# Timber Reload panel: design (approved 2026-12-14)

The panel is readable at a glance and stays out of the way while testing.

- **Game style:** built from the game's own dialog box (`Core/DialogBox`), inside the game's UI document, in the
  main menu and in the game. A click on it can't reach the map or the game's buttons.
- **Place:** right edge, below the top-right buttons.
- **Grouped by mod:** each mod's name with a green "load" or orange "restart" mark, then its reasons (4, then "and N
  more").
- **Load what can be loaded:** `Load N mods` (`Apply N mods` in the main menu) even when another mod needs a restart;
  those are named underneath.
- **Later** shrinks the panel to a `Timber Reload · N` tab. Clicking it, or a new build, opens the panel again.

## Approaches
| Way | Cost | Decision |
|---|---|---|
| Restyle the IMGUI panel | Never looks like the game; clicks still pass through | No |
| Own UI from an asset bundle | Needs a Unity project to build it | No |
| Reuse the game's dialog box | Depends on that view's element names | Chosen |

Host: a Harmony postfix on `PanelStack.Initialize`, which both the title screen and the game's layout call.
