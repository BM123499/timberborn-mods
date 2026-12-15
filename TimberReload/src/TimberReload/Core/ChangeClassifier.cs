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
            bool rescanAssets = false)
        {
            CodeOnly = codeOnly;
            Level = level;
            Reasons = reasons;
            DllChanged = dllChanged;
            RescanAssets = rescanAssets;
        }

        public ReloadLevel Level { get; }
        public IReadOnlyList<string> Reasons { get; }
        public bool DllChanged { get; }
        public bool RescanAssets { get; }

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
            var reasons = new List<string>();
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
                var dll = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                var startup = name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)
                    || parts.Take(parts.Length - 1).Any(IsReadAtStartup);
                otherChanged |= !dll;
                ReloadLevel needed;
                if (!was || !there)
                {
                    var looseAsset = !startup && IsLooseAsset(name);
                    needed = looseAsset ? ReloadLevel.Load : ReloadLevel.Restart;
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
                level == ReloadLevel.Load && rescanAssets);
        }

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

        private static bool IsReadAtStartup(string folder) =>
            folder.Equals("Localizations", StringComparison.OrdinalIgnoreCase)
            || folder.Equals("AssetBundles", StringComparison.OrdinalIgnoreCase);
    }
}
