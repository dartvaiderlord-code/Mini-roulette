package main

import (
	"bufio"
	"bytes"
	"crypto/rand"
	"crypto/sha256"
	_ "embed"
	"encoding/hex"
	"encoding/json"
	"io"
	"net"
	"net/url"
	"path/filepath"
	"regexp"
	"strings"
	"time"
)

const speakerTarget = -11
const staticMillis = 864
const maxSongBytes = 32 << 20

//go:embed catalog.json
var catalogJSON []byte

type track struct {
	File       string  `json:"file"`
	Title      string  `json:"title"`
	Duration   int64   `json:"duration"`
	BPM        float64 `json:"bpm,omitempty"`
	BeatOffset float64 `json:"beatOffset,omitempty"`
}

var catalog struct {
	Favorite track
	Offline  []track
}

func init() {
	if err := json.Unmarshal(catalogJSON, &catalog); err != nil || len(catalog.Offline) == 0 {
		panic("invalid radio catalog")
	}
}

const defaultPlaylist = "PL_if7n6yJWsmkVnH_jh6eyTuo5J3dzajU"

type youtubeSource struct {
	Playlist string `json:"playlist,omitempty"`
	Video    string `json:"video,omitempty"`
}

var playlistID = regexp.MustCompile(`^[a-zA-Z0-9_-]{2,128}$`)
var videoID = regexp.MustCompile(`^[a-zA-Z0-9_-]{11}$`)

func parseYouTube(raw string) (youtubeSource, bool) {
	raw = strings.TrimSpace(raw)
	if !strings.Contains(raw, "://") {
		raw = "https://" + raw
	}
	u, err := url.Parse(raw)
	if err != nil || (u.Scheme != "https" && u.Scheme != "http") || u.User != nil || u.Port() != "" {
		return youtubeSource{}, false
	}
	path := strings.Trim(u.Path, "/")
	var video string
	switch strings.ToLower(u.Hostname()) {
	case "youtube.com", "www.youtube.com", "m.youtube.com", "music.youtube.com":
		if path == "watch" || path == "playlist" {
			if list := u.Query().Get("list"); list != "" {
				return youtubeSource{Playlist: list}, playlistID.MatchString(list)
			}
			if path == "watch" {
				video = u.Query().Get("v")
			}
		} else if strings.HasPrefix(path, "live/") || strings.HasPrefix(path, "embed/") {
			_, video, _ = strings.Cut(path, "/")
		}
	case "youtu.be":
		if list := u.Query().Get("list"); list != "" {
			return youtubeSource{Playlist: list}, playlistID.MatchString(list)
		}
		video = path
	}
	return youtubeSource{Video: video}, videoID.MatchString(video)
}

func (g *Room) setYouTube(id int, raw string) string {
	r := g.Radio
	if id != g.Host || r.Broken || r.Mode != "youtube" {
		return "Источник может изменить ведущий в режиме YouTube"
	}
	source, ok := parseYouTube(raw)
	if !ok {
		return "Введите ссылку YouTube на плейлист или трансляцию"
	}
	r.YouTube = source
	r.Index = 0
	g.playNext(time.Now().UnixMilli(), false)
	return ""
}

type station struct {
	YouTube youtubeSource `json:"youtube"`
	Mode    string        `json:"mode"`
	Seq     int           `json:"seq"`
	Broken  bool          `json:"broken"`
	Starts  int64         `json:"starts"`
	Index   int           `json:"index"`
	Track   track         `json:"track"`
}
type recording struct {
	track
	data []byte
}

func (g *Room) playNext(now int64, gap bool) {
	r := g.Radio
	r.Seq++
	r.Starts = now
	if gap {
		r.Starts += staticMillis
	}
	switch r.Mode {
	case "offline":
		if len(g.mix) == 0 {
			g.mix = g.rng.Perm(len(catalog.Offline))
			if len(g.mix) > 1 && catalog.Offline[g.mix[0]].File == r.Track.File {
				g.mix[0], g.mix[1] = g.mix[1], g.mix[0]
			}
		}
		r.Track = catalog.Offline[g.mix[0]]
		g.mix = g.mix[1:]
	case "favorite":
		r.Track = catalog.Favorite
		if g.custom != nil {
			r.Track = g.custom.track
		}
	case "youtube":
		if gap && r.YouTube.Video == "" {
			r.Index++
		}
		r.Track = track{Title: "YouTube"}
	}
}
func (g *Room) changeRadio(id int, mode string, advance bool, seq int) string {
	r := g.Radio
	if id != g.Host || r.Broken {
		return "Колонкой управляет ведущий, пока она исправна"
	}
	if advance {
		if r.Mode != "youtube" || seq != r.Seq {
			return "Трек уже изменился"
		}
		g.playNext(time.Now().UnixMilli(), true)
	} else {
		if mode != "offline" && mode != "youtube" && mode != "favorite" {
			return "Неизвестный режим колонки"
		}
		if mode != r.Mode {
			r.Mode = mode
			r.Index = 0
			g.playNext(time.Now().UnixMilli(), false)
		}
	}
	return ""
}
func (g *Room) repairRadio() {
	if g.Radio.Broken {
		g.Radio.Broken = false
		g.playNext(time.Now().UnixMilli(), false)
	}
}
func (g *Room) radioDue(now int64) bool {
	r := g.Radio
	if r.Broken || r.Mode == "youtube" || now < r.Starts+r.Track.Duration {
		return false
	}
	g.playNext(now, true)
	return true
}
func mediaTicket() string {
	var b [24]byte
	if _, err := rand.Read(b[:]); err != nil {
		panic(err)
	}
	return hex.EncodeToString(b[:])
}
func (t *table) owner(ticket string) *client {
	for c := range t.peers {
		if ticket != "" && c.ticket == ticket {
			return c
		}
	}
	return nil
}
func (t *table) media(conn net.Conn, in *bufio.Reader, q command) {
	conn.SetDeadline(time.Now().Add(2 * time.Minute))
	enc := json.NewEncoder(conn)
	fail := func(s string) { enc.Encode(map[string]string{"error": s}) }
	t.Lock()
	owner := t.owner(q.Ticket)
	room := t.game
	if owner == nil {
		t.Unlock()
		fail("Нет подключения к комнате")
		return
	}
	if q.Type == "fetch" {
		song := room.custom
		t.Unlock()
		if song == nil || song.File != q.File {
			fail("Трек изменился")
			return
		}
		if enc.Encode(map[string]int{"size": len(song.data)}) == nil {
			io.Copy(conn, bytes.NewReader(song.data))
		}
		return
	}
	if owner.id != room.Host || t.uploading != nil || q.Size <= 0 || q.Size > maxSongBytes ||
		(q.File != ".mp3" && q.File != ".ogg" && q.File != ".wav") {
		t.Unlock()
		fail("Загрузка недоступна или файл превышает лимит")
		return
	}
	t.uploading = owner
	t.Unlock()
	defer func() {
		t.Lock()
		if t.uploading == owner {
			t.uploading = nil
		}
		t.Unlock()
	}()
	if enc.Encode(map[string]bool{"ready": true}) != nil {
		return
	}
	b := make([]byte, q.Size)
	if _, err := io.ReadFull(in, b); err != nil {
		return
	}
	duration := durationOf(q.File, b)
	if duration < 500 || duration > 3600000 {
		fail("Нужен аудиотрек длительностью от 0,5 секунды до часа")
		return
	}
	digest := sha256.Sum256(b)
	key := hex.EncodeToString(digest[:]) + q.File
	title := []rune(strings.TrimSpace(filepath.Base(q.Name)))
	if len(title) > 64 {
		title = title[:64]
	}
	t.Lock()
	defer t.Unlock()
	if room != t.game || t.owner(q.Ticket) != owner || room.Host != owner.id {
		fail("Ведущий сменился")
		return
	}
	room.custom = &recording{track{File: key, Title: string(title), Duration: duration}, b}
	if !room.Radio.Broken {
		room.Radio.Mode = "favorite"
		room.playNext(time.Now().UnixMilli(), false)
	}
	t.notify()
	enc.Encode(map[string]bool{"ok": true})
}
func (t *table) radioClock() {
	ticker := time.NewTicker(200 * time.Millisecond)
	for now := range ticker.C {
		t.Lock()
		if len(t.peers) > 0 && t.game.radioDue(now.UnixMilli()) {
			t.notify()
		}
		t.Unlock()
	}
}
