using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        public PreparedReload HotCandidate;
        public string HotBlocker;
        public GameHandles HotCheckedScene;
        public bool CanHotReload => Verdict.Level == ReloadLevel.Load && Verdict.CodeOnly && HotBlocker == null;
    }

    internal sealed class Watched
    {
        public string Folder;
        public IReadOnlyDictionary<string, string> Baseline;
        public readonly SettleDetector Detector = new SettleDetector();
        public Change Change;
        public string Dismissed;
        public bool NeedsRestart;
        public bool Settled;
    }

    /// <summary>Watches the local mod folders (a thread reads them every second) and applies what the panel asks for.</summary>
    internal sealed class ModWatcher : MonoBehaviour
    {
        private readonly List<Watched> _watched = new List<Watched>();
        private SnapshotPoller _poller;
        private Action _action;
        private ReloadPanel _panel;
        // Mods whose reasons the player opened; they all start closed.
        private readonly HashSet<string> _open = new HashSet<string>();
        private float _nextShow;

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

            _poller = new SnapshotPoller(_watched.Select(w => w.Folder), TimeSpan.FromSeconds(1),
                onError: e => Debug.LogWarning($"{Log.Prefix} watching a mod folder failed.\n{e}"));
        }

        private void OnDestroy() => _poller?.Dispose();

        private void Update()
        {
            // Loading runs here, not inside a UI callback: the load destroys the panel.
            if (_action != null)
            {
                var action = _action;
                _action = null;
                action();
                _nextShow = 0;
                return;
            }

            // The thread reads the folders; what a snapshot means is worked out here, on the main thread.
            var polled = false;
            foreach (var watched in _watched)
            {
                if (_poller.TryTake(watched.Folder, out var snapshot))
                {
                    Poll(watched, snapshot);
                    polled = true;
                }
            }

            if (polled)
            {
                _nextShow = 0;
            }

            if (Time.unscaledTime >= _nextShow)
            {
                _nextShow = Time.unscaledTime + 0.25f;
                Show();
            }
        }

        // A mod has a Change once its files have been still for two polls and differ from what the game took in.
        private static void Poll(Watched watched, IReadOnlyDictionary<string, string> snapshot)
        {
            watched.Settled = watched.Detector.Observe(snapshot);
            if (!watched.Settled)
            {
                return;
            }

            if (watched.Baseline == null)
            {
                watched.Baseline = snapshot;
                return;
            }

            var verdict = ChangeClassifier.Classify(watched.Baseline, snapshot);
            if (verdict.Level == ReloadLevel.None)
            {
                watched.Change = null;
                return;
            }

            var signature = Signature(snapshot);
            if (watched.Change?.Signature != signature)
            {
                watched.Change = new Change { Mod = watched, Verdict = verdict, Snapshot = snapshot, Signature = signature };
            }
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
                changes.Select(c => new ModChange(c.Name, c.Verdict.Level,
                    c.Verdict.Level == ReloadLevel.Load && inGame && c.HotBlocker != null
                        ? c.Verdict.Reasons.Prepend($"Hot reload unavailable: {c.HotBlocker}.").ToList()
                        : c.Verdict.Reasons,
                    c.Mod.Dismissed == c.Signature, _open.Contains(c.Name), inGame && c.CanHotReload)).ToList(),
                inGame, inGame && handles.Loader.LoadedSave == null, ModReloader.Ready, message, GameRestarter.Available);
            if (_panel?.Host != root)
            {
                if (!view.Visible)
                {
                    return;
                }

                _panel = new ReloadPanel(root)
                {
                    Load = () => Ask(Risk.Load, Apply),
                    HotReload = () => Ask(Risk.HotReload, HotReload),
                    Restart = () => Ask(Risk.Restart, Restart),
                    Later = PutOff,
                    Expand = BringBack,
                    Toggle = Toggle
                };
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
                },
                risk == Risk.Restart ? GameRestarter.Target(handles) : null);
        }

        private void Restart()
        {
            var handles = GameHandles.Current;
            if (handles == null)
            {
                return;
            }

            try
            {
                GameRestarter.Restart(handles);
            }
            catch (Exception e)
            {
                Message = "Couldn't restart the game, close it yourself. Details are in Player.log.";
                Debug.LogWarning($"{Log.Prefix} restart failed.\n{e}");
            }
        }

        private static void VerifyPrepared(Change change)
        {
            var latest = ModSnapshot.Take(change.Mod.Folder);
            if (latest == null || Signature(latest) != change.Signature)
            {
                throw new BuildInProgressException(change.Name);
            }

            foreach (var path in change.HotCandidate.DllPaths)
            {
                ModSnapshot.ReadChecked(change.Mod.Folder, path, change.Snapshot);
            }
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
            foreach (var change in Changes(handles).Where(c => c.CanHotReload))
            {
                try
                {
                    change.HotCandidate ??= ModReloader.Prepare(ModIn(handles, change.Mod.Folder), change,
                        reloadAssemblies: true);
                    VerifyPrepared(change);
                    var methods = ModReloader.HotReload(change.HotCandidate);
                    MarkApplied(change);
                    news.Add($"{change.Name}: {methods} {(methods == 1 ? "method" : "methods")} replaced.");
                    Debug.Log($"{Log.Prefix} {change.Name}: hot reloaded, {methods} methods replaced.");
                }
                catch (BuildInProgressException)
                {
                    news.Add($"{change.Name}: a build is still writing. Try again in a moment.");
                }
                catch (HotSwapRefusedException e)
                {
                    change.HotBlocker = e.Message;
                    change.HotCheckedScene = handles;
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

        // The changes to offer in this scene, for enabled mods only. The verdict is worked out again each time because
        // what can be done with a build depends on the scene, not only on its files.
        private List<Change> Changes(GameHandles handles)
        {
            var changes = new List<Change>();
            foreach (var watched in _watched)
            {
                var change = watched.Settled ? watched.Change : null;
                var mod = change == null ? null : ModIn(handles, watched.Folder);
                if (mod != null && !ModReloader.IsPending(change))
                {
                    change.Name = mod.Manifest.Name;
                    // Availability can recover between scene changes without a new build.
                    change.Verdict = ChangeClassifier.Classify(watched.Baseline, change.Snapshot);
                    if (change.HotCheckedScene != handles)
                    {
                        change.HotBlocker = null;
                    }

                    if (watched.NeedsRestart && change.Verdict.Level != ReloadLevel.Restart)
                    {
                        change.Verdict = new Verdict(ReloadLevel.Restart, change.Verdict.Reasons
                            .Prepend("A previous reload failed partway.").ToList(), change.Verdict.DllChanged, false);
                    }
                    else if (change.Verdict.RescanAssets && (PanelHost.LooseAssets == null
                             || (change.Verdict.ReloadLocales && !PanelHost.LooseAssets.IndexesLocales)))
                    {
                        change.Verdict = new Verdict(ReloadLevel.Restart, change.Verdict.Reasons
                            .Prepend("The game's loose asset index is unavailable.").ToList(), change.Verdict.DllChanged, false);
                    }

                    changes.Add(change);
                }
            }

            return changes;
        }

        private void Apply()
        {
            var handles = GameHandles.Current;
            if (handles == null)
            {
                return;
            }

            Message = null;
            _notice = null;
            // Also what was put off with "Later": it is rebuilt code like the rest.
            var changes = Selection.ToApply(Changes(handles), c => c.Verdict.Level);
            if (changes.Count == 0)
            {
                return;
            }

            var prepared = new List<PreparedReload>();
            try
            {
                // A new copy also for a changed bundle: the running one keeps the bundle it opened.
                foreach (var change in changes)
                {
                    if (change.HotCandidate != null)
                    {
                        VerifyPrepared(change);
                        prepared.Add(change.HotCandidate);
                    }
                    else
                    {
                        var reload = ModReloader.Prepare(ModIn(handles, change.Mod.Folder), change,
                            change.Verdict.DllChanged || ChangedBundles(change).Any());
                        if (change.Verdict.RescanAssets)
                        {
                            reload.AssetIndex = PanelHost.LooseAssets;
                        }

                        if (change.Verdict.ReloadLocales)
                        {
                            reload.Localization = handles.Localization;
                        }

                        prepared.Add(reload);
                    }
                }

                var previous = ModReloader.SetPending(prepared);
                try
                {
                    if (handles.Loader == null)
                    {
                        _notice = "Queued for the next save you open.";
                        _noticeScene = handles;
                    }
                    else
                    {
                        handles.SceneLoader.StartSaveGameInstantly(handles.Loader.LoadedSave);
                    }
                }
                catch
                {
                    ModReloader.RestorePending(prepared, previous);
                    throw;
                }
            }
            catch (BuildInProgressException e)
            {
                Message = "A build is still writing. Try again in a moment.";
                Debug.Log($"{Log.Prefix} not applied yet: {e.Message}");
            }
            catch (Exception e)
            {
                Message = "Not applied, restart the game. Details are in Player.log.";
                Debug.LogWarning($"{Log.Prefix} not applied.\n{e}");
            }
        }

        // The applied build is what the game has now. A newer one, built meanwhile, stays on offer against it.
        internal static void MarkApplied(Change change)
        {
            change.Mod.Baseline = change.Snapshot;
            var latest = change.Mod.Change;
            if (latest?.Signature == change.Signature)
            {
                change.Mod.Change = null;
            }
            else if (latest != null)
            {
                latest.Verdict = ChangeClassifier.Classify(change.Mod.Baseline, latest.Snapshot);
                latest.HotBlocker = null;
                latest.HotCheckedScene = null;
            }
        }

        internal static void UnloadBundles(Change change)
        {
            foreach (var bundle in OwnBundles(change))
            {
                Debug.Log($"{Log.Prefix} unloading bundle {bundle.name}.");
                bundle.Unload(false);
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
