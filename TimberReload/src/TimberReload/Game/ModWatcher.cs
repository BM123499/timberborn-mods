using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Timberborn.GameSaveRepositorySystem;
using Timberborn.GameSaveRuntimeSystem;
using Timberborn.Modding;
using Timberborn.PlatformUtilities;
using TimberReload.Core;
using UnityEngine;

namespace TimberReload.Game
{
    /// <summary>What changed in a mod since the running game took it in.</summary>
    internal sealed class Change
    {
        public Watched Mod;
        public string Name;
        public Verdict Verdict;
        public IReadOnlyDictionary<string, string> Snapshot;
        public string Signature;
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
        private Action _action;
        private ReloadPanel _panel;
        // Mods whose reasons the player opened; they all start closed.
        private readonly HashSet<string> _open = new HashSet<string>();
        private float _nextShow;
        private bool _layoutLogged;

        // News about what was just done; it belongs to the scene it happened in.
        private string _notice;
        private GameHandles _noticeScene;

        // The scene whose risk message is up: the panel stays out of its way.
        private GameHandles _asking;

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

        private void Update()
        {
            // Saving and loading run here, not inside a UI callback: the load destroys the panel.
            if (_action != null)
            {
                var action = _action;
                _action = null;
                action();
                _nextShow = 0;
                return;
            }

            if (Time.unscaledTime >= _next)
            {
                _next = Time.unscaledTime + 1f;
                foreach (var watched in _watched)
                {
                    Poll(watched);
                }

                _nextShow = 0;
            }

            if (Time.unscaledTime >= _nextShow)
            {
                _nextShow = Time.unscaledTime + 0.25f;
                Show();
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
                : new Change
                    { Mod = watched, Verdict = verdict, Snapshot = snapshot, Signature = Signature(snapshot) };
        }

        private void Show()
        {
            var root = PanelHost.Root;
            var handles = GameHandles.Current;
            // A scene that was left keeps its root object, but no longer on a screen.
            if (root?.panel == null || handles == null)
            {
                return;
            }

            var changes = Changes(handles);
            var message = Message ?? (_noticeScene == handles ? _notice : null);
            var inGame = handles.Loader != null;
            var view = PanelView.Build(
                changes.Select(c => new ModChange(c.Name, c.Verdict.Level, c.Verdict.Reasons,
                    c.Mod.Dismissed == c.Signature, _open.Contains(c.Name), c.Verdict.CodeOnly)).ToList(),
                inGame, inGame && handles.Loader.LoadedSave == null, ModReloader.Ready, message);
            if (_panel?.Host != root)
            {
                if (!view.Visible)
                {
                    return;
                }

                _panel = new ReloadPanel(root)
                {
                    Load = () => Ask(Risk.Load, () => Apply(false)),
                    SaveAndLoad = () => Ask(Risk.SaveAndLoad, () => Apply(true)),
                    HotReload = () => Ask(Risk.HotReload, HotReload),
                    Later = PutOff,
                    Expand = BringBack,
                    Toggle = Toggle
                };
                _layoutLogged = false;
            }
            else if (!_layoutLogged)
            {
                _layoutLogged = true;
                Debug.Log($"{Log.Prefix} panel layout:\n{_panel.Layout()}");
            }

            _panel.Show(view);
            _panel.Hidden = _asking == handles;
        }

        // Each reload can leave the game in a bad state: say so first, unless the player has silenced that warning.
        private void Ask(Risk risk, Action action)
        {
            var handles = GameHandles.Current;
            if (handles == null || _asking == handles)
            {
                return;
            }

            if (RiskDialog.Silenced(risk, handles.Loader != null))
            {
                _action = action;
                return;
            }

            _asking = handles;
            _nextShow = 0;
            RiskDialog.Show(handles.Dialogs, risk, handles.Loader != null,
                () =>
                {
                    _asking = null;
                    _action = action;
                },
                () =>
                {
                    _asking = null;
                    _nextShow = 0;
                });
        }

        // Each mod by itself: one that can't be swapped doesn't hold the others back.
        private void HotReload()
        {
            var handles = GameHandles.Current;
            if (handles == null)
            {
                return;
            }

            Message = null;
            var news = new List<string>();
            foreach (var change in Changes(handles).Where(c => c.Verdict.Level == ReloadLevel.Load))
            {
                if (!change.Verdict.CodeOnly)
                {
                    news.Add($"{change.Name} needs a Load: more than code changed.");
                    continue;
                }

                try
                {
                    var prepared = ModReloader.Prepare(ModIn(handles, change.Mod.Folder), change.Mod.Folder,
                        change.Snapshot);
                    var methods = ModReloader.HotReload(prepared);
                    change.Mod.Baseline = change.Snapshot;
                    change.Mod.Change = null;
                    news.Add($"{change.Name}: {methods} {(methods == 1 ? "method" : "methods")} replaced.");
                    Debug.Log($"{Log.Prefix} {change.Name}: hot reloaded, {methods} methods replaced.");
                }
                catch (BuildInProgressException)
                {
                    news.Add($"{change.Name}: a build is still writing. Try again in a moment.");
                }
                catch (HotSwapRefusedException e)
                {
                    news.Add($"{change.Name} needs a Load: {e.Message}.");
                    Debug.Log($"{Log.Prefix} {change.Name} not hot reloaded: {e.Message}");
                }
                catch (Exception e)
                {
                    news.Add($"{change.Name}: not applied, details are in Player.log.");
                    Debug.LogWarning($"{Log.Prefix} {change.Name} not hot reloaded.\n{e}");
                }
            }

            _notice = news.Count > 0 ? string.Join("\n", news) : null;
            _noticeScene = handles;
        }

        private void PutOff()
        {
            Message = null;
            _notice = null;
            foreach (var watched in _watched.Where(watched => watched.Change != null))
            {
                watched.Dismissed = watched.Change.Signature;
            }

            _nextShow = 0;
        }

        private void BringBack()
        {
            foreach (var watched in _watched)
            {
                watched.Dismissed = null;
            }

            _nextShow = 0;
        }

        private void Toggle(string mod)
        {
            if (!_open.Remove(mod))
            {
                _open.Add(mod);
            }

            _nextShow = 0;
        }

        private List<Change> Changes(GameHandles handles)
        {
            var changes = new List<Change>();
            foreach (var watched in _watched)
            {
                var change = watched.Change;
                var mod = change == null ? null : ModIn(handles, watched.Folder);
                if (mod != null)
                {
                    change.Name = mod.Manifest.Name;
                    changes.Add(change);
                }
            }

            return changes;
        }

        private void Apply(bool save)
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
            var changes = Selection.ToApply(_watched.Select(watched => watched.Change)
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
