Your colony slows down and you don't know why. Timber Profiler shows live FPS and frame times in a small in-game panel. Switch to Methods to see measured game and mod code, or record a report to share. It works with other mods without requiring an integration.

![](https://images.steamusercontent.com/ugc/16603186833159314829/CC62204AF718818BFB7E7096EE2DAB315422B847/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

## See it at a glance

- Press **Alt+P** to open the panel. While it's open, it measures live and keeps the last minute, with no file and no time limit.
- **Compact**: a small strip for the side of the screen with your FPS, a rating (Smooth, Uneven or Slow), the slowest 1% of frames and the number of stutters. It shows measured mod share when method timing is enabled.

![](https://images.steamusercontent.com/ugc/12550246279443425556/E81332BC4B45CFEBAEA24B810BEAFC0DD15E8E53/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

- **Summary**: FPS, slow moments, stutters, a graph of the last 300 frames, and measured game and mod time when method timing is enabled.

![](https://images.steamusercontent.com/ugc/15644780646387783014/BFAE6C9B9AB6C462C57AC9FD2842259F71AD5E12/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

## Find the cause

The **Detailed** view is for investigating slowdowns. Frame only is the default and installs no method hooks; select Methods in Mod Settings for individual game and mod method timing, or Phases for shared dispatcher timing.

- **Methods**: every timed method with its cost per frame and per call, its slowest single call and how often it runs. Sort, search, and group by category or by mod.

![](https://images.steamusercontent.com/ugc/18355568327678452301/11CF30BAF71C99908787FD96454F8457C9B31B22/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

![](https://images.steamusercontent.com/ugc/9943693305282911255/62598EB7ABC7A371F47704BD930E73DA5A732FCD/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

- **Stutters**: isolated slow frames with measured clues, such as a slow method or garbage collection. A separate notice identifies sustained low FPS. Clues are not proof of cause.

![](https://images.steamusercontent.com/ugc/17307748722841254773/9A074B90D8390CED4836B7266C9472E3737B1362/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

- **System**: your colony's size and speed, CPU and GPU frame time, memory and garbage collection, and the game's own behavior and workplace timers.

![](https://images.steamusercontent.com/ugc/9494661523326134329/12FA8FE814BE8AE8BAB6A8A9AAE9D6FBC80DAC30/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

- **Mod metrics**: extra counters from mods that report them, such as Beaver Breeze's air simulation.

![](https://images.steamusercontent.com/ugc/12277538768601974033/B238CA7C2CF9A52D10AA0B25A87D22E0D19DC6EA/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

## Record a report

- Press **Record** (or **Alt+Shift+P**) and play through the slowdown. Press **Save** to write a text report, and optionally a frame-by-frame CSV.
- The report records frame times, measured code, and what remains unattributed. Methods mode adds per-method and per-mod code timing. Attach it when you report a performance problem to a mod author.
- Reports are saved in *AppData\LocalLow\Mechanistry\Timberborn\TimberProfiler*. Click the line at the bottom of the panel to copy the path.
- For modders: an optional deep scan times additional managed methods of one selected mod, up to a configured cap.

## Themes

Game (the default, the game's own wood look), Classic (dark) or Light.

![](https://images.steamusercontent.com/ugc/18253088756258719593/7DACBC5096F4F55B4A7353F3397088E8385AFE7B/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

![](https://images.steamusercontent.com/ugc/15315588653695843921/B151C8F5D466061E44648839E0A8A6454B1C3EA1/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

## Settings

Everything is in the Mod Settings screen: the theme, what the compact strip shows, which parts of the panel appear, opening the panel or recording when a save loads, the recording time limit, and advanced timing options. Both keys can be changed in Controls.

## Requirements

Harmony 2.4.1 or later and Mod Settings 1.1.1.0 or later. Select Frame only, Methods or Phases under Recording. Existing saved settings keep their selected mode.

## Good to know

- Frame only is the default and installs no method timing hooks. Detailed timing adds overhead; the panel and report estimate part of the profiler's own work.
- Method and mod totals cover observed managed code only. Hot methods, native rendering, indirect effects and some worker work can remain unmeasured. Do not read a mod's measured time as its total impact.
- Stutter clues and duration-matched Unity timings are provisional. A steady slowdown may have no isolated stutters.

## Support

Timber Profiler is free and always will be. If you enjoy it and want to say thanks, you can buy me a coffee on [Ko-fi](https://ko-fi.com/123499).
