using System;
using System.Linq;
using System.Text;
using Timberborn.AssetSystem;
using TimberReload.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberReload.Game
{
    /// <summary>
    /// The game's own dialog box at the top centre, with its header ribbon as the title and a card per mod. It is part
    /// of the game's UI, so a click on it reaches neither the map nor the game's buttons. One per scene.
    /// </summary>
    internal sealed class ReloadPanel
    {
        // The game's images, and the darkening Building Rules uses so white text reads on its tan wood.
        private const string Card = "UI/Images/Backgrounds/bg-square-3";
        private const string Wood = "UI/Images/Buttons/button-game";
        private const string Header = "UI/Images/Core/header";
        private static readonly Color DarkWood = new Color(0.42f, 0.36f, 0.3f);
        private static readonly Color GreenWood = new Color(0.22f, 0.62f, 0.5f);

        private readonly IAssetLoader _assets;
        private readonly VisualElement _view;
        private readonly VisualElement _tab;
        private readonly VisualElement _tabRow = new VisualElement { pickingMode = PickingMode.Ignore };
        private readonly Label _tabText;
        private readonly Label _style;
        private readonly VisualElement _lines = new VisualElement();
        private readonly VisualElement _load;
        private readonly Label _loadText;
        private readonly VisualElement _saveAndLoad;
        private readonly VisualElement _hotReload;
        private readonly Label _laterText;
        private readonly PanelDrag _drag;
        private string _shown;

        public Action Load;
        public Action SaveAndLoad;
        public Action HotReload;
        public Action Later;
        public Action Expand;
        public Action<string> Toggle;

        public ReloadPanel(VisualElement host)
        {
            Host = host;
            _assets = PanelHost.Assets;
            _view = PanelHost.Loader.LoadVisualElement("Core/DialogBox");
            var box = _view.Q<VisualElement>("Box");
            var frame = box.parent;
            var content = _view.Q<VisualElement>("Content");
            var confirm = _view.Q<Button>("ConfirmButton");
            var buttons = confirm.parent;

            Place(_view);
            box.style.width = 550;
            box.style.minWidth = 0;
            // Only the box takes the pointer: what surrounds it in the dialog's view must not cover the screen.
            for (var element = frame; element != null; element = element.parent)
            {
                element.pickingMode = PickingMode.Ignore;
            }

            box.pickingMode = PickingMode.Position;

            // The dialog's message label is only kept for its text style.
            _style = _view.Q<Label>("Message");
            _style.style.display = DisplayStyle.None;
            content.Add(_lines);

            // The title, on the top edge of the box as in Building Rules.
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.style.position = Position.Absolute;
            head.style.left = 0;
            head.style.right = 0;
            head.style.top = -13;
            head.style.flexDirection = FlexDirection.Row;
            head.style.justifyContent = Justify.Center;
            var title = Ribbon("Timber Reload", 20, 60, 60);
            head.Add(title);
            frame.Add(head);

            // Later on the left, what loads on the right. The dialog's own buttons are not used: its green image has empty
            // room around the art, so at this size it would look smaller than the others.
            confirm.style.display = DisplayStyle.None;
            _view.Q<Button>("InfoButton").style.display = DisplayStyle.None;
            _view.Q<Button>("CancelButton").style.display = DisplayStyle.None;
            buttons.style.flexDirection = FlexDirection.Row;
            buttons.style.alignSelf = Align.Stretch;
            buttons.style.alignItems = Align.Center;
            var later = WoodButton("Later", () => Later(), out _laterText);
            var gap = new VisualElement();
            gap.style.flexGrow = 1;
            _saveAndLoad = WoodButton("Save + Load", () => SaveAndLoad(), out _);
            _hotReload = WoodButton("Hot reload", () => HotReload(), out _);
            _load = WoodButton("", () => Load(), out _loadText);
            _load.style.unityBackgroundImageTintColor = GreenWood;
            buttons.Add(later);
            buttons.Add(gap);
            buttons.Add(_saveAndLoad);
            buttons.Add(_hotReload);
            buttons.Add(_load);
            Size(later);
            Size(_saveAndLoad);
            Size(_hotReload);
            Size(_load);
            later.style.marginLeft = 0;

            // After "Later", only the ribbon is left.
            _tab = Ribbon("", 16, 44, 30);
            _tabText = _tab.Q<Label>();
            Place(_tabRow);
            _tabRow.Add(_tab);

            host.Add(_view);
            host.Add(_tabRow);
            // Both move together, and each stays wholly on the screen. A click on the ribbon alone opens the panel.
            _drag = new PanelDrag(host);
            _drag.Add(_view, title, null, frame, title);
            _drag.Add(_tabRow, _tab, () => Expand(), _tab);
            _view.style.display = DisplayStyle.None;
            _tabRow.style.display = DisplayStyle.None;
        }

        public VisualElement Host { get; }

        /// <summary>Out of the way of a dialog, without forgetting what it shows.</summary>
        public bool Hidden
        {
            set
            {
                var visibility = value ? Visibility.Hidden : Visibility.Visible;
                _view.style.visibility = visibility;
                _tabRow.style.visibility = visibility;
            }
        }

        public void Show(PanelView view)
        {
            _drag.Refresh();
            var text = Describe(view);
            if (text == _shown)
            {
                return;
            }

            _shown = text;
            Display(_view, view.Visible && !view.Collapsed);
            Display(_tabRow, view.Visible && view.Collapsed);
            _tabText.text = view.TabText;

            Display(_load, view.LoadText != null);
            Display(_saveAndLoad, view.SaveAndLoad);
            Display(_hotReload, view.HotReload);
            _loadText.text = view.LoadText ?? "";
            _load.SetEnabled(view.LoadEnabled);
            _load.style.opacity = view.LoadEnabled ? 1f : 0.5f;
            _laterText.text = view.LaterText;

            _lines.Clear();
            if (view.Message != null)
            {
                _lines.Add(Centred(view.Message));
            }

            foreach (var mod in view.Mods)
            {
                _lines.Add(ModCard(mod));
            }

            if (view.Note != null)
            {
                _lines.Add(Centred(view.Note));
            }
        }

        private VisualElement ModCard(ModChange mod)
        {
            var card = new VisualElement();
            Nine(card, Card, 10);
            card.style.marginBottom = 6;
            card.style.paddingTop = 6;
            card.style.paddingBottom = 6;
            card.style.paddingLeft = 12;
            card.style.paddingRight = 12;

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.justifyContent = Justify.SpaceBetween;
            header.RegisterCallback<ClickEvent>(_ => Toggle(mod.Name));
            var name = Text($"{(mod.Open ? "−" : "+")}  {mod.Name}");
            name.style.unityFontStyleAndWeight = FontStyle.Bold;
            header.Add(name);
            header.Add(Text(mod.Level == ReloadLevel.Restart
                ? "<color=#f0a040>● restart</color>"
                : "<color=#8fd36a>● load</color>"));
            card.Add(header);

            if (mod.Open)
            {
                foreach (var reason in mod.Reasons)
                {
                    var line = Text(reason);
                    line.style.marginLeft = 18;
                    card.Add(line);
                }
            }

            return card;
        }

        private Label Text(string text)
        {
            var label = new Label(text);
            foreach (var style in _style.GetClasses())
            {
                label.AddToClassList(style);
            }

            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginTop = 0;
            label.style.marginBottom = 0;
            return label;
        }

        private Label Centred(string text)
        {
            var label = Text(text);
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            label.style.marginTop = 4;
            label.style.marginBottom = 4;
            return label;
        }

        private VisualElement Ribbon(string text, int size, int height, int padding)
        {
            var ribbon = new VisualElement();
            Nine(ribbon, Header, 60, 30);
            ribbon.style.unityBackgroundImageTintColor = DarkWood;
            ribbon.style.minHeight = height;
            ribbon.style.paddingLeft = padding;
            ribbon.style.paddingRight = padding;
            ribbon.style.justifyContent = Justify.Center;
            var label = Text(text);
            label.style.fontSize = size;
            label.style.color = Color.white;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            ribbon.Add(label);
            return ribbon;
        }

        // The game's tan button, darkened, made of its image: the game's own button class is internal.
        private VisualElement WoodButton(string text, Action clicked, out Label label)
        {
            var button = new VisualElement();
            Nine(button, Wood, 14, 14);
            button.style.unityBackgroundImageTintColor = DarkWood;
            button.style.minHeight = 33;
            button.style.paddingLeft = 14;
            button.style.paddingRight = 14;
            button.style.justifyContent = Justify.Center;
            label = Text(text);
            label.style.color = Color.white;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            button.Add(label);
            button.RegisterCallback<ClickEvent>(_ => clicked());
            return button;
        }

        // One size for all four, whatever their text and the game's own button style say.
        private static void Size(VisualElement button)
        {
            button.style.width = 108;
            button.style.minWidth = 108;
            button.style.height = 34;
            button.style.minHeight = 34;
            button.style.paddingLeft = 4;
            button.style.paddingRight = 4;
            button.style.paddingTop = 0;
            button.style.paddingBottom = 0;
            button.style.marginTop = 0;
            button.style.marginBottom = 0;
            button.style.marginLeft = 6;
            button.style.marginRight = 0;
            button.style.flexShrink = 0;
        }

        private void Nine(VisualElement element, string path, int slice) => Nine(element, path, slice, slice);

        // Without the image the element stays plain; the panel still works.
        private void Nine(VisualElement element, string path, int sides, int ends)
        {
            var image = _assets.LoadSafe<Texture2D>(path);
            if (image == null)
            {
                Debug.LogWarning($"{Log.Prefix} UI image not found: {path}");
                return;
            }

            element.style.backgroundImage = new StyleBackground(image);
            element.style.unitySliceLeft = sides;
            element.style.unitySliceRight = sides;
            element.style.unitySliceTop = ends;
            element.style.unitySliceBottom = ends;
            element.style.unitySliceScale = 0.5f;
        }

        // A strip across the top of the screen that centres its one child; the strip itself takes no clicks.
        private static void Place(VisualElement element)
        {
            element.style.position = Position.Absolute;
            element.style.top = 24;
            element.style.right = 0;
            element.style.left = 0;
            element.style.flexDirection = FlexDirection.Row;
            element.style.justifyContent = Justify.Center;
            element.style.bottom = StyleKeyword.Auto;
            element.style.width = StyleKeyword.Auto;
            element.style.alignItems = Align.FlexStart;
            element.style.height = StyleKeyword.Auto;
        }

        private static void Display(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        private static string Describe(PanelView view) =>
            string.Join("|", view.Visible, view.Collapsed, view.TabText, view.Message, view.Note, view.LoadText,
                view.LoadEnabled, view.SaveAndLoad, view.HotReload, view.LaterText,
                string.Join(";", view.Mods.Select(m =>
                    $"{m.Name},{m.Level},{m.Open},{string.Join(",", m.Reasons)}")));

        /// <summary>The panel's elements and where they ended up, for when it looks wrong.</summary>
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
