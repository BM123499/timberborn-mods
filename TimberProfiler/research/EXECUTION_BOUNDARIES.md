# Central execution boundaries

The research goal is a small set of observations that explains **where wall time went, whether the simulation kept up, what work was requested, and which code or input can be traced to a mod**. These are different outputs. [HOOK_CANDIDATES.md](HOOK_CANDIDATES.md) records the exact targets and tradeoffs.

## 1. Main simulation and frame progress

- **Normal simulation.** Unity calls TickSystem/TickerUnityAdapter.cs:16–19 with scaled Time.deltaTime. Ticker.cs:28–58 translates accumulated time into bucket demand. TickableBucketService.cs:7–17,39–101 uses one singleton bucket plus 128 entity buckets and wraps its cursor. A cheap batch observer can preserve requested buckets, start/end cursor, completed cycles, and elapsed time. Cursor difference alone loses full wraps. When completion or exceptions matter, verify the cursor/result at the same boundary. Scheduling start and entity work can cross frame windows. Do not name a singleton visit “one whole simulation tick”.
- **Forced simulation.** GameSaver calls Ticker.FinishFullTick before saving. Single-tick tooling and the profiler's current LoadTick call TickOnce, which can complete an existing partial cycle and then start and complete a new one. Mark these separately from normal Ticker.Update even when they share TickNextBucket. TimeSystem/TickProgressService.cs:24–49 provides scaled interpolation, not actual progress. TimeSystem/SpeedManager.cs:77–95 applies both selected and effective speed; use progress per wall second as a separate outcome.
- **Unity phases.** SingletonLifecycleUnityAdapter.cs:26–35 routes to SingletonLifecycleService.UpdateAll/LateUpdateAll. BaseComponentSystem has separate Unity adapters for active objects, and ticker, save, transform sync and presentation also have independent callbacks. No decompiled Unity scheduling guarantee puts the recorder after all of that work. Compare a consistent Unity frame stamp plus monotonic callback timestamps with render/context signals and native counters before partitioning frame time.
- **Identity at dispatch.** SingletonLifecycleService.cs:107–119 has one callvirt per update loop and sees the actual singleton instance. TickSystem/MeteredTickableComponent.cs:22–33 sees the runtime TickableComponent, and the equivalent nested singleton wrapper sees each singleton. A single detour reduces **installed patch count**, while cost still scales with dispatch count. Prefer aggregate phases first, then selected type or sampled receiver attribution. Per-object spans can accumulate many more invocations than the present hot-hook threshold.
- **DI constraints.** SingletonSystem/SingletonSystemConfigurator.cs:6–21 creates the listeners and binds lifecycle/event bus for multiple scenes. SingletonListener.cs:22–29 freezes the concrete collection; later provision/injection of a singleton can fail (lines 32–83). Resolve from an initialized scene. Observing Bindito controller/creation globally would include transient objects, reflection and loader paths while raising interference and identity-retention risks.

## 2. Parallel scheduling and critical path

```text
simulation phase / scheduling producer
  -> Parallelizer.Schedule / ScheduledTask.Initialize
  -> completed prerequisites make logical task ready
  -> AddReadyTask enqueues one or many batch entries
  -> dedicated worker -> ExecuteTask -> IScheduledTask.Run -> task runner -> job body
  -> successor release, pool return, pending logical count drops
main thread -> Parallelizer.Wait -> continues when pending work clears
```

A `scheduledTask.GetType()` can distinguish closed `ScheduledTask<LoopTaskRunner<T>>` and `ScheduledTask<SingleTaskRunner<T>>`; `T` provides code ownership even when scheduler method ownership is Game. Cache this mapping per type. A logical task instance needs a separate generation identity. ScheduledTask.cs:34–68 accepts only version-matching prerequisites; lines 70–88 can return pooled objects before the worker wrapper exits. Recover exact dependency edges from *accepted* transitions if worthwhile. A queue item or worker batch alone cannot establish why a join was late. Assign a scheduler epoch and relate enqueue/ready/start/end, accepted dependencies, and join intervals without materializing a global timeline on each callback.

**Competing approaches.** Existing SnapshotCollector already measures game worker batches and is a strong reference format, but it changes speed when activated and lacks generation/dependency IDs. Independent `ExecuteTask` plus `Wait` supplies batch demand and a direct stall envelope with two hooks, and is a better first experiment at ordinary speed. Sampling only scheduler calls gives task quantities and producer identity, but misses actual execution and completion. Instrumenting the generic runner or individual loop bodies can go deeper after a dominant task is known, with higher ABI and call-rate costs. A measured worker batch is elapsed wall time and may include lock/queue/scheduler effects. It cannot be added to the frame budget.

Static source contains 17 directly declared stock IParallelizer task bodies across water simulation, water rendering, moisture and contamination and one in the ignored AdvancedAutomation example. This is a discovery count, not runtime prevalence. A full water render update also has a synchronous branch that runs the same tasks outside the worker wrapper. HttpApiSystem/HttpApi.cs:96 and HttpWebhookCaller.cs:59 show explicit Task.Run and dedicated Thread code outside the game scheduler. Arbitrary mod threads, native Unity work, Burst, asynchronous completions, and shared Unity services remain separate lanes.

## 3. Callback and source attribution

| Observation | What it answers | What it cannot establish |
|---|---|---|
| EventBus.PostNow plus runtime event type | Which synchronous event families and fan-outs coincide with a slow phase. The bus also drains early posts and defers subscriber mutations. | Which subscriber consumed the time without a callback-level observation. |
| Dispatch callsite or registration metadata | Runtime receiver, handler MethodInfo, event type and subscription relationship. At EventBus.cs:148–165 the actual delegate is a game-owned reflection closure. Its assembly alone misattributes every handler to Game. | All Unity/ordinary C# events. Preserve callback ordering, exceptions and deferred add/remove semantics. |
| InputService.CallInputProcessors | Which priority/normal processing was visited at an input boundary; one callsite per interface can identify receiver type. | Full UI runtimes and engine input; normal dispatch must stop at the first consumer and preserve reversed copy ordering. |
| Task type and caller context | Owned job body and producer of scheduled work, even when scheduler code is stock. | Entire causal effect of a mod, especially when it changes job inputs or world state. |
| Loader identity | A verified assembly-to-manifest association for code. ModCodeStarter.cs:14,21–42 has the authoritative map, but ModManagerSceneUI/ModManagerScenePanel.cs:112–122 constructs it transiently and loads every DLL before IModStarter runs. | A late profiler starter cannot reliably capture that map by patching the loader. Name/path heuristics remain ambiguous for byte-loaded DLLs and copies. |
| Content lineage | A blueprint may carry multiple ordered stock/mod inputs and modifier names. BlueprintSystem/SpecService.cs:42–55,96–109 registers deserialized results and BlueprintSourceService.cs:9–17 exposes already registered bundles. | Loaded prefab/object lineage is not exclusive CPU ownership. Lazy deserialization and asset IO during lookup would change the observed workload. |

An alternative ownership strategy is a read-only manifest-directory PE index keyed by MVID, simple name and version, joined to the loaded assemblies. Treat duplicates and external loads as ambiguous. Validate the selected version directory and root path. Capture mod identity before entering hot callbacks; allocation-heavy or reflection-heavy lookups belong outside them. Use separate fields for **declaring code owner**, **runtime receiver/task owner**, **scheduling or event origin**, and **content contributors**. A mod-on/off comparison with identical conditions remains the stronger test of *indirect* impact.

Two community examples demonstrate why ownership snapshots must be tied to scene lifetime. AdvancedAutomation and SmartPower each use `IgorZ.TimberDev.Utils/CustomizableInstantiator.cs:17–31` to patch BaseComponentSystem/BaseInstantiator.cs:46–72 and dispatch custom Action delegates that add components. Each Harmony owner string is that helper's assembly-qualified type, separate from its manifest ID. Their HarmonyPatcher and HarmonyPatcherUnpatcher paths add patches during configuration and remove them at unload. Where available, the higher TemplateInstantiator boundary avoids wrapping this shared patched method again.

The tree sweep also found 499 literal `[OnEvent]` occurrences across 282 source files and 144 first-level corpus folders, including optional mods and excluding generated files. This indicates broad static reach for an EventBus observer. It does not count alternate attribute spellings, instantiated registrations or actual dispatch rates.

## 4. Subsystem and stutter explanations

Prefer compact observations near broad work boundaries and use per-method tracing only when the boundary establishes a clear target.

| Signal | Can help explain | Important competing explanations |
|---|---|---|
| More buckets, collider sync, more entity work or automation partitions | Simulation budget changed, distinct from lower throughput due to waiting. | Slow frames themselves can alter subsequent bucket demand. Capture both workload and elapsed time. |
| Worker batches time near a long main wait | Candidate worker pressure, queue readiness or scheduler lag. | Many batches can overlap without delaying the wait. Only an accepted dependency and completion timeline can establish the critical chain. |
| Water layers, terrain dirty tiles, active animator work | Managed CPU prep and requested graphics work. | Native upload, GPU cost and present padding can follow on different frames. |
| Save, screenshot, new scene, focus/speed change | Legitimate concurrent incidents, including previously unexplained hitches. | Requests and completions can span a different boundary from the accepted frame; external capture or OS stalls may leave no managed event. |
| GC collections, measured allocation, recorded profiler work | Timing and work that can disturb several otherwise unrelated scopes. | Collections and allocation indicators are not attribution by method. Use calibrated, opt-in per-thread allocation deltas in broad phases if supported. |
| Accepted frame elapsed minus comparable observed main-thread phases | Size of the unexplained region. | It includes pacing/idle, uninstrumented managed work, native work, stalls and alignment error. Preserve residual and uncertainty; never fill it by adding parallel worker totals. |

Maintain at least a **frame-only baseline**, a **low-frequency phase view**, and a **targeted trace** with bounded duration. Repeat an identical paused/1×/high-speed sequence with no overlay, overlay, and CSV independently enabled. Measure install latency and instrumentation work separately. For negative controls, pause or force a save, exercise a synthetic worker dependency, trigger a screenshot, introduce a secondary DLL and data-only mod, and compare what each candidate actually sees.

## Selective installed IL checks

- TickSystem: MeteredTickableComponent.Tick and nested MeteredSingleton.Tick have their distinct callvirt sites at IL_0019. SingletonSystem.UpdateSingletons and LateUpdateSingletons use the expected interface callvirt at IL_0010. EventBus has the compiler-generated RegisterMethod delegate with MethodBase.Invoke at IL_0016.
- Multithreading: Parallelizer.ThreadStart has the concrete ExecuteTask call at IL_001e, and ExecuteTask calls IScheduledTask.Run at IL_0002. ScheduledTask<T>.RunTask checks IsCollecting at IL_0006, invokes constrained ITaskRunner.Run and emits the sample. LoopTaskRunner<T>.Run uses constrained per-index Run at IL_00b1.
- Render pipeline: installed Unity.RenderPipelines.Core.Runtime `UnityEngine.Rendering.ProfilingScope` constructors and Dispose are single-instruction `ret` at RVAs 0xe06d, 0xe06f, 0xe071, 0xe073. The installed URP code names scopes for context/camera/submit, but these bodies do not establish working package instrumentation in the shipped player. The context/camera events and native counters are separate candidates. Targeted inspection used `ilspycmd -il -t <fully-qualified-type> <dll>` on installed DLLs, with stdout only. These checks confirm managed callsites for this build, not JIT dispatch, Harmony compatibility, or runtime overhead.
