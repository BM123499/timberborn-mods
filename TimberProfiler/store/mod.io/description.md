Your colony slows down and you don't know why. Is it the game, a big map, or one of your mods? Timber Profiler shows your FPS and how much of every frame each mod costs, live, in a small panel that looks like part of the game. It works with any mod, with nothing for mod authors to add.

![]({{10-summary-live.gif}})

## See it at a glance

- Press **Alt+P** to open the panel. While it's open, it measures live and keeps the last minute, with no file and no time limit.
- **Compact**: a small strip for the side of the screen with your FPS, a rating (Smooth, Uneven or Slow), the slowest 1% of frames, the mods' share and the number of stutters.

![]({{01-compact-strip.png}})

- **Summary**: FPS, slow moments, stutters, a graph of the last 300 frames, where each frame goes (game, mods, untimed) and what the game and each mod cost in milliseconds per frame.

![]({{02-summary.png}})

## Find the cause

The **Detailed** view is for when you want to know exactly what is slow.

- **Methods**: every timed method with its cost per frame and per call, its slowest single call and how often it runs. Sort, search, and group by category or by mod.

![]({{03-methods.png}})

![]({{06-methods-by-category.png}})

- **Stutters**: each long frame with its likely cause, such as a slow method, garbage collection or time spent outside timed code.

![]({{04-stutters.png}})

- **System**: your colony's size and speed, CPU and GPU frame time, memory and garbage collection, and the game's own behavior and workplace timers.

![]({{05-system.png}})

- **Mod metrics**: extra counters from mods that report them, such as Beaver Breeze's air simulation.

![]({{07-mod-metrics.png}})

## Record a report

- Press **Record** (or **Alt+Shift+P**) and play through the slowdown. Press **Save** to write a text report, and optionally a frame-by-frame CSV.
- The report tells you when the game slowed down, what was measured, which mod and method were involved, and what couldn't be measured. Attach it when you report a performance problem to a mod author.
- Reports are saved in *AppData\LocalLow\Mechanistry\Timberborn\TimberProfiler*. Click the line at the bottom of the panel to copy the path.
- For modders: a deep recording also times every method of one mod you pick.

## Themes

Game (the default, the game's own wood look), Classic (dark) or Light.

![]({{08-theme-classic.png}})

![]({{09-theme-light.png}})

## Settings

Everything is in the Mod Settings screen: the theme, what the compact strip shows, which parts of the panel appear, opening the panel or recording when a save loads, the recording time limit, and advanced timing options. Both keys can be changed in Controls.

## Good to know

- Opening the panel pauses the game for about a second while the timing hooks are installed.
- Timing costs a little time itself. The panel shows how much (usually about 0.3 ms per frame) and doesn't count it against your mods.
- Methods called thousands of times per frame are too fast to time on every call. Their time is counted in the methods that call them.
- Much of a frame is spent drawing it, which no mod can time. The panel shows it as "Not timed".

## Requirements

- [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=3284904751)
- [Mod Settings](https://steamcommunity.com/sharedfiles/filedetails/?id=3283831040)

## Support

Timber Profiler is free and always will be. If you enjoy it and want to say thanks, you can buy me a coffee on [Ko-fi](https://ko-fi.com/123499).
