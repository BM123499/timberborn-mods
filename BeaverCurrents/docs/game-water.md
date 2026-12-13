# How the base game's water works (Timberborn 1.1.2)

This page covers the game's own water: what it stores, how one tick moves water and dirt, the constants, and where it
differs from real water. Beaver Currents patches into this code, so read this before you change the mod's water.

Sources: the decompiled `WaterSystem`, `WaterObjects`, `WaterBuildings` and `WaterSourceSystem` in
`..\decompiled\` (paths below are relative to `..\decompiled\WaterSystem\Timberborn.WaterSystem\` unless
named), and the specs in the game's `resources.assets`. The figures are worked out from the code and say so.
None of them was measured in game unless the text says so.

## 1. Constants

`WaterSimulatorSpec` (resources.assets):

| Name | Value | Used for |
|---|---|---|
| WaterFlowFactor | 2.25 | how hard a level difference pushes the water (× dt = **F = 0.675** per substep) |
| WaterSpillThreshold | 0.1 m | subtracted from the push onto a dry tile at the same floor |
| NormalEvaporationSpeed | 0.0001 m/s | × the tile's evaporation modifier |
| FastEvaporationDepthThreshold | 0.02 m | below this depth... |
| FastEvaporationSpeed | 0.001 m/s | ...evaporation is 10× faster |
| OutflowBalancingScaler | 0.8 | share of the opposite flow subtracted when a face's flow is stored |
| OverflowPressureFactor | 8 | a full column's level rises 8 m per m³ of overflow |
| SoftDamOffset / HardDamOffset | 0.1 m / 0.1 m | ramps at a gate's top (section 6) |
| HardDamSmoothingFactor, Min/MaxHardDamSmoothing | 2.25, 0.5, 2.0 | same |
| MaxHardDamDecrease | 0.02 m³/s per substep | same |
| DiffusionOutflowLimit / DiffusionDepthLimit / DiffusionRate | 0.125 m³/s / 0.1 m / 0.45 /s | badwater spreading |
| MaxWaterContamination | 1 | |

Other constants:
- TickTimeSpec 0.6 s per tick. `WaterSimulationTaskStarter.SubstepCount` = 2, so **dt = 0.3 s**.
- The carried flow is kept at 0.999 per substep (hard-coded, `OutflowsUpdateTask.cs:226`), and at 0.995 more when
  the target has a gate (`:230`).
- `WaterStrengthSpec`: MaxWaterSourceStrength 8 per source tile, MaxWaterSourceChangePerSecond 0.0058.
- `WaterDepthStrengthModifierSpec` DepthLimit 0.8 m (a source with it shuts off above that depth, section 8).

Units: a tile is 1 × 1 m, so a face flow in m³/s is also m² of flow per metre of width. Depth changes are flow × dt
over 1 m².

## 2. What is stored

**Columns** (`WaterColumn.cs`). Each map tile holds one or more stacked columns, each the open space between two
solids: `Floor` and `Ceiling` (bytes, z levels), `WaterDepth`, `OldWaterDepth` (last substep's depth, used by the
gates), `Contamination` (0..1), and `Overflow`.
- Arrays are indexed `index3D = index2D + k × VerticalStride`, where k is the column's order in its tile (bottom
  first), **not** its height. k = 0 is the "base level". The 2D index has a margin of one tile around the map
  (`(y + 1) × stride + x + 1`).
- Terrain, buildings and dams are **full obstacles**: they cut a cell out of a column (`WaterSimulator.cs:369`).
  Platforms and floors are **horizontal obstacles**: they split a column at a height without taking a cell
  (`:426`). A **partial obstacle** (a gate or dam whose top isn't a whole number) is no obstacle at all: it sets a
  *height limit* in that cell (section 6).
- A tile with two columns (a tunnel under a bridge, a cave under an overhang) has no vertical flow between them.
  Water reaches a lower column only through a neighbour.
- Changing obstacles moves water around in simple ways. Building into a wet cell deletes up to 1 m of water
  (`:381`, `SplitColumn :480`). Removing an obstacle between two columns merges them and adds their depths, mixing
  their contamination by volume (`:494`).

**Overflow** (`WaterDepthSetter.cs`). When a column is full (depth = ceiling − floor), the rest is stored as
`Overflow` in m³. Its pressure level is floor + depth + **8 × overflow**. The most it can hold is
`(TotalSize.z + 1 − ceiling) / 8` (`WaterOverflowCalculator.cs:46`), so the pressure level stops at the map's top
+ 1. **Water beyond that is deleted**: `SetWaterDepth` clamps it and nothing puts it back.

**Stored outflows** (`ColumnOutflows`). Each column keeps four outflows (bottom/left/top/right, each with its target
column) plus a list for more targets. These hold the water's inertia. They are saved with the game
(`WaterMapNew`: Levels, WaterColumns, ColumnOutflows), so a load keeps the flow running.

## 3. One tick

The main thread, every 0.6 s:
- `ThreadSafeWaterMap.Tick` copies the columns for readers and works out `FlowDirections`. Everything outside the
  water threads therefore sees the water as it was one tick ago.
- `WaterSourceRegistry` and `WaterChangeService` snapshot the sources and the queued pump and workshop changes.
  `FlowLimiterService` and `WaterSimulator` apply the queued gate, valve and obstacle changes.

The water threads, `WaterSimulationTaskStarter.Simulate` (`:177`). Twice (2 substeps):
1. `ClearBuffersTask`: clears the flow and diffusion scratch buffers.
2. `OutflowsUpdateTask` (rows in parallel): the new outflows of every column (section 4), from the columns as they
   are at the start of the substep (one explicit, Jacobi-style step).
3. `WaterParametersUpdateTask` (rows in parallel): each column's depth += (inflows − outflows − evaporation) × dt.
   It stores the outflows for the next substep (section 5).
4. `SimulateContaminationTask` and `UpdateContaminationTask`: badwater (section 9).
5. `UpdateWaterSourcesTask` (one thread): each source adds strength × dt, split evenly over its tiles. This comes
   **after** the flows, so source water first moves in the next substep.

Once per tick, after both substeps, `UpdateWaterChangesTask` applies the pump, workshop and brush changes and
records what was really removed.

## 4. The flow on one face (`OutflowsUpdateTask.GetOutflow`, `:190`)

For a column A and each column B of the four neighbours that overlaps it (`Outflow`, `:138`: B's ceiling above A's
floor, and B's floor below A's water surface):

1. **Direction limits** (`FlowLimitCalculator.cs:15`). If B's cell (at its floor) has a direction d, water may enter
   it only when moving along d. If A's cell has a direction d, water may leave it along +d or −d but not sideways.
   A closed throttling valve is a full obstacle instead.
2. **Level difference** Δ = (A's floor + depth + 8 × A's overflow) − (the same for B).
3. **Pressure share** (`:208-224`). The part of Δ that comes from overflow, or that lies above the receiving
   column's ceiling, is divided by 8. Open water: Δ_eff = Δ. Both sides fully pressurised: Δ_eff = Δ / 8.
4. **Carried flow**: c = 0.999 × the flow A stored toward B last substep (only when the stored target is this same
   column B).
5. **Gate on B** (section 6), else **spill threshold**: if B is dry and on the same floor, Δ_eff −= 0.1.
6. Result: **q = c + F × Δ_eff**, F = 0.675. Only q > 0 is kept. A throttling valve's limit then caps it
   (`GetInflowLimit`, per face, at B's floor).

Then, per column (`UpdateOutflows`, `:100`): if the outflows would take more than the column holds,
Σq × dt > depth + overflow, all of them are scaled down so that exactly everything leaves. Flows to a neighbour's
base column go into `WaterFlow[]` (fast path). Flows to any other column go into a `DirectedFlow` list.

As a continuous equation, per metre of width and with Δx = 1 m:

  dq/dt = −(0.001 / dt) q − (F / dt) ∂η/∂x  =  −0.0033 q  −  2.25 ∂η/∂x   (per second, η = the level)

Real shallow water (no advection, no friction) is dq/dt = −g h ∂η/∂x. So:
- **The push doesn't depend on depth.** The game behaves as if g × h = 2.25 m²/s² everywhere: right for water
  0.23 m deep, a fifth of real gravity at 1 m (0.23 share), half at 0.5 m.
- **Every wave runs at √2.25 = 1.5 tiles/s**, at any depth (real: 3.1 m/s at 1 m, 1.0 m/s at 0.1 m). The flows
  are computed from the levels and the levels then from the new flows (forward-backward on a staggered grid). That
  is stable up to a Courant number of 1 in 1D and 1/√2 ≈ 0.71 in 2D. Here it is 1.5 × 0.3 = 0.45.
- **Why pressure divides the push by 8.** In a full column the level rises 8 m per m³, so without the /8 a pressure
  wave would run at √(8 × 2.25) ≈ 4.2 tiles/s, a Courant number of 1.27, which is unstable. With the /8 the two
  cancel and pressure waves run at 1.5 tiles/s too. Removing the /8 to make a U level out is therefore not an
  option. Making up for it would need more substeps or an implicit solve.
- **The 0.999 is a linear drag.** Left alone, a flow decays with a time constant of 0.3 / 0.001 = 300 s
  (500 ticks).
- **There is no advection.** A face's flow is carried in place, not downstream. A current turns any corner freely
  and a jet doesn't travel into a lake.

## 5. Applying the flows (`WaterParametersUpdateTask`, `:79`)

For each column: net = Σ inflows − Σ outflows, the inflows read from the neighbours' new outflows. Then
`SetWaterDepth((net − evaporation) × dt)`.

What is stored per face for the next substep is **not** the raw outflow: stored = out − 0.8 × in (the flow the
neighbour sends back on the same face), kept only if > 0 (`:106` and below). A face carries flow both ways only
while a reversal is passing. This subtraction damps those reversals (sloshing). In a steady one-way current
in = 0, so nothing is lost.

`ThreadSafeWaterMap.FlowDirections` is built from these stored flows: right − left and top − bottom, from the top
column of each neighbour (`FlowVectorCalculator`). The flow overlay and the stream gauge read it.

**Evaporation** (`:251`): 0.0001 m/s (0.001 below 0.02 m) × `EvaporationModifiers[index3D]` (from
`SoilMoistureSystem.WaterEvaporationMap`, about 2 on CurrentsLab's lanes), taken from every column every substep.
A dry column just clamps at 0.

## 6. Gates and dams: height limits (`GetOutflow :227-245`)

`WaterObstacle.AddToWaterService` (WaterObjects) blocks each whole metre of a gate or dam as a full obstacle. The
top fraction becomes `SetPartialObstacle(cell, fraction)`: a height limit, in metres above that cell's floor.
`GetHeightLimit` looks for one in **B's** cells from the face's water base (the higher floor) up to A's surface.

With a limit L on B, and A's head above B's floor H = A's level (with pressure) − B's floor:
- The carried flow is multiplied by 0.995 more (extra drag on every gate face).
- **H < L (below the crest): "hard dam".** No push at all. The carried flow shrinks by up to 0.02 m³/s per substep:
  0.02 × clamp01(clamp01((L − H) / 0.1) × s), with s = clamp(1 − 2.25 × A's depth change this substep, 0.5, 2). So the flow
  over a crest that the water has just dropped below dies out in a few substeps instead of stopping at once.
- **L ≤ H < L + 0.1: "soft dam".** The push is scaled by (H − L) / 0.1.
- **Above that, the face is an ordinary face.** The push is still the full level difference between A and B.

So a gate has **no weir law**. Real water pours over a free crest at q ≈ 1.7 × (head over the crest)^1.5,
whatever happens downstream. In the game, the flow over a gate is set by the level difference A − B, as on any
face. A drowned gate (both sides above its top) costs only the 0.995.

## 7. Falls and ledges

A face to a lower neighbour counts the whole drop in Δ: water 0.3 m deep on a 2 m ledge pushes as if the head were
2.3 m. The flow on that face then grows by about 1.5 m³/s per substep until the per-column cap (section 4) takes
over. From then on **the brink column empties completely each substep**, and its depth is just what flowed in
during one substep: **h_brink ≈ q × dt = 0.3 q** (derived; holds once the drop is more than about 0.5 m).

Real water at a free fall settles at critical depth upstream ((q²/g)^(1/3) = 0.47 m at q = 1) and about 0.33 m at
the lip, and doesn't depend on how high the fall is. So the game's brink depth is in the right range by
coincidence, but it is set by dt, not by gravity. Water reaching the foot keeps none of the fall's speed: the face
leaving the foot carries only the foot's own stored flow, not the falling water's.

## 8. Sources, pumps and the map edge

**Sources** (`UpdateWaterSourcesTask`, `WaterSourceSystem\...\WaterSource.cs`): each adds CurrentStrength × dt per
substep, split over its tiles, as depth (straight into overflow when the column is full). CurrentStrength =
SpecifiedStrength × every `IWaterStrengthModifier` (drought, Badtide, the mod's eased start, ...), capped at 8 per
tile. A source with `WaterDepthStrengthModifier` shuts off while its tile is deeper than 0.8 m and starts again
below 0.72 m, fading back in at 0.5 per second. Contamination is mixed in by volume.

**Pumps, workshops, the water brush** (`UpdateWaterChangesTask`): applied once per tick after the substeps, clamped
at 0. The amount really removed is reported back (`IWaterRemovalService`) so a pump can't take water that isn't
there.

**Directional sources** set a direction limit on their tiles (`DirectionalWaterSource.cs`).

**The map edge.** The margin tiles around the map are columns at floor 0 that the water threads never update. A
tile on the edge sends water into them with the full drop to z = 0 as its head, and that water is gone. The game
blocks the margin tiles beside a source (`WaterMapBoundary`, `WaterMapBoundaryService`) so a source on the edge
doesn't pour straight out.

**Old saves** (`WaterSimulationMigrator`, before 2025-07-16): stored flows and source strengths are halved on load,
so strength 1 now is 0.5 of the old scale.

## 9. Badwater

`SimulateContaminationTask`:
- **Advection, upwind:** for each face, the net flow (B's stored flow to A − A's to B) × dt. Water coming in brings
  B's contamination. New contamination = (c × (V − in) + Σ in × c_B) / V, with V = depth + 8 × overflow.
- **Diffusion:** a face spreads when |net flow| < 0.125, both sides are wet, the levels are within 0.1 m, the
  direction limits allow both ways, and neither side is 1 m deep or less with a gate's height limit at its floor
  (`CanDiffuse :175`; it passes the height limits to `HasInflowLimit`).

`UpdateContaminationTask`: each diffusing face moves the contamination difference, shared among each column's
diffusing faces, × 0.45 × the other side's share of the depth, per second. In a river the sideways faces are all
below 0.125, so they spread at the still-water rate. A current mixes across in 15-20 tiles, much faster than real
turbulence (see CLAUDE.md, "Badwater across a current").

**Inconsistency:** contamination weighs overflow 8 times over.
- Between columns: a column's own overflow counts 8× in V, but the water flowing in counts once. A pressurised
  column's contamination therefore changes more slowly than its volume would make it.
- Sources and pumps (`UpdateWaterSourcesTask :55-68`, `UpdateWaterChangesTask :58`): before and after both count
  overflow ×8. So water added into the overflow counts 8×, and water in the depth part counts once. Source water
  pouring into a full column outweighs what it holds.

## 10. Steady states (derived from section 4, at the default constants)

- **Open channel, no mod:** steady, c = 0.999 q, so the level drop per tile is **Δh = 0.001 q / F = 0.00148 q** m
  (0.0015 per m³/s). It is linear in q and **doesn't depend on depth**: a laminar-like drag. This agrees with
  CLAUDE.md's "~0.0015 m per tile per m³/s".
- **Compared with Manning** (the mod, n = 0.025): n²q²/h^(10/3) is 0.0006 at q 1, h 1 m and 0.006 at h 0.5 m. In
  deep, slow water the game's own drag is larger than the mod's friction. In shallow, fast water the mod's is.
  Even with the mod's roughness at 0, a river still keeps the game's slope.
- **Full tunnel:** the push is divided by 8, so **Δh = 8 × 0.00148 q = 0.0119 q per tile**. CurrentsLab case T
  (30 tiles, q 1): 30 × 0.0119 ≈ 0.36 m between the two shafts at roughness 0, all of it the game's drag made 8×
  larger by pressure. This is derived and not yet seen in game.
- **Brink of a fall:** h ≈ 0.3 q (section 7).
- **Thin films:** a front doesn't advance onto dry ground at the same floor until it is 0.1 m above it (the spill
  threshold). Water under 2 cm evaporates 10× faster. Puddles therefore stop spreading at about 0.1 m.

## 11. Where it differs from real water, and what the mod does about it

| Game behaviour | Real water | Beaver Currents |
|---|---|---|
| Push independent of depth (as if gh = 2.25) | g h: deep water accelerates much harder | momentum's gravity share scales the carried flow; push not changed |
| Linear drag 0.999 per substep, Δh ∝ q | Manning, ∝ q² / h^(10/3) | Manning friction added on top; the game's drag is still there |
| No advection: flow carried in place | momentum travels with the water | semi-Lagrangian momentum, sideways mixing |
| Falls push with the full drop; foot gets no momentum | critical depth at the lip, a jet at the foot | fall momentum at the foot (`FallCarried`) |
| No weir law at gates | q ∝ H^1.5 over a free crest | none |
| Pressure push / 8 (keeps pressure waves stable); full tunnels 8× drag | pipes level out like open water | friction and wheel drag scaled by the same share; the push not changed |
| Pressure capped at map top + 1; excess deleted | none | none |
| Contamination counts overflow 8× | volume is volume | none |
| Diffusion at still-water rate across a current | turbulent mixing ~80 m | shelved |
| Wave speed 1.5 tiles/s at any depth | √(g h) | none |

Anything that changes F, the 0.999 or the /8 changes how fast every map fills and drains, and possibly its
stability. Test it first in `tools/game_water_1d.js` or the headless checks
(`tests/BeaverCurrents.GameAssemblyChecks`).

## 12. Where to look

| What | File (relative to `decompiled\WaterSystem\Timberborn.WaterSystem\`) |
|---|---|
| Substep order | `WaterSimulationTaskStarter.cs:177-218` |
| Face flow, pressure share, gates, spill | `OutflowsUpdateTask.cs:190-252` |
| Neighbour columns, per-column cap | `OutflowsUpdateTask.cs:100-188` |
| Depth update, stored flow (0.8), evaporation | `WaterParametersUpdateTask.cs:79-255` |
| Overflow and its cap | `WaterDepthSetter.cs`, `WaterOverflowCalculator.cs:46` |
| Direction / height / inflow limits | `FlowLimitCalculator.cs`, `FlowLimiterService.cs` |
| Columns, obstacles, splits, merges, saving | `WaterSimulator.cs` |
| Readers' copy, FlowDirections | `ThreadSafeWaterMap.cs:210-247`, `FlowVectorCalculator.cs` |
| Sources, pumps | `UpdateWaterSourcesTask.cs`, `UpdateWaterChangesTask.cs`, `WaterChangeService.cs` |
| Badwater | `SimulateContaminationTask.cs:89-209`, `UpdateContaminationTask.cs:72-134` |
| Map edge beside sources | `WaterMapBoundary.cs`, `WaterMapBoundaryService.cs` |
| Gates and dams to height limits | `..\..\WaterObjects\Timberborn.WaterObjects\WaterObstacle.cs:32` |
| Valves | `..\..\WaterBuildings\Timberborn.WaterBuildings\ThrottlingValve.cs:328` |
| Source strength and modifiers | `..\..\WaterSourceSystem\Timberborn.WaterSourceSystem\WaterSource.cs:149` |
