package main

import (
	"math/rand"
	"testing"
)

func match(t *testing.T, n int) *Room {
	t.Helper()
	g := NewRoom(rand.New(rand.NewSource(93)))
	for i := 0; i < n; i++ {
		if _, e := g.join("гость", false); e != "" {
			t.Fatal(e)
		}
	}
	if e := g.start(g.Host); e != "" {
		t.Fatal(e)
	}
	return g
}
func TestRingAdvancesAndSpinRepositions(t *testing.T) {
	rng := rand.New(rand.NewSource(83))
	r := &Ring{slots: make([]*Charge, 6)}
	for k := 0; k < 20; k++ {
		r.Refill(rng, Charge{"burst"})
		hits := 0
		for i := 0; i < 6; i++ {
			if c, h := r.Activate(rng, false); h {
				hits++
				if c.Effect != "burst" {
					t.Fatal(c)
				}
			}
		}
		if hits != 1 || r.cursor != 0 {
			t.Fatalf("cycle hits %d cursor %d", hits, r.cursor)
		}
	}
	r.Refill(rng, Charge{"burst"})
	reference := rand.New(rand.NewSource(94))
	expected := reference.Intn(6)
	r.Activate(rand.New(rand.NewSource(94)), true)
	if r.cursor != (expected+1)%6 {
		t.Fatal("spin did not select slot")
	}
}
func TestRulesSpectatorAndRematch(t *testing.T) {
	g := match(t, 3)
	g.device.Magazine = &Ring{slots: []*Charge{nil, nil, {Effect: "burst"}}}
	a, b, c := g.Players[0].ID, g.Players[1].ID, g.Players[2].ID
	g.Turn = a // Exercise a full clockwise sequence from seat one.
	if e := g.move(a, a, g.Revision, false, false); e != "" || g.Turn != a {
		t.Fatal("self blank", e)
	}
	if e := g.move(a, c, g.Revision, false, false); e != "" || g.Turn != b {
		t.Fatal("other blank", e)
	}
	before := g.Revision
	if g.move(b, c, before-1, false, false) == "" || g.move(a, b, before, false, false) == "" || g.move(b, -8, before, false, false) == "" || g.Revision != before {
		t.Fatal("invalid move mutated state")
	}
	if e := g.move(b, c, g.Revision, false, false); e != "" || g.Turn != a || g.Round != 2 || g.byID(c).Alive || !g.Shot.Hit {
		t.Fatal("hit", e, g.State)
	}
	if g.move(c, a, g.Revision, false, false) == "" || g.move(g.Turn, c, g.Revision, false, false) == "" {
		t.Fatal("spectator involved in move")
	}
	g.device.Magazine = &Ring{slots: []*Charge{{Effect: "burst"}}}
	if e := g.move(g.Turn, a, g.Revision, false, false); e != "" || g.Phase != "end" || g.Winner != b {
		t.Fatal("finish", e)
	}
	if g.returnLobby(-1) == "" || g.returnLobby(g.Host) != "" || g.start(g.Host) != "" || g.survivors() != 3 || g.Round != 1 {
		t.Fatal("rematch")
	}
}
func TestLobbyAndDeparture(t *testing.T) {
	g := match(t, 5)
	a := g.Host
	index := 0
	for g.Players[index].ID != a {
		index++
	}
	b := g.Players[(index+1)%len(g.Players)].ID
	if p, _ := g.join("late", false); p != nil {
		t.Fatal("late join")
	}
	g.Turn = a
	g.leave(a)
	if g.Host == a || g.Turn != b || g.byID(a).Alive {
		t.Fatal("host departure")
	}
	for _, p := range g.Players {
		if p.ID != b && p.ID != a {
			g.leave(p.ID)
		}
	}
	if g.Winner != b {
		t.Fatal("remaining player should win")
	}
	if g.returnLobby(b) != "" || len(g.Players) != 1 || g.start(b) == "" {
		t.Fatal("room reset")
	}
	for len(g.Players) < 5 {
		g.join("вход", false)
	}
	if p, _ := g.join("шестой", false); p != nil {
		t.Fatal("sixth player admitted")
	}
}
func TestSizeAndBots(t *testing.T) {
	for n := 2; n <= 5; n++ {
		g := match(t, n)
		for _, p := range g.Players {
			p.Bot = true
		}
		for i := 0; i < 1024 && g.Phase == "match"; i++ {
			g.botTurn()
		}
		if g.Phase != "end" || g.survivors() != 1 || g.Round != n-1 {
			t.Fatal("bot match", n, g.State)
		}
	}
}

func TestSpinCommandPreservesTurnAndCharge(t *testing.T) {
	g := match(t, 3)
	r := g.device.Magazine.(*Ring)
	initial := g.Revision
	actor := g.Turn
	other := g.Players[0].ID
	if other == actor {
		other = g.Players[1].ID
	}
	if g.spin(other, initial) == "" || g.spin(actor, initial-1) == "" {
		t.Fatal("invalid spin accepted")
	}
	if g.spin(actor, initial) != "" || g.SpinSeq != initial+1 || g.SpinActor != actor || g.Turn != actor || g.Round != 1 || g.Shot != nil {
		t.Fatal(g.State)
	}
	hits := 0
	for _, slot := range r.slots {
		if slot != nil {
			hits++
		}
	}
	if hits != 1 || g.move(actor, actor, initial, false, false) == "" || g.move(actor, actor, g.Revision, false, false) != "" {
		t.Fatal("unexpected state after independent spin")
	}
}

func TestShootingSpeakerConsumesSlotAndRepairsForRematch(t *testing.T) {
	g := match(t, 2)
	r := g.device.Magazine.(*Ring)
	clear(r.slots)
	r.cursor = 0
	charge := Charge{"burst"}
	r.slots[1] = &charge
	a, b := g.Turn, g.Players[0].ID
	if a == b {
		b = g.Players[1].ID
	}
	if e := g.move(a, speakerTarget, g.Revision, false, false); e != "" || g.Radio.Broken || g.Turn != b || g.Shot.Hit {
		t.Fatal(e, g.State)
	}
	if e := g.move(b, speakerTarget, g.Revision, false, false); e != "" || !g.Radio.Broken || g.Turn != a || g.Shot.Effect != "speaker" || g.Round != 1 || g.survivors() != 2 {
		t.Fatal(e, g.State)
	}
	before := g.Revision
	if e := g.move(a, speakerTarget, before, false, false); e == "" || g.Revision != before {
		t.Fatal("accepted a broken target")
	}
	clear(r.slots)
	r.slots[r.cursor] = &charge
	if e := g.move(a, b, g.Revision, false, false); e != "" || g.Phase != "end" {
		t.Fatal(e)
	}
	if e := g.returnLobby(g.Host); e != "" || g.Radio.Broken {
		t.Fatal("speaker not repaired", e)
	}
}
func TestRoomPlaylists(t *testing.T) {
	g := match(t, 2)
	if g.Radio.Mode != "party" || g.changeRadio(-1, "horror") == "" {
		t.Fatal(g.Radio)
	}
	for _, mode := range []string{"party", "horror"} {
		if e := g.changeRadio(g.Host, mode); e != "" {
			t.Fatal(e)
		}
		if len(catalog[mode]) == 0 {
			t.Fatal("empty built-in playlist", mode)
		}
		first := g.Radio.Track.File
		seen := map[string]bool{first: true}
		for i := 1; i < len(catalog[mode]); i++ {
			now := g.Radio.Starts + g.Radio.Track.Duration
			if !g.radioDue(now) || seen[g.Radio.Track.File] || g.Radio.Starts != now+staticMillis {
				t.Fatal(g.Radio)
			}
			seen[g.Radio.Track.File] = true
		}
		last := g.Radio.Track.File
		g.radioDue(g.Radio.Starts + g.Radio.Track.Duration)
		if g.Radio.Track.File == last {
			t.Fatal("shuffle repeated across bags")
		}
	}
	if g.changeRadio(g.Host, "youtube") == "" {
		t.Fatal("obsolete station")
	}
	if g.changeRadio(g.Host, "custom") != "" || g.Radio.Track.File != "" || g.radioDue(g.Radio.Starts+3600000) {
		t.Fatal("empty custom station", g.Radio)
	}
	g.custom = []recording{{track: track{File: "first", Duration: 500}}, {track: track{File: "second", Duration: 500}}}
	g.startStation("custom")
	for _, file := range []string{"first", "second", "first"} {
		if g.Radio.Track.File != file {
			t.Fatal(g.Radio)
		}
		g.radioDue(g.Radio.Starts + g.Radio.Track.Duration)
	}
}

func TestSessionSeatingAndClockwiseTurns(t *testing.T) {
	for n := 2; n <= 5; n++ {
		hostSeats, openers, rematchOpeners := map[int]bool{}, map[int]bool{}, map[int]bool{}
		for seed := int64(0); seed < 128; seed++ {
			g := NewRoom(rand.New(rand.NewSource(seed)))
			for i := 0; i < n; i++ {
				g.join("гость", i != 0)
			}
			if e := g.start(g.Host); e != "" {
				t.Fatal(e)
			}
			seats := append([]*Player(nil), g.Players...)
			for i, p := range seats {
				if p.ID == g.Host {
					hostSeats[i] = true
				}
			}
			openers[g.Turn] = true
			for g.Phase == "match" {
				actor := g.Turn
				i := 0
				for seats[i].ID != actor {
					i++
				}
				next := func(start int, skip int) int {
					for j := 1; j <= n; j++ {
						p := seats[(start+j)%n]
						if p.Alive && p.ID != skip {
							return p.ID
						}
					}
					return -1
				}
				target := actor
				if (seed+int64(g.Round))%2 == 0 {
					target = next(i, 0)
				}
				want := next(i, target)
				g.device.Magazine = &Ring{slots: []*Charge{{Effect: "burst"}}}
				if e := g.move(actor, target, g.Revision, false, false); e != "" {
					t.Fatal(e)
				}
				if g.Phase == "match" && g.Turn != want {
					t.Fatalf("after %d -> %d got %d, want %d", actor, target, g.Turn, want)
				}
			}
			if g.returnLobby(g.Host) != "" || g.start(g.Host) != "" {
				t.Fatal("rematch")
			}
			rematchOpeners[g.Turn] = true
			for i, p := range seats {
				if g.Players[i] != p {
					t.Fatal("seat changed within session")
				}
			}
		}
		if len(hostSeats) != n || len(openers) != n || len(rematchOpeners) != n {
			t.Fatalf("incomplete seat/opener coverage for %d players", n)
		}
	}
}

func TestLampAndMissDoNotEliminatePlayers(t *testing.T) {
	g := match(t, 3)
	a := g.Turn
	g.device.Magazine = &Ring{slots: []*Charge{nil, {Effect: "burst"}}}
	if e := g.move(a, lampTarget, g.Revision, false, false); e != "" || g.LightsOut || g.Turn == a {
		t.Fatal("blank at fixture", e)
	}
	for _, target := range []int{lampTarget, missTarget} {
		g.device.Magazine = &Ring{slots: []*Charge{{Effect: "burst"}}}
		actor := g.Turn
		if e := g.move(actor, target, g.Revision, false, false); e != "" || !g.LightsOut || !g.Shot.Hit || g.Turn == actor || g.survivors() != 3 || g.Round != 1 {
			t.Fatal("loaded shot", e, g.State)
		}
		if g.device.Magazine.(*Ring).slots[0] == nil {
			t.Fatal("empty magazine after live miss")
		}
	}
	for g.Phase == "match" {
		g.move(g.Turn, g.Turn, g.Revision, false, false)
	}
	if e := g.returnLobby(g.Host); e != "" || g.LightsOut {
		t.Fatal("rematch in darkness", e)
	}
}

func TestMadnessDodge(t *testing.T) {
	g := match(t, 3)
	a, b := g.Turn, g.Players[0].ID
	if a == b {
		b = g.Players[1].ID
	}
	rev := g.Revision
	if g.setLean(b, 1) == "" {
		t.Fatal("classic allowed lean")
	}
	g.Mode = madnessMode
	if g.setLean(b, 2) == "" || g.setLean(b, -1) != "" || rev != g.Revision || g.Turn != a {
		t.Fatal("invalid pose or turn revision")
	}
	g.device.Magazine = &Ring{slots: []*Charge{{Effect: "burst"}}}
	if e := g.aimedMove(a, b, rev, 0, false, false); e != "" || !g.byID(b).Alive || g.Shot.Target != missTarget {
		t.Fatal("stale aim didn't miss", e)
	}
	g.Turn = a
	if e := g.aimedMove(a, b, g.Revision, -1, false, false); e != "" || g.byID(b).Alive {
		t.Fatal("aim on displaced player", e)
	}
	if g.setLean(b, 0) == "" {
		t.Fatal("eliminated player changed pose")
	}
}

func TestBodyDamageAcrossTurns(t *testing.T) {
	for _, mode := range []string{classicMode, madnessMode} {
		g := match(t, 3)
		g.Mode = mode
		a, b := g.Players[0], g.Players[1]
		g.Turn = a.ID
		g.fillRing(6)
		if err := g.move(a.ID, b.ID, g.Revision, false, true); err != "" || !b.Alive || !b.Wounded || g.Shot.Effect != "wound" || g.Turn != b.ID || a.Cash != 0 {
			t.Fatal("first body hit", err)
		}
		c := g.Players[2]
		g.move(b.ID, 0, g.Revision, false, false)
		if err := g.move(c.ID, b.ID, g.Revision, false, true); err != "" || b.Alive || g.Shot.Effect != "bodyKill" {
			t.Fatal("second body hit", err)
		}
		if mode == madnessMode && c.Cash != 500 {
			t.Fatal("kill credit", c.Cash)
		}
		g.finish(c.ID)
		g.returnLobby(g.Host)
		if b.Wounded {
			t.Fatal("wound persisted into rematch")
		}
	}
}

func TestRandomAmmoSlot(t *testing.T) {
	g := match(t, 2)
	g.Mode = madnessMode
	r := g.device.Magazine.(*Ring)
	actor := g.byID(g.Turn)
	added, removed := map[int]bool{}, map[int]bool{}
	for i := 0; i < 100; i++ {
		actor.Cash = 1000
		clear(r.slots)
		r.slots[0] = &g.device.Load
		if e := g.buy(actor.ID, g.Revision, "add", ""); e != "" {
			t.Fatal(e)
		}
		for j := 1; j < len(r.slots); j++ {
			if r.slots[j] != nil {
				added[j] = true
			}
		}
		g.fillRing(6)
		if e := g.buy(actor.ID, g.Revision, "remove", ""); e != "" {
			t.Fatal(e)
		}
		for j, c := range r.slots {
			if c == nil {
				removed[j] = true
			}
		}
	}
	if len(added) != 5 || len(removed) != 6 {
		t.Fatal(added, removed)
	}
}
