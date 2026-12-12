## :stopwatch: Timber Profiler 1.1.0

The second release improves how Timber Profiler measures and explains colony slowdowns. New installations start in Frame only; Methods adds measured game and mod code time.

**See it at a glance**
- **Alt+P** opens the panel. It measures live while open and keeps the last minute, with no file and no time limit
- **Compact:** a small strip for the side of the screen with FPS, a rating and the slowest 1%; measured mod share appears with method timing enabled
- **Summary:** a frame graph, measured code time when enabled, and unattributed time

**Find the cause**
- **Methods:** every timed method, sortable and searchable, grouped by category or by mod
- **Stutters:** isolated slow frames with provisional clues, plus a sustained slowdown notice
- **System:** CPU and GPU time, memory, garbage collection and the game's own timers

**Share it**
- **Record** saves a text report you can send to a mod author when something is slow

Reports now distinguish measured code, unattributed time and provisional stutter clues. Phases offers shared game timing with worker capture optional. Needs Timberborn 1.1, Harmony and Mod Settings. Feedback is welcome!
