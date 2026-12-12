# Research coverage

This pass used the decompilation sibling of Timber Profiler at repository baseline `738e536`. The installed player log identifies Unity 6000.5.11f1. No new game run, Harmony patch, benchmark or source rebuild of Timberborn was performed. Targeted installed IL inspection and an offline Roslyn research build were done.

## Census and assembly disposition

| Scope | Directly investigated | Automatically indexed | Deferred | Irrelevant to this pass |
|---|---:|---:|---:|---:|
| Game source projects | 69 | 388 | 37 | 6 |
| Decompiled mod projects | 2 | 0 | 0 | 0 |
| Managed binary references with no source project | 0 | 0 | 173 | 0 |

[The exhaustive classification](SOURCE_INDEX/assembly-coverage.csv) gives one row per source project and one per binary-only reference, with rationale, file counts, and syntax issues. “Directly investigated” means at least one relevant path was opened and interpreted, with depth varying by domain. “Automatically indexed” means declarations, dependency metadata, and candidate signal sweeps were completed, without a manual runtime claim. “Deferred” covers out-of-colony contexts, supplemental data and binary-only source gaps; selected Unity/URP members still received targeted installed IL inspection. “Irrelevant” applies to storefront/achievements/web navigation for the main colony measurement pass. These files are still indexed. The two remaining top-level folders containing repository/graph output metadata do not represent assemblies, and mods is a container for its two projects.

The source index covers **5,948 C# files** across 502 project folders. The earlier count of **5,730** matches non-generated inputs: 5,228 source files and 502 assembly-info files. The additional 218 generated files were included in the syntax pass, with no duplicate generated declarations added to semantic compilations. Indexed evidence includes:

- 530 distinct declared namespace names, 5,564 type declarations, 28,540 method/accessor/local declarations, and 1,669 lambda locations.
- 32,633 inheritance, override and interface relations, including 1,779 distinct lifecycle implementation rows and 18 stock/mod IParallelizer Run implementation rows.
- 63,370 static sites, including calls, constructor calls, delegate invokes, event subscriptions and method groups. Roslyn bound 63,182. The remaining 188 are explicitly queryable by file and line, with 140 unresolved, 45 overload resolution failures and 3 NotAVariable results. These labels describe the static binder in this pass.
- 20,282 line-level signal rows across every project. Discovery included Stopwatch, Unity profiling APIs, allocation/GC, metrics, workload, lifecycle, callbacks, DI, tasks, threads and synchronization. Signals are deliberately broad. A signal hit does not prove active instrumentation.
- 670 managed binary identities, 7,146 project dependency declarations, and 8,218 installed PE reference edges. Project folders and installed binary identities are independently keyed.

Across the three duplicated assembly names, every C# file present under the same project-relative path had the same hash: 17 for DistributionSystem, 22 for Goods and 18 for WaterObjects. Source-only extras and generated files still remain separate. Paths distinguish variants when resolving a location.

## Parse issues and limitations

Four source files produced `CS1525` (“Invalid expression term 'ref'”). They remained indexed with Roslyn recovery and should be checked against installed IL when a claim depends on the affected bodies.

| File under the corpus | Line |
|---|---:|
| MergeableObjects/Timberborn.MergeableObjects/MergeableObjectModel.cs | 81 |
| PathSystem/Timberborn.PathSystem/DynamicPathModel.cs | 114 |
| TubeSystem/Timberborn.TubeSystem/TubeModel.cs | 81 |
| mods/AdvancedAutomation/IgorZ.Automation.ScriptingEngine.ScriptableComponents.Components/InventoryScriptableComponent.cs | 42 |

There were no read failures or index exceptions. Assembly grouping uses the nearest csproj without evaluating its MSBuild item rules, and semantic binding uses the currently installed reference pool and default preprocessor symbols. The index therefore describes navigable source and static contracts. It cannot guarantee exact installed binary parity for every body, legal builds, complete reflection/queue tracing, realized dispatch matches, Unity script execution order, native/cloud activity, Mono JIT behavior, or Harmony installation safety. We verified selected IL boundaries and documented how to rerun those checks. Other modules discovered by index queries remain candidates for later review, not silently extrapolated implementation results.

## Reproducibility and validation

- The Roslyn scanner, SQLite loader, census exporter and example queries are in [SOURCE_INDEX](SOURCE_INDEX/README.md). SQLite quick_check, saved queries, file inventory comparison, archive round-trip, and assembly-classification census were checked. The corpus is read-only input; the index retains hashes and location data rather than copies of its source.
- Source identity, SHA-256 over ordinal-sorted `relative-path<TAB>file-sha256<LF>` records: `51430d7f0b63efad8d1193b48c6d7e1466aa9cb507af234fe8bcf4e27543141a`.
- Archive SHA-256: `1001a598172d9ec3f5ddf7496f4b2e349abba08400b60c51d0eb19bfc2132676`. The index enumerates actual installed binary MVIDs in `metadata_assemblies`.
- Installed probes of interest: UnityEngine.CoreModule `f99acb06-7905-4ec6-a18a-2b6420297559`; SRP Core `dd592c94-836b-4365-a698-2983eae4317a`; URP Runtime `b5991859-430a-4f7a-adba-ae52b3ca8d18`; Timberborn.Multithreading `7c6593b6-a1d5-46b8-9eb4-6a7237eaae52`. Use the MVID and exact symbol when repeating IL checks on a later install.

## Open evidence that could change the ranking

| Next verification | What would change the conclusion |
|---|---|
| Frame identity and render/present time | Independent timestamp/engine marker evidence must associate repeat and missing timing records with accepted frames. If it cannot, report phase timings and frame clues separately. |
| Worker job independence, dependency latency and join | Determine whether non-generic batch observation is precise enough at high speed. If not, use sampled task identity or accepted dependency transitions only in a constrained capture. |
| Hook reachability and runtime overhead | Check installed Mono methods with existing Harmony patches, repeated scene load/unload, paused stop, high worker activity, and native or Burst exclusions. Compare call counts and allocations with frame-only baseline. |
| Code and content attribution | Validate loader identity by MVID against secondary, copied and externally loaded DLLs. Compare data-only and mixed blueprint modifications without assigning them exclusive time. |
| Reusable counters | Verify precise reset and publishing order of automation metrics and water timings, and fresh availability of native memory/pacing signals on the actual player. |
