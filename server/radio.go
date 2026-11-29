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
	"path/filepath"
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

const defaultStation = "party"
const maxPlaylistBytes = 128 << 20
const maxPlaylistTracks = 32

var catalog map[string][]track

func init() {
	if err := json.Unmarshal(catalogJSON, &catalog); err != nil || len(catalog[defaultStation]) == 0 {
		panic("invalid radio catalog")
	}
}

type station struct {
	Mode          string `json:"mode"`
	Seq           int    `json:"seq"`
	Broken        bool   `json:"broken"`
	Starts        int64  `json:"starts"`
	Track         track  `json:"track"`
	CustomVersion int    `json:"customVersion"`
	CustomCount   int    `json:"customCount"`
}

type recording struct {
	track
	data []byte
}

func (g *Room) playNext(now int64, gap bool) {
	r := g.Radio
	previous := r.Track.File
	r.Seq++
	r.Starts = now
	r.Track = track{}
	if r.Mode == "custom" {
		if len(g.custom) > 0 {
			r.Track = g.custom[g.customIndex].track
			g.customIndex = (g.customIndex + 1) % len(g.custom)
		}
	} else if songs := catalog[r.Mode]; len(songs) > 0 {
		if len(g.mix) == 0 {
			g.mix = g.rng.Perm(len(songs))
			if len(g.mix) > 1 && songs[g.mix[0]].File == previous {
				g.mix[0], g.mix[1] = g.mix[1], g.mix[0]
			}
		}
		r.Track = songs[g.mix[0]]
		g.mix = g.mix[1:]
	}
	if gap && r.Track.File != "" {
		r.Starts += staticMillis
	}
}

func (g *Room) startStation(mode string) {
	g.Radio.Mode = mode
	g.mix = nil
	g.customIndex = 0
	g.playNext(time.Now().UnixMilli(), false)
}

func (g *Room) changeRadio(id int, mode string) string {
	r := g.Radio
	if id != g.Host || r.Broken {
		return "Колонкой управляет ведущий, пока она исправна"
	}
	switch mode {
	case "party", "horror", "custom":
		if mode != r.Mode {
			g.startStation(mode)
		}
	default:
		return "Неизвестный режим колонки"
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
	if r.Broken || r.Track.Duration <= 0 || now < r.Starts+r.Track.Duration {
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
		var song *recording
		for i := range room.custom {
			if room.custom[i].File == q.File {
				song = &room.custom[i]
				break
			}
		}
		t.Unlock()
		if song == nil {
			fail("Трек изменился")
			return
		}
		if enc.Encode(map[string]int{"size": len(song.data)}) == nil {
			io.Copy(conn, bytes.NewReader(song.data))
		}
		return
	}
	if owner.id != room.Host || room.Radio.Broken || t.uploading != nil || q.Count < 1 || q.Count > maxPlaylistTracks {
		t.Unlock()
		fail("Загрузка подборки недоступна")
		return
	}
	t.uploading = owner
	t.Unlock()
	defer func() {
		t.Lock()
		t.uploading = nil
		t.Unlock()
	}()

	if enc.Encode(map[string]bool{"ready": true}) != nil {
		return
	}
	songs := make([]recording, 0, q.Count)
	totalBytes := 0
	for i := 0; i < q.Count; i++ {
		var file command
		line, err := in.ReadSlice('\n')
		if err != nil || json.Unmarshal(line, &file) != nil {
			return
		}
		if file.Size <= 0 || file.Size > maxSongBytes || totalBytes+file.Size > maxPlaylistBytes ||
			(file.File != ".mp3" && file.File != ".ogg" && file.File != ".wav") {
			fail("Выберите MP3, OGG или WAV до 32 МиБ на файл и 128 МиБ на подборку")
			return
		}
		if enc.Encode(map[string]bool{"ready": true}) != nil {
			return
		}
		data := make([]byte, file.Size)
		if _, err := io.ReadFull(in, data); err != nil {
			return
		}
		duration := durationOf(file.File, data)
		if duration < 500 || duration > 3600000 {
			fail("Каждый трек должен длиться от 0,5 секунды до часа")
			return
		}
		hash := sha256.Sum256(data)
		key := hex.EncodeToString(hash[:]) + file.File
		title := []rune(strings.TrimSpace(filepath.Base(file.Name)))
		if len(title) > 64 {
			title = title[:64]
		}
		songs = append(songs, recording{track{File: key, Title: string(title), Duration: duration}, data})
		totalBytes += file.Size
		if enc.Encode(map[string]bool{"ok": true}) != nil {
			return
		}
	}

	t.Lock()
	defer t.Unlock()
	if room != t.game || t.owner(q.Ticket) != owner || room.Host != owner.id || room.Radio.Broken {
		fail("Колонка или ведущий сменились во время загрузки")
		return
	}
	room.custom = songs
	room.Radio.CustomVersion++
	room.Radio.CustomCount = len(songs)
	room.startStation("custom")
	t.notify()
	enc.Encode(map[string]bool{"ok": true})
}

func (t *table) radioClock() {
	ticker := time.NewTicker(200 * time.Millisecond)
	for now := range ticker.C {
		t.Lock()
		if t.game.expireBomb(now.UnixMilli()) {
			t.notify()
		}
		if len(t.peers) > 0 && t.game.radioDue(now.UnixMilli()) {
			t.notify()
		}
		t.Unlock()
	}
}
