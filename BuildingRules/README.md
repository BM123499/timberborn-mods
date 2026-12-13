# Building Rules

Requires the Harmony mod (2.4.1 or newer) and the Mod Settings mod.

Signal producers, including weather stations, sensors, counters, relays, timers, memory, and levers, use the
**Building Rules toggle** to select their controller. On hides native logic controls and uses rules with an optional
**Output: On / Off** action to drive existing wires. Without an output action, the mod outputs Off. Turn the toggle
off to restore native logic. Native settings and wires are preserved. Timers and
memory restart from Off when returning to Native.

Buildings with customizable lights also offer color actions. An indicator copying its input's color must have
color replication disabled before rules can control its color.
Choose **Custom color…** to enter six RGB hex digits, with or without `#`. The summary names preset colors and
shows custom colors as `#RRGGBB`, alongside their swatch.

Building Rules adds editable rules to Timberborn buildings. Conditions can read district stock, a building's
inventory and production, seasons, water, power, workers, wired automation, and the
signal of any lever or sensor in the settlement, with no wire. Actions can pause a building,
change a recipe or floodgate height, control storage, show a warning, and more.

A floodgate height set by rules follows **Synchronize with adjacent floodgates**: the connected ticked gates move
with it, except those whose own rules set their height.

## Start with a preset

Select an empty warehouse and choose **Empty this storage above 70% and stop below 30%**. The preset opens in the
editor as ordinary blocks. Adjust the two thresholds, inspect **Result now**, then choose **Done**. Below 30%, the
warehouse accepts goods. Above 70%, it starts emptying. Between those levels it keeps its current mode. **Cancel**
discards the draft.

Pumps and gatherers have starter rules too. The **Settlement logic** button lists configured buildings, manual
overrides, and shared values. If you change a controlled setting by hand, Building Rules stops controlling that one
setting until you choose **Resume logic**, edit the rules, or turn the program off and on.

Rules can set local counters and shared numeric values. A floodgate can follow a named shared value, such as water
depth published by a water wheel or stream gauge. If the source disappears, the building panel reports that the
value is unavailable. The settlement overview can also create a manual shared value that is saved with the
settlement.

Construction sites have logic too: while a building is being built its rules can pause it and raise warnings, using
**Construction progress** and the usual conditions; its other settings start once it is built. A rule "Construction
progress at least 100 → Warning" tells you when it is finished. Breeding pods have **Breeding progress**, and stream
gauges **Greatest depth** and a **Reset** action.

Conditions also cover the game's population counts (adults, kits, jobs, vacancies, healthy and contaminated beavers and
more), what any building holds (a breeding pod's nutrients, an engine's fuel, what a gatherer brought in), a home's
residents and free beds, the tiles a forester or farmhouse can plant, and the day and cycle number. The job and worker counts
are beavers only (no bots); spots to plant leaves out tiles a beaver is already heading to.

Each active building checks its rules once every few simulation ticks (3 by default; the Mod Settings screen has
"Ticks between checks", 1 to 10). A counter such as `x = x + 1` advances once
per check. Completed workshop batches are counted from production events, including batches between checks.
TimberProfiler can record Building Rules evaluation, rule engine, district need reading, building panel, and editor
render timings. The mod runs without TimberProfiler installed.

## Build and test

`dotnet build src/BuildingRules` deploys to `Documents\Timberborn\Mods\BuildingRules`. Use
`dotnet build src/BuildingRules -p:Deploy=false` to build without deploying. Run
`dotnet test tests/BuildingRules.Tests` for the core rule tests.
