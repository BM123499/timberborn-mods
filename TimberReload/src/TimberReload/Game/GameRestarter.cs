using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Timberborn.PlatformUtilities;
using TimberReload.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace TimberReload.Game
{
    /// <summary>Quits the game and starts it again, into the save that is open when the game can open it.</summary>
    internal static class GameRestarter
    {
        // The script is a batch file: only Windows has it.
        public static bool Available => Application.platform == RuntimePlatform.WindowsPlayer;

        /// <summary>The save the restarted game opens, or null: it starts at the main menu.</summary>
        public static string Target(GameHandles handles)
        {
            var save = handles?.Loader?.LoadedSave;
            var reference = save?.SettlementReference;
            return reference != null
                && RestartCommand.CanOpen(reference.SaveDirectory, UserDataFolder.Folder, Experimental())
                    ? save.ToString()
                    : null;
        }

        public static void Restart(GameHandles handles)
        {
            var save = Target(handles) == null ? null : handles.Loader.LoadedSave;
            var arguments = RestartCommand.Arguments(Environment.GetCommandLineArgs(), save?.SaveName,
                save?.SettlementReference.SettlementName);
            var process = Process.GetCurrentProcess();
            var script = RestartCommand.Script(process.Id, process.MainModule.FileName, arguments);
            var path = Path.Combine(Path.GetTempPath(), "TimberReload-restart.cmd");
            File.WriteAllText(path, script, new UTF8Encoding(false));
            Debug.Log($"{Log.Prefix} restarting: {string.Join(" ", arguments)}");
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"\"{path}\"\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Application.Quit();
        }

        private static bool Experimental() =>
            Array.IndexOf(Environment.GetCommandLineArgs(), "-experimental") >= 0;
    }
}
