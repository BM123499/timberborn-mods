# Mod metrics contract

Copy `PerfKit.cs` into a mod without a TimberProfiler assembly reference. Keep the class's full name and contract version. Timber Profiler finds it in enabled mod assemblies when a recording starts and calls `Connect`. When the recording stops, it calls `Disconnect`.

Use constant metric names and units. Register timing around an operation with `using var scope = PerfKit.Measure("Air worker", worker: true)`. Use `PerfKit.Count("Air ticks dropped")` for occurrences, `PerfKit.Value("Warm-up duration", "ms", elapsed)` for a latest value, and `PerfKit.Event("Warm-up completed")` for an event count. On a worker, call `scope.Count`, `scope.Value`, or `scope.Event` to keep the recording session in which the job began.

The kit is inert between recordings. Worker elapsed time can overlap multiple frames. Timber Profiler shows it separately from measured main-thread source time.
