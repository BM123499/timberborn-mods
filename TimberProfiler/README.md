[All mods](../README.md) · [Search Workshop](https://steamcommunity.com/workshop/browse/?appid=1062090&searchtext=Timber%20Profiler) · [mod.io](https://mod.io/g/timberborn/m/timber-profiler) · [Changelog](store/mod.io/changelog.txt) · [Source](src/)

# Timber Profiler

Timber Profiler shows live FPS and frame times inside Timberborn. **Frame only** is the default and installs no method timing hooks. Select **Methods** in Mod Settings to inspect measured game and mod code, or **Phases** to time shared game dispatchers. The Compact, Summary and Detailed views can stay open while playing.

## Install and use

Requires Timberborn 1.1 or later, Harmony 2.4.1 or later, and Mod Settings 1.1.1.0 or later. Install the release archive as a `TimberProfiler` mod folder, then restart the game.

- **Alt+P** opens or closes the panel; **Alt+Shift+P** starts or stops a recording. Both shortcuts can be changed in Controls.
- The panel measures live while open. Recording writes a TXT report and, if enabled, a per-frame CSV to `%USERPROFILE%\AppData\LocalLow\Mechanistry\Timberborn\TimberProfiler`.
- Capture mode, panel appearance, automatic recording and advanced timing controls are in Mod Settings. An existing saved capture-mode preference is preserved when updating.

![Timber Profiler live summary](store/steam/10-summary-live.gif)

## Reading the results

Method and mod totals represent **observed managed code time**, not a mod's full impact. Hot methods, native rendering, worker work and changes a mod causes elsewhere can remain unattributed. Worker elapsed time may overlap main-thread time. Stutter clues and Unity frame-timing matches are provisional; the panel separately notes sustained low FPS that does not qualify as an isolated stutter.

Deep scanning one mod and timing every worker batch are optional diagnostic settings that can add overhead. Save incident annotation is unavailable; managed screenshot requests can be annotated in Methods or Phases.

## Build and package

From the `TimberProfiler` folder, run `dotnet restore src/TimberProfiler`, then `dotnet test tests/TimberProfiler.Tests` and `pwsh -File tools/package-release.ps1`. The script builds the Release DLL without deploying it and creates `dist/TimberProfiler-<version>.zip`. The archive contains only the manifest, thumbnail, game data and DLL; it excludes local Workshop metadata, reports and debug symbols.

Further technical notes are in [CLAUDE.md](CLAUDE.md) and [research/README.md](research/README.md).
