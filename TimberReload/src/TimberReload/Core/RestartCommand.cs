using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TimberReload.Core
{
    /// <summary>
    /// Starting the game again into the save that is open: the command that starts it once this run is gone.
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
        /// Arguments for cmd.exe: look once a second until the process is gone, then start the program. The game
        /// refuses to start while another copy runs. It's all on the command line: antivirus software blocked a
        /// script file that did this. Gives up after some two minutes.
        /// </summary>
        public static string WaitThenStart(int processId, string executable, IEnumerable<string> arguments)
        {
            var program = string.Join(" ", new[] { executable }.Concat(arguments).Select(Quote));
            // By full path: another program's "find" on the PATH would end the wait at once.
            const string system = @"%SystemRoot%\System32\";
            return "/d /s /c \"for /l %i in (1,1,120) do @("
                + $"{system}tasklist.exe /fi \"PID eq {processId}\" /nh | {system}find.exe \"{processId}\" >nul"
                + $" && {system}ping.exe -n 2 127.0.0.1 >nul"
                // The inner parentheses keep the space before "&" out of the program's arguments.
                + $" || ((start \"\" {program}) & exit))\"";
        }

        // In quotes cmd reads everything as it is; a backslash before the closing quote would swallow it.
        private static string Quote(string text)
        {
            if (text.Contains("\""))
            {
                throw new ArgumentException("A quote can't be passed to the restarted game: " + text);
            }

            var trailing = text.Length - text.TrimEnd('\\').Length;
            return "\"" + text + new string('\\', trailing) + "\"";
        }

        private static string Normal(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
    }
}
