using System;
using System.Linq;
using System.Text;
using TimberReload.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberReload.Game
{
    /// <summary>
    /// The game's own dialog box, moved to the right edge. It is part of the game's UI, so a click on it reaches
    /// neither the map nor the game's buttons. One per scene.
    /// </summary>
    internal sealed class ReloadPanel
    {
        private readonly VisualElement _view;
        private readonly Label _title;
        private readonly VisualElement _box;
        private readonly VisualElement _content;
        private readonly VisualElement _lines = new VisualElement();
        private readonly Button _load;
        private readonly Button _saveAndLoad;
        private readonly Button _later;
        private string _shown;

        public Action Load;
        public Action SaveAndLoad;
        public Action Later;
        public Action Expand;

        private bool _collapsed;

        public ReloadPanel(VisualElement host)
        {
            Host = host;
            _view = PanelHost.Loader.LoadVisualElement("Core/DialogBox");
            _box = _view.Q<VisualElement>("Box");
            _title = _view.Q<Label>("Message");
            _content = _view.Q<VisualElement>("Content");
            _load = _view.Q<Button>("ConfirmButton");
            _saveAndLoad = _view.Q<Button>("InfoButton");
            _later = _view.Q<Button>("CancelButton");

            _view.style.position = Position.Absolute;
            _view.style.top = 90;
            _view.style.right = 8;
            _view.style.left = StyleKeyword.Auto;
            _view.style.bottom = StyleKeyword.Auto;
            _view.style.width = StyleKeyword.Auto;
            _view.style.height = StyleKeyword.Auto;
            _box.style.maxWidth = 460;
            _box.style.minWidth = 0;
            // Only the box takes the pointer: what surrounds it in the dialog's view must not cover the screen.
            for (var element = _box.parent; element != null; element = element.parent)
            {
                element.pickingMode = PickingMode.Ignore;
            }

            // The title is inside Content too: the mod list gets its own element, so clearing it keeps the title.
            _content.Add(_lines);
            // One row, the main action first. The game's buttons are too wide for three, so they share the width.
            foreach (var button in new[] { _load, _saveAndLoad, _later })
            {
                button.BringToFront();
                button.style.width = StyleKeyword.Auto;
                button.style.minWidth = 0;
                button.style.flexBasis = 0;
                button.style.flexGrow = 1;
                button.style.flexShrink = 1;
                button.style.marginLeft = 4;
                button.style.marginRight = 4;
            }

            Wire(_load, () => Load());
            Wire(_saveAndLoad, () => SaveAndLoad());
            Wire(_later, () => (_collapsed ? Expand : Later)());
            host.Add(_view);
            _view.style.display = DisplayStyle.None;
        }

        public VisualElement Host { get; }

        public void Show(PanelView view)
        {
            var text = Describe(view);
            if (text == _shown)
            {
                return;
            }

            _shown = text;
            _collapsed = view.Collapsed;
            Display(_view, view.Visible);
            _box.style.width = view.Collapsed ? 280 : 460;
            Display(_title, !view.Collapsed);
            Display(_content, !view.Collapsed);
            Display(_load, !view.Collapsed && view.LoadText != null);
            Display(_saveAndLoad, !view.Collapsed && view.SaveAndLoad);

            _title.text = view.Message == null ? "Timber Reload" : "Timber Reload\n" + view.Message;
            _load.text = view.LoadText ?? "";
            _load.SetEnabled(view.LoadEnabled);
            _saveAndLoad.text = "Save + Load";
            _later.text = view.Collapsed ? view.TabText : view.LaterText;

            _lines.Clear();
            foreach (var mod in view.Mods)
            {
                var mark = mod.Level == ReloadLevel.Restart
                    ? "<color=#f0a040>● restart</color>"
                    : "<color=#8fd36a>● load</color>";
                Line($"{mod.Name}   {mark}", 0, 8);
                foreach (var reason in mod.Reasons)
                {
                    Line(reason, 16, 0);
                }
            }

            if (view.Note != null)
            {
                Line(view.Note, 0, 8);
            }
        }

        private void Line(string text, int indent, int gap)
        {
            var label = new Label(text);
            foreach (var style in _title.GetClasses())
            {
                label.AddToClassList(style);
            }

            label.style.marginLeft = indent;
            label.style.marginTop = gap;
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            label.style.whiteSpace = WhiteSpace.Normal;
            _lines.Add(label);
        }

        private static void Wire(Button button, Action clicked)
        {
            button.focusable = false;
            button.RegisterCallback<ClickEvent>(_ => clicked());
        }

        private static void Display(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        private static string Describe(PanelView view) =>
            string.Join("|", view.Visible, view.Collapsed, view.TabText, view.Message, view.Note, view.LoadText,
                view.LoadEnabled, view.SaveAndLoad, view.LaterText,
                string.Join(";", view.Mods.Select(m => $"{m.Name},{m.Level},{string.Join(",", m.Reasons)}")));

        /// <summary>The dialog's elements and where they ended up, for when the panel looks wrong.</summary>
        public string Layout()
        {
            var text = new StringBuilder();
            Append(_view, 0, text);
            return text.ToString();
        }

        private static void Append(VisualElement element, int depth, StringBuilder text)
        {
            text.Append(' ', depth * 2).Append(element.GetType().Name).Append(" '").Append(element.name)
                .Append("' [").Append(string.Join(" ", element.GetClasses())).Append("] ")
                .Append(element.worldBound).Append('\n');
            foreach (var child in element.Children())
            {
                Append(child, depth + 1, text);
            }
        }
    }
}
