using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Timberborn.Localization;
using Timberborn.ModManagerScene;
using Timberborn.Modding;
using TimberReload.Core;
using UnityEngine;

namespace TimberReload.Game
{
    /// <summary>A mod's new DLLs, loaded but hidden from the game until committed.</summary>
    internal sealed class PreparedReload
    {
        public Mod Mod;
        public Change Change;
        public List<Assembly> Old = new List<Assembly>();
        public List<Assembly> New = new List<Assembly>();
        public List<string> DllPaths = new List<string>();
        public LooseAssetIndex AssetIndex;
        public ILocalizationService Localization;
    }

    internal static class ModReloader
    {
        private static ushort _revision = 61000;
        private static List<PreparedReload> _pending;

        /// <summary>False when the game's scans couldn't be filtered: a reload would then load everything twice.</summary>
        public static bool Ready { get; set; }

        /// <summary>Prepares a settled change and, if needed, loads its DLLs.</summary>
        public static PreparedReload Prepare(Mod mod, Change change, bool reloadAssemblies)
        {
            var reload = new PreparedReload { Mod = mod, Change = change };
            if (!reloadAssemblies)
            {
                return reload;
            }

            var folder = change.Mod.Folder;
            var snapshot = change.Snapshot;
            var active = mod.ModDirectory.Directory.FullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            reload.DllPaths.AddRange(snapshot.Keys.Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                && Path.GetFullPath(Path.Combine(folder, p)).StartsWith(active, StringComparison.OrdinalIgnoreCase)));
            var builds = reload.DllPaths.Select(path => (path, bytes: ModSnapshot.ReadChecked(folder, path, snapshot))).ToList();
            foreach (var (path, bytes) in builds)
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var old = Retired.LiveAssemblies(AppDomain.CurrentDomain).Where(a => a.GetName().Name == name).ToList();
                var copy = Assembly.Load(VersionStamp.Stamp(bytes, ++_revision));
                Debug.Log($"{Log.Prefix} {name}: loaded {copy.GetName().Version}, replacing "
                    + string.Join(", ", old.Select(a => a.GetName().Version)));
                if (old.Contains(copy))
                {
                    throw new InvalidOperationException($"The runtime gave back the loaded {name} instead of the new one.");
                }

                // Hidden until committed, so a scene built in the meantime doesn't run it beside the old code.
                Retired.Add(copy);
                // Fails here, before anything is replaced, if a type can't load against this game.
                copy.GetTypes();
                reload.Old.AddRange(old);
                reload.New.Add(copy);
            }

            return reload;
        }

        /// <summary>Puts the new code into the running assemblies, now; returns how many methods changed.</summary>
        public static int HotReload(PreparedReload reload) => HotSwap.Apply(HotSwapPairs(reload));

        private static List<(Assembly running, Assembly next)> HotSwapPairs(PreparedReload reload)
        {
            if (reload.New.Count == 0)
            {
                throw new HotSwapRefusedException("there are no DLLs in the enabled version of this mod");
            }

            var live = Retired.LiveAssemblies(AppDomain.CurrentDomain);
            var pairs = new List<(Assembly running, Assembly next)>();
            foreach (var copy in reload.New)
            {
                var name = copy.GetName().Name;
                var matches = live.Where(old => old.GetName().Name == name).ToList();
                if (matches.Count != 1)
                {
                    throw new HotSwapRefusedException($"expected one running copy of {name}, found {matches.Count}");
                }

                pairs.Add((matches[0], copy));
            }

            return pairs;
        }

        /// <summary>Queues reloads for the next scene, keeping earlier ones of other mods.</summary>
        public static List<PreparedReload> SetPending(List<PreparedReload> reloads)
        {
            var previous = _pending;
            var others = previous?.Where(p => reloads.All(r => r.Mod.Manifest.Id != p.Mod.Manifest.Id));
            _pending = (others ?? Enumerable.Empty<PreparedReload>()).Concat(reloads).ToList();
            return previous;
        }

        public static void RestorePending(List<PreparedReload> staged, List<PreparedReload> previous)
        {
            if (_pending != null && staged.All(_pending.Contains))
            {
                _pending = previous;
            }
        }

        public static bool IsPending(Change change) => _pending?.Any(r =>
            r.Change.Mod == change.Mod && r.Change.Signature == change.Signature) == true;

        /// <summary>Prefix of the game's configurator install: the old scene has stopped, the scan is next.</summary>
        public static void CommitPending()
        {
            var reloads = _pending;
            if (reloads == null)
            {
                return;
            }

            _pending = null;
            var assetIndex = reloads.FirstOrDefault(reload => reload.AssetIndex != null)?.AssetIndex;
            if (assetIndex != null)
            {
                try
                {
                    assetIndex.Refresh();
                    Debug.Log($"{Log.Prefix} rescanned loose assets for enabled mods.");
                }
                catch (Exception e)
                {
                    ModWatcher.Message = "Loose asset rescan failed. The changes weren't applied. Try Load again. Details are in Player.log.";
                    Debug.LogWarning($"{Log.Prefix} loose asset rescan failed.\n{e}");
                    reloads = reloads.Where(reload => reload.AssetIndex == null).ToList();
                }
            }

            var localization = reloads.FirstOrDefault(reload => reload.Localization != null)?.Localization;
            if (localization != null)
            {
                try
                {
                    var language = localization.CurrentLanguage;
                    // Reload the dictionary before the next scene builds UI and runs mod starters.
                    localization.Load(language);
                    Debug.Log($"{Log.Prefix} reloaded localization for {language}.");
                }
                catch (Exception e)
                {
                    ModWatcher.Message = "Localization reload failed. The changes weren't applied. Try Load again. Details are in Player.log.";
                    Debug.LogWarning($"{Log.Prefix} localization reload failed.\n{e}");
                    reloads = reloads.Where(reload => reload.Localization == null).ToList();
                }
            }

            foreach (var reload in reloads)
            {
                try
                {
                    Commit(reload);
                    ModWatcher.MarkApplied(reload.Change);
                }
                catch (Exception e)
                {
                    reload.Change.Mod.NeedsRestart = true;
                    ModWatcher.Message = $"{reload.Mod.Manifest.Name} failed to reload partway, restart the game.";
                    Debug.LogWarning($"{Log.Prefix} {reload.Mod.Manifest.Id}: the reload failed partway, restart the game.\n{e}");
                }
            }
        }

        private static void Commit(PreparedReload reload)
        {
            if (reload.New.Count == 0)
            {
                return;
            }

            ModWatcher.UnloadBundles(reload.Change);
            var removed = 0;
            foreach (var old in reload.Old)
            {
                Retired.Add(old);
                removed += PatchRemover.RemoveAll(old);
            }

            var environment = new Environment(reload.Mod);
            var started = 0;
            foreach (var copy in reload.New)
            {
                Retired.Restore(copy);
                foreach (var type in copy.GetTypes().Where(IsModStarter))
                {
                    ((IModStarter)Activator.CreateInstance(type)).StartMod(environment);
                    started++;
                }
            }

            Debug.Log($"{Log.Prefix} {reload.Mod.Manifest.Id}: committed, {removed} old patches removed, "
                + $"{started} starters run.");
            foreach (var name in reload.New.Select(a => a.GetName().Name))
            {
                // What the game's scans will see: more than one means the old copy still runs beside the new one.
                var live = Retired.LiveAssemblies(AppDomain.CurrentDomain).Count(a => a.GetName().Name == name);
                Debug.Log($"{Log.Prefix} {name}: {live} live copies (expected 1).");
            }
        }

        private static bool IsModStarter(Type type) =>
            typeof(IModStarter).IsAssignableFrom(type) && !type.IsAbstract
            && type.GetConstructor(Type.EmptyTypes) != null;

        // The game's own ModEnvironment is internal.
        private sealed class Environment : IModEnvironment
        {
            public Environment(Mod mod)
            {
                ModPath = mod.ModDirectory.Directory.FullName;
                OriginPath = mod.ModDirectory.OriginPath;
            }

            public string ModPath { get; }
            public string OriginPath { get; }
        }
    }
}
