A tool for mod developers: rebuild your mod and apply it without restarting the game. A panel shows what changed and offers the smallest step that applies it.

## Three ways to apply a change

- **Hot reload** (blue): swaps the code inside your methods while the game keeps running. For edits inside method bodies.
- **Load** (green): loads the save you opened again, with the new build. For code and many kinds of files.
- **Restart** (amber): quits the game and opens it again into the same save, skipping the mod window. For changes the game only reads at startup, such as manifest.json.

## How to use it

- Enable Timber Reload and the mod you are working on.
- Open a save and build your mod into **Documents\Timberborn\Mods**.
- The panel appears a few seconds later. It lists each changed mod; click one to see the files added (+), changed (~) and removed (−).
- Only the buttons that apply are shown: Hot reload appears when a change can be hot reloaded, and Restart when a change needs one. Press the one you want. **Later** folds the panel into a small tab.

## Read before you use it

This changes code under a running game. Use it for testing, not on a settlement you care about. Save first.
- **Load** and **Restart** lose progress not saved into the save you opened. Restart makes no autosave on the way out.
- A loaded mod can leave old state, patches or UI behind. If something looks wrong, restart the game.
- Hot reload doesn't run setup again (constructors, Load, static values), and very small methods may keep their old code.
- Hot reload is refused when you add or remove classes, methods or fields (a new lambda counts) or change anything besides DLLs. Use Load then.
- Each reload leaves the old copy of the mod in memory, so restart now and then.

## Requirements

- Harmony.
- Mods in your local Mods folder. Workshop mods are not watched, and Timber Reload can't reload itself.
- Tested on Windows with the Steam version. The Restart button is Windows only.

## Support

Timber Reload is free and always will be. If you enjoy it and want to say thanks, you can buy me a coffee on [Ko-fi](https://ko-fi.com/123499).
