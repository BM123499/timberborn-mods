Your colony slows down and you don't know why. Is it the game, a big map, or one of your mods? Timber Profiler shows your FPS and how much of every frame each mod costs, live, in a small panel that looks like part of the game. It works with any mod, with nothing for mod authors to add.

![](https://images.steamusercontent.com/ugc/16603186833159314829/CC62204AF718818BFB7E7096EE2DAB315422B847/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

## See it at a glance

- Press **Alt+P** to open the panel. While it's open, it measures live and keeps the last minute, with no file and no time limit.
- **Compact**: a small strip for the side of the screen with your FPS, a rating (Smooth, Uneven or Slow), the slowest 1% of frames, the mods' share and the number of stutters.

![](https://images.steamusercontent.com/ugc/12550246279443425556/E81332BC4B45CFEBAEA24B810BEAFC0DD15E8E53/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

- **Summary**: FPS, slow moments, stutters, a graph of the last 300 frames, where each frame goes (game, mods, untimed) and what the game and each mod cost in milliseconds per frame.

![](https://images.steamusercontent.com/ugc/15644780646387783014/BFAE6C9B9AB6C462C57AC9FD2842259F71AD5E12/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

## Find the cause

The **Detailed** view is for when you want to know exactly what is slow.

- **Methods**: every timed method with its cost per frame and per call, its slowest single call and how often it runs. Sort, search, and group by category or by mod.

![](https://images.steamusercontent.com/ugc/18355568327678452301/11CF30BAF71C99908787FD96454F8457C9B31B22/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

![](https://images.steamusercontent.com/ugc/9943693305282911255/62598EB7ABC7A371F47704BD930E73DA5A732FCD/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

- **Stutters**: each long frame with its likely cause, such as a slow method, garbage collection or time spent outside timed code.

![](https://images.steamusercontent.com/ugc/17307748722841254773/9A074B90D8390CED4836B7266C9472E3737B1362/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

- **System**: your colony's size and speed, CPU and GPU frame time, memory and garbage collection, and the game's own behavior and workplace timers.

![](https://images.steamusercontent.com/ugc/9494661523326134329/12FA8FE814BE8AE8BAB6A8A9AAE9D6FBC80DAC30/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

- **Mod metrics**: extra counters from mods that report them, such as Beaver Breeze's air simulation.

![](https://images.steamusercontent.com/ugc/12277538768601974033/B238CA7C2CF9A52D10AA0B25A87D22E0D19DC6EA/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

## Record a report

- Press **Record** (or **Alt+Shift+P**) and play through the slowdown. Press **Save** to write a text report, and optionally a frame-by-frame CSV.
- The report tells you when the game slowed down, what was measured, which mod and method were involved, and what couldn't be measured. Attach it when you report a performance problem to a mod author.
- Reports are saved in *AppData\LocalLow\Mechanistry\Timberborn\TimberProfiler*. Click the line at the bottom of the panel to copy the path.
- For modders: a deep recording also times every method of one mod you pick.

## Themes

Game (the default, the game's own wood look), Classic (dark) or Light.

![](https://images.steamusercontent.com/ugc/18253088756258719593/7DACBC5096F4F55B4A7353F3397088E8385AFE7B/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

![](https://images.steamusercontent.com/ugc/15315588653695843921/B151C8F5D466061E44648839E0A8A6454B1C3EA1/?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&imcolor=%23000000&letterbox=false)

## Settings

Everything is in the Mod Settings screen: the theme, what the compact strip shows, which parts of the panel appear, opening the panel or recording when a save loads, the recording time limit, and advanced timing options. Both keys can be changed in Controls.

## Good to know

- Opening the panel pauses the game for about a second while the timing hooks are installed.
- Timing costs a little time itself. The panel shows how much (usually about 0.3 ms per frame) and doesn't count it against your mods.
- Methods called thousands of times per frame are too fast to time on every call. Their time is counted in the methods that call them.
- Much of a frame is spent drawing it, which no mod can time. The panel shows it as "Not timed".

## Support

Timber Profiler is free and always will be. If you enjoy it and want to say thanks, you can buy me a coffee on [Ko-fi](https://ko-fi.com/123499).
