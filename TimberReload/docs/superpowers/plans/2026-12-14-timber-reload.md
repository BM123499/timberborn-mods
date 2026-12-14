# Timber Reload Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Apply a rebuilt Timberborn mod by loading a save instead of restarting the game.

**Architecture:** Load the new DLL beside the old one, hide the old copy from the two game searches that scan all
assemblies, move Harmony patches from old to new, then load the save. `Core/` holds everything testable
outside the game.

**Tech Stack:** C#, netstandard2.1 mod, Harmony 2.4.1, xunit on net10.0 with NuGet `Lib.Harmony` 2.4.1 (net9.0 only if that Harmony fails on 10).

**Spec:** `docs/superpowers/specs/2026-12-14-timber-reload-design.md`

## Global Constraints
- Mod id and folder `TimberReload`; log prefix `[TimberReload]`; requires only `Harmony` 2.4.1.
- Copy `Directory.Build.props` and the csproj pattern from `..\Beaver_Breeze` (game DLLs `Private="false"`,
  deploy to `%USERPROFILE%\Documents\Timberborn\Mods\TimberReload\`, `-p:Deploy=false` to skip).
- `src/TimberReload/Core/**` has no Unity or Timberborn references.
- Never write a file inside any mod folder.
- Commit on `main`, once per task.

## Review Focus
1. A build caught half-written: nothing is applied until two polls agree.
2. A new DLL that cannot be loaded: nothing is retired or unpatched; the panel says restart.
3. A second reload in a row: every earlier copy stays hidden, not only the last one.
4. Several mods rebuilt together: all are applied before the one save load.
5. A new game never saved: Load is disabled and says why; Save + Load still works.

---

### Task 1: Reload primitives

**Files:**
- Create: `src/TimberReload/{TimberReload.csproj,Core/VersionStamp.cs,Core/Retired.cs,Core/PatchRemover.cs}`, `mod/manifest.json`, `Directory.Build.props`, `.gitignore`, `CLAUDE.md`
- Test: `tests/TimberReload.Tests/ReloadTests.cs`, `tests/Sample/Sample.csproj` (assembly `Sample`, one class with a Harmony patch on a test method)

**Interfaces (Produces):**
- `byte[] VersionStamp.Stamp(byte[] dll, ushort revision)`: throws `InvalidDataException` unless exactly one
  Assembly table row is found (hash algorithm `04 80 00 00`, 8 version bytes, 4 zero flag bytes). Needed because
  Mono can return the already loaded assembly for an identical name and version.
- `void Retired.Add(Assembly a)`, `bool Retired.Contains(Assembly a)`,
  `Assembly[] Retired.LiveAssemblies(AppDomain domain)`
- `void Retired.FilterScan(Harmony h, MethodBase scan)`: transpiler replacing the `callvirt AppDomain.GetAssemblies`
  in `scan` with `call LiveAssemblies`; throws if the method has no such call.
- `int PatchRemover.RemoveAll(Assembly owner)`: over `Harmony.GetAllPatchedMethods()`, unpatches every prefix,
  postfix, transpiler and finalizer whose `PatchMethod.DeclaringType.Assembly == owner`; returns the count.

These tests run on .NET, which always gives a distinct assembly for loaded bytes, so they check the stamping code
only. Whether the game's Mono accepts the second copy is answered by Task 2 alone.

- [ ] **Step 1: Write the failing tests**
  - `Stamp_GivesASecondDistinctAssembly`: load `Sample` bytes and `Stamp(bytes, 61001)`; `Assert.NotSame`;
    second one's `GetName().Version.Revision == 61001`.
  - `Stamp_RejectsNonAssembly`: `Assert.Throws<InvalidDataException>(() => VersionStamp.Stamp(new byte[100], 1))`.
  - `FilterScan_HidesRetiredCopies`: a test method returning `AppDomain.CurrentDomain.GetAssemblies()`, filtered;
    after retiring two loaded copies, neither is in the result and a third, newer copy is.
  - `RemoveAll_RemovesOnlyThatCopysPatches`: patch from two copies; after `RemoveAll(first) == 1`, the target
    runs the second's patch only.
- [ ] **Step 2:** `dotnet test tests/TimberReload.Tests`. Expected: FAIL, types not defined.
- [ ] **Step 3:** Implement the three classes.
- [ ] **Step 4:** Run the tests again. Expected: PASS.
- [ ] **Step 5:** Commit `Add reload primitives`.

### Task 2: In-game spike (gate)

**Files:** Create `src/TimberReload/{ModStarter.cs,Game/GameHandles.cs,Game/ModReloader.cs,Game/SpikeHotkey.cs}`

**Interfaces:**
- Consumes: Task 1.
- Produces:
  - `GameHandles` (static `Current`), bound in `[Context("MainMenu")]` with `ModRepository`, and in
    `[Context("Game")]` also with `GameLoader`, `GameSaver`, `GameSceneLoader`, `SettlementReferenceService`.
  - `PreparedReload ModReloader.Prepare(Mod mod)`: reads the mod's DLL bytes, stamps, `Assembly.Load`,
    `GetTypes()`. Changes nothing in the game.
  - `void ModReloader.Commit(PreparedReload r)`: retires every earlier copy, `PatchRemover.RemoveAll`, then runs
    each `IModStarter.StartMod` of the new copy with our own `IModEnvironment`
    (`ModPath = mod.ModDirectory.Directory.FullName`, `OriginPath = mod.ModDirectory.OriginPath`).

- [ ] **Step 1:** `StartMod` applies `FilterScan` to `Bindito.Core.Internal.ContainerDefinition.FindConfigurators`
  and `Timberborn.BlueprintSystem.SpecTypeCache.Create` (find them with `AccessTools.Method`).
- [ ] **Step 2:** A Harmony prefix on `ContainerDefinition.InstallAll(string)` runs `Commit` once for any pending
  reload: after the old scene stopped ticking, right before the scan. Ctrl+Shift+L in a game:
  `Prepare(BeaverCurrents)`, mark it pending, `GameSceneLoader.StartSaveGameInstantly(GameLoader.LoadedSave)`.
- [ ] **Step 3:** Log `ReferenceEquals(old, new)`, both assembly versions, patches removed, and (diagnostic only)
  whether `SceneManager.sceneUnloaded` fired before the commit.
- [ ] **Step 4:** `dotnet build src/TimberReload`. Expected: `Deployed TimberReload`.
- [ ] **Step 5: Manual check (user).** Add a marker log to `FrictionState.Load()` in Beaver Currents and build it
  before starting the game. Load a save; then, with the game open, change the marker, build, press Ctrl+Shift+L;
  twice. Expected after each reload: exactly one marker line, the newest, after the `committed` line, and
  `1 live copies`. Two marker lines mean the old copy was not hidden.
- [ ] **Step 6:** Commit `Add in-game reload spike`.

**Stop here.** Continue only after the user reports a clean reload, twice in a row.

If the log shows Mono returned the old assembly despite the stamp, rename the new copy's assembly with
`Mono.Cecil` (NuGet, shipped in TimberReload's own `Scripts/`) before loading it, and repeat the gate. For any
other failure, revise the design.

### Task 3: Deciding what a change needs

**Files:** Create `src/TimberReload/Core/{ModSnapshot.cs,ChangeClassifier.cs,SettleDetector.cs}`; test `tests/TimberReload.Tests/ClassifierTests.cs`

**Interfaces (Produces):**
- `IReadOnlyDictionary<string,string> ModSnapshot.Take(string modDir)`: relative path with `/` to SHA-256;
  `.pdb` left out; a file that cannot be opened makes the result `null`.
  Each poll compares size and modified time; only files where either differs are hashed again, so polling does
  not stall the game.
- `enum ReloadLevel { None, Load, Restart }`
- `Verdict ChangeClassifier.Classify(baseline, current)`: `Level`, `IReadOnlyList<string> Reasons`,
  `bool DllChanged`
- `bool SettleDetector.Observe(IReadOnlyDictionary<string,string> snapshot)`: true when equal to the previous,
  non-null observation.

- [ ] **Step 1: Write the failing tests**, one per row of the spec's "Which action" table, plus:
  - `HighestLevelWins`: a changed dll and an added file give `Restart` with both reasons.
  - `Settle_NeedsTwoEqualObservations`: A → false, B → false, B → true, null → false.
  - `Take_ReturnsNullWhileAFileIsLocked`.
- [ ] **Step 2:** Run tests. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run tests. Expected: PASS.
- [ ] **Step 5:** Commit `Classify mod folder changes`.

### Task 4: Watcher and panel

**Files:** Create `src/TimberReload/Game/{ModWatcher.cs,ReloadPanel.cs}`; delete `Game/SpikeHotkey.cs`

**Interfaces:**
- Consumes: `ModReloader`, `GameHandles`, `ModSnapshot`, `ChangeClassifier`, `SettleDetector`.
- Produces: `ModWatcher`, a `MonoBehaviour` kept with `DontDestroyOnLoad`, polling every second; `ReloadPanel`
  drawn with `OnGUI`.

- [ ] **Step 1:** Watch enabled mods under `UserDataFolder.Folder\Mods` except `TimberReload`. Take baselines in
  `StartMod`. A baseline moves forward only after its change is applied.
- [ ] **Step 2:** Panel text and buttons as in the spec's "What the player sees". `Load` prepares every mod with
  `DllChanged` first; if any `Prepare` throws, commit none and show the message with "restart the game".
- [ ] **Step 3:** `Save + Load`: `GameSaver.SaveInstantlySkippingNameValidation(new SaveReference("TimberReload",
  settlement), callback)`, loading from the callback. `LoadedSave == null` disables `Load` with the reason.
- [ ] **Step 4:** Before the load, `Unload(false)` every loaded `AssetBundle` whose `name` equals a file name of a
  mod being applied, outside its `AssetBundles/` folder (those belong to the game's loader).
- [ ] **Step 5:** Build. Expected: success.
- [ ] **Step 6: Manual check (user):** a rebuilt mod shows "load needed"; an added blueprint file shows
  "restart needed"; two mods rebuilt together apply with one load; in the main menu the button reads Apply.
- [ ] **Step 7:** Commit `Add watcher and panel`.

### Task 5: Beaver Breeze can be built and reloaded while running

**Files:** Modify `..\Beaver_Breeze\src\BeaverBreeze\Gpu\GpuShaders.cs` (around line 96), `..\Beaver_Breeze\src\BeaverBreeze\BeaverBreeze.csproj` (shader `Copy`)

- [ ] **Step 1:** Replace `AssetBundle.LoadFromFile(path)` with `AssetBundle.LoadFromMemory(File.ReadAllBytes(path))`,
  so the file is never locked.
- [ ] **Step 2:** Add `SkipUnchangedFiles="true"` to the shader bundle `Copy`.
- [ ] **Step 3:** `dotnet test tests/BeaverBreeze.Tests` and `dotnet build src/BeaverBreeze`. Expected: PASS.
- [ ] **Step 4: Manual check (user):** with the game running, build twice; reload; the air flow still reports
  that it runs on the graphics card.
- [ ] **Step 5:** Commit in the Beaver Breeze repo: `Load the shader bundle from memory`.

### Task 6: All four mods

- [ ] **Step 1: Manual check (user):** reload each mod twice in one session. Expected: no errors in
  `Player.log`, Mod Settings shows each setting once, patched behaviour follows the newest build.
- [ ] **Step 2:** Record what failed or needs a restart in `CLAUDE.md` of `TimberReload`, and commit.
