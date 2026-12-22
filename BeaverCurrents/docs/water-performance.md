# Beaver Currents water performance

See the [follow-up wheel and momentum comparison](wheel-group-benchmarks.md) for the current
four-index groups, memory cost and 128² through 512² results.

## Headless comparison, 2026-12-20

The base for this comparison is main at `3b9548a`, with the same mod code as the 1.6.0 release commit
`692905c`. The installed turbine build is separate. No game session was run or modified.

Median nanoseconds per directional outflow call, including amortized flow recording, buffer swapping and
checksum work. Negative changes mean less time. These measurements cover a synthetic C# workload with the
installed game assemblies. Unity frame time, the full water tick and the game's parallel scheduling remain unmeasured.

| Configuration | Original (ns) | Updated (ns) | Time change |
|---|---:|---:|---:|
| Minimal patch | 19.71 | 17.10 | −13.2% |
| Friction only | 69.12 | 69.24 | +0.2% |
| Momentum only | 144.64 | 138.42 | −4.3% |
| Momentum and friction | 199.93 | 188.75 | −5.6% |
| Friction and spillways | 83.67 | 77.06 | −7.9% |
| All three, no wheels | 213.90 | 194.52 | −9.1% |
| All three, 1 elevation | 218.38 | 198.92 | −8.9% |
| All three, 5 elevations | 238.20 | 203.70 | −14.5% |
| All three, 10 elevations | 256.20 | 202.95 | −20.8% |
| All three, 20 elevations | 284.24 | 206.84 | −27.2% |

The no-wheel case with all three features improved by 9.1%, below the 15–25% target. The 10- and
20-elevation cases benefited most from avoiding distant wheel lookups. Wheel levels are occupied outside
the swept rows, so these cases measure **misses**. They do not predict performance in a dense wheel
farm. The change in friction alone is smaller than run-to-run variation. No median regressed by 5%.

### Method

- i9-12900H, Windows, .NET 10 Release, SDK 10.0.405. Set process affinity mask 4 and
  `DOTNET_TieredCompilation=0` for each benchmark process. Rotate the order of original, updated and
  an intermediate build without the net-flow reuse optimization. Report the median of three process
  medians per build. The intermediate build is excluded from the table.
- Each process warms up each case, then measures 11 batches of five sweeps. Each sweep has
  63,504 calls across a 126 × 126 interior with both directions along both axes. It includes missing
  flow records, dry and shallow tiles, pressurized columns, gates, floor steps and directional limits.
  Momentum uses 100% and friction uses 0.025 when enabled.
- Every updated batch in the comparison measured zero managed bytes on the benchmark thread.
  Two baseline friction runs saw an isolated 3,568-byte maximum. The harness reports the median and
  peak separately and fails on a nonzero median. These counts exclude setup and all other threads.
- At this stage the wheel occupancy index used one integer per 32 indices, about 8.1 KiB on a padded 256² map,
  allocated on first registration. The two fixed timing arrays use 32 KiB in total.
- The eight feature combinations match the original float-bit checksums. A separate diagnostic sweep
  returned 25,418 momentum cache hits and 27,347 misses. The sequential sweep cannot establish the
  hit rate with workers racing in a live game.

### Reproduce

From the repository root in PowerShell, with the game and reference assemblies installed, run

```powershell
dotnet test tests/BeaverCurrents.Tests -c Release -p:Deploy=false
dotnet run --project tests/BeaverCurrents.GameAssemblyChecks -c Release -p:Deploy=false
$env:DOTNET_TieredCompilation = '0'
dotnet run --project tests/BeaverCurrents.GameAssemblyChecks -c Release -p:Deploy=false -- --bench
```

For the baseline, build the original mod in a separate checkout with `-p:Deploy=false`. Copy the
updated check runner's Release output to a separate benchmark directory and replace only its
`BeaverCurrents.dll` with the original DLL. Run that copy with `--bench` only. Use the same processor
affinity for both processes on hybrid CPUs. The normal checks require the updated diagnostics.

## In-game capture

Turn on **Diagnostic files** in developer mode. The existing settings, water, wheel and gauge rows
keep their meanings. The new `water_perf` row uses columns a through h for median ms, P95 ms, sample
count, timing-only flag, momentum cache hits, misses, spillways enabled and momentum percent.
Percentiles cover the last 2,048 ticks at most per interval. Median averages the middle pair and
P95 uses nearest rank. The original mean, maximum and count cover all ticks.

For timing runs, start the game with `BEAVERCURRENTS_TIMING_ONLY=1` in its environment and enable
**Diagnostic files**. This writes only settings, water and water_perf rows. It skips the text dump,
entity and map scans, and shared per-face counters. Zero cache counts in this mode mean unmeasured.
Use regular diagnostics separately for gauges, wheel shares and cache counts. For comparable results,
apply the same timing instrumentation to a baseline build before measuring. Archive the CSV after
each capture because a new load starts fresh.

## Release checks still pending

Use copies of the pre-turbine CurrentsLab and CurrentsLab_IronTeeth saves. The current turbine saves
use buildings absent from main. Preserve the experimental installation and originals.

- Compare vanilla, minimal mod, friction only, momentum only, both together, and all features with wheels.
  Keep camera, save, speed and other mods constant between builds. Use 30 seconds of warm-up and at
  least three 60-second recordings per configuration. Use TimberProfiler in frame-only mode for frame
  statistics and separate diagnostic runs for attribution. Vanilla has no mod timing rows.
- Compare water tick median and P95, frame timings and allocation behavior. Investigate repeatable
  regressions above 5% and any unexplained difference in water levels, flows or wheel power.
- Check gauges (152,80) and (185,80) at default roughness after settling. Expect approximately 0.48 m
  difference. Check the tunnel outlet jet, crest heights, dam discharge, overlay modes, wheel networks,
  waterfall spray toggles, editor initialization and settings across reloads.
- Follow [the game verification checklist](in-game-verification.md) before release.
