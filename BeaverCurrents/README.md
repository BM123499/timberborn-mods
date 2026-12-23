[All mods](../README.md) · [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3852171596) · [mod.io](https://mod.io/g/timberborn/m/beaver-currents) · [Changelog](store/mod.io/changelog.txt) · [Source](src/)

# Beaver Currents

**Requires** Timberborn 1.0+, Harmony 2.4.1+ and Mod Settings 1.1.1.0+. [Installation guide](../README.md#installation)

A narrow channel can send a jet far into a lake. A bend pushes the current toward the outside bank. Use the overlays to see where that energy goes before you build.

![A channel sending a jet of water into a lake](store/steam/03-jet-into-lake.jpg)

## Read the river

Press **J** to toggle the overlay. **Shift+J** moves forward through the modes and **Ctrl+J** moves back. Hover over a tile to inspect the water there. The overlays also work in the map editor.

| Overlay | What to look for |
| --- | --- |
| Flow | Follow the arrows around obstacles and through narrow channels. |
| Depth | Compare shallow shelves and deeper channels using the contour bands. |
| Contamination | Trace badwater downstream. A dot marks still water that mixes with its neighbors, a ring marks isolated water. |
| Water power | Compare potential wheel output tile by tile. |
| Momentum | Orange shows where momentum carries the current onward. Blue shows where it holds the current back. |

## Place a wheel

Compare the **Water power** overlay upstream and downstream of a working wheel. Water can bypass a narrow wheel, and wheels in a row share the same river's energy. If a wheel barely slows the current, check demand on its power network.

**Realistic power** is off by default. Enable it in **Mod Settings** to make output depend on current speed and paddle depth. Wheel drag and **Follow demand** work with either power setting.

## Existing settlements

**Realistic spillways** is on by default for new games. Saves from before 1.6.0 retain the earlier water behavior. If you enable spillways on an older map, check the banks above dams and floodgates for rising water. Water and wheel settings belong to the save. Overlay preferences carry across saves.
