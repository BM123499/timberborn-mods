# Timber Profiler milestones

This is the implementation order for the standalone profiler. Each milestone must work with an arbitrary installed mod; optional integration code may add detail but must never be required to identify a mod's measured methods and Harmony patches.

## Current state: recording prototype (done)

- The game loads the mod and can start/stop a recording from the panel or F9.
- It records frame time, actual tick count, singleton and component stages, Harmony-patched methods, patch methods, and measured main-thread time per mod.
- It writes TXT and CSV reports and removes hooks from methods that are too hot to time continuously.
- Recent one-minute game run: 3,597 frames, 16.76 ms average, 23.82 ms p99. The inherited-method hook fix has been built but still needs a game run to verify.

The prototype has since gained frame percentiles, stutter and slow-frame data, a hook-overhead estimate, explicit hot-method warnings, and a live graph with Overview and Methods views. Those M1/M2 changes compile and pass core tests, but still need an in-game visual and runtime check. GPU/memory data and configurable controls remain later milestones.

## M1 — Trustworthy measurements and UI data

**Status:** a game report confirms zero hook failures and matching frame rows. A 411-second unfocused gap exposed a pause-accounting edge case; the fix is built and tested but needs an in-game check. Separate-run overhead comparison remains pending.

**Build:** Move frame samples and calculations into a small Unity-free core. Add p50, p95, p99, 1% low, actual ms/tick, slowest frames, and a stutter flag. Measure hook cost. Distinguish main-thread and worker-thread time in results. Keep hot methods visible as *unmeasured* rather than presenting a partial per-mod total as a complete cost. Fix or explicitly skip inherited/generic hook failures. Add unit tests for arithmetic and report/CSV columns.

**Done when:** A one-minute game run has no recurring hook errors, frame and tick totals agree with the CSV, and every per-mod total clearly says what was excluded. Measure the profiler's own effect with the same save and speed in separate runs.

## M2 — Live UI, first usable dashboard

**Status:** The panel is rebuilt in UI Toolkit with the game's look (its stylesheets, boxes and buttons, as in Building Rules), in the game's absolute UI layer. Themes (Mod Settings "Panel theme"): Game, Classic (dark) and Light (flat colours). While the panel is open it measures live (last minute kept, no file, no time limit; "Measure live while the panel is open"); Record saves a report, on the same hooks. Three views: Compact (a 200-px strip for the side of the screen: FPS, rating, slowest 1%, mods' share, stutters, and a graph, a frame bar or nothing, per "Compact view shows"), Summary (FPS, slow moments, stutters, graph, where each frame goes (optional), game and mods) and Detailed (method table with sortable columns, search, category/source/none grouping, run filters, collapsible groups and details, worst single call per method; Stutters, System (with the colony line) and Mod metrics tabs). The window drags by its top row; Summary and Developer resize from the corner and remember their size; Developer adds columns and the side column as it widens. Build passes; the look and interactions need an in-game check.

**Build:** Make the panel useful without opening a report:

- Compact header: current FPS/frame time, p50/p99/1% low, actual ticks/s, recording state and elapsed time.
- Expandable frame-time graph (recent 300 frames), top methods, per-mod main-thread time, and visible warnings for hot/unmeasurable hooks.
- Start/stop/save controls and the last report location. Refresh formatted text at most once a second; sample the graph each frame.
- Hide during loading/blocking panels, block game input while the pointer is over the panel, and disable the panel after a first UI exception with one log message.

**Done when:** The user can find a slowdown and its measured mod/method from the panel, record it, and locate the report. The panel itself has no visible FPS regression while idle.

## M3 — Settings, keys, and UI polish

**Status:** Implemented per-computer settings for auto show/record, visible panel sections, recording cap, CSV output, component/patch hooks, hot-method limit, and one-shot recheck of saved hot methods. Added game key bindings for panel and recording actions, plus saved panel position, view, and collapsed groups. Build and automated tests pass; restart, Controls rebinding, and in-game panel behavior still need a game check.

**Build:** Add per-computer Mod Settings for show-at-start, visible sections, recording cap, CSV output, component/patch hooks, and hot-method limit. Use Timberborn key bindings for rebindable panel and record actions. Add localization keys and persist panel position/collapse state.

**Done when:** Settings survive a restart, bindings can be changed in Controls, and the panel works without development mode. The declared Mod Settings dependency is actually used.

## M4 — Game and colony diagnostics

**Status:** Implemented sampled Unity CPU/GPU frame timing, memory and GC counters, parallel tick timing, optional built-in game timers read by differences, and rotating beaver activity sampling. The System tab in the Detailed view starts with the colony (day, population, speed); the beaver activity list is in the report only. Mod Settings show the tab and read game timers. The TXT report includes these counters. Build and automated tests pass; availability of Unity counters and preservation of Timberborn's `-metrics` output need an in-game check.

**Build:** Add CPU/GPU frame timing, GC/heap/allocation rate, parallel-tick wait, and optional built-in behavior/workplace timers. Read built-in timers by differences; never reset the game's global timers. Add colony context and a bounded beaver activity sample. Put these in optional panel sections and the report, clearly separating whole-millisecond game timers from precise method probes.

**Done when:** The UI shows whether a slowdown is in simulation, rendering/GPU, memory, or waiting. The game's own `-metrics` output still has non-zero totals when built-in timers are enabled.

## M5 — Reports that explain a run

**Status:** Implemented a Unity-free report model and writer with invariant numbers, run context, frame and tick reconciliation, stutter clues, source and method totals, patch targets, worker CPU, hook limits, game timers, and attribution limits. CSV headers are escaped and its existing columns are unchanged. Build and 13 automated tests pass. The 216.5-second in-game recording on 2026-12-10 produced matching TXT/CSV frame and tick totals and populated built-in game timers.

**Build:** Use a plain report model and writers. Add context, frame percentiles, slowest frames and likely stutter causes, per-mod top methods and patch code, worker-thread totals, allocation sources, hook overhead, missing/hot hooks, and game-timer sections. Keep CSV columns stable and use invariant numbers. Document what cannot be attributed, including transpilers and skipped hot methods.

**Done when:** A TXT report answers *when it slowed*, *what was measured*, *which mod/method was involved*, and *what remains unknown*. CSV and TXT agree on frame/tick totals. Unit tests cover report layout and CSV escaping.

## M6 — Deep diagnosis and separate-run comparison

**Status:** Implemented opt-in one-mod deep recording with a Mod Settings selector and extra-hook cap, prioritizing update/tick/job-like managed methods and including lambdas. Deep reports flag inflated timing and list coverage, skipped/failed/Burst candidates, and uncalled hooks. Added an offline separate-run comparison tool with mod-presence checks, context warnings, and ordinary-run frame/tick deltas. Automated tests and builds pass; deep-hook behavior and an on/off comparison still need in-game runs.

**Build:** Allow selecting one mod for a deep recording that also probes its ordinary methods, lambdas, and job code. Limit hook count and hot calls, report failed/inlined/Burst methods, and label deep-recording frame times as inflated. Add a comparison workflow for two reports from the same save and speed, one with the target mod enabled and one disabled. Do not use live mod suspension for the initial comparison workflow.

**Done when:** Deep scan identifies costly methods in a mod that has no integration code, and the comparison reports frame/tick differences without claiming that a partial method sum equals the mod's full cost.

## M7 — Optional PerfKit decision and Beaver Breeze migration

**Status:** The user chose to remove the old Breeze profiler without PerfKit. Its recorder, panel, probes, counter file, call sites, and dev-menu controls have been removed; the parity copy script and Breeze documentation were updated. An existing 183.6-second legacy recording is documented in `M7_REFERENCE.md` as a likely BreezeLab reference (the old report omits save name). Breeze builds and all 150 tests pass; Timber Profiler builds and all 17 tests pass. The deployed Breeze DLL contains no old profiler types. In-game checks of Breeze alone, Timber Profiler alone, and both together remain.

**Decision before coding:** Confirm whether to keep the copied PerfKit counter contract. If yes, implement and test the reflection contract, then migrate Breeze counters and info lines. If no, remove Breeze's old profiling calls and recorder without replacing them with PerfKit. In either case, capture a 120-second BreezeLab reference report before deleting Breeze code, and leave unrelated user edits alone.

**Done when:** Breeze runs alone without its old profiler; Timber Profiler runs alone; together they show generic Breeze method/patch timings. If PerfKit is retained, its extra counters and info appear without creating a hard dependency.

## M8 — Release preparation

**Build:** README and limitations, thumbnail, localization review, Workshop/mod.io pages, metadata, dependency check, and clean-install testing with other mods. Keep development controls out of the normal UI.

**Done when:** A player can install it, open the panel, record, find a report, and understand its accuracy limits without reading source code.

## Verification rule

Build and automated tests run after each code milestone. The assistant cannot play Timberborn, so a milestone that changes runtime hooks or UI also needs a short user game run; inspect its TXT/CSV and `Player.log` before calling that milestone verified.
