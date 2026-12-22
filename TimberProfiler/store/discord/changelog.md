## :stopwatch: Timber Profiler 1.1.0

This update improves measurement and diagnosis beyond the 1.0 release:

- **Frame only** is the default for new installations. It shows FPS and frame times without method hooks; existing settings keep their selected mode.
- **Phases** is a new option for shared game update and tick timing. Worker batch timing is optional and off by default.
- **Reports** now reconcile frame and simulation counts and separate measured code, unattributed time, worker time and coverage gaps.
- **Mod attribution** matches loaded code to mod DLLs and leaves unknown or ambiguous ownership visible.
- **Stutters** show multiple provisional clues. The panel also flags sustained low FPS that does not appear as an isolated spike.

Feedback on the new capture modes and reports is welcome!
