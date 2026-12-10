# M7 Beaver Breeze reference

The user chose to remove Beaver Breeze's built-in profiling code and not add PerfKit. Before that migration, an existing legacy Beaver Breeze recording was preserved in the game's data folder:

- Matching `.csv` — SHA-256 `8D96A15C895B0DEC5273CE4249D287A1F0F6AB9A52A6E541A8F51F2BB08682AB`

It records 183.6 seconds, 10,946 frames and 2,121 ticks (11.6 ticks/s, consistent with speed button 3). Its 256×256 grid and zero plant cells match the BreezeLab save's 256×256 map and absence of plant entities. **The legacy report does not record the save name, so BreezeLab attribution is inferred, not proven.** It remains available for a practical before/after check.

The reference is not an apples-to-apples profiler overhead baseline: the legacy recorder uses different hooks and frame sampling than Timber Profiler. Compare broad behavior and gameplay integrity, not its per-method totals directly.
