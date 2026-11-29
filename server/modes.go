package main

const (
	classicMode = "classic"
	madnessMode = "madness"
	lampTarget  = -12
	missTarget  = 0
)

// Modifiers resolve a declared target before the shared magazine and turn rules.
// Reward hooks see the resolved shot exactly once, after the turn has settled.
type modeRules struct {
	allowLean bool
	modifiers []func(*Room, int, int, int) int
	rewards   []func(*Room, Shot)
}

var modes = map[string]modeRules{
	classicMode: {},
	madnessMode: {allowLean: true, modifiers: []func(*Room, int, int, int) int{resolveDodge}},
}

func resolveDodge(g *Room, actor, target, seenLean int) int {
	if p := g.byID(target); p != nil && p.Alive && actor != target && p.Lean != seenLean {
		return missTarget
	}
	return target
}

func (g *Room) setLean(id, direction int) string {
	p := g.byID(id)
	if (g.Global == "freeze" || p != nil && p.Frozen) && direction != 0 {
		return "Заморозка до конца раунда"
	}
	if g.Phase != "match" || !modes[g.Mode].allowLean || p == nil || !p.Alive || direction < -1 || direction > 1 {
		return "Наклон недоступен"
	}
	p.Lean = direction
	return ""
}
