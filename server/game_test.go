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
	if e := g.move(a, a, g.Revision, false); e != "" || g.Turn != a {
		t.Fatal("self blank", e)
	}
	if e := g.move(a, c, g.Revision, false); e != "" || g.Turn != b {
		t.Fatal("other blank", e)
	}
	before := g.Revision
	if g.move(b, c, before-1, false) == "" || g.move(a, b, before, false) == "" || g.move(b, -8, before, false) == "" || g.Revision != before {
		t.Fatal("invalid move mutated state")
	}
	if e := g.move(b, c, g.Revision, false); e != "" || (g.Turn != a && g.Turn != b) || g.Round != 2 || g.byID(c).Alive || !g.Shot.Hit {
		t.Fatal("hit", e, g.State)
	}
	if g.move(c, a, g.Revision, false) == "" || g.move(g.Turn, c, g.Revision, false) == "" {
		t.Fatal("spectator involved in move")
	}
	g.device.Magazine = &Ring{slots: []*Charge{{Effect: "burst"}}}
	if e := g.move(g.Turn, a, g.Revision, false); e != "" || g.Phase != "end" || g.Winner != b {
		t.Fatal("finish", e)
	}
	if g.returnLobby(b) == "" || g.returnLobby(a) != "" || g.start(a) != "" || g.survivors() != 3 || g.Round != 1 {
		t.Fatal("rematch")
	}
}
func TestLobbyAndDeparture(t *testing.T) {
	g := match(t, 5)
	a, b := g.Players[0].ID, g.Players[1].ID
	if p, _ := g.join("late", false); p != nil {
		t.Fatal("late join")
	}
	g.Turn = a
	g.leave(a)
	if g.Host != b || g.Turn != b || g.byID(a).Alive {
		t.Fatal("host departure")
	}
	for _, p := range g.Players[2:] {
		g.leave(p.ID)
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
	if hits != 1 || g.move(actor, actor, initial, false) == "" || g.move(actor, actor, g.Revision, false) != "" {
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
	if e := g.move(a, speakerTarget, g.Revision, false); e != "" || g.Radio.Broken || g.Turn != b || g.Shot.Hit {
		t.Fatal(e, g.State)
	}
	if e := g.move(b, speakerTarget, g.Revision, false); e != "" || !g.Radio.Broken || g.Turn != a || g.Shot.Effect != "speaker" || g.Round != 1 || g.survivors() != 2 {
		t.Fatal(e, g.State)
	}
	before := g.Revision
	if e := g.move(a, speakerTarget, before, false); e == "" || g.Revision != before {
		t.Fatal("accepted a broken target")
	}
	clear(r.slots)
	r.slots[r.cursor] = &charge
	if e := g.move(a, b, g.Revision, false); e != "" || g.Phase != "end" {
		t.Fatal(e)
	}
	if e := g.returnLobby(g.Host); e != "" || g.Radio.Broken {
		t.Fatal("speaker not repaired", e)
	}
}
func TestRoomPlaylistAndConductor(t *testing.T) {
	g := match(t, 2)
	first := g.Radio.Track.File
	seen := map[string]bool{first: true}
	for i := 1; i < len(catalog.Offline); i++ {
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
	if g.changeRadio(g.Players[1].ID, "youtube", false, 0) == "" {
		t.Fatal("guest changed mode")
	}
	if g.changeRadio(g.Host, "youtube", false, 0) != "" || g.radioDue(g.Radio.Starts+3600000) {
		t.Fatal("online clock")
	}
	seq := g.Radio.Seq
	if g.changeRadio(g.Host, "", true, seq) != "" || g.Radio.Index != 1 || g.changeRadio(g.Host, "", true, seq) == "" {
		t.Fatal("duplicate online track end")
	}
	if g.changeRadio(g.Host, "favorite", false, 0) != "" || g.Radio.Track != catalog.Favorite {
		t.Fatal("favorite")
	}
}

func TestRoundOpenersIncludeEveryEligibleSeat(t *testing.T) {
	for seats := 2; seats <= 5; seats++ {
		first, next, rematch := map[int]bool{}, map[int]bool{}, map[int]bool{}
		for seed := int64(1); seed <= 128; seed++ {
			g := NewRoom(rand.New(rand.NewSource(seed)))
			for i := 0; i < seats; i++ {
				g.join("гость", i%2 == 1)
			}
			if e := g.start(g.Host); e != "" {
				t.Fatal(e)
			}
			first[g.Turn] = true
			for g.Phase == "match" {
				victim := g.Players[g.Round-1].ID
				g.device.Magazine = &Ring{slots: []*Charge{{Effect: "burst"}}}
				if e := g.move(g.Turn, victim, g.Revision, false); e != "" {
					t.Fatal(e)
				}
				if g.Phase == "match" {
					if !g.byID(g.Turn).Alive {
						t.Fatalf("eliminated opener at round %d", g.Round)
					}
					if g.Round == 2 {
						next[g.Turn] = true
					}
				}
			}
			if g.returnLobby(g.Host) != "" || g.start(g.Host) != "" || g.Round != 1 {
				t.Fatal("rematch")
			}
			rematch[g.Turn] = true
		}
		if len(first) != seats || len(rematch) != seats || (seats > 2 && len(next) != seats-1) {
			t.Fatalf("%d seats, opener coverage first %v, second %v, rematch %v", seats, first, next, rematch)
		}
	}
}
