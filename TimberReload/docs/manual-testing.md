# TimberReload manual testing

Session started December 15, 2026, Fortaleza time.

## Build under test

- Commit `fb0fba2` checks hot reload on demand and preserves newer pending builds.
- Installed TimberReload DLL matches the workspace build by SHA-256.
- Rebuilt and deployed immediately before the user launches the test session. Build succeeded with zero warnings and zero errors, and the installed DLL hash was verified again.
- Automated baseline passes all 91 tests. Mono smoke tests cover asset indexing, locale file discovery, temporary restriction recovery, and preservation of newer changes.
- The user controls the game. The assistant prepares builds and fixtures, inspects Player.log, restores fixtures, and records results.
- Existing Beaver Currents edit appends `Hot reload works!` to the water readout. Preserve this edit during testing.

## Earlier evidence

| Test | Result | Evidence |
| --- | --- | --- |
| Hot Reload of a tooltip method | Passed in an earlier build | User confirmed it worked. Existing Player.log records two successful Beaver Currents reloads, each replacing one method. |
| Loose asset additions and removals | Passed Mono smoke test | Real game providers discovered additions and renames, removed deleted paths, restored a lower-priority override, and restored indexes after a failed scan. Full game test pending. |
| Locale CSV additions and removals | Passed Mono smoke test | Real TextAsset provider updated the file index. Visible translations in the game still need checking. |
| Managed AssetBundles | Passed in current game session | Added, replaced, and removed a bundle through successive Loads; details below. |

## Current game session

| Test | Status | Observations |
| --- | --- | --- |
| Start with the deployed build and load a test save | Passed | User loaded a save and confirmed the baseline readout displays `Hot reload works!`. Fresh Player.log confirms TimberReload and Beaver Currents loaded. |
| Rebuild without applying, then Hot Reload the readout | Passed for application | User confirmed `Hot reload test 1` appeared. Player.log confirms revision 61001 loaded and one method replaced. Post-build log inspection before the click showed no replacement assembly loaded. User did not separately confirm the pre-click readout text. |
| Repeat Hot Reload with a second readout edit | Passed | User confirmed `Hot reload test 2`. Player.log confirms revision 61002 loaded and one method replaced. |
| Rebuild identical method bodies | Passed | Rebuilt with temporary InformationalVersion `1.5.0-timberreload-noop`, changing DLL bytes while preserving source method bodies. User confirmed the result. Player.log records revision 61005 and `0 methods replaced`. |
| Edit an existing locale CSV, then Load | Passed | User confirmed `Depth locale test` appeared after Load. |
| Add a locale CSV, then Load | Passed | User screenshot confirms `Depth added CSV test: 1.71 m`. Player.log confirms the loose asset rescan and localization reload. |
| Remove a locale CSV, then Load | Passed | User confirmed `Depth locale test` returned. Player.log confirms another loose asset rescan and enUS localization reload. Temporary override CSV removed from source and deployed Localizations folder. |
| Add a loose image and update its blueprint reference | Passed | User screenshot confirms the Iron Teeth turbine icon changed to the Folktails image. Player.log confirms the loose asset rescan. |
| Rename the loose image fixture | Passed | User screenshot confirms the replacement icon remains visible after Load using the renamed PNG. Player.log records another loose asset rescan. |
| Remove the loose image fixture | Passed | User screenshot confirms the original round Iron Teeth turbine icon returned. Player.log confirms the rescan. Source blueprint restored and all test PNGs and sidecars removed from source and deployment. |
| Add, replace, and remove a managed AssetBundle, loading after each change | Passed for bundle loading | Unity Editor could not build the original visible fixture because it has no valid license. Added Beaver Breeze's valid Windows shader bundle under `BeaverCurrents/AssetBundles/timberreload_bundle_test_win`; user loaded, and Player.log shows revision 61006 committed and the save opened without a bundle error. Replaced that file with the different `customtools_win` Workshop bundle (SHA-256 `0E8E625E...3CF5D1`); user loaded again at 12:20 and Player.log shows the save opened without a bundle error. Removed the test bundle and its empty directory; user loaded a third time at 12:21 and Player.log records a completed save load without bundle errors. The fixtures had no visible game asset, so this verifies load/unload behavior, not visual asset replacement. |
| Replace a visible asset inside a managed AssetBundle | Passed for add, replace, and remove | Unity license is now active. Built two `timberreload_test_win` bundles with the same Sprite path but different icons using Unity 6000.5.11f1. Both the normal bundle (12:29) and a rebuild using `AssetBundleStripUnityVersion` (12:56) failed on Load; Player.log says the game finds them incompatible with its Unity runtime. After each failure, removed the installed bundle and restored the Iron Teeth blueprint exactly from source (hash matched). Inspected older installed Workshop bundles in Unity and verified `customtools_win` and `automation_win` each expose distinct tool-group icons as Sprites. User recovered the game. Installed `customtools_win` as `timberreload_bundle_test_win` and pointed the Iron Teeth blueprint icon at `sprites/bottombar/igorz.customtools/custom-tools-group`. User screenshot confirms the wrench and hammer icon after Load; Player.log shows the save completed. Replaced the same bundle file with `automation_win` and changed the icon reference to `sprites/igorz/automation-tool-group`; user screenshot confirms the gear and play icon after Load, and Player.log shows another completed save load. Removed the test bundle and restored the original installed blueprint exactly; user confirmed the default round turbine icon returned after the final Load. Player.log records the save loaded at 13:11 with no bundle errors. Installed blueprint hash matches source and the temporary bundle directory is absent. The visual replacement also changed the blueprint's icon path; the earlier bundle-only replacement test covered swapping a bundle at the same path without a visible asset. |
| Queue an older build in the menu, rebuild, then load | Passed | User queued A, B was deployed afterward, and user opened the save and confirmed build A. B remained offered and user confirmed it appeared after Hot Reload. Player.log confirms A committed with one live assembly and B hot reloaded with one method replaced. |
| Restore test fixtures | Completed on disk | Restored original `Depth: {0} m`, preserved the user's pre-existing `Hot reload works!` readout edit, removed all temporary PNG and CSV fixtures, and rebuilt/deployed Beaver Currents normally with zero warnings or errors. The running game may still show build B until a Load or restart. |

Record actual game observations and relevant log messages before marking any current-session case passed.
