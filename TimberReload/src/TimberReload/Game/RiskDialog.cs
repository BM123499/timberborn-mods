using System;
using Timberborn.CoreUI;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberReload.Game
{
    internal enum Risk
    {
        Load,
        HotReload,
        Restart
    }

    /// <summary>
    /// The game's own dialog box, saying what a reload can break before it happens; each kind can be silenced for good.
    /// </summary>
    internal static class RiskDialog
    {
        // The main menu's Apply has its own: silencing it must not hide that a Load in a game loses progress.
        private static string Key(Risk risk, bool inGame) => $"TimberReload.NoWarning.{risk}.{(inGame ? "Game" : "Menu")}";

        public static bool Silenced(Risk risk, bool inGame) => PlayerPrefs.GetInt(Key(risk, inGame), 0) == 1;

        public static void Show(DialogBoxShower dialogs, Risk risk, bool inGame, Action confirm, Action cancel,
            string restartTarget = null)
        {
            var hot = risk == Risk.HotReload;
            var restart = risk == Risk.Restart;
            var button = restart ? "Restart" : hot ? "Hot reload" : inGame ? "Load" : "Apply";
            var never = false;
            var box = dialogs.Create()
                .SetMessage(restart ? Restart(restartTarget) : hot ? HotReload() : Load(inGame))
                .SetConfirmButton(() =>
                {
                    // Only a warning the player went on from: a cancelled one comes back.
                    if (never)
                    {
                        PlayerPrefs.SetInt(Key(risk, inGame), 1);
                        PlayerPrefs.Save();
                    }

                    confirm();
                }, button)
                .SetCancelButton(cancel, "Cancel")
                .Show();
            AddTitle(box.GetPanel(), restart ? "Restart the game?" : hot ? "Hot reload the code?" : "Load the rebuilt mods?");
            AddTick(box.GetPanel(), "Never show this again", ticked => never = ticked);
        }

        private static string Load(bool inGame)
        {
            var first = inGame
                ? "The save you opened is loaded again: progress not saved into it is lost."
                : "The next save you open runs the new code.";
            return "This swaps mod code while the game runs. It is meant for testing.\n\n"
                + $"• {first}\n"
                + "• A mod can leave old state, patches or UI behind, and cause errors a restart wouldn't.\n"
                + "• If something looks wrong, restart the game before trusting it, and don't keep playing for real "
                + "on a save made this way.";
        }

        private static string Restart(string target) =>
            "The game quits and starts again, so every rebuilt mod is read from scratch.\n\n"
            + (target != null
                ? $"• It opens {target} again: progress not saved into it is lost. No autosave is made on the way out.\n"
                : "• It starts at the main menu: progress not saved is lost.\n")
            + "• The window closes and opens again by itself, which takes as long as starting the game.";

        private static string HotReload() =>
            "This replaces the code inside methods while the game keeps running. It is meant for testing.\n\n"
            + "• Setup that already ran (constructors, Load, static values) doesn't run again.\n"
            + "• Very small methods may keep running their old code.\n"
            + "• New code working on old state can cause errors or a crash, and a broken state goes into your next "
            + "save. Save first.";

        private static void AddTick(VisualElement panel, string text, Action<bool> changed)
        {
            var message = panel?.Q<Label>("Message");
            if (message?.parent == null)
            {
                return;
            }

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.justifyContent = Justify.Center;
            row.style.alignItems = Align.Center;
            row.style.marginTop = 12;

            var square = new VisualElement();
            square.style.width = 16;
            square.style.height = 16;
            square.style.marginRight = 8;
            square.style.alignItems = Align.Center;
            square.style.justifyContent = Justify.Center;
            square.style.borderTopWidth = square.style.borderBottomWidth = 2;
            square.style.borderLeftWidth = square.style.borderRightWidth = 2;
            square.style.borderTopColor = square.style.borderBottomColor = Color.white;
            square.style.borderLeftColor = square.style.borderRightColor = Color.white;
            var mark = new VisualElement();
            mark.style.width = 8;
            mark.style.height = 8;
            mark.style.backgroundColor = Color.white;
            mark.style.display = DisplayStyle.None;
            square.Add(mark);

            var label = new Label(text);
            foreach (var style in message.GetClasses())
            {
                label.AddToClassList(style);
            }

            var ticked = false;
            row.RegisterCallback<ClickEvent>(_ =>
            {
                ticked = !ticked;
                mark.style.display = ticked ? DisplayStyle.Flex : DisplayStyle.None;
                changed(ticked);
            });
            row.Add(square);
            row.Add(label);
            message.parent.Add(row);
        }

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
