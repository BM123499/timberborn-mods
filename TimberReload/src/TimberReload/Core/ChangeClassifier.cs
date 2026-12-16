using System;
using System.Collections.Generic;
using System.Linq;

namespace TimberReload.Core
{
    public enum ReloadLevel
    {
        None,
        Load,
        Restart
    }

    public sealed class Verdict
    {
        public Verdict(ReloadLevel level, IReadOnlyList<string> reasons, bool dllChanged, bool codeOnly,
            bool rescanAssets = false, bool reloadLocales = false)
        {
            CodeOnly = codeOnly;
            Level = level;
            Reasons = reasons;
            DllChanged = dllChanged;
            RescanAssets = rescanAssets;
            ReloadLocales = reloadLocales;
        }

        public ReloadLevel Level { get; }
        public IReadOnlyList<string> Reasons { get; }
        public bool DllChanged { get; }
        public bool RescanAssets { get; }
        public bool ReloadLocales { get; }

        /// <summary>Nothing but DLLs differ: a hot reload can carry all of it.</summary>
        public bool CodeOnly { get; }
    }

    /// <summary>The smallest action that applies the differences between two snapshots of a mod.</summary>
    public static class ChangeClassifier
    {
        public static Verdict Classify(IReadOnlyDictionary<string, string> baseline,
            IReadOnlyDictionary<string, string> current)
        {
            var level = ReloadLevel.None;
            var dllChanged = false;
            var otherChanged = false;
            var rescanAssets = false;
            var reloadLocales = false;
            var reasons = new List<string>();
            // Restart: what the game reads only at startup, and any file added or removed that it can't pick up later.
            // Load: everything else that differs. The strongest need of any file wins.
            foreach (var path in baseline.Keys.Union(current.Keys).OrderBy(p => p, StringComparer.Ordinal))
            {
                var was = baseline.TryGetValue(path, out var before);
                var there = current.TryGetValue(path, out var after);
                if (was && there && before == after)
                {
                    continue;
                }

                var parts = path.Split('/');
                var name = parts[parts.Length - 1];
                var managedBundlePath = IsManagedBundlePath(parts);
                if (managedBundlePath && name.EndsWith(".manifest", StringComparison.Ordinal))
                {
                    // Timberborn's bundle loader skips the Unity build's manifest sidecars.
                    continue;
                }

                var dll = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                var manifest = name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase);
                var bundle = managedBundlePath && !dll && !manifest;
                var folders = parts.Take(parts.Length - 1);
                var localization = folders.Any(folder => folder.Equals("Localizations", StringComparison.OrdinalIgnoreCase));
                var localeCsv = localization && name.EndsWith(".csv", StringComparison.Ordinal);
                var startup = manifest || (!bundle && folders.Any(IsAssetBundleDirectory))
                    || (localization && !localeCsv);
                otherChanged |= !dll;
                reloadLocales |= localeCsv && !startup;
                ReloadLevel needed;
                if (!was || !there)
                {
                    var looseAsset = !startup && !bundle && (localeCsv || IsLooseAsset(name));
                    needed = bundle || looseAsset ? ReloadLevel.Load : ReloadLevel.Restart;
                    rescanAssets |= looseAsset;
                    reasons.Add($"{name} {(there ? "added" : "removed")}");
                }
                else if (startup)
                {
                    needed = ReloadLevel.Restart;
                    reasons.Add($"{name} changed, and the game reads it only at startup");
                }
                else
                {
                    needed = ReloadLevel.Load;
                    dllChanged |= dll;
                    reasons.Add($"{name} {(dll ? "rebuilt" : "changed")}");
                }

                if (needed > level)
                {
                    level = needed;
                }
            }

            return new Verdict(level, reasons, dllChanged, level == ReloadLevel.Load && !otherChanged,
                level == ReloadLevel.Load && rescanAssets, level == ReloadLevel.Load && reloadLocales);
        }

        // The game scans AssetBundles directly under the active mod directory, without recursing.
        private static bool IsManagedBundlePath(string[] parts) =>
            (parts.Length == 2 && IsAssetBundleDirectory(parts[0]))
            || (parts.Length == 3 && parts[0].StartsWith("version-", StringComparison.OrdinalIgnoreCase)
                && IsAssetBundleDirectory(parts[1]));

        private static bool IsAssetBundleDirectory(string name) =>
            name.Equals("AssetBundles", StringComparison.OrdinalIgnoreCase);

        private static bool IsLooseAsset(string name)
        {
            const string metadata = ".meta.json";
            if (name.EndsWith(metadata, StringComparison.Ordinal))
            {
                name = name.Substring(0, name.Length - metadata.Length);
            }

            return name.EndsWith(".blueprint.json", StringComparison.Ordinal)
                || name.EndsWith(".png", StringComparison.Ordinal)
                || name.EndsWith(".jpg", StringComparison.Ordinal)
                || name.EndsWith(".timbermesh", StringComparison.Ordinal);
        }
    }
}
