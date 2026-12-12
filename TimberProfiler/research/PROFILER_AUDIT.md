# Profiler audit (reconstructed record)

The original audit response is not available verbatim in this conversation context. This file preserves the actionable findings recorded in the later research and roadmap. It is **not** a copy of that response. Source anchors below refer to the pre-P0 implementation; line numbers can move after edits.

## Confirmed static findings at the research baseline

- `Probes.cs` finalizers looked up a mutable `ByMethod` dictionary while installation, burst transitions and hot removal changed it. The prefix did not capture a stable slot; a failed lookup skipped depth restoration. `ResetCounters` cleared slots that workers could still finish into. See [roadmap audit anchors](IMPLEMENTATION_ROADMAP.md#audit-anchors-for-p0p2).
- A method marked too hot was excluded from source totals and per-frame CSV deltas, removing its earlier valid measurements from cumulative totals. Hot bursts had mutable state across session boundaries. A hot `B` containing timed `C` could leave `C` counted both separately and within the caller of `B`.
- `ModMetrics.cs` omitted frame zero and read then cleared a frame's PerfKit values in separate operations. A publish between them could be lost.
- Paused stopping depended on the parallel tick barrier; report creation and writes could throw after recording state changed. Same-second report names could collide.
- TXT/UI stutter classification could change after a CSV row had been serialized. Frame, tick and source totals used differing interval boundaries. Worker elapsed time was presented alongside frame timing but can overlap main-thread work.
- `SourceMap.cs` used assembly-name/path heuristics. Identical display names could merge sources, and fallback assembly names were absent from normal source rollups. Accurate code and content provenance remains open.

## Observed and unverified impact

Two existing TXT/CSV pairs reconciled frame and tick counts. One deep capture showed hook removals near a ~246 ms hitch. These observations do not establish that hook changes caused the hitch. See [runtime validation](RUNTIME_VALIDATION.md) for controlled checks.

## Scope

The P0 changes address collection and lifecycle correctness. Frame identity, delayed stutter export, fuller attribution, Unity diagnostics and replacement hooks remain assigned to later phases or the [backlog](RESEARCH_BACKLOG.md).
