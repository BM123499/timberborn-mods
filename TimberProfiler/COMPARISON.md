# Deep diagnosis and separate-run comparison

## Deep recording

In Timber Profiler's Mod Settings, choose one enabled mod under **Deep scan one mod**. The next recording will also hook ordinary managed methods, compiler-generated lambdas, and job methods in that mod, up to **Deep scan hook cap** (default 500). **Off** is the normal mode.

Deep recording can substantially increase startup time and frame times. Use it to find candidate methods, then switch the setting back to **Off** for frame-rate comparisons. The TXT report labels a deep run and lists the candidate count, hook cap, skipped or failed hooks, and hooked methods with no observed calls. A method with no calls may simply not have run; inlining or native/Burst execution can also prevent managed hooks from seeing it.

## Compare a mod on and off

1. Load a save with the target mod enabled. Set the desired game speed and camera view. Set deep scan to **Off**. Record a fixed duration without taking screenshots during the run; save the TXT report.
2. Disable only that mod, restart Timberborn, and load the **same save**. Keep speed, view, and duration as close as possible. Record and save a second TXT report.
3. From this repository, run:

   ```powershell
   dotnet run --project tools/TimberProfiler.Compare -- "C:\path\with-mod.txt" "C:\path\without-mod.txt" "Mod Display Name"
   ```

The first report must include the named mod; the second must not. The tool rejects deep recordings and warns when selected speed, colony snapshot, or other enabled mods differ. It compares frame averages and percentiles plus actual ticks per second. These are **separate runs**, so a difference is evidence to investigate, not a guaranteed causal measurement. Measured method totals are partial and are not used as the mod's full cost. The tool never suspends a mod in a running save.
