# Timberborn Mods

Find a windy ridge for your mills, see where a river carries the most power, or let a floodgate adjust itself. Three gameplay mods change how your settlement works. Two tools help you measure performance and test your own mods.

[Choose a mod](#choose-a-mod) · [Installation](#installation) · [Build from source](#build-from-source) · [Support](#support)

<p align="center">
  <a href="BeaverCurrents/README.md"><img src="BeaverCurrents/store/steam/08-wheels-share-the-river.gif" width="800" alt="Four water wheels in a row sharing the same current in Beaver Currents"></a>
</p>

## Choose a mod

Each mod works independently. Select its name for the guide or use the store links to install it.

| Mod | Version | Minimum game version | Get the mod |
| --- | --- | --- | --- |
| [**Beaver Breeze**](Beaver_Breeze/README.md) | [`v1.2.0`](Beaver_Breeze/mod/manifest.json) | 1.0 | [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3852171105) |
| [**Beaver Currents**](BeaverCurrents/README.md) | [`v1.6.0`](BeaverCurrents/mod/manifest.json) | 1.0 | [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3852171596) |
| [**Building Rules**](BuildingRules/README.md) | [`v1.0.0`](BuildingRules/mod/manifest.json) | 1.0 | [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3855370962) · [mod.io](https://mod.io/g/timberborn/m/building-rules) |
| [**Timber Profiler**](TimberProfiler/README.md) | [`v1.1.0`](TimberProfiler/mod/manifest.json) | 1.1 | [Search Workshop](https://steamcommunity.com/workshop/browse/?appid=1062090&searchtext=Timber%20Profiler) |
| [**Timber Reload**](TimberReload/README.md) | [`v1.0.1`](TimberReload/mod/manifest.json) | 1.0 | [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3856966810) · [mod.io](https://mod.io/g/timberborn/m/timber-reload) |

## Gameplay

### [Beaver Breeze](Beaver_Breeze/README.md)

A windmill on an open ridge can outproduce one behind a forest. Wind also carries industrial smog toward nearby homes. Check the local wind at a weather station, then use fans, tall chimneys and air scrubbers to protect your beavers.

[![Wind trails crossing a row of windmills on a terraced ridge](Beaver_Breeze/store/steam/03-windmills-on-the-ridge.jpg)](Beaver_Breeze/README.md)

### [Beaver Currents](BeaverCurrents/README.md)

Water carries momentum around bends and slows against the bed and banks. Press **J** to see the current, then **Shift+J** to cycle to **Water power**. Compare sites before placing a wheel and check how much flow reaches the next one downstream.

[![Water flow overlay showing a waterfall and the current below it](BeaverCurrents/store/steam/07-flow-overlay-waterfall.jpg)](BeaverCurrents/README.md)

### [Building Rules](BuildingRules/README.md)

Pause a workshop when storage fills, change recipes as supplies run low, or set floodgate heights for different water levels. Select a building, choose **Edit rules** and check **Result now** before applying the rule.

[![Floodgate automation in the Building Rules editor](BuildingRules/store/steam/03-floodgate.jpg)](BuildingRules/README.md)

## Performance and development

| [**Timber Profiler**](TimberProfiler/README.md) | [**Timber Reload**](TimberReload/README.md) |
| --- | --- |
| [![Frame time and FPS summary](TimberProfiler/store/steam/02-summary.png)](TimberProfiler/README.md) | [![Changed files and reload options](TimberReload/store/steam/02-panel-changes.png)](TimberReload/README.md) |
| Press **Alt+P** to check frame times. Record a slowdown with **Alt+Shift+P** and inspect the report. | Rebuild a local mod, then apply a method edit, reload the save or restart the game. Use a test save and save first. |

## Installation

1. Check the minimum Timberborn version in the table. Install **Harmony 2.4.1 or newer** for all five mods. Install **Mod Settings 1.1.1.0 or newer** for every mod except Timber Reload.
2. Pick one installation method below for each mod and its dependencies.
3. Enable the dependencies and the mod in Timberborn's mod manager. Restart the game if prompted.

| Method | What to do |
| --- | --- |
| Steam Workshop | Open the listing, select **Subscribe** and let Steam finish downloading. |
| mod.io | Where listed, download the release archive and follow the manual steps below. |
| Manual on Windows | Extract a built mod into its own folder under `Documents\Timberborn\Mods`. Check that `manifest.json` and the mod DLL sit directly inside that folder. |

GitHub's **Download ZIP** contains source code. For a playable build, use a store listing or build from source.

## Build from source

<details>
<summary>Requirements and PowerShell commands</summary>

Use PowerShell 7, Python 3, Git, the .NET 10 SDK and the .NET 9 and 10 runtimes. Builds also need the game and Harmony assemblies.

Run these commands from the repository root. Setup changes the repository's local Git identity and hooks. Read the [development guide](docs/development.md) before using it in your own clone.

```powershell
./tools/setup.ps1
./tools/build.ps1 BeaverCurrents
./tools/test.ps1 BeaverCurrents
./tools/verify.ps1
```

Replace `BeaverCurrents` with another mod's folder name or use `-All`. The build and test wrappers leave your installed mods untouched. See the [development guide](docs/development.md) for custom game paths, experiments and releases.

</details>

## Support

### ☕ Buy me a coffee

If these mods have earned a place in your settlement, you can [buy me a coffee on Ko-fi](https://ko-fi.com/123499). Thanks for supporting my work!

## License

Copyright © 2026 Timberborn Mods Contributors

The original code, documentation and assets for all five mods and the shared tools are licensed under the [GNU General Public License, version 3 only](LICENSE) (`GPL-3.0-only`). They are provided without warranty.

Timberborn and third-party code, libraries and assets remain subject to their respective licenses.
