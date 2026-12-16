A tool for mod developers: rebuild your mod and apply it without restarting the game. A panel shows what changed and offers the smallest step that applies it.

![](https://images.steamusercontent.com/ugc/13061845532785590223/D63C54D34FA69378C9A2840B28B496795CA2CEFE/)


## Three ways to apply a change

- **Hot reload** (blue): swaps the code inside your methods while the game keeps running. For edits inside method bodies.
- **Load** (green): loads the save you opened again, with the new build. For code and many kinds of files.
- **Restart** (amber): quits the game and opens it again into the same save, skipping the mod window. For changes the game only reads at startup, such as manifest.json.

![](https://images.steamusercontent.com/ugc/13346624928508400570/23246E25D8983EFEB7A84D71CE425B6D33955C6E/)

![](https://images.steamusercontent.com/ugc/10668863860778370591/1BAD1B8535E14538B3FDDBBDF784ABE80DCF37DA/)


## How to use it

- Enable Timber Reload and the mod you are working on.
- Open a save and build your mod into **Documents\Timberborn\Mods**.
- The panel appears a few seconds later. It lists each changed mod; click one to see the files added (+), changed (~) and removed (−).
- Only the buttons that apply are shown: Hot reload appears when a change can be hot reloaded, and Restart when a change needs one. Press the one you want. **Later** folds the panel into a small tab.

![](https://images.steamusercontent.com/ugc/10350930320425527468/12F64E581B08E1F4B2F4EB204010BF5821AB9360/)

![](https://images.steamusercontent.com/ugc/9855237077588199821/5D87C4B4A662E41897A1482B1D5A45517F8E58E4/)


## Read before you use it

This changes code under a running game. Use it for testing, not on a settlement you care about. Save first.
- **Load** and **Restart** lose progress not saved into the save you opened. Restart makes no autosave on the way out.
- A loaded mod can leave old state, patches or UI behind. If something looks wrong, restart the game.
- Hot reload doesn't run setup again (constructors, Load, static values), and very small methods may keep their old code.
- Hot reload is refused when you add or remove classes, methods or fields (a new lambda counts) or change anything besides DLLs. Use Load then.
- Each reload leaves the old copy of the mod in memory, so restart now and then.

![](https://images.steamusercontent.com/ugc/9986392158825818093/6A3E4834B1C2F02F0791FDD6BEEB12FF16E93F05/)


## Requirements

- Harmony.
- Mods in your local Mods folder. Workshop mods are not watched, and Timber Reload can't reload itself.
- Tested on Windows with the Steam version. The Restart button is Windows only.

## Support

Timber Reload is free and always will be. If you enjoy it and want to say thanks, you can buy me a coffee on [Ko-fi](https://ko-fi.com/123499).
