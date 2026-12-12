# Research backlog

These entries are deferred unless a [validation gate](RUNTIME_VALIDATION.md) fails. Each prompt scopes a future research turn. Cost is relative to a targeted source follow-up: **low** is a few known files or one game experiment, **medium** is several boundaries or experiments, and **high** is trace tooling, cross-build work or multiple controlled game sessions. Priority is independent of cost.

## B01 · Central dispatch and receiver identity — High

- **Objective:** Replace many leaf hooks with a bounded view of which runtime singleton, component or subscriber ran.
- **Evidence and targets:** [A4 and B1–B5](HOOK_CANDIDATES.md) identify `SingletonLifecycleService.UpdateAll/LateUpdateAll`, `MeteredTickableComponent.Tick`, `EventBus.PostNow/RegisterMethod`, `InputService.CallInputProcessors` and `TimeTrigger.Finish`. Installed IL confirms selected call sites.
- **Unknown and approach:** Measure real call rates, inlining, reentrancy and exception preservation. Compare aggregate wrappers, sampled receiver identity, narrow call-site instrumentation and selected leaf hooks. Check deferred EventBus mutations and game-owned reflection closures.
- **Depends on:** P0, P1, V4. **Complexity:** high. **Token cost:** high.
- **Resume prompt:** “In TimberProfiler, read research/EXECUTION_BOUNDARIES.md and candidates A4/B1–B5. Compare aggregate and receiver-aware dispatch on singleton, component and event paths. Identify which current hooks can be removed per mode and give concrete cost, semantic and runtime gates. Record evidence without changing production code.”

## B02 · Worker critical path and queue latency — High

- **Objective:** Explain which dependency delayed a main-thread wait and distinguish queue delay, worker duration and overlapping work.
- **Evidence and targets:** [A5–A8](HOOK_CANDIDATES.md) cover `Parallelizer.Wait/ExecuteTask/AddReadyTask`, `ScheduledTask<T>.Initialize/AddDependent` and `SnapshotCollector`. Accepted edges and pooled generations matter.
- **Unknown and approach:** Whether A6 alone answers common cases, whether batch identity survives pool reuse and whether accepted-edge tracing is safe and affordable. Use a known dependency chain first, then water/soil at speed. Compare bounded scheduler trace, sampled queue events and optional owner instrumentation.
- **Depends on:** P0, validated A5/A6 and V5. **Complexity:** high. **Token cost:** high.
- **Resume prompt:** “Read TimberProfiler research/EXECUTION_BOUNDARIES.md §2 and candidates A5–A8. Design and validate a bounded worker trace on a known dependency chain, accounting for generation, accepted dependencies, ready/start/end and the main join. Compare it with batch-only capture at ordinary and high speed. Keep production code unchanged.”

## B03 · Unity clocks, native instrumentation and memory — High

- **Objective:** Separate CPU activity, GPU completion, present pacing and managed allocation without more per-method hooks.
- **Evidence and targets:** [D1/D2](HOOK_CANDIDATES.md), [installed IL checks](EXECUTION_BOUNDARIES.md#selective-installed-il-checks), `FrameTimingManager`, `RenderPipelineManager`, `ProfilerRecorderHandle` and `GC.GetAllocatedBytesForCurrentThread`. The installed package profiling scope bodies are inert.
- **Unknown and approach:** Counter availability and units in the player, freshness, timestamp epochs and renderer/backend differences. Run isolated pacing, GPU and known-allocation experiments. Compare context events, native counters and bounded external captures.
- **Depends on:** P1 and V7. **Complexity:** high. **Token cost:** medium.
- **Resume prompt:** “Read TimberProfiler research/EXISTING_DIAGNOSTICS.md and candidates D1/D2. Verify which Unity frame, GPU and allocation counters are available in the installed Timberborn player, calibrate their timeline against accepted frame IDs, and record fallbacks if alignment fails. Do not assume the URP scope names are active.”

## B04 · Code ownership and content lineage beyond simple MVID matches — High

- **Objective:** Attribute mixed mod/game work while preserving ambiguous DLLs, shared dependencies and indirect content effects.
- **Evidence and targets:** [B6–B8](HOOK_CANDIDATES.md), `ModCodeStarter.LoadAssemblies`, `SpecService.Deserialize`, `BlueprintSourceService.Add`, `TemplateInstantiator.Instantiate` and patch owners in AdvancedAutomation/SmartPower.
- **Unknown and approach:** Late/dynamic assemblies, shared DLL copies, externally loaded mods, ordered overrides and provenance of instantiated clones. Test a small matrix using MVID joins, registered blueprint lineage and opt-in mod metadata. Keep direct time separate from indirect impact.
- **Depends on:** P2, P4's basic identity, V6. **Complexity:** high. **Token cost:** medium.
- **Resume prompt:** “Use TimberProfiler research/EXECUTION_BOUNDARIES.md §3 and candidates B6–B8 to test mod identity for secondary, shared and late-loaded DLLs and data-only blueprint overrides. Compare PE matching, loader cooperation and content lineage. Report ambiguity rules and coverage gaps without implementing changes.”

## B05 · Sampling and hybrid profiler — Medium

- **Objective:** Recover broad diagnostic coverage with less overhead than tracing every method call, and retain precision for known hotspots.
- **Evidence and targets:** [Recorder/probe audit anchors](IMPLEMENTATION_ROADMAP.md#audit-anchors-for-p0p2), A4–A6, [D2](HOOK_CANDIDATES.md). Existing hot exclusions and one-tick bursts have known coverage and accounting limits.
- **Unknown and approach:** Which periodic, event-triggered or stratified samples represent bursty colony work, and whether safe managed/native stack sampling is available. Compare phase counters plus sampled dispatcher/task traces to a short targeted deterministic capture; quantify bias, activation cost and missed work. Avoid recurring repatching as a default assumption.
- **Depends on:** P0–P3 and V4. **Complexity:** high. **Token cost:** high.
- **Resume prompt:** “Read TimberProfiler research/DECISIONS.md and HOOK_CANDIDATES.md. Compare deterministic targeted timing with periodic, stratified and stutter-triggered observation on the installed player. Design a repeatable cost and attribution comparison, including missed spikes and activation overhead.”

## B06 · Honest hitch classification and capture boundaries — Medium

- **Objective:** Explain residual frames using concurrent evidence and retain unresolved symptoms without invented causal labels.
- **Evidence and targets:** [V7/V8](RUNTIME_VALIDATION.md), [C9–C15](HOOK_CANDIDATES.md), `GameSaver.Save`, `GameSaver.SaveQueued`, `GameSaver.SaveInstantlySkippingNameValidation`, `ScreenshotService.CaptureScreenshot`, `SceneLoader.LoadSceneInternal`, `ThumbnailSaveEntryWriter.WriteToSaveEntryStream` and `StutterLog`. A live patch attempt on `GameSaver.Save` failed Harmony code generation for an exception block and was disabled.
- **Unknown and approach:** Find a safe save boundary that observes actual saving without per-frame patch cost or false positives; validate Harmony generation and scene transitions before enabling it. Also resolve delay from request to presentation/readback, effects of sustained slow frames on thresholds, and how to rank overlapping clues. Run labeled trials and compare robust baselines, explicit incidents, confidence and per-frame versus trace exports.
- **Depends on:** P2, P4, B03 when native attribution is claimed. **Complexity:** medium. **Token cost:** medium.
- **Resume prompt:** “Read TimberProfiler research/RUNTIME_VALIDATION.md V7/V8 and the 2026-12-12 `GameSaver.Save` Harmony failure. Investigate a safe save observation boundary without patching the exception-filter method again. Then compare save, thumbnail, screenshot, GC and profiler hitches, separating request, completion and confidence. Preserve no production edits until a boundary is validated.”

## B07 · Subsystem workload beyond current candidates — Medium

- **Objective:** Find counters or shared phases that explain work growth and can replace probes on small methods.
- **Evidence and targets:** [Coverage census](SOURCE_INDEX/assembly-coverage.csv) marks CharacterMovementSystem, CharacterNavigation, WalkingSystem, TerrainNavigationSystem, BlockSystemNavigation and PathSystem as automatically indexed. Start from [C2/C3](HOOK_CANDIDATES.md), `PathfindingService.TryFillRoadFlowField` and `BehaviorManager.TickRunningExecutor`, then query nearby callers. GameDistricts, LaborSystem, DistributionSystem, ResourceCountingSystem and PowerManagement are separate leads.
- **Unknown and approach:** Which bursts scale with population, path invalidations, logistics, jobs or topology rather than individual calls. Pick one subsystem from a real unexplained capture and inspect only the clustered dispatcher, counters and callers.
- **Depends on:** P1, P3, one relevant capture. **Complexity:** medium. **Token cost:** medium per subsystem.
- **Resume prompt:** “In TimberProfiler, use research/SOURCE_INDEX and its coverage CSV to select one indexed-only subsystem matching a real hitch. Trace its top-level boundary, available workload counters and caller types. Compare one observer against current leaf hooks and cite exact sources. Do not rebuild the index.”

## B08 · Execution outside stock scheduler and scene phases — Medium

- **Objective:** Discover missing managed or native boundaries while avoiding global detours in Unity or reflection.
- **Evidence and targets:** [Execution boundaries](EXECUTION_BOUNDARIES.md) records `HttpApi.ProcessRequests` and `HttpWebhookCaller.ThreadLoop`, plus synchronous `WaterRenderingTaskStarter.StartTask`. Existing index leads include SoundSystem, UISound and SaveThumbnailCapturing.
- **Unknown and approach:** How much observed residual comes from asynchronous continuations, coroutines, IO, audio or mod-owned threads. Use one observed incident and query its registration/execution edges. Compare phase markers, cooperative tracing and native tooling.
- **Depends on:** P1/P2 and a repeatable residual. **Complexity:** high. **Token cost:** medium per path.
- **Resume prompt:** “Read TimberProfiler research/EXECUTION_BOUNDARIES.md and use research/SOURCE_INDEX to trace one reproducible residual outside Parallelizer. Determine its enqueue and completion boundaries, safe identity and timing coverage, and compare targeted observation with a no-hook alternative.”

## B09 · Query-led discovery and cross-build drift — Low

- **Objective:** Preserve new instrumentation leads and keep chosen boundaries valid across game versions.
- **Evidence and targets:** [Coverage](COVERAGE.md) retains source hashes, unresolved Roslyn edges and installed MVIDs. A4, B3 and generic A8 rely on exact call shapes; indexed-only PopulationStatisticsSampling and resource/UI registries may expose cheaper counters.
- **Unknown and approach:** Which unknown targets recur in actual captures, which driver/call sites changed after a version update, and whether a version guard or different anchor is appropriate. Query the existing index by lifecycle, calls and dependencies, then inspect only affected installed IL and workload paths.
- **Depends on:** new version or concrete coverage gap. **Complexity:** medium. **Token cost:** low to medium per target.
- **Resume prompt:** “Use TimberProfiler research/COVERAGE.md and the existing SOURCE_INDEX to investigate a named coverage gap or version change. Compare the current installed MVID and IL for the affected hooks, then query adjacent dispatchers or counters. Record new candidates and exactly which findings changed.”
