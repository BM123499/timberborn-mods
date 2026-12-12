# Implementation roadmap

Start with **P0**. It fixes observed inconsistencies in the profiler's data model independently of any new Timberborn hook. Run the listed [validation experiments](RUNTIME_VALIDATION.md) before promoting runtime-dependent changes. The phases describe separate reviewable changes. The detailed game-side signatures are in [hook candidates](HOOK_CANDIDATES.md).

| Phase | Work | Exit criteria |
|---|---|---|
| **P0 · Correct collection and lifecycle** | Give each session a generation and each in-flight probe a stable slot handle. Balance nesting on every exit, reject late writes to retired sessions and remove unsynchronized registry reads from callback state. Separate retiring collection from safely removing detours. Derive per-frame/source deltas from stable counters; a hot removal changes future coverage only. Reset burst state across sessions, retire any active burst, and leave bursts off by default until nesting is validated. Drain PerfKit's frame values atomically, including frame one. Make paused stop and failed save recoverable, with collision-safe output names. | Deterministic accounting checks plus V1. Closed session data is stable; a hot slot retains history; a batch of metrics is emitted once; failed export or unsafe detour removal does not trap recording state. |
| **P1 · Common frame/tick accounting and a frame-only mode** | Give every accepted interval a session/frame ID, time window and explicit partial or excluded status. Use matching denominators for frame, method, source and overhead figures; report coverage changes. Provide a frame-only mode with zero method detours and no forced tick. Keep the existing load-tick option separate from observation. Rename the current tick count to singleton visits until completed cycles can be observed. Prototype A1–A3 for normal batches, singleton visits, entity buckets and completed rounds; count forced completion separately and record selected/effective speed. | V2. Focus changes, partial start/stop and trailing work follow a documented policy. CSV, TXT and selected live window reconcile; full-cycle labels appear only after validation. |
| **P2 · Report evidence, then control overhead** | Give TXT and CSV a versioned shared frame record with Game, known mods, unknown measured source and residual fields. Keep worker elapsed separate. Finalize or mark missing delayed stutter evidence before export. Include interval counts, hook/coverage changes, profiler work and capture conditions. Separate camera/pacing or wait evidence from unexplained residual. Bound or stream CSV buffering, defer file processing using an owned snapshot, and keep the panel refresh independent from sampling. Preserve old TXT comparison where possible; warn when capture modes differ. | V3/V4. One frame ID and one finalized evidence record across outputs. Report construction, formatting and optional UI are measured separately from the hooks. A same-save frame-only comparison is repeatable. |
| **P3 · Replace hooks where the signal is equivalent** | Add a small phase view after V4. Use A5 `Parallelizer.Wait` **instead of** using the entire `FinishParallelTick` envelope as the wait. Trial A4 singleton aggregate phases instead of broad leaf hooks in phase mode; keep method detail opt-in. Trial bounded A6 worker batch capture in place of broad worker-body detours for scheduler work. Read existing named game timers and water counters directly where available. Use A1/A2 only when each adds distinct information. | V4/V5. Document coverage lost and gained, installed hooks and actual calls. Remove the superseded hook from that mode once replacement passes. Keep unsupported or unattributed work visible. |
| **P4 · Attribution and diagnosis** | Map assemblies by verified manifest/module identity, with unknown and ambiguous states. Keep code, task/receiver, and content provenance separate. Add passive pacing/focus/speed context, validate Unity sample identity, and read automation and water with freshness. Add save/screenshot/GC/profiler annotations to stutters with multiple clues and confidence. Defer per-handler traces, dependency graphs and inferred causal blame. | V5–V8. A secondary DLL, a data-only mod, a known wait and a screenshot all produce distinguishable evidence. Unsupported native counters and unmatched timestamps remain explicitly unavailable. |

## Status after P0 implementation

| Work | Status | Evidence or gate |
|---|---|---|
| Stable prefix slot, generation retirement, nesting restoration, historical hot totals, burst reset and nested accounting | **Implemented** | New deterministic Core checks and clean build; V1/V3 game runs pending. |
| Atomic PerfKit frame drain including first frame; distinct fallback source bucket; paused stop with deferred detour removal; guarded, collision-resistant export | **Implemented** | Unit suite and build pass; verify in a Timberborn session under V1/V3. |
| Safe worker quiescence for detour removal and live report reconciliation | **Partially complete** | Barrier gating and slot retirement are implemented. Independent mod workers and report/UI behavior require runtime evidence. |
| P1–P4 | **Pending at P0 commit** | See current P1 status below. |

## Status after P1 implementation

| Work | Status | Evidence or gate |
|---|---|---|
| Frame-only mode with no method hooks or forced save-load tick | **Implemented** | Build and Core tests pass; verify actual Harmony count in V2/V4. |
| Session and interval IDs, accepted/partial/excluded windows, aligned method and source totals, coverage version, selected/effective speed | **Implemented** | Deterministic frame and counter tests pass. Focus and Unity ordering require V2. |
| A1–A3 normal batches, singleton/entity buckets, completed natural and forced cycles | **Prototype implemented** | Source-supported arithmetic and unit tests pass. Hook reachability, cursor interpretation and exceptional paths require V2. |
| P1 runtime exit criteria | **Partially complete** | No game session has yet validated frame IDs, focus transitions, paused save, forced completion or independent worker behavior. |
| P2–P4 | **Pending at P1 commit** | See current P2 status below. |

## Status after P2 implementation

| Work | Status | Evidence or gate |
|---|---|---|
| Versioned frame record for TXT/CSV with Game, known mods, unknown measured, signed residual, separate worker and wait, profiler work, focus and coverage | **Implemented** | Core tests reconcile fields; V3 game run pending. |
| Delayed stutter CSV and explicit heuristic/unmatched/unavailable timing status | **Implemented** | Delayed record serialization tested; Unity timing correlation remains a heuristic pending V3/V7. |
| Bounded CSV queue and temporary file, background chunk writes, capture conditions, capture-mode comparison warning, separately timed report build/format/CSV queue/UI work | **Implemented** | 39 unit tests and non-deploying build pass; V4 must quantify impact and exercise slow disk/failure. |
| Frame-level camera/present-pacing attribution and asynchronous TXT finalization | **Pending** | Current residual explicitly retains pacing/native/unknown work. Per-frame Unity alignment requires V7; synchronous TXT is built after capture retires. |
| P2 runtime exit criteria | **Partially complete** | No Timberborn session has yet validated report reconciliation, hook reachability, CSV finalization, or overhead claims. |
| P3 | **Trial implemented; runtime gates pending** | See status below. |
| P4 | **Pending** | No P4 work was started. |

## Status after P3 trial implementation

| Work | Status | Evidence or gate |
|---|---|---|
| Opt-in `Phases (experimental)` replacing singleton/component/patch/deep detail with seven aggregate boundaries | **Implemented as trial** | A4 UpdateAll/LateUpdateAll, singleton TickSingletons/StartParallelTick, A2 TickBuckets, A5 Wait, A6 ExecuteTask. Four existing progress detours remain. Default Methods unchanged. |
| Exact wait replacement | **Trial only** | Phases uses Parallelizer.Wait and excludes FinishParallelTick. Methods retains its existing envelope, now labeled as including bookkeeping. V4/V5 required before promotion. |
| Bounded worker batch aggregation and shared phase view | **Trial only** | Fixed slots, no task retention or per-task trace. System view and TXT expose main/worker elapsed and calls. CSV schema 3 adds capture mode and retains aggregate shared time in unknown measured. No per-mod or task identity inferred. |
| Existing named game timers and cached water timings | **Implemented** | Named timers retain passive delta collection. Water mesh/texture scalars use IWaterRenderer; publication age explicitly unknown, values may be stale. |
| Automated validation | **Passed** | 44 Core tests pass; production build passes with zero warnings. Tests do not exercise Harmony or Unity. |
| P3 exit criteria | **Partially validated** | Two-minute 7× capture confirms calls at all seven boundaries and TXT/CSV reconciliation. One negative-residual frame confirms an interval attribution problem; cause unresolved. 3.36 million worker batches require observer-cost controls. V4/V5 alignment, overhead, nesting and lifecycle gates remain open; see runtime validation. No default replacement or performance improvement is claimed. |

**P3 follow-up implementation:** main-thread phase elapsed is now split at Recorder boundaries using an exclusive active-scope timeline; late callbacks cannot write to a replacement timeline. Worker batch timing is a separate setting, off by default; phase capture installs six timing hooks without workers, seven with workers. Mode provenance in TXT/CSV distinguishes the controls. Core regression tests cover nested spanning scopes, exclusions, partial edges and retirement. Re-run V3/V4/V5 before treating the negative-residual or observer-cost gates as closed. Methods accounting is unchanged.

**Follow-up runtime observation:** `143906_4c6a29bb` reconciles 7,257 frames with zero negative residuals, all six main phase boundaries active, ten total hooks and 40,551 timed calls with workers off. This supports alignment in the tested run and confirms worker-off configuration. Controlled worker-on/off overhead, focus/partial/reuse paths, worker coverage and quiescence remain open; P3 stays experimental.

**Worker-on validation:** `145935_d78c0a84` reconciles 6,652 frames with zero negative residuals and all seven timing boundaries active, including 3.48 million worker batches. Both effective worker configurations now have export/alignment observations on the corrected build. A Beaver Currents version change and differing colony/GPU conditions prevent a controlled overhead conclusion. Lifecycle, forced/focus paths and broader worker quiescence remain pending; worker capture stays opt-in/off by default.

## P4 implementation status

User requested pausing game verification and proceeding to P4. P3 runtime gates remain open; no additional user capture is required while implementation proceeds.

| Work | Status | Evidence or limit |
|---|---|---|
| Module identity attribution and ownership evidence | **Implemented; game validation deferred** | Read enabled-mod payloads by PE name/version/MVID, including secondary DLLs. Shared payloads stay ambiguous; unmatched modules stay unknown. Unique display labels avoid merged source columns. Catalogue cached per colony; loaded module map refreshed between sessions. 55 automated tests pass; production build passes. |
| Scheduling/receiver and content provenance | **Not implemented** | Code identity does not establish indirect mod impact. Data-only mods have no measured code ownership. |
| Incident annotations, passive context and confidence | **Partial; game validation deferred** | Screenshot observation remains optional in Methods/Phases; no incident detours in Frame only. Save observation was disabled after a live Harmony code-generation failure on `GameSaver.Save`. Bounded incident ledger, concurrent clues and cause-unproven confidence remain in UI/TXT/CSV schema 4. Per-frame background/vSync/cap context. |
| Unity clock identity, automation reset-boundary evidence and water freshness | **Pending** | Existing heuristic match and unknown freshness labels remain; V5/V7 deferred. |

## Audit anchors for P0–P2 (baseline)

The static audit anchors below are from the pre-P0 baseline. Consult the [reconstructed audit](PROFILER_AUDIT.md) and current source before making another change.

These are confirmed static findings at the research baseline. Runtime reproduction is useful for impact, but it is not needed to justify correcting the accounting rules.

- `Probes.cs:527,535,578,598` and `Recorder.cs:389` contain the late-finalizer, reset, hot-removal and session-reuse issues. `Probes.cs:419,535` shows the burst lifetime and nested double-count case.
- `Recorder.cs:250,279,492,558` explains interval mismatches, filtered cumulative CSV deltas, synchronous report failure and retrospectively changing source totals.
- `ModMetrics.cs:62,85` shows frame-zero exclusion and the split read/clear. `GameDiagnostics.cs:91` and `Recorder.cs:268,291` explain why CSV can retain a provisional label while TXT changes.
- `SourceMap.cs:13` and `Recorder.cs:124,459,527` show assembly heuristics, shared display-name keys and fallback sources disappearing from rollups. P0/P2 establish the unknown bucket first; P4 improves identification.

Keep [backlog entries](RESEARCH_BACKLOG.md) out of the production critical path unless a validation failure makes one a dependency.
