using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TimberReload.Core
{
    /// <summary>
    /// Starting the game again into the save that is open: the command line to start it with.
    /// </summary>
    public static class RestartCommand
    {
        private const string SaveKey = "-saveName";
        private const string SettlementKey = "-settlementName";
        // Without it the game stops at its list of mods and waits for a click.
        private const string SkipModsKey = "-skipModManager";

        /// <summary>
        /// This run's arguments (the program first, as the game reports them) with its save replaced, and the mod
        /// window skipped. Without a save name the game starts at its main menu.
        /// </summary>
        public static IReadOnlyList<string> Arguments(IEnumerable<string> current, string saveName, string settlementName)
        {
            var kept = new List<string>();
            var rest = current.Skip(1).ToList();
            for (var i = 0; i < rest.Count; i++)
            {
                if (rest[i] == SaveKey || rest[i] == SettlementKey)
                {
                    i++;
                    continue;
                }

                kept.Add(rest[i]);
            }

            if (!kept.Contains(SkipModsKey))
            {
                kept.Add(SkipModsKey);
            }

            if (saveName != null && settlementName != null)
            {
                kept.AddRange(new[] { SaveKey, saveName, SettlementKey, settlementName });
            }

            return kept;
        }

        /// <summary>The game only opens a save from this command line out of its own saves folder.</summary>
        public static bool CanOpen(string saveDirectory, string userDataFolder, bool experimental)
        {
            if (saveDirectory == null || userDataFolder == null)
            {
                return false;
            }

            var expected = Path.Combine(userDataFolder, experimental ? "ExperimentalSaves" : "Saves");
            return string.Equals(Normal(saveDirectory), Normal(expected), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The arguments as one Windows command line, quoted so the started game reads back exactly these.
        /// </summary>
        public static string CommandLine(IEnumerable<string> arguments) => string.Join(" ", arguments.Select(Quote));

        // Windows' own rules: backslashes are literal, except in a run that ends at a quote.
        private static string Quote(string argument)
        {
            if (argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
            {
                return argument;
            }

            var text = new StringBuilder("\"");
            var backslashes = 0;
            foreach (var c in argument)
            {
                if (c == '"')
                {
                    text.Append('\\', backslashes + 1);
                }

                backslashes = c == '\\' ? backslashes + 1 : 0;
                text.Append(c);
            }

            return text.Append('\\', backslashes).Append('"').ToString();
        }

        private static string Normal(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
    }
}
