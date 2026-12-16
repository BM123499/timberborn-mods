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
        // Set once the new run is waiting: this run is only closing to make room for it.
        private static bool _restarting;

        /// <summary>
        /// Prefix of the autosave the game writes while quitting: a restart reopens the save as it is, so it is
        /// skipped. Quitting any other way still writes it.
        /// </summary>
        public static bool BeforeExitSave() => !_restarting;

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
            var process = Process.GetCurrentProcess();
            var executable = process.MainModule.FileName;
            var command = RestartCommand.WaitThenStart(process.Id, executable, arguments);
            Debug.Log($"{Log.Prefix} restarting: {string.Join(" ", arguments)}");
            // The waiting command inherits this run's environment, so Steam knows the new run as the same game.
            // Throws before the quit if it can't start.
            Process.Start(new ProcessStartInfo("cmd.exe", command)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(executable)
            });
            _restarting = true;
            Application.Quit();
        }

        private static bool Experimental() =>
            Array.IndexOf(Environment.GetCommandLineArgs(), "-experimental") >= 0;
    }
}
