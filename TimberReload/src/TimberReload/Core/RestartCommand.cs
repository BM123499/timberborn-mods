using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TimberReload.Core
{
    /// <summary>
    /// Starting the game again into the save that is open: the command line to start it with, and the script that
    /// waits for this run to exit first, so two runs never use the saves and settings together.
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

        /// <summary>A batch file: wait until the process is gone, then start the game.</summary>
        public static string Script(int processId, string executable, IEnumerable<string> arguments)
        {
            var quoted = new List<string> { Quote(executable) };
            quoted.AddRange(arguments.Select(Quote));
            return string.Join("\r\n",
                "@echo off",
                "chcp 65001 >nul",
                ":wait",
                $"tasklist /FI \"PID eq {processId}\" /NH | find \"{processId}\" >nul",
                "if not errorlevel 1 (",
                "  ping -n 2 127.0.0.1 >nul",
                "  goto wait",
                ")",
                $"cd /d {Quote(Path.GetDirectoryName(executable) ?? ".")}",
                "start \"\" " + string.Join(" ", quoted),
                "");
        }

        // Inside quotes a batch file reads everything literally except a percent sign.
        private static string Quote(string text)
        {
            if (text.Contains("\""))
            {
                throw new ArgumentException("A quote can't be passed through the restart script: " + text);
            }

            return "\"" + text.Replace("%", "%%") + "\"";
        }

        private static string Normal(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
    }
}
