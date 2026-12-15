using System;
using Timberborn.CoreUI;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberReload.Game
{
    internal enum Risk
    {
        Load,
        SaveAndLoad,
        HotReload
    }

    /// <summary>The game's own dialog box, saying what a reload can break before it happens.</summary>
    internal static class RiskDialog
    {
        public static void Show(DialogBoxShower dialogs, Risk risk, bool inGame, Action confirm, Action cancel)
        {
            var hot = risk == Risk.HotReload;
            var button = hot ? "Hot reload"
                : risk == Risk.SaveAndLoad ? "Save + Load"
                : inGame ? "Load" : "Apply";
            var box = dialogs.Create()
                .SetMessage(hot ? HotReload() : Load(risk, inGame))
                .SetConfirmButton(confirm, button)
                .SetCancelButton(cancel, "Cancel")
                .Show();
            AddTitle(box.GetPanel(), hot ? "Hot reload the code?" : "Load the rebuilt mods?");
        }

        private static string Load(Risk risk, bool inGame)
        {
            var first = !inGame ? "The next save you open runs the new code."
                : risk == Risk.SaveAndLoad ? "The game is saved as \"TimberReload\", replacing the last one, then loaded."
                : "The last save is loaded again: progress since then is lost.";
            return "This swaps mod code while the game runs. It is meant for testing.\n\n"
                + $"• {first}\n"
                + "• A mod can leave old state, patches or UI behind, and cause errors a restart wouldn't.\n"
                + "• If something looks wrong, restart the game before trusting it, and don't keep playing for real "
                + "on a save made this way.";
        }

        private static string HotReload() =>
            "This replaces the code inside methods while the game keeps running. It is meant for testing.\n\n"
            + "• Setup that already ran (constructors, Load, static values) doesn't run again.\n"
            + "• Very small methods may keep running their old code.\n"
            + "• New code working on old state can cause errors or a crash, and a broken state goes into your next "
            + "save. Save first.";

        // The game's dialog box has no title: a label above the message, in the message's style.
        private static void AddTitle(VisualElement panel, string text)
        {
            var message = panel?.Q<Label>("Message");
            if (message?.parent == null)
            {
                return;
            }

            var title = new Label(text);
            foreach (var style in message.GetClasses())
            {
                title.AddToClassList(style);
            }

            title.style.unityTextAlign = TextAnchor.MiddleCenter;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.fontSize = 22;
            title.style.marginBottom = 12;
            message.parent.Insert(message.parent.IndexOf(message), title);
        }
    }
}
