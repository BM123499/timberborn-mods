# Timber Reload: design

A private developer mod for Timberborn. After `dotnet build`, it applies the rebuilt mod by **loading a save**
instead of restarting the game, and says when a restart is still needed.

## Why
Starting the game again to test each change is slow. Existing tools (TImprove 4 Modders, Save Restart Load)
shorten the restart; none found so far avoids it.

## Approaches
| Way | Gain | Cost | Decision |
|---|---|---|---|
| Restart with existing tools | Nothing to build | Full game startup every time | Use for restarts |
| Load the new DLL, hide the old copy, load a save | New fields, methods, classes and setup code all apply | A save load per change | **v1** |
| Swap method bodies while the game runs | Instant | Only code inside existing methods; can silently look applied | Later, if loading is too slow |

The v1 scope is the recommendation given in conversation; live swapping was not asked for in v1.

## What the player sees
A panel appears a few seconds after a build:

    Timber Reload
    Beaver Currents changed: load needed
    BeaverCurrents.dll rebuilt
    [Load]  [Save + Load]  [Later]

- **Load:** opens the save that was loaded, with the new code.
- **Save + Load:** saves as `TimberReload` in the current settlement, then loads it.
- In the main menu the button reads **Apply**; the next save opened uses the new code.
- **Restart needed:** the panel says so and why. Later (2026-12-15) it also offers a Restart button: the game quits and
  starts again into the same save (`-saveName`, `-settlementName`), skipping the mod window. A hidden `cmd`
  command waits for the old process to exit, since the game allows one copy. Antivirus software blocked a batch file.

## Which action
| Change in a mod folder | Action |
|---|---|
| Existing `.dll` changed | Load |
| Existing data file changed, outside `Localizations/` and `AssetBundles/` | Load |
| File added, removed or renamed | Restart |
| `manifest.json`, `Localizations/` or `AssetBundles/` changed | Restart |
| `.pdb` changed | Nothing |

With several changes, the highest action wins. A changed bundle that a mod loads itself also loads a new copy of
the mod, because the running copy keeps the bundle it opened. Ticking or unticking a mod needs a restart.

## Goals
- A rebuilt Beaver Currents, Beaver Breeze or Building Rules applies with one click.
- A failed reload is reported, with "restart the game" as the way out.

## Non-goals (v1)
Live method swapping, restart buttons, enabling or disabling mods, Workshop mods, naming what changed inside a DLL.

## Constraints
- Watches only enabled mods under `Documents\Timberborn\Mods`, never itself.
- Never writes a file inside any mod folder: the game loads every `*.dll` there and indexes every file.
- Never published.
- Requires only Harmony 2.4.1.

## Known limits
- Each reload leaves the old copy in memory; restart now and then.
- A mod that keeps objects or event hooks across save loads keeps its old code running. A search of the four
  mods for the usual cases found none.
- Timber Profiler identifies mods by the files loaded at startup, so it does not collect metrics from a
  reloaded copy. Restart before profiling.
- Setup code registered for the game's startup stage is never run again. None of the four mods has any.
- Unproven until the first in-game test: that the game's runtime accepts a second copy of a DLL.
