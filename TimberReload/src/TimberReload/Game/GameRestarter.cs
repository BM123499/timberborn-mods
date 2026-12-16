using System;
using System.Diagnostics;
using System.IO;
using Timberborn.PlatformUtilities;
using TimberReload.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace TimberReload.Game
{
    /// <summary>Quits the game and starts it again, into the save that is open when the game can open it.</summary>
    internal static class GameRestarter
    {
        // Only tried on Windows.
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
            var executable = Process.GetCurrentProcess().MainModule.FileName;
            var commandLine = RestartCommand.CommandLine(arguments);
            Debug.Log($"{Log.Prefix} restarting: {commandLine}");
            // Straight to the game, with no script or shell in between: antivirus software blocks those. It
            // inherits this run's environment, so Steam knows it as the same game. Throws before the quit if it
            // can't start.
            Process.Start(new ProcessStartInfo(executable, commandLine)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executable)
            });
            Application.Quit();
        }

        private static bool Experimental() =>
            Array.IndexOf(Environment.GetCommandLineArgs(), "-experimental") >= 0;
    }
}
