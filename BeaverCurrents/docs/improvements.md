# Beaver Currents: what we can improve

The running log of water physics ideas: add new ones here and keep the status up to date. Started 2026-12-13,
last updated 2026-12-20. How the game's water works, and where these gaps come from: [game-water.md](game-water.md).

Size is a rough guess: **small** = one patch or one screen change, **medium** = a new mechanism with its own tests,
**large** = changes how every map behaves. The effects are worked out from the code, not measured in game, unless
the text says so.

## Order

| # | What | Kind | Size | Changes existing saves? | Status |
|---|---|---|---|---|---|
| 1 | Check the pressure case in game | check | small | no | to do |
| 2 | Wheel power preview when placing | interface | small to medium | no | idea |
| 3 | Give back the game's hidden drag | physics | small | yes | idea |
| 4 | Weir rule for dams and gates | physics | medium | yes (setting, on by default in new games) | built, not run in game |
| 5 | Momentum where it's skipped | physics | medium | yes | idea |
| 6 | Dam turbine | building | large | no | built on branch `turbines` |
| 7 | Deflector | building | medium | no | idea |
| 8 | Real gravity and a higher speed limit | physics | large | yes, everything | idea |
| 9 | Openings under pressure: a limit and a jet | physics | medium | yes (with the spillway setting) | proposed, prototype first |
| 10 | Check the jet at a tunnel mouth | check | small | no | to do |
| 11 | Badwater heavier than water | physics | medium | yes (would be a setting, off in older saves) | prototyped, works in the simulation |

1, 2 and 10 come first because they don't change the water. 3 should follow 1, so there is a measurement to compare
against. 9 is the one to prototype next if fast water out of a dam is wanted.

## Now

### 1. Check the pressure case
The friction fix for water under pressure shipped in 1.4.0 (2026-12-11) and hasn't been measured in game. Load
CurrentsLab, read gauges A (152, 80) and B (185, 80) after the water settles. Expected
A − B at default roughness: **~0.48 m**. ~1.3 m means the old build is still loaded. Any other value means the
reading of the game is wrong somewhere: find out before building on it.

### 2. Wheel power preview
While placing a wheel, show what it would get at the hovered spot. The speed, depth and power rule exist already
(`Core/WheelBetz.cs`); the work is mostly interface. It can't show the backwater the wheel will cause, so say
"at the current now".

## Physics

### 3. Give back the game's hidden drag
The game keeps 99.9% of each face's flow per substep. In steady flow that costs 0.0015 m of level per tile per
m³/s at any depth, and 8 times that under pressure. In deep water it is larger than the mod's friction.
- Gain: the Roughness setting becomes the only friction. Case T's gap would fall from ~0.48 m to ~0.12 m.
- Risk: the drag also calms sloshing. Prototype in `tools/game_water_1d.js` first, then the lab.
- After: deep rivers run faster and shallower, so check the wheels' power again.

### 4. Weir rule for dams and gates
The game pushes over an edge by the whole level difference, so a lake sits too low: behind a Dam almost exactly at its
top up to about 1 m³/s per metre of width, behind a ledge or levee about 0.3 m above per m³/s. A real free crest passes
q = 1.7 H^1.5: a lake stands about **0.7 m above the top** at 1 m³/s (a channel running to the edge, about 0.47 m).
- Gain: reservoirs rise with the river, and spillways matter.
- Risk: it raises reservoirs in existing saves and can flood banks. Make it a setting, off by default.

Prototyped in one row (`node tools/weir_1d.js`, 2026-12-13), with the game's gate rule. Lake above the top, m:

| m³/s per metre | 0.25 | 0.5 | 1 | 2 | 4 |
|---|---|---|---|---|---|
| Textbook | 0.28 | 0.44 | 0.70 | 1.11 | 1.77 |
| Game, 1 m ledge or levee | 0.08 | 0.15 | 0.31 | 0.61 | 1.23 |
| Game, Dam (0.65 m) | 0.00 | 0.00 | 0.01 | 0.12 | 0.90 |
| Rule, 1 m ledge or levee | 0.27 | 0.44 | 0.69 | 1.08 | 1.68 |
| Rule, Dam | 0.27 | 0.43 | 0.68 | 1.05 | 1.63 |

- No swinging, and the same level after a flood. A floodgate at 1.5 m behaves like the Dam.
- Needed: the limit damped (else lakes swing by metres), and drowning judged from the head the flow needs (else the
  level depends on the history). A sill drowned by an equal one loses almost no head, probably less than real.
- Not tried: 2D, the mod's friction and momentum (friction should set most of a river's depth away from the edge),
  pressure, wheels. The map edge counts as an edge, so rivers leaving the map stand deeper near the border.

Built 2026-12-13 as "Realistic spillways" (on by default in new games from 1.6.0). The mod's rule matches these levels on
moving water (`WeirRiverTests`):
- The thread-safe columns are enough: they are copied between ticks, so they are 0 or 1 substep old, and the prototype
  stays steady and at the same levels with that. Copies 2-3 substeps old swing by metres, so there is no margin. (The
  live array can be had from the `OutflowsUpdateTask` constructor if a game update changes the order.)
- The flow record now runs whenever the setting is on. Faces under bridges, in caves and under pressure are left to
  the game.

### 5. Momentum where it's skipped
Water under pressure, above the base level (bridges, caves) and across a step in the floor carries no momentum
(`Patches/OutflowPatch.cs`).

Inside a full pipe of constant width there is little to carry (the speed is the same all along, and the game keeps
each face's flow anyway), and adding carried flow to the pressure push risks oscillation. The part that shows is the
exit: see 10.

### 8. Real gravity and a higher speed limit
Two limits come from the game's time step (dt = 0.3 s, two substeps per tick):
- **Gravity** pushes as if g × h = 2.25 m²/s² at any depth: a fifth of real at 1 m.
- **Speed** stops at about **3.3 m/s** (one tile per substep), because a column can't send out more than it holds.
  Real water after a 2 m fall moves at ~6 m/s. Full pressurised tunnels can go faster.

How (read from `WaterSimulationTaskStarter`, 2026-12-16): `SubstepCount` only sets dt, and `Simulate` calls the
substep twice by hand. So patch `Load` (dt and `_waterFlowFactor` for 4) and `Simulate` (four substeps); changing
the number alone would make the water run at half speed.

Both need more substeps. Four would give ~6.7 m/s at roughly double the water's cost. Several game rules act once
per substep (the 0.999, the gate rules, the spill threshold's effect), so they need checking again. Do both
together or neither.

The divide-by-8 under pressure stays: without it, pressure waves are unstable.

### 9. Openings under pressure: a limit and a jet
The game has no link between head and exit speed: water through an opening at the foot of a dam only follows the
level difference, its pressure part divided by 8. Real water leaves at v = sqrt(2 g head), ~7.7 m/s with 3 m.
- Limit on the opening, like the weir rule but under or through a wall: q <= 0.6 x area x sqrt(2 g head), so the
  lake builds up behind it.
- Jet at the exit, like the fall momentum: the first open tile carries water at sqrt(2 g head).
- Only shows when much water gets through: a 1 x 1 opening at 3 m head passes ~4.6 m3/s. With 1 m3/s the lake
  settles just above the opening and the water leaves gently, as in reality.
- It doesn't make water arc out of a high opening: the game's water has no flight path.
- Wheels just after an opening would give more with more head: check their balance. The game's ~3.3 m/s limit
  (see 8) caps the jet.
- Prototype in one row first and check it doesn't oscillate.

### 10. Check the jet at a tunnel mouth
From the code, momentum skips covered and pressurised water, but the first open tiles after a mouth read the
recorded flow upstream, so a jet should already carry into a pool. Not seen in game. Run a source through a tunnel
into a pool with the Momentum overlay: tunnel dark grey, tiles after the mouth orange along the jet. If the jet
dies at the mouth, fix only that spot.

### 11. Badwater heavier than water
Density = 1 + K x contamination (K 0.1-0.2). Rule from the user: clean water and badwater side by side keep the same
level. Prototype: `node tools/badwater-mixing/density.js` (one row and 2D, the game's flow and contamination rules).
- **Multiplying the head by the density: rejected.** 3 m deep, K 0.2: badwater sits 39 cm lower after 30 s, 13 cm after 10 min (worst swing 89 cm).
  Two tanks joined by a tunnel stay ~50 cm apart for good, because a gap over 10 cm stops the game's mixing. It also
  speeds up a river that is all badwater, which real density doesn't (weight and inertia cancel).
- **Layers: works.** Levels and flows stay the game's, so the level gap is 0. Contamination c counts as a layer c x
  depth thick at the bottom. (a) Under-flow: badwater slides under, the same volume of clean water comes back over it;
  one exchange flow kept per face. (b) Over a wall the top of the column leaves, through a low opening the bottom.
- Effects, K 0.2: a 2 m wall with 20% badwater coming in lets 1-5% past for the first 10 min (game: 20% after 5), then
  the basin is full (70-80%) and 20% passes again. A 2 m hole holds 28% against 7% on the shelf (game: 15% / 15%).
  Price: badwater crosses a still 1 m lake ~3x faster (20 tiles in 30 s, game 6).
- The layers must fade where the current is fast (g K depth / v² from 4 down to 1): later, c stands in a zigzag from
  tile to tile. At 1 m and K 0.2 they fade from 0.7 to 1.4 m/s.
- K 0.1 and 0.2 differ little: an on/off setting may do.
- Hook: the shelved `ContaminationMixingPatch` (same patch point). Not tried: gates and dams (only floor steps),
  momentum and wheels together with it, columns under bridges, the cost on the water threads, the game itself.

## Buildings

### 6. Dam turbine
Power from head, P = ρ g Q H η, built into the dam's base: intake at the lake bottom, powerhouse at the foot.
Built on branch `turbines` (2026-12-16), not on main. Its notes are on that branch.

### 7. Deflector
A loss that grows with speed²: holds back fast water, barely slow water. Both directions, no settings.

### Other ideas, not agreed
- **Overshot wheel:** powered by a drop, where today's wheels only use speed.
- **Hydraulic ram:** lifts a little flowing water higher, with no power.
- **Circulation pump:** keeps still water moving.
- **Settling basin:** cleans badwater in slow water.

## Smaller things

| What | Note |
|---|---|
| On-screen colour key for the overlay | today only text in the button's tooltip |
| Flow sensor reading speed or wheel power | extends the game's sensor |
| Badwater under pressure counts 8×, so it mixes too slowly | easy, but the mod leaves contamination alone today |
| Badwater spreads across a current in 15-20 tiles | shelved; options in `CLAUDE.md` |
| `CLAUDE.md` lists "load from the power network" as not done | "Follow demand" does it: delete the line |

## Leave alone
- **Spill threshold** (water doesn't spread onto dry ground below 10 cm): changing it affects irrigation and farming.
- **Water deleted above the map's top, or off the map edge:** rare.
