# Timberborn Mods

Five independently built Timberborn mods share this repository.

| Folder | Purpose | Release tag prefix |
| --- | --- | --- |
| Beaver_Breeze | Wind and airflow simulation | beaver-breeze/ |
| BeaverCurrents | Water currents | beaver-currents/ |
| BuildingRules | Building placement rules | building-rules/ |
| TimberProfiler | Performance profiling | timber-profiler/ |
| TimberReload | Mod reloading | timber-reload/ |

Use PowerShell 7, Python 3, Git and the .NET 10 SDK with the .NET 9 and 10 runtimes.
Builds need the game and Harmony assemblies. Each project retains its own build settings.

```powershell
./tools/setup.ps1
./tools/build.ps1 BeaverCurrents
./tools/test.ps1 BeaverCurrents
./tools/verify.ps1
```

See [development](docs/development.md) for local experiments, tests and releases.

## ☕ Buy me a coffee

If you enjoy these mods, you can [buy me a coffee on Ko-fi](https://ko-fi.com/123499). Thanks for supporting my work!
