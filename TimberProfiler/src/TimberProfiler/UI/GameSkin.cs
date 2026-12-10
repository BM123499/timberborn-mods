using System;
using System.Collections.Generic;
using Timberborn.AssetSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberProfiler.UI {
  /// <summary>
  /// The game's look for UI built in code (after Beaver Logic's skin): the game's stylesheets and text classes, and
  /// its images drawn as nine-slice backgrounds (boxes, buttons, input fields). The game's button class is internal,
  /// so buttons are its images on plain elements. Every colour of the panel is here, so other themes can be added.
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

    public static readonly Color Ink = new(0.97f, 0.93f, 0.84f);
    public static readonly Color Muted = new(0.80f, 0.72f, 0.56f);
    /// <summary>The game's yellow: warnings and the selected row.</summary>
    public static readonly Color Highlight = new(0.96f, 0.78f, 0.31f);
    public static readonly Color Good = new(0.64f, 0.84f, 0.42f);
    public static readonly Color Bad = new(0.95f, 0.50f, 0.36f);
    /// <summary>The game's tan rim colour; also the game's share in bars.</summary>
    public static readonly Color Rim = new(0.78f, 0.66f, 0.42f);
    public static readonly Color Track = new(0f, 0f, 0f, 0.32f);
    public static readonly Color GroupRow = new(0f, 0f, 0f, 0.30f);
    public static readonly Color StripeRow = new(1f, 1f, 1f, 0.05f);
    public static readonly Color32 GraphBack = new(36, 28, 17, 255);
    public static readonly Color32 GraphLine = new(120, 104, 78, 255);
    public static readonly Color DarkWood = new(0.42f, 0.36f, 0.3f);
    public static readonly Color DarkWoodHover = new(0.55f, 0.48f, 0.4f);
    public static readonly Color Amber = new(1f, 0.6f, 0.22f);
    public static readonly Color AmberHover = new(1f, 0.74f, 0.4f);

    private readonly IAssetLoader _assets;
    private readonly Dictionary<string, Texture2D> _images = new();

    public GameSkin(IAssetLoader assets) {
      _assets = assets;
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

    /// <summary>Dark brown with a tan rim: the window.</summary>
    public void BrownBox(VisualElement e) => Nine(e, Backgrounds + "bg-square-3", 10);

    /// <summary>Dark green with a tan rim: cards.</summary>
    public void GreenBox(VisualElement e) => Nine(e, Backgrounds + "bg-square-1", 10);

    public void Input(VisualElement e) => Nine(e, Backgrounds + "bg-input", 8);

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

  /// <summary>The game's tan button, made of its images, darkened for light text; green while selected.</summary>
  public sealed class GameButton : VisualElement {
    private const string Path = "UI/Images/Buttons/button-game";
    private readonly GameSkin _skin;
    private readonly Label _label;
    private bool _selected;
    private bool _hover;
    private Color _tint = GameSkin.DarkWood;
    private Color _hoverTint = GameSkin.DarkWoodHover;

    public GameButton(GameSkin skin, string text, Action onClick, bool selected) {
      _skin = skin;
      style.flexDirection = FlexDirection.Row;
      style.alignItems = Align.Center;
      style.justifyContent = Justify.Center;
      style.flexShrink = 0;
      style.height = 24;
      GameSkin.Padding(this, 0, 9);
      _label = GameSkin.Text(text, 12, true);
      _label.style.unityTextAlign = TextAnchor.MiddleCenter;
      _label.pickingMode = PickingMode.Ignore;
      Add(_label);
      _selected = selected;
      if (onClick != null) this.AddManipulator(new Clickable(onClick));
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
        var tint = value ? GameSkin.Amber : GameSkin.DarkWood;
        if (_tint == tint) return;
        _tint = tint;
        _hoverTint = value ? GameSkin.AmberHover : GameSkin.DarkWoodHover;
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
      _skin.Nine(this, _selected ? Path + "-active" : Path, 14);
      if (!_selected) style.unityBackgroundImageTintColor = _hover ? _hoverTint : _tint;
    }
  }
}
