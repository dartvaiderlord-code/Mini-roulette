package main

import "testing"

func TestShopAndRoundRules(t *testing.T) {
	g := match(t, 3)
	g.Mode = madnessMode
	a, b, c := g.Players[0], g.Players[1], g.Players[2]
	a.Name, b.Name, c.Name = "A", "B", "C"
	for _, p := range g.Players {
		p.Cash = 20000
	}
	buy := func(p *Player, item, name string) {
		t.Helper()
		if e := g.buy(p.ID, g.Revision, item, name); e != "" {
			t.Fatalf("%s: %s", item, e)
		}
	}
	buy(a, "night", "")
	buy(a, "helmet", "")
	buy(a, "reverse", "")
	if !a.Night || !a.Helmet || !g.Reverse || a.Cash != 15000 {
		t.Fatal(a)
	}
	g.Turn = a.ID
	g.fillRing(6)
	g.move(a.ID, a.ID, g.Revision, false, false)
	if a.Helmet || !a.Alive || a.Cash != 15300 || g.Turn != c.ID {
		t.Fatal("protected shot", g.State)
	}
	g.fillRing(1)
	buy(a, "add", "")
	buy(a, "remove", "")
	r := g.device.Magazine.(*Ring)
	if r.remaining() != 1 || g.buy(a.ID, g.Revision, "remove", "") == "" {
		t.Fatal("ammo floor")
	}
	buy(a, "vodka", "")
	buy(a, "coolant", "")
	for _, p := range []*Player{b, c} {
		if p.Sick || p.Blind {
			buy(p, "milk", "")
			if p.Sick || p.Blind {
				t.Fatal("milk")
			}
		}
	}
	buy(a, "all", "")
	for i := 5; i > 0; i-- {
		if e := g.move(g.Turn, 0, g.Revision, false, false); e != "" || r.remaining() != i {
			t.Fatal("fixed ring", i, e)
		}
	}
	g.applyGlobal("self")
	if r.remaining() != 5 || g.move(g.Turn, 0, g.Revision, false, false) == "" {
		t.Fatal("self only")
	}
	g.setLean(b.ID, 1)
	g.applyGlobal("freeze")
	if b.Lean != 0 || g.setLean(b.ID, -1) == "" {
		t.Fatal("freeze")
	}
	g.beginRound()
	g.Global = ""
	if g.setLean(b.ID, -1) != "" {
		t.Fatal("lean after thaw")
	}
	g.applyGlobal("zero")
	g.applyGlobal("grant")
	if a.Cash != 4500 || g.buy(a.ID, g.Revision, "loaf", "") == "" {
		t.Fatal("global wallet")
	}
	a.Cash = 10000
	buy(a, "book", "B")
	if b.Alive || b.Cash != 2500 {
		t.Fatal(b)
	}
	a.Cash = 5000
	buy(a, "loaf", "")
	if g.Winner != a.ID || a.Cash != 1000 || a.Loaves != 1 || g.Phase != "end" {
		t.Fatal("purchase victory")
	}
}

func TestShopBomb(t *testing.T) {
	for _, timed := range []bool{false, true} {
		g := match(t, 3)
		g.Mode = madnessMode
		buyer := g.byID(g.Turn)
		buyer.Cash = 6000
		if e := g.buy(buyer.ID, g.Revision, "bomb", ""); e != "" {
			t.Fatal(e)
		}
		if timed {
			if g.expireBomb(g.BombEnd-1) || !g.expireBomb(g.BombEnd) {
				t.Fatal("deadline")
			}
		} else {
			g.fillRing(6)
			if e := g.move(buyer.ID, bombTarget, g.Revision, false, false); e != "" {
				t.Fatal(e)
			}
		}
		if g.survivors() != 0 || g.Winner != -1 || g.Phase != "end" || buyer.Cash != 3300 {
			t.Fatal("explosion", g.State, buyer.Cash)
		}
	}
}

func TestRoomChancePurchase(t *testing.T) {
	g := match(t, 2)
	g.Mode = madnessMode
	p, q := g.Players[0], g.Players[1]
	p.Cash = 2500
	q.Cash = 5000
	if g.globalChance() != 10 || g.buy(p.ID, g.Revision, "chaos", "") != "" || g.globalChance() != 50 || p.Cash != 0 {
		t.Fatal("boost purchase")
	}
	if g.buy(q.ID, g.Revision, "chaos", "") == "" || q.Cash != 5000 {
		t.Fatal("charged twice")
	}
	g.beginRound()
	if !g.Boosted {
		t.Fatal("lost boost across rounds")
	}
	g.finish(p.ID)
	g.returnLobby(g.Host)
	if g.start(g.Host) != "" || g.globalChance() != 50 || !g.Boosted {
		t.Fatal("lost room boost at rematch")
	}
}

func TestSnowballAndMilk(t *testing.T) {
	g := match(t, 2)
	g.Mode = madnessMode
	buyer, target := g.Players[0], g.Players[1]
	buyer.Cash = 2500
	target.Cash = 1500
	if err := g.setLean(target.ID, 1); err != "" {
		t.Fatal(err)
	}
	if err := g.buy(buyer.ID, g.Revision, "snow", ""); err != "" || !target.Frozen || target.Lean != 0 || buyer.Cash != 1600 || buyer.Purchases != 1 {
		t.Fatal("snowball", err)
	}
	if g.setLean(target.ID, -1) == "" || g.setLean(buyer.ID, 1) != "" {
		t.Fatal("personal freeze")
	}
	if g.buy(buyer.ID, g.Revision, "snow", "") == "" || buyer.Cash != 1600 || buyer.Purchases != 1 {
		t.Fatal("duplicate purchase")
	}
	target.Sick = true
	if g.buy(target.ID, g.Revision, "milk", "") != "" || !target.Frozen || target.Sick || g.setLean(target.ID, -1) == "" {
		t.Fatal("snowball thawed early")
	}
	g.beginRound()
	if target.Frozen {
		t.Fatal("freeze survived end of round")
	}
}

func TestMedkitRestoresBodyHits(t *testing.T) {
	g := match(t, 2)
	g.Mode = madnessMode
	actor := g.byID(g.Turn)
	victim := g.Players[0]
	if victim == actor {
		victim = g.Players[1]
	}
	victim.Cash = 1000
	if g.buy(victim.ID, g.Revision, "medkit", "") == "" || victim.Cash != 1000 || victim.Purchases != 0 {
		t.Fatal("healthy purchase")
	}
	hitBody := func() {
		g.Turn = actor.ID
		g.fillRing(6)
		if err := g.move(actor.ID, victim.ID, g.Revision, false, true); err != "" {
			t.Fatal(err)
		}
	}
	hitBody()
	if !victim.Wounded || g.buy(victim.ID, g.Revision, "medkit", "") != "" || victim.Wounded || victim.Cash != 0 || victim.Purchases != 1 {
		t.Fatal("heal", victim)
	}
	hitBody()
	if !victim.Alive || !victim.Wounded {
		t.Fatal("first hit after healing")
	}
	hitBody()
	if victim.Alive || actor.Earned != 1500 || actor.Cash != 1500 {
		t.Fatal("kill and victory rewards", actor, victim)
	}
}
