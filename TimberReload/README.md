[All mods](../README.md) · [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3856966810) · [mod.io](https://mod.io/g/timberborn/m/timber-reload) · [Changelog](store/mod.io/changelog.txt) · [Source](src/)

# Timber Reload

**Requires** Timberborn 1.0+ and Harmony 2.4.1+. [Installation guide](../README.md#installation)

Test a local mod while Timberborn is running. Timber Reload watches your local Mods folder and shows which files changed after a build.

> **Use a test settlement and save first.** Load and Restart discard changes since the save you opened. Restart skips the exit autosave.

![Timber Reload detecting a new build and applying a hot reload](store/steam/01-hot-reload.gif)

## Try a change

1. Enable Harmony, Timber Reload and the mod you are developing. Open a test save.
2. Edit the body of an existing method. Build and deploy the new DLL into your mod folder under `Documents\Timberborn\Mods`. The repository's shared build wrapper disables deployment.
3. Wait a few seconds for the panel. Select the mod to review added, changed and removed files. Choose an available action or select **Later** to minimize the panel.

| Action | When to use it |
| --- | --- |
| **Hot reload** | Only method bodies changed. The game keeps running with its current state. |
| **Load** | You changed a type, field, method signature or other files that can be loaded with the save. Even a new lambda can add a method. |
| **Restart** | Startup data such as `manifest.json` changed. This action is Windows only. |

## When an edit seems to have no effect

Hot reload leaves constructors, initial setup and static values alone. Small methods may keep their old code. If the UI, patches or state look stale, restart the game. Restart periodically during long sessions because previous copies remain in memory.

Workshop subscriptions are outside the watched folder. Timber Reload cannot reload itself.
