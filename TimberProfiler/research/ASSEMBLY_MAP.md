# Assembly map

The index treats a **source project folder**, **assembly name**, and **installed DLL** as distinct identities. This matters when assigning timing to a subsystem or a mod. The snapshot contains 500 game source projects covering 497 distinct game assembly names, plus 2 decompiled community projects. The full dependency graph is in [SOURCE_INDEX](SOURCE_INDEX/README.md), and every source project and binary-only reference has a row in [assembly-coverage.csv](SOURCE_INDEX/assembly-coverage.csv).

| Cluster | Representative source assemblies | What crosses the boundary |
|---|---|---|
| Scene and composition | GameScene, GameStartup, SceneLoading, SingletonSystem, RootProviders, BaseComponentSystem, EntitySystem | Bindito-provided objects become scene singletons; runtime components attach to instantiated prefabs. Scene context and live receiver identity matter. |
| Simulation and time | TickSystem, TimeSystem, SimulationSystem, BaseComponentSystem, EntitySystem | Unity update passes scaled time to Ticker; buckets dispatch singleton and entity work; a full simulation cycle may cross frames. |
| Task execution | Multithreading, MultithreadingAnalysis, MultithreadingAnalysisUI, WaterSystem, SoilMoistureSystem, SoilContaminationSystem, WaterSystemRendering | Non-generic scheduler dispatches pooled generic runners on dedicated threads. Queue entries represent batches and dependencies refer to logical tasks. |
| Workload domains | BehaviorSystem, WorkSystem, Automation, Navigation, CharacterMovementSystem, MechanicalSystem, WaterSystem | Higher-level boundaries expose behavior, path queries, partition evaluation, graph edits, shape/size and work counts even when inner code is uninstrumented. |
| Presentation | ScreenSystem, GraphicsQualitySystem, Rendering, SelectionSystem, TerrainSystemRendering, WaterSystemRendering, Timbermesh, TimbermeshAnimations, CoreUI | Managed preparation, Unity callbacks, native submissions, presentation and GPU execution are separate. Native/engine assemblies are metadata references. |
| Debugging and benchmarking | Metrics, Diagnostics, DiagnosticsUI, Debugging, DebuggingUI, Benchmarking, BenchmarkingUI, TickSystemUI | Reusable counters and event context coexist with controllers that mutate speed, save state, GC behavior, or process lifetime. |
| Mod and data composition | Modding, ModManagerScene, ModManagerSceneUI, ModdingAssets, AssetSystem, BlueprintSystem, TemplateSystem, TemplateInstantiation | Code assembly ownership and ordered blueprint/asset contributions are different relationships. Enabled manifests alone cannot identify each running callback. |
| Incidents and unowned work | Autosaving, GameSaveRuntimeSystem, GameSaveRepositorySystemUI, SceneLoading, ScreenCapturing, InputSystem, ApplicationSettingsSystem, HttpApiSystem | Save/screenshot/focus intervals, UI dispatch, file and external work can explain otherwise unattributed elapsed time. |
| Community samples | mods/AdvancedAutomation, mods/SmartPower | Kept distinct from stock assemblies; useful for version-specific counters and for testing ownership and scheduler assumptions. |

## Provenance and dependency comparisons

- Project references are taken from each decompiled csproj, including declared dependencies absent from disk. PE dependencies are read from the installed managed DLLs without loading or executing them. The database stores both sets so a declared dependency and an installed binary edge can be checked independently.
- `Timberborn.DistributionSystem`, `Timberborn.Goods`, and `Timberborn.WaterObjects` each have two source projects. They are deliberately separate keys. Matching a binary assembly name does not select a source variant. Use file hashes and targeted IL checks before using a variant-specific method.
- The archive has 7,146 declared dependency rows and 8,218 PE reference edges. All 500 game project rows have an installed binary name match. The community projects have semantic references to installed game/Workshop libraries, but their own binaries were not used as metadata inputs.
- A dependency-edge count is an inventory, not runtime data. Most mods loaded after this snapshot, Mono runtime, and native player/graphics code cannot be represented by decompiled source edges.

## How this map drove the independent reviews

The simulation review followed the lifecycle, tick, task, and water/soil graph. The diagnostics review followed the metrics, benchmark, UI, render, engine-counter and graphics graph. The ownership review followed loader, composition, events, input, save and asset provenance. The coordinator cross-checked all projects with the index and followed automation, navigation, behavior, workload and source coverage leads. [COVERAGE.md](COVERAGE.md) separates this manual evidence from automatic indexing.
