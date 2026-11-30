package main

import (
	"strings"
	"time"
)

const bombTarget = -13

var prices = map[string]int{"night": 2000, "helmet": 2000, "reverse": 1000, "vodka": 1000, "coolant": 1500, "milk": 1500, "book": 4750, "bomb": 1700, "snow": 900, "medkit": 1000, "add": 700, "remove": 500, "all": 2000, "loaf": 5000, "chaos": 2500}
var globals = []string{"blind", "sick", "bomb", "zero", "grant", "all", "self", "freeze"}

type Wallet struct {
	Frozen    bool `json:"frozen"`
	Earned    int  `json:"earned"`
	Purchases int  `json:"purchases"`
	Cash      int  `json:"cash"`
	Helmet    bool `json:"helmet"`
	Night     bool `json:"night"`
	Blind     bool `json:"blind"`
	Sick      bool `json:"sick"`
	Loaves    int  `json:"loaves"`
}
type RoundRules struct {
	Global    string `json:"global"`
	Reverse   bool   `json:"reverse"`
	BombEnd   int64  `json:"bombEnd"`
	FixedRing bool   `json:"fixedRing"`
}

func (r *Ring) remaining() int {
	n := 0
	for _, c := range r.slots {
		if c != nil {
			n++
		}
	}
	return n
}
func (g *Room) fillRing(count int) {
	r := g.device.Magazine.(*Ring)
	clear(r.slots)
	for _, i := range g.rng.Perm(len(r.slots))[:count] {
		r.slots[i] = &g.device.Load
	}
}
func (g *Room) beginRound() {
	g.device.Magazine.Refill(g.rng, g.device.Load)
	if g.Mode != madnessMode {
		return
	}
	g.Global = ""
	g.FixedRing = false
	for _, p := range g.Players {
		p.Frozen = false
		p.Blind = false
		p.Sick = false
	}
	if g.rng.Intn(100) < g.globalChance() {
		g.applyGlobal(globals[g.rng.Intn(len(globals))])
	}
}
func (g *Room) globalChance() int {
	if g.Boosted {
		return 50
	}
	return 10
}
func (g *Room) applyGlobal(kind string) {
	g.Global = kind
	switch kind {
	case "freeze":
		for _, p := range g.Players {
			p.Lean = 0
		}
	case "bomb":
		if g.BombEnd == 0 {
			g.armBomb(0)
		}
	case "all", "self":
		g.FixedRing = true
		count := 6
		if kind == "self" {
			count = 5
		}
		g.fillRing(count)
	default:
		for _, p := range g.Players {
			if !p.Alive {
				continue
			}
			switch kind {
			case "blind":
				p.Blind = true
			case "sick":
				p.Sick = true
			case "grant":
				p.earn(4500)
			case "zero":
				p.Cash = 0
			}
		}
	}
}
func (p *Player) earn(amount int) {
	p.Cash += amount
	p.Earned += amount
}

func (g *Room) armBomb(owner int) {
	g.bombOwner = owner
	g.BombEnd = time.Now().Add(40 * time.Second).UnixMilli()
}
func (g *Room) eliminate(p *Player, killer int) {
	if !p.Alive {
		return
	}
	p.Alive = false
	if g.Mode == madnessMode {
		p.Cash = max(0, p.Cash-2000)
		if actor := g.byID(killer); actor != nil && actor != p {
			actor.earn(500)
		}
	}
}
func (g *Room) finish(winner int) {
	g.Winner = winner
	g.Phase = "end"
	g.Turn = -1
	g.BombEnd = 0
	if p := g.byID(winner); p != nil && g.Mode == madnessMode {
		p.earn(1000)
	}
}
func (g *Room) explode(killer int) {
	kills := g.survivors()
	actor := g.byID(killer)
	if actor != nil && actor.Alive {
		kills--
	}
	for _, p := range g.Players {
		g.eliminate(p, 0)
	}
	if actor != nil {
		actor.earn(500 * kills)
	}
	g.finish(-1)
}
func (g *Room) expireBomb(now int64) bool {
	if g.Phase != "match" || g.BombEnd == 0 || now < g.BombEnd {
		return false
	}
	g.Revision++
	g.Shot = &Shot{Seq: g.Revision, Effect: "timeout", Seed: g.rng.Intn(1 << 30)}
	g.explode(g.bombOwner)
	return true
}
func (g *Room) buy(id, revision int, item, name string) string {
	price, ok := prices[item]
	p := g.byID(id)
	if !ok || g.Mode != madnessMode || g.Phase != "match" || p == nil || !p.Alive || revision != g.Revision {
		return "Покупка сейчас недоступна"
	}
	if p.Cash < price {
		return "Недостаточно денег"
	}
	var others []*Player
	for _, q := range g.Players {
		if q != p && q.Alive {
			others = append(others, q)
		}
	}
	advanceRound := false
	r := g.device.Magazine.(*Ring)
	switch item {
	case "chaos":
		if g.Boosted {
			return "Шанс событий уже повышен"
		}
		g.Boosted = true
	case "helmet":
		if p.Helmet {
			return "Каска уже надета"
		}
		p.Helmet = true
	case "night":
		if p.Night {
			return "Очки уже надеты"
		}
		p.Night = true
	case "reverse":
		g.Reverse = !g.Reverse
	case "vodka", "coolant", "snow":
		candidates := others[:0]
		for _, q := range others {
			if item == "vodka" && !q.Sick || item == "coolant" && !q.Blind || item == "snow" && !q.Frozen && g.Global != "freeze" {
				candidates = append(candidates, q)
			}
		}
		if len(candidates) == 0 {
			return "Нет подходящей цели"
		}
		q := candidates[g.rng.Intn(len(candidates))]
		if item == "vodka" {
			q.Sick = true
		} else if item == "snow" {
			q.Frozen = true
			q.Lean = 0
		} else {
			q.Blind = true
		}
	case "medkit":
		if !p.Wounded {
			return "Аптечка нужна при ранении"
		}
		p.Wounded = false
	case "milk":
		if !p.Sick && !p.Blind {
			return "Вы здоровы"
		}
		p.Sick = false
		p.Blind = false
	case "bomb":
		if g.BombEnd != 0 {
			return "Таймер уже запущен"
		}
		g.armBomb(id)
	case "book":
		var victim *Player
		for _, q := range others {
			if strings.EqualFold(q.Name, strings.TrimSpace(name)) {
				if victim != nil {
					return "Несколько игроков с таким именем"
				}
				victim = q
			}
		}
		if victim == nil {
			return "Введите имя живого соперника"
		}
		g.Shot = &Shot{Seq: g.Revision + 1, Actor: id, Target: victim.ID, Effect: "book", Seed: g.rng.Intn(1 << 30)}
		g.eliminate(victim, id)
		g.settle(victim.ID, g.Turn == victim.ID)
		if g.Phase == "match" && !g.FixedRing {
			advanceRound = true
		}
	case "loaf":
		p.Loaves++
		g.finish(id)
	case "all":
		if g.FixedRing || r.remaining() == len(r.slots) {
			return "Барабан недоступен"
		}
		g.fillRing(len(r.slots))
		g.FixedRing = true
	case "add", "remove":
		if g.FixedRing {
			return "Состав барабана закреплён"
		}
		add := item == "add"
		if add && r.remaining() == len(r.slots) || !add && r.remaining() <= 1 {
			return "Достигнут предел патронов"
		}
		for _, i := range g.rng.Perm(len(r.slots)) {
			if add && r.slots[i] == nil {
				r.slots[i] = &g.device.Load
				break
			}
			if !add && r.slots[i] != nil {
				r.slots[i] = nil
				break
			}
		}
	}
	p.Purchases++
	p.Cash -= price
	if advanceRound {
		g.Round++
		g.beginRound()
	}
	g.Revision++
	return ""
}
