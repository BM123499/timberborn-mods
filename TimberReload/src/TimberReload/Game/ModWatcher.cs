using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Timberborn.GameSaveRepositorySystem;
using Timberborn.GameSaveRuntimeSystem;
using Timberborn.InputSystem;
using Timberborn.Modding;
using Timberborn.PlatformUtilities;
using TimberReload.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TimberReload.Game
{
    /// <summary>What changed in a mod since the running game took it in.</summary>
    internal sealed class Change
    {
        public Watched Mod;
        public string Name;
        public Verdict Verdict;
        public IReadOnlyDictionary<string, string> Snapshot;
    }

    internal sealed class Watched
    {
        public string Folder;
        public IReadOnlyDictionary<string, string> Baseline;
        public readonly SettleDetector Detector = new SettleDetector();
        public Change Change;
        public string Dismissed;
    }

    /// <summary>Polls the local mod folders every second and applies what the panel asks for.</summary>
    internal sealed class ModWatcher : MonoBehaviour
    {
        private const string SaveName = "TimberReload";

        private readonly List<Watched> _watched = new List<Watched>();
        private float _next;
        private readonly Hold<InputBlocker> _block = new Hold<InputBlocker>(b => b.Block(), b => b.Unblock());
        private Action _action;

        // News about what was just done; it belongs to the scene it happened in.
        private string _notice;
        private GameHandles _noticeScene;

        /// <summary>What went wrong last; shown until dismissed.</summary>
        public static string Message;

        public static void Create(string ownPath)
        {
            var host = new GameObject("TimberReload");
            DontDestroyOnLoad(host);
            host.AddComponent<ModWatcher>().Watch(ownPath);
        }

        // Every local mod, enabled or not: the list of enabled ones is only known inside a scene.
        private void Watch(string ownPath)
        {
            var mods = Path.Combine(UserDataFolder.Folder, "Mods");
            if (!Directory.Exists(mods))
            {
                return;
            }

            foreach (var folder in Directory.GetDirectories(mods))
            {
                if (!IsIn(ownPath, folder))
                {
                    _watched.Add(new Watched { Folder = folder, Baseline = ModSnapshot.Take(folder) });
                }
            }
        }

        // The panel is drawn outside the game's UI, so the game doesn't know a click on it isn't a click on the map.
        private void BlockGameInput()
        {
            var mouse = Mouse.current;
            var held = mouse != null && (mouse.leftButton.isPressed || mouse.rightButton.isPressed);
            var blocks = _action == null && PanelRules.Blocks(ReloadPanel.PointerOver, held, _block.Held != null);
            _block.Set(blocks ? GameHandles.Current?.Blocker : null);
        }

        private void Update()
        {
            BlockGameInput();

            // Saving and loading run here, not inside OnGUI.
            if (_action != null)
            {
                var action = _action;
                _action = null;
                action();
                return;
            }

            if (Time.unscaledTime < _next)
            {
                return;
            }

            _next = Time.unscaledTime + 1f;
            foreach (var watched in _watched)
            {
                Poll(watched);
            }
        }

        private static void Poll(Watched watched)
        {
            var snapshot = ModSnapshot.Take(watched.Folder);
            if (!watched.Detector.Observe(snapshot))
            {
                watched.Change = null;
                return;
            }

            if (watched.Baseline == null)
            {
                watched.Baseline = snapshot;
                return;
            }

            var verdict = ChangeClassifier.Classify(watched.Baseline, snapshot);
            watched.Change = verdict.Level == ReloadLevel.None
                ? null
                : new Change { Mod = watched, Verdict = verdict, Snapshot = snapshot };
        }

        private void OnGUI()
        {
            var handles = GameHandles.Current;
            if (handles == null || _action != null)
            {
                ReloadPanel.PointerOver = false;
                return;
            }

            var changes = Changes(handles);
            var message = Message ?? (_noticeScene == handles ? _notice : null);
            if (changes.Count == 0 && message == null)
            {
                ReloadPanel.PointerOver = false;
                return;
            }

            ReloadPanel.Draw(changes, message, handles,
                load: () => _action = () => Apply(changes, false),
                saveAndLoad: () => _action = () => Apply(changes, true),
                later: () => Dismiss(changes));
        }

        private List<Change> Changes(GameHandles handles)
        {
            var changes = new List<Change>();
            foreach (var watched in _watched)
            {
                var change = watched.Change;
                var mod = change == null ? null : ModIn(handles, watched.Folder);
                if (mod != null && watched.Dismissed != Signature(change.Snapshot))
                {
                    change.Name = mod.Manifest.Name;
                    changes.Add(change);
                }
            }

            return changes;
        }

        private void Dismiss(List<Change> changes)
        {
            Message = null;
            _notice = null;
            foreach (var change in changes)
            {
                change.Mod.Dismissed = Signature(change.Snapshot);
            }
        }

        private void Apply(List<Change> changes, bool save)
        {
            var handles = GameHandles.Current;
            if (handles == null)
            {
                return;
            }

            Message = null;
            _notice = null;
            var saved = false;
            // Also what was put off with "Later": it is rebuilt code like the rest.
            changes = Selection.ToApply(_watched.Select(watched => watched.Change)
                .Where(c => c != null && ModIn(handles, c.Mod.Folder) != null), c => c.Verdict.Level);
            var prepared = new List<PreparedReload>();
            try
            {
                // A new copy also for a changed bundle: the running one keeps the bundle it opened.
                var reloaded = changes.Where(c => c.Verdict.DllChanged || ChangedBundles(c).Any()).ToList();
                foreach (var change in reloaded)
                {
                    prepared.Add(ModReloader.Prepare(ModIn(handles, change.Mod.Folder), change.Mod.Folder,
                        change.Snapshot));
                }

                ModReloader.SetPending(prepared);
                if (handles.Loader == null)
                {
                    // Main menu: the next save opened uses the new code.
                    Take(changes);
                    _notice = "Applied: the next save you open uses it.";
                    _noticeScene = handles;
                }
                else if (save)
                {
                    var reference = new SaveReference(SaveName, handles.Settlement.SettlementReference);
                    handles.Saver.SaveInstantlySkippingNameValidation(reference, () =>
                    {
                        saved = true;
                        Take(changes);
                        handles.SceneLoader.StartSaveGameInstantly(reference);
                    });
                }
                else
                {
                    Take(changes);
                    handles.SceneLoader.StartSaveGameInstantly(handles.Loader.LoadedSave);
                }
            }
            catch (BuildInProgressException e)
            {
                ModReloader.Drop(prepared);
                Message = "A build is still writing. Try again in a moment.";
                Debug.Log($"{Log.Prefix} not applied yet: {e.Message}");
            }
            catch (GameSaverException e) when (!saved)
            {
                ModReloader.Drop(prepared);
                Message = "Couldn't save, so nothing was applied. You can try again.";
                Debug.LogWarning($"{Log.Prefix} not applied, the save failed.\n{e}");
            }
            catch (Exception e)
            {
                ModReloader.Drop(prepared);
                Message = "Not applied, restart the game. Details are in Player.log.";
                Debug.LogWarning($"{Log.Prefix} not applied.\n{e}");
            }
        }

        // The running game is about to have these changes: they become what later builds are compared with.
        private static void Take(List<Change> changes)
        {
            foreach (var change in changes)
            {
                // Only bundles of a mod that gets a new copy: the running one would be left with a dead bundle.
                foreach (var bundle in ChangedBundles(change).Count > 0 || change.Verdict.DllChanged
                             ? OwnBundles(change) : new List<AssetBundle>())
                {
                    Debug.Log($"{Log.Prefix} unloading bundle {bundle.name}.");
                    bundle.Unload(false);
                }

                change.Mod.Baseline = change.Snapshot;
                change.Mod.Change = null;
            }
        }

        // Loaded bundles named like a file of the mod. Those under AssetBundles belong to the game's loader.
        private static List<AssetBundle> OwnBundles(Change change)
        {
            var names = new HashSet<string>(change.Snapshot.Keys
                .Where(p => !p.Split('/').Contains("AssetBundles", StringComparer.OrdinalIgnoreCase))
                .Select(Path.GetFileName));
            return AssetBundle.GetAllLoadedAssetBundles().Where(b => names.Contains(b.name)).ToList();
        }

        private static List<AssetBundle> ChangedBundles(Change change) =>
            OwnBundles(change).Where(bundle => change.Snapshot.Any(f => Path.GetFileName(f.Key) == bundle.name
                && (!change.Mod.Baseline.TryGetValue(f.Key, out var before) || before != f.Value))).ToList();

        private static Mod ModIn(GameHandles handles, string folder) =>
            handles.Mods.EnabledMods.FirstOrDefault(m => IsIn(m.ModDirectory.Directory.FullName, folder));

        // The folder itself or one of its version folders.
        private static bool IsIn(string path, string folder) =>
            (Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).StartsWith(
                Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);

        private static string Signature(IReadOnlyDictionary<string, string> snapshot) =>
            string.Join("|", snapshot.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + "=" + f.Value));
    }
}
