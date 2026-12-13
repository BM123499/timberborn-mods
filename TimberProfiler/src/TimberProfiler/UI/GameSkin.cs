using System;
using System.Collections.Generic;
using Timberborn.AssetSystem;
using Timberborn.UISound;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberProfiler.UI {
  /// <summary>
  /// The panel's look. The Game theme borrows the game's (after Building Rules' skin): its stylesheets and text
  /// classes, and its images drawn as nine-slice backgrounds (boxes, buttons, input fields); the game's button class
  /// is internal, so buttons are its images on plain elements. Classic and Light are flat colours on the same layout.
  /// Every colour of the panel is here; <see cref="Use"/> picks the theme before the panel is built.
  /// </summary>
  public sealed class GameSkin {
    private static readonly string[] StyleSheets = {
        "UI/Views/Core/CoreStyle",
        "UI/Views/Common/CommonStyle",
        "UI/Views/Common/CommonMiscStyle",
        "UI/Views/Common/EntityPanel/EntityPanelCommonStyle",
        "UI/Views/Game/GameStyle",
    };

    private const string Backgrounds = "UI/Images/Backgrounds/";
    public const string Normal = "game-text-normal";
    public const string Bold = "text--bold";

    /// <summary>The game's images (true) or flat colours.</summary>
    public static bool Images { get; private set; } = true;
    public static Color Ink { get; private set; }
    public static Color Muted { get; private set; }
    /// <summary>Warnings and the selected row (the game's yellow).</summary>
    public static Color Highlight { get; private set; }
    public static Color Good { get; private set; }
    public static Color Bad { get; private set; }
    /// <summary>Rims of graphs, swatches and the resize grip.</summary>
    public static Color Rim { get; private set; }
    /// <summary>The game's share in bars.</summary>
    public static Color GameShare { get; private set; }
    public static Color Track { get; private set; }
    public static Color GroupRow { get; private set; }
    public static Color StripeRow { get; private set; }
    public static Color32 GraphBack { get; private set; }
    public static Color32 GraphLine { get; private set; }
    public static Color ButtonFill { get; private set; }
    public static Color ButtonHover { get; private set; }
    public static Color ButtonSelected { get; private set; }
    public static Color ButtonText { get; private set; }
    public static Color Amber { get; private set; }
    public static Color AmberHover { get; private set; }
    // Flat themes only: the window, cards and input fields.
    private static Color _window, _card, _edge;

    static GameSkin() { Use("Game"); }

    public static string Theme { get; private set; }

    /// <summary>Picks the theme (Game, Classic or Light) for elements made from now on.</summary>
    public static void Use(string theme) {
      Theme = theme == "Classic" || theme == "Light" ? theme : "Game";
      Images = Theme == "Game";
      Amber = new Color(1f, 0.6f, 0.22f);
      AmberHover = new Color(1f, 0.74f, 0.4f);
      if (Theme == "Light") {
        Ink = new Color(0.13f, 0.13f, 0.15f);
        Muted = new Color(0.40f, 0.41f, 0.45f);
        Highlight = new Color(0.74f, 0.47f, 0.02f);
        Good = new Color(0.16f, 0.53f, 0.24f);
        Bad = new Color(0.80f, 0.22f, 0.16f);
        Rim = new Color(0.70f, 0.69f, 0.66f);
        GameShare = new Color(0.33f, 0.49f, 0.78f);
        Track = new Color(0f, 0f, 0f, 0.10f);
        GroupRow = new Color(0f, 0f, 0f, 0.07f);
        StripeRow = new Color(0f, 0f, 0f, 0.035f);
        GraphBack = new Color32(252, 251, 248, 255);
        GraphLine = new Color32(196, 192, 184, 255);
        ButtonFill = new Color(0.87f, 0.86f, 0.83f);
        ButtonHover = new Color(0.80f, 0.79f, 0.76f);
        ButtonSelected = new Color(0.69f, 0.85f, 0.66f);
        ButtonText = Ink;
        _window = new Color(0.95f, 0.94f, 0.91f, 0.97f);
        _card = Color.white;
        _edge = new Color(0.78f, 0.77f, 0.74f);
      } else if (Theme == "Classic") {
        Ink = new Color(0.92f, 0.94f, 0.96f);
        Muted = new Color(0.60f, 0.65f, 0.71f);
        Highlight = new Color(0.98f, 0.79f, 0.30f);
        Good = new Color(0.42f, 0.82f, 0.52f);
        Bad = new Color(0.95f, 0.43f, 0.38f);
        Rim = new Color(0.34f, 0.38f, 0.44f);
        GameShare = new Color(0.47f, 0.64f, 0.92f);
        Track = new Color(1f, 1f, 1f, 0.08f);
        GroupRow = new Color(1f, 1f, 1f, 0.06f);
        StripeRow = new Color(1f, 1f, 1f, 0.03f);
        GraphBack = new Color32(18, 21, 26, 255);
        GraphLine = new Color32(70, 78, 90, 255);
        ButtonFill = new Color(0.20f, 0.23f, 0.28f);
        ButtonHover = new Color(0.27f, 0.31f, 0.37f);
        ButtonSelected = new Color(0.20f, 0.42f, 0.30f);
        ButtonText = Ink;
        _window = new Color(0.09f, 0.10f, 0.12f, 0.95f);
        _card = new Color(0.14f, 0.16f, 0.19f);
        _edge = new Color(0.25f, 0.28f, 0.33f);
      } else {
        Ink = new Color(0.97f, 0.93f, 0.84f);
        Muted = new Color(0.80f, 0.72f, 0.56f);
        Highlight = new Color(0.96f, 0.78f, 0.31f);
        Good = new Color(0.64f, 0.84f, 0.42f);
        Bad = new Color(0.95f, 0.50f, 0.36f);
        Rim = new Color(0.78f, 0.66f, 0.42f);
        GameShare = Rim;
        Track = new Color(0f, 0f, 0f, 0.32f);
        GroupRow = new Color(0f, 0f, 0f, 0.30f);
        StripeRow = new Color(1f, 1f, 1f, 0.05f);
        GraphBack = new Color32(36, 28, 17, 255);
        GraphLine = new Color32(120, 104, 78, 255);
        ButtonFill = new Color(0.42f, 0.36f, 0.3f);
        ButtonHover = new Color(0.55f, 0.48f, 0.4f);
        ButtonSelected = Good;
        ButtonText = Ink;
      }
    }

    private readonly IAssetLoader _assets;
    private readonly Dictionary<string, Texture2D> _images = new();

    private readonly UISoundController _sound;

    public GameSkin(IAssetLoader assets, UISoundController sound) {
      _assets = assets;
      _sound = sound;
    }

    /// <summary>The game's click sound (its own UI plays it through styles the panel's elements don't have).</summary>
    public void ClickSound() => _sound.PlayClickSound();

    /// <summary>A flat box: fill and a one-pixel edge (Classic and Light).</summary>
    private static void Flat(VisualElement e, Color fill, float radius) {
      e.style.backgroundImage = new StyleBackground();
      e.style.backgroundColor = fill;
      Rimmed(e, _edge, 1, radius);
    }

    public void AddStyles(VisualElement root) {
      foreach (var path in StyleSheets) {
        var sheet = _assets.LoadSafe<StyleSheet>(path);
        if (sheet != null && !root.styleSheets.Contains(sheet)) root.styleSheets.Add(sheet);
      }
    }

    private Texture2D Image(string path) {
      if (!_images.TryGetValue(path, out var image)) {
        image = _assets.LoadSafe<Texture2D>(path);
        if (image == null) Debug.LogWarning("[TimberProfiler] UI image not found: " + path);
        _images[path] = image;
      }
      return image;
    }

    /// <summary>A nine-slice background from one of the game's images (scale 0.5: they are drawn at 2x).</summary>
    public void Nine(VisualElement e, string path, int slice, float scale = 0.5f) {
      var image = Image(path);
      if (image == null) return;
      e.style.backgroundImage = new StyleBackground(image);
      e.style.unitySliceLeft = e.style.unitySliceTop = e.style.unitySliceRight = e.style.unitySliceBottom = slice;
      e.style.unitySliceScale = scale;
      e.style.backgroundColor = Color.clear;
      e.style.unityBackgroundImageTintColor = Color.white;
    }

    /// <summary>The main window background.</summary>
    public void WindowBox(VisualElement e) {
      if (Images) Nine(e, Backgrounds + "bg-square-1", 10);
      else Flat(e, _window, 6);
    }

    /// <summary>Cards and inset panels.</summary>
    public void CardBox(VisualElement e) {
      if (Images) Nine(e, Backgrounds + "bg-square-3", 10);
      else Flat(e, _card, 4);
    }

    public void Input(VisualElement e) {
      if (Images) Nine(e, Backgrounds + "bg-input", 8);
      else Flat(e, _card, 3);
    }

    public static void Rimmed(VisualElement e, Color color, float width, float radius) {
      e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = width;
      e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = color;
      e.style.borderTopLeftRadius = e.style.borderTopRightRadius =
          e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = radius;
    }

    public static void Padding(VisualElement e, float vertical, float horizontal) {
      e.style.paddingTop = e.style.paddingBottom = vertical;
      e.style.paddingLeft = e.style.paddingRight = horizontal;
    }

    /// <summary>A thinner vertical scroll bar than the game's.</summary>
    public static void ThinScroller(ScrollView scroll, float width) {
      if (scroll == null) return;
      var scroller = scroll.verticalScroller;
      scroller.style.width = scroller.style.minWidth = scroller.style.maxWidth = width;
      foreach (var part in new[] { scroller.slider, scroller.slider.Q("unity-tracker"), scroller.slider.Q("unity-dragger") }) {
        if (part == null) continue;
        part.style.width = Length.Percent(100);
        part.style.minWidth = 0;
        part.style.left = 0;
        part.style.marginLeft = part.style.marginRight = 0;
      }
    }

    /// <summary>One line of text in the game's font, <paramref name="size"/> px.</summary>
    public static Label Text(string text, float size = 12, bool bold = false, Color? color = null) {
      var label = new Label(text);
      label.AddToClassList(Normal);
      if (bold) label.AddToClassList(Bold);
      label.style.fontSize = size;
      label.style.color = color ?? Ink;
      label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
      label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
      label.style.whiteSpace = WhiteSpace.NoWrap;
      label.style.overflow = Overflow.Hidden;
      label.style.textOverflow = TextOverflow.Ellipsis;
      label.style.unityTextAlign = TextAnchor.MiddleLeft;
      return label;
    }

    public GameButton Button(string text, Action onClick, bool selected = false) => new(this, text, onClick, selected);
  }

  /// <summary>
  /// The game's tan button, made of its images, darkened for light text; green while selected. Flat themes fill it
  /// with their button colours.
  /// </summary>
  public sealed class GameButton : VisualElement {
    private const string Path = "UI/Images/Buttons/button-game";
    private readonly GameSkin _skin;
    private readonly Label _label;
    private bool _selected;
    private bool _hover;
    private Color _tint = GameSkin.ButtonFill;
    private Color _hoverTint = GameSkin.ButtonHover;

    public GameButton(GameSkin skin, string text, Action onClick, bool selected) {
      _skin = skin;
      style.flexDirection = FlexDirection.Row;
      style.alignItems = Align.Center;
      style.justifyContent = Justify.Center;
      style.flexShrink = 0;
      style.height = 24;
      GameSkin.Padding(this, 0, 9);
      _label = GameSkin.Text(text, 12, true, GameSkin.ButtonText);
      _label.style.unityTextAlign = TextAnchor.MiddleCenter;
      _label.pickingMode = PickingMode.Ignore;
      Add(_label);
      _selected = selected;
      if (onClick != null) this.AddManipulator(new Clickable(() => {
        skin.ClickSound();
        onClick();
      }));
      RegisterCallback<PointerEnterEvent>(_ => { _hover = true; Paint(); });
      RegisterCallback<PointerLeaveEvent>(_ => { _hover = false; Paint(); });
      Paint();
    }

    public string Text {
      get => _label.text;
      set { if (_label.text != value) _label.text = value; }
    }

    public bool Selected {
      get => _selected;
      set { if (_selected == value) return; _selected = value; Paint(); }
    }

    /// <summary>Amber (an action that changes something) or the default dark wood.</summary>
    public bool Amber {
      set {
        var tint = value ? GameSkin.Amber : GameSkin.ButtonFill;
        if (_tint == tint) return;
        _tint = tint;
        _hoverTint = value ? GameSkin.AmberHover : GameSkin.ButtonHover;
        // Dark text on amber in the flat themes; the game theme's darkened image keeps light text readable.
        _label.style.color = value && !GameSkin.Images ? new Color(0.12f, 0.10f, 0.08f) : GameSkin.ButtonText;
        Paint();
      }
    }

    public GameButton Small() {
      style.height = 22;
      GameSkin.Padding(this, 0, 7);
      _label.style.fontSize = 11;
      return this;
    }

    private void Paint() {
      if (!GameSkin.Images) {
        style.backgroundImage = new StyleBackground();
        style.backgroundColor = _selected ? GameSkin.ButtonSelected : _hover ? _hoverTint : _tint;
        GameSkin.Rimmed(this, _selected ? GameSkin.Good : GameSkin.Rim, 1, 3);
        return;
      }
      _skin.Nine(this, _selected ? Path + "-active" : Path, 14);
      if (!_selected) style.unityBackgroundImageTintColor = _hover ? _hoverTint : _tint;
    }
  }
}
