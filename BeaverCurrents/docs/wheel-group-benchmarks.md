# Wheel lookup and momentum benchmarks

This follow-up uses the optimized base at `708e743` as the reference. The [first comparison](water-performance.md)
uses an earlier baseline. All measurements here are headless .NET 10 Release runs on an i9-12900H,
with tiered compilation disabled and processor affinity mask 4. These timings exclude Unity and rendering.

## Wheel lookup

Four indices per group gave the lowest median lookup time in 17 of 18 scenarios. The exception was
the sparse 512² map at one elevation, where eight indices took 5.70 ns and four took 5.91 ns.
The table gives median nanoseconds per directional `FaceLoss` query across the three map sizes.

| Occupied elevations | Registered faces per eligible cell | 4 | 8 | 16 | 32 (previous) | 64 |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 1/256 | 5.84 | 5.93 | 5.85 | 6.39 | 6.58 |
| 1 | 1/32 | 6.63 | 7.16 | 7.85 | 9.01 | 9.44 |
| 1 | 1/4 | 11.02 | 11.68 | 11.70 | 12.33 | 11.98 |
| 5 | 1/256 | 5.96 | 6.24 | 6.66 | 7.77 | 9.23 |
| 5 | 1/32 | 8.22 | 10.18 | 12.89 | 17.42 | 20.94 |
| 5 | 1/4 | 19.50 | 23.07 | 24.95 | 25.50 | 24.52 |

The 256² case with five elevations and 1/32 density fell from 17.422 to 8.149 ns per query.
Smaller groups skip more empty lookups. With one integer per group the index grows from 8.13 to
65.00 KiB on a 258 × 258 padded map. It remains allocated only after a wheel face is registered
and adds nothing to saves.

The benchmark distributes distinct low cells with a fixed seed, alternating X and Y faces. These are
synthetic connections rather than complete wheel footprints. Every sweep queries both axes in both
directions and verifies twice as many hits as registered faces. The checksums matched across all five
builds. Each size ran in five rotating process orders, with seven timed batches per process after warmup.
Timing includes a checksum and hit count. The median allocation per batch was zero. Some batches
had isolated allocations up to 7,816 bytes on the benchmark thread.

## Momentum

The scaling comparison uses the directional outflow test over a padded map, without registered wheels.
It exercises momentum on a mixed terrain fixture, momentum on a uniform X current, and all three rules
(momentum, Manning friction and spillways) on mixed terrain. The following are medians of four
alternating process runs with seven timed batches after warmup per process, in ns per directional call.
Timing includes the same flow recording and checksum overhead as the first comparison.

| Side | Mixed momentum, before / candidate | Straight momentum, before / candidate | All three, before / candidate |
|---:|---:|---:|---:|
| 128 | 133.15 / 146.99 | 108.62 / 100.79 | 192.37 / 198.69 |
| 256 | 136.64 / 139.93 | 114.26 / 98.08 | 205.03 / 191.24 |
| 512 | 136.41 / 134.01 | 114.57 / 96.51 | 195.73 / 192.24 |

The candidate skips interpolation corners with zero weight and skips mixing only if all three
parallel flows are exactly zero. All nine output checksums matched the baseline. We also tried
forced inlining of flow reads in a separate trial and dropped it after inconsistent timings.

The 128² mixed momentum result was 10.4% slower in this series. To check reproducibility, we ran
the longer `--bench` fixture six times per build with alternating order, eleven batches of five sweeps
per process. The median rose from 130.15 to 133.23 ns (+2.4%) for momentum alone and from 182.90
to 189.02 ns (+3.3%) for all three rules. The >5% regression did not repeat. Retain the candidate for
the straight-current gains (7.2–15.8% lower times), with mixed-flow performance still a release check.
The comparison does not demonstrate a general speedup on mixed terrain.

## Reproduce

Use PowerShell from the repository root with the game's reference assemblies installed.
Keep a copy of the baseline Release DLL from commit `708e743` outside the current build output.
Run these commands in a separate PowerShell session to limit affinity to that session and its children.

```powershell
(Get-Process -Id $PID).ProcessorAffinity = [intptr]4
python tools/bench_groups.py
python tools/bench_groups.py --scale-baseline C:\path\to\baseline\BeaverCurrents.dll
```

The script compiles isolated group sizes in temporary folders with deployment disabled and writes
`tools/out/groups.csv` or `tools/out/scale.csv`. Each CSV contains the per-process medians, checksum,
maximum thread allocation in a batch and median time per call. The check runner also accepts
`--groups` or `--scale` directly for a single build. No game runs were performed.
