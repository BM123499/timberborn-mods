using System.Collections.Generic;
using System.Linq;

namespace TimberReload.Core
{
    public sealed class ModChange
    {
        public ModChange(string name, ReloadLevel level, IReadOnlyList<string> reasons, bool putOff,
            bool open = false, bool canHotReload = false)
        {
            CanHotReload = canHotReload;
            Name = name;
            Level = level;
            Reasons = reasons;
            PutOff = putOff;
            Open = open;
        }

        public string Name { get; }
        public ReloadLevel Level { get; }
        public IReadOnlyList<string> Reasons { get; }

        /// <summary>The player chose "Later" for exactly this build.</summary>
        public bool PutOff { get; }

        /// <summary>Its reasons are shown: the player opened it.</summary>
        public bool Open { get; }

        /// <summary>A DLL-only rebuild can be attempted. Compatibility is checked when clicked.</summary>
        public bool CanHotReload { get; }
    }

    /// <summary>What the panel shows.</summary>
    public sealed class PanelView
    {
        private const int ReasonLimit = 10;

        public bool Visible { get; private set; }

        /// <summary>Only the tab: everything on offer was put off.</summary>
        public bool Collapsed { get; private set; }

        public string TabText { get; private set; }
        public IReadOnlyList<ModChange> Mods { get; private set; }
        public string Message { get; private set; }
        public string Note { get; private set; }

        /// <summary>Null when there is nothing a load can apply.</summary>
        public string LoadText { get; private set; }

        public bool LoadEnabled { get; private set; }
        /// <summary>Code can be swapped into the running game, without loading a save.</summary>
        public bool HotReload { get; private set; }

        /// <summary>Null unless a rebuilt mod can only be applied by starting the game again.</summary>
        public string RestartText { get; private set; }

        public string LaterText { get; private set; }

        public static PanelView Build(IReadOnlyList<ModChange> mods, bool inGame, bool neverSaved, bool ready,
            string message, bool canRestart = false)
        {
            var loadable = ready ? mods.Count(m => m.Level == ReloadLevel.Load) : 0;
            var restarts = mods.Where(m => m.Level == ReloadLevel.Restart).Select(m => m.Name).ToList();
            var notes = new List<string>();
            if (restarts.Count > 0)
            {
                notes.Add($"{string.Join(", ", restarts)} {(restarts.Count == 1 ? "needs" : "need")} a restart.");
            }

            if (neverSaved && loadable > 0)
            {
                notes.Add("Load is off: this game wasn't opened from a save.");
            }

            var restart = canRestart && restarts.Count > 0;
            return new PanelView
            {
                Visible = mods.Count > 0 || message != null,
                Collapsed = message == null && mods.Count > 0 && mods.All(m => m.PutOff),
                TabText = $"Timber Reload · {mods.Count}",
                Mods = mods.Select(Cut).ToList(),
                Message = message,
                Note = notes.Count > 0 ? string.Join("\n", notes) : null,
                LoadText = loadable == 0
                    ? null
                    : $"{(inGame ? "Load" : "Apply")} {loadable} {(loadable == 1 ? "mod" : "mods")}",
                LoadEnabled = !neverSaved,
                RestartText = restart ? "Restart" : null,
                // A restart applies it all: swapping code now would only be undone.
                HotReload = !restart && inGame && ready && mods.Any(m => m.Level == ReloadLevel.Load && m.CanHotReload),
                LaterText = mods.Count > 0 ? "Later" : "OK"
            };
        }

        private static ModChange Cut(ModChange mod) =>
            mod.Reasons.Count <= ReasonLimit
                ? mod
                : new ModChange(mod.Name, mod.Level,
                    mod.Reasons.Take(ReasonLimit).Append($"and {mod.Reasons.Count - ReasonLimit} more").ToList(),
                    mod.PutOff, mod.Open, mod.CanHotReload);
    }
}
