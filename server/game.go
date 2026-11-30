package main

import (
	"math/rand"
	"strings"
	"time"
	"unicode"
)

// A device deals abstract game events. The room never serializes its private slots.
type Charge struct{ Effect string }
type Magazine interface {
	Refill(*rand.Rand, Charge)
	Spin(*rand.Rand)
	Activate(*rand.Rand, bool) (Charge, bool)
}
type Ring struct {
	slots  []*Charge
	cursor int
}

func (r *Ring) Refill(rng *rand.Rand, charge Charge) {
	clear(r.slots)
	r.cursor = 0
	r.slots[rng.Intn(len(r.slots))] = &charge
}
func (r *Ring) Spin(rng *rand.Rand) { r.cursor = rng.Intn(len(r.slots)) }
func (r *Ring) Activate(rng *rand.Rand, spin bool) (Charge, bool) {
	if spin {
		r.Spin(rng)
	}
	i := r.cursor
	r.cursor = (i + 1) % len(r.slots)
	if r.slots[i] == nil {
		return Charge{}, false
	}
	c := *r.slots[i]
	r.slots[i] = nil
	return c, true
}

type Device struct {
	Name     string
	Magazine Magazine
	Load     Charge
}

type Player struct {
	Wounded bool `json:"wounded"`
	Wallet
	Lean      int    `json:"lean"`
	ID        int    `json:"id"`
	Name      string `json:"name"`
	Bot       bool   `json:"bot"`
	Alive     bool   `json:"alive"`
	Connected bool   `json:"connected"`
}
type Shot struct {
	Body      bool        `json:"body,omitempty"`
	Direction *[3]float32 `json:"direction,omitempty"`
	Seq       int         `json:"seq"`
	Actor     int         `json:"actor"`
	Target    int         `json:"target"`
	Spin      bool        `json:"spin"`
	Hit       bool        `json:"hit"`
	Seed      int         `json:"seed"`
	Effect    string      `json:"effect"`
}
type State struct {
	RoundRules
	Boosted         bool      `json:"boosted"`
	Mode            string    `json:"mode"`
	LightsOut       bool      `json:"lightsOut"`
	Radio           *station  `json:"radio"`
	IndependentSpin bool      `json:"independentSpin"`
	SpinSeq         int       `json:"spinSeq"`
	SpinActor       int       `json:"spinActor"`
	Phase           string    `json:"phase"`
	Revision        int       `json:"revision"`
	Round           int       `json:"round"`
	Turn            int       `json:"turn"`
	Winner          int       `json:"winner"`
	Host            int       `json:"host"`
	Players         []*Player `json:"players"`
	Shot            *Shot     `json:"shot,omitempty"`
}
type Room struct {
	State
	rng         *rand.Rand
	bombOwner   int
	device      Device
	serial      int
	seated      bool
	custom      []recording
	customIndex int
	mix         []int
}

func NewRoom(rng *rand.Rand) *Room {
	g := &Room{State: State{Mode: classicMode, Radio: &station{Mode: defaultStation}, IndependentSpin: true, Phase: "lobby", Turn: -1, Winner: -1, Host: -1}, rng: rng, device: Device{"Карусель", &Ring{slots: make([]*Charge, 6)}, Charge{"burst"}}}
	g.playNext(time.Now().UnixMilli(), false)
	return g
}
func (g *Room) byID(id int) *Player {
	for _, p := range g.Players {
		if p.ID == id {
			return p
		}
	}
	return nil
}
func (g *Room) join(name string, bot bool) (*Player, string) {
	if g.Phase != "lobby" {
		return nil, "Матч уже идёт"
	}
	if len(g.Players) >= 5 {
		return nil, "Все места заняты"
	}
	runes := []rune(strings.TrimSpace(strings.Map(func(r rune) rune {
		if unicode.IsControl(r) || r == '<' || r == '>' {
			return -1
		}
		return r
	}, name)))
	if len(runes) > 16 {
		runes = runes[:16]
	}
	name = strings.TrimSpace(string(runes))
	if name == "" {
		name = "Гость"
	}
	g.serial++
	p := &Player{ID: g.serial, Name: name, Bot: bot, Alive: true, Connected: true}
	g.Players = append(g.Players, p)
	if g.Host == -1 && !bot {
		g.Host = p.ID
	}
	g.Revision++
	return p, ""
}
func (g *Room) start(id int) string {
	if id != g.Host || g.Phase != "lobby" || len(g.Players) < 2 {
		return "Старт доступен ведущему при двух участниках"
	}
	if !g.seated {
		g.rng.Shuffle(len(g.Players), func(i, j int) {
			g.Players[i], g.Players[j] = g.Players[j], g.Players[i]
		})
		g.seated = true
	}
	g.Phase = "match"
	g.Turn = g.Players[g.rng.Intn(len(g.Players))].ID
	g.Round = 1
	g.beginRound()
	g.SpinSeq, g.SpinActor = 0, 0
	g.Shot = nil
	g.Winner = -1
	g.Revision++
	return ""
}
func (g *Room) survivors() int {
	n := 0
	for _, p := range g.Players {
		if p.Alive {
			n++
		}
	}
	return n
}
func (g *Room) settle(actor int, pass bool) {
	if g.survivors() <= 1 {
		winner := -1
		for _, p := range g.Players {
			if p.Alive {
				winner = p.ID
			}
		}
		g.finish(winner)
		return
	}
	if !pass {
		return
	}
	i := 0
	for i < len(g.Players) && g.Players[i].ID != actor {
		i++
	}
	for n := 1; n <= len(g.Players); n++ {
		offset := n
		if g.Reverse {
			offset = -n
		}
		p := g.Players[(i+offset+len(g.Players))%len(g.Players)]
		if p.Alive {
			g.Turn = p.ID
			return
		}
	}
}
func (g *Room) spin(id, revision int) string {
	if g.Phase != "match" || g.Revision != revision || g.Turn != id {
		return "Ход уже изменился"
	}
	g.device.Magazine.Spin(g.rng)
	g.Revision++
	g.SpinSeq = g.Revision
	g.SpinActor = id
	return ""
}
func (g *Room) move(id, target, revision int, spin, body bool) string {
	if g.Phase != "match" || revision != g.Revision || id != g.Turn {
		return "Ход уже изменился"
	}
	if g.Global == "self" && target != id {
		return "В этом раунде можно выбрать только себя"
	}
	bomb := target == bombTarget && g.BombEnd != 0
	p := g.byID(target)
	lamp := target == lampTarget && !g.LightsOut
	box := target == speakerTarget && !g.Radio.Broken
	if !bomb && !box && !lamp && target != missTarget && (p == nil || !p.Alive) {
		return "Выберите участника в игре"
	}
	charge, hit := g.device.Magazine.Activate(g.rng, spin)
	g.Revision++
	g.Shot = &Shot{Body: body && target != id && p != nil, Seq: g.Revision, Actor: id, Target: target, Spin: spin, Hit: hit, Seed: int(g.rng.Int31n(1 << 30)), Effect: charge.Effect}
	if g.Mode == madnessMode && id == target {
		p.earn(300)
	}
	if hit && bomb {
		g.Shot.Effect = "explosion"
		g.explode(id)
		return ""
	}
	if hit && box {
		g.Radio.Broken = true
		g.Radio.Seq++
		g.Shot.Effect = "speaker"
	} else if hit && lamp {
		g.LightsOut = true
		g.Shot.Effect = "lamp"
	} else if hit && target == missTarget {
		g.Shot.Effect = "miss"
	} else if hit && p.Helmet {
		p.Helmet = false
		g.Shot.Effect = "helmet"
	} else if hit && body && target != id && !p.Wounded {
		p.Wounded = true
		g.Shot.Effect = "wound"
	} else if hit {
		if body && target != id {
			g.Shot.Effect = "bodyKill"
		}
		g.eliminate(p, id)
	}
	g.settle(id, hit || target != id)
	if hit && g.Phase == "match" {
		dead := p != nil && !p.Alive
		if g.FixedRing {
			if g.device.Magazine.(*Ring).remaining() == 0 {
				g.Round++
				g.beginRound()
			}
		} else if dead {
			g.Round++
			g.beginRound()
		} else if r, ok := g.device.Magazine.(*Ring); !ok || r.remaining() == 0 {
			g.device.Magazine.Refill(g.rng, g.device.Load)
		}
	}
	for _, reward := range modes[g.Mode].rewards {
		reward(g, *g.Shot)
	}
	return ""
}
func (g *Room) aimedMove(id, target, revision, seenLean int, spin, body bool) string {
	for _, modify := range modes[g.Mode].modifiers {
		target = modify(g, id, target, seenLean)
	}
	return g.move(id, target, revision, spin, body)
}
func (g *Room) botTurn() {
	p := g.byID(g.Turn)
	if g.Phase != "match" || p == nil || !p.Bot {
		return
	}
	var targets []int
	for _, q := range g.Players {
		if q.Alive {
			targets = append(targets, q.ID)
		}
	}
	target := targets[g.rng.Intn(len(targets))]
	if g.Mode == madnessMode {
		if p.Wounded && p.Cash >= prices["medkit"] {
			g.buy(p.ID, g.Revision, "medkit", "")
		}
		if !p.Helmet && p.Cash >= 2000 && g.rng.Intn(4) == 0 {
			g.buy(p.ID, g.Revision, "helmet", "")
		}
		if (p.Sick || p.Blind) && p.Cash >= 1500 {
			g.buy(p.ID, g.Revision, "milk", "")
		}
		if g.Global == "self" {
			target = p.ID
		}
	}
	seenLean := g.byID(target).Lean
	if target != p.ID {
		// Sometimes a bot tracks the old upright position or guesses wrong in the dark.
		if p.Sick && g.rng.Intn(8) != 0 || (p.Blind || g.LightsOut && !p.Night) && g.rng.Intn(3) != 0 {
			target = missTarget
		}
		if seenLean != 0 && g.rng.Intn(2) == 0 {
			seenLean = 0
		}
	}
	g.aimedMove(p.ID, target, g.Revision, seenLean, g.rng.Intn(2) == 0, target != p.ID && g.rng.Intn(3) != 0)
}
func (g *Room) returnLobby(id int) string {
	if g.Phase != "end" || id != g.Host {
		return "В лобби может вернуть ведущий после матча"
	}
	seats := g.Players[:0]
	for _, p := range g.Players {
		if p.Connected {
			p.Wounded = false
			p.Alive = true
			p.Lean = 0
			seats = append(seats, p)
		}
	}
	g.Players = seats
	g.RoundRules = RoundRules{}
	for _, p := range g.Players {
		p.Night = false
		p.Helmet = false
		p.Blind = false
		p.Sick = false
		p.Frozen = false
	}
	g.Phase = "lobby"
	g.repairRadio()
	g.LightsOut = false
	g.Turn = -1
	g.Winner = -1
	g.Round = 0
	g.SpinSeq, g.SpinActor = 0, 0
	g.Shot = nil
	g.Revision++
	return ""
}
func (g *Room) leave(id int) {
	p := g.byID(id)
	if p == nil {
		return
	}
	p.Connected = false
	p.Alive = false
	g.Revision++
	if g.Host == id {
		g.Host = -1
		for _, q := range g.Players {
			if q.Connected && !q.Bot {
				g.Host = q.ID
				break
			}
		}
	}
	if g.Phase == "lobby" {
		for i, q := range g.Players {
			if q == p {
				g.Players = append(g.Players[:i], g.Players[i+1:]...)
				break
			}
		}
	} else if g.Phase == "match" {
		g.settle(id, id == g.Turn)
	}
}
