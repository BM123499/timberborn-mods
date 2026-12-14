using System;
using System.Collections.Generic;
using System.Linq;
using TimberReload.Core;
using UnityEngine;

namespace TimberReload.Game
{
    /// <summary>The panel at the top of the screen: what changed, and what to do about it.</summary>
    internal static class ReloadPanel
    {
        private const float Width = 520f;

        public static void Draw(List<Change> changes, GameHandles handles, Action load, Action saveAndLoad,
            Action later)
        {
            // Sized for a 1080p screen and scaled with it.
            var scale = Mathf.Max(1f, Screen.height / 1080f);
            var before = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUILayout.BeginArea(new Rect((Screen.width / scale - Width) / 2f, 90f, Width, 500f));
            GUILayout.BeginVertical(GUI.skin.window);
            GUILayout.Label("Timber Reload");
            if (ModWatcher.Message != null)
            {
                GUILayout.Label(ModWatcher.Message);
            }

            var restart = changes.Any(c => c.Verdict.Level == ReloadLevel.Restart);
            if (changes.Count > 0)
            {
                GUILayout.Label($"{string.Join(", ", changes.Select(c => c.Name))} changed: "
                    + (restart ? "restart needed" : "load needed"));
                foreach (var reason in changes.SelectMany(c => c.Verdict.Reasons).Take(8))
                {
                    GUILayout.Label(reason);
                }
            }

            var inGame = handles.Loader != null;
            var neverSaved = inGame && handles.Loader.LoadedSave == null;
            GUILayout.BeginHorizontal();
            if (changes.Count > 0 && !restart && ModReloader.Ready)
            {
                GUI.enabled = !neverSaved;
                if (GUILayout.Button(inGame ? "Load" : "Apply"))
                {
                    load();
                }

                GUI.enabled = true;
                if (inGame && GUILayout.Button("Save + Load"))
                {
                    saveAndLoad();
                }
            }

            if (GUILayout.Button(changes.Count > 0 ? "Later" : "OK"))
            {
                later();
            }

            GUILayout.EndHorizontal();
            if (neverSaved && changes.Count > 0 && !restart)
            {
                GUILayout.Label("Load is off: this game was never saved.");
            }

            GUILayout.EndVertical();
            GUILayout.EndArea();
            GUI.matrix = before;
        }
    }
}
