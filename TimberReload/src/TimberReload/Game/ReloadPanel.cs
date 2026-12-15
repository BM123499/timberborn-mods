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

        /// <summary>True when the pointer was on the panel the last time it was painted.</summary>
        public static bool PointerOver;

        public static void Draw(List<Change> changes, string message, GameHandles handles, Action load,
            Action saveAndLoad, Action later)
        {
            // Sized for a 1080p screen and scaled with it.
            var scale = Mathf.Max(1f, Screen.height / 1080f);
            var before = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUILayout.BeginArea(new Rect((Screen.width / scale - Width) / 2f, 90f, Width, 500f));
            GUILayout.BeginVertical(GUI.skin.window);
            GUILayout.Label("Timber Reload");
            if (message != null)
            {
                GUILayout.Label(message);
            }

            var restart = changes.Any(c => c.Verdict.Level == ReloadLevel.Restart);
            if (changes.Count > 0)
            {
                GUILayout.Label($"{string.Join(", ", changes.Select(c => c.Name))} changed: "
                    + (restart ? "restart needed" : "load needed"));
                foreach (var line in PanelRules.ReasonLines(changes.Select(c => (c.Name, c.Verdict.Reasons)), 8))
                {
                    GUILayout.Label(line);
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
                GUILayout.Label("Load is off: this game wasn't opened from a save. Use Save + Load.");
            }

            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint)
            {
                PointerOver = GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition);
            }

            GUILayout.EndArea();
            GUI.matrix = before;
        }
    }
}
