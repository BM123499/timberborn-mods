[All mods](../README.md) · [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3855370962) · [mod.io](https://mod.io/g/timberborn/m/building-rules) · [Changelog](store/mod.io/changelog.txt) · [Source](src/)

# Building Rules

**Requires** Timberborn 1.0+, Harmony 2.4.1+ and Mod Settings 1.1.1.0+. [Installation guide](../README.md#installation)

Building Rules adds editable rules to Timberborn buildings. Conditions can read district stock, a building's
inventory and production, seasons, water, power, workers, wired automation, and the
signal of any lever or sensor in the settlement, with no wire. Actions can pause a building,
change a recipe, move a floodgate between any number of heights, control storage, show a warning, and more.

A floodgate height set by rules follows **Synchronize with adjacent floodgates**: the connected ticked gates move
with it, except those whose own rules set their height.

## Add your first rule

Select a building and click **Edit rules**. Use the **+** slots to add a condition and what the building should do
when it is true, check **Result now**, then choose **Done**; **Cancel** discards the changes. Conditions have icons, in
their rows and in the lists, mostly the game's own, such as the good a condition counts.

To give other buildings the same rules, click **Copy rules to area** on the building's panel and drag over them, or
click one. Only buildings of the same type take them, and their other settings stay. It asks before replacing
different rules.

![Nested conditions in the Building Rules editor](store/steam/02-nested-rules.jpg)

## Settlement rules

The **Settlement rules** window (press **N**, a key you can change in the game's key bindings, or use the button on
a building's panel) lists the buildings that
have rules, grouped by building type. Search by building or district, filter by district or status, and click a
building to go to it. It also shows manual overrides and shared values. If you change a controlled setting by hand,
Building Rules stops controlling that one setting until you choose **Resume rules**, edit the rules, or turn them off
and on.

## Warnings

A rule can put a warning on its building: an icon only, or an icon and an entry in the game's alert list. Pick one of
the game's icons or make your own from a shape, a ring, a centre and a symbol (which can be a good's icon), and give
it your own text and sound. The alert list has one entry for each text.

Rules can set local counters and shared numeric values. A floodgate can follow a named shared value, such as water
depth published by a water wheel or stream gauge. If the source disappears, the building panel reports that the
value is unavailable. The Settlement rules window can also create a manual shared value that is saved with the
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

## Signals and lights

Signal producers, including weather stations, sensors, counters, relays, timers, memory, and levers, use the
**Building Rules toggle** to select their controller. On hides native logic controls and uses rules with an optional
**Output: On / Off** action to drive existing wires. Without an output action, the mod outputs Off. Turn the toggle
off to restore native logic. Native settings and wires are preserved. Timers and
memory restart from Off when returning to Native.

Buildings with customizable lights also offer color actions. An indicator copying its input's color must have
color replication disabled before rules can control its color.
Choose **Custom color…** to enter six RGB hex digits, with or without `#`. The summary names preset colors and
shows custom colors as `#RRGGBB`, alongside their swatch.

## Build and test

From the `BuildingRules` folder, `dotnet build src/BuildingRules` deploys to `Documents\Timberborn\Mods\BuildingRules`. Use
`dotnet build src/BuildingRules -p:Deploy=false` to build without deploying. Run
`dotnet test tests/BuildingRules.Tests` for the core rule tests.
