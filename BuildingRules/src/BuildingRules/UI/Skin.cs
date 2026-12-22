using System;
using System.Collections.Generic;
using BuildingRules.Core.Blocks;
using Timberborn.AssetSystem;
using Timberborn.TooltipSystem;
using Timberborn.UISound;
using UnityEngine;
using UnityEngine.UIElements;

namespace BuildingRules.UI {

  /// <summary>
  /// The game's look for UI built in code: its stylesheets (fonts, text colours, toggles, scroll bars, through the
  /// game's own classes) and its images drawn as nine-slice backgrounds (boxes, buttons, + / −, ✕, lights).
  /// The game's nine-slice button class is internal, so buttons are its images on plain elements.
  /// Images and stylesheets are the game's resources (UI/Images/…, UI/Views/…).
  /// </summary>
  public class Skin {

    private static readonly string[] StyleSheets = {
        "UI/Views/Core/CoreStyle",
        "UI/Views/Common/CommonStyle",
        "UI/Views/Common/CommonMiscStyle",
        "UI/Views/Common/EntityPanel/EntityPanelCommonStyle",
        "UI/Views/Game/GameStyle",
    };

    private const string Backgrounds = "UI/Images/Backgrounds/";
    private const string Buttons = "UI/Images/Buttons/";

    // Text classes of the game (CommonStyle / CoreStyle).
    public const string Title = "game-text-title";
    public const string Heading = "game-text-heading";
    public const string Normal = "game-text-normal";
    public const string Small = "game-text-small";
    public const string Big = "game-text-big";
    public const string Bold = "text--bold";
    public const string Yellow = "text--yellow";
    public const string Dark = "game-text--black";

    /// <summary>The game's yellow, for the block that decided and the row that matched.</summary>
    public static readonly Color Highlight = new(0.96f, 0.78f, 0.31f);

    /// <summary>Darkens the game's tan wood and parchment so white text reads on them.</summary>
    public static readonly Color DarkWood = new(0.42f, 0.36f, 0.3f);

    /// <summary>The same, lighter, under the pointer.</summary>
    public static readonly Color DarkWoodHover = new(0.55f, 0.48f, 0.4f);

    /// <summary>Actions (what a rule does): the game's button, amber.</summary>
    public static readonly Color Amber = new(1f, 0.6f, 0.22f);

    public static readonly Color AmberHover = new(1f, 0.74f, 0.4f);

    /// <summary>The game's tan rim colour.</summary>
    public static readonly Color Rim = new(0.78f, 0.66f, 0.42f);

    private readonly IAssetLoader _assets;
    private readonly UISoundController _sound;
    private readonly ITooltipRegistrar _tooltips;
    private readonly Dictionary<string, Texture2D> _images = new();

    public Skin(IAssetLoader assets, UISoundController sound, ITooltipRegistrar tooltips) {
      _tooltips = tooltips;
      _assets = assets;
      _sound = sound;
    }

    public void ClickSound() => _sound.PlayClickSound();

    /// <summary>
    /// Shows the game's tooltip over an element. Unity's own <c>tooltip</c> is never drawn in game; it holds the text,
    /// so assigning it later changes what is shown.
    /// </summary>
    public void Tip(VisualElement element, string text) {
      element.tooltip = text;
      _tooltips.RegisterUpdatable(element, () => element.tooltip);
    }

    /// <summary>Adds the game's shared stylesheets to an element built in code.</summary>
    public void AddStyles(VisualElement root) {
      foreach (var path in StyleSheets) {
        var sheet = _assets.LoadSafe<StyleSheet>(path);
        if (sheet != null && !root.styleSheets.Contains(sheet)) {
          root.styleSheets.Add(sheet);
        }
      }
    }

    public Texture2D Image(string path) {
      if (!_images.TryGetValue(path, out var image)) {
        image = _assets.LoadSafe<Texture2D>(path);
        if (image == null) {
          Debug.LogWarning($"[BuildingRules] UI image not found: {path}");
        }
        _images[path] = image;
      }
      return image;
    }

    /// <summary>
    /// Shows a dropdown's <paramref name="list"/> (hidden until then) once laid out: under <paramref name="anchor"/>
    /// (above it when there is no room below), at least as wide, kept inside <paramref name="layer"/>.
    /// </summary>
    public static void PlaceUnder(VisualElement layer, VisualElement list, VisualElement anchor) {
      list.RegisterCallback<GeometryChangedEvent>(_ => {
        var bounds = anchor.worldBound;
        var at = layer.WorldToLocal(bounds.position);
        var size = list.layout.size;
        var room = layer.layout.size;
        if (float.IsNaN(size.x) || float.IsNaN(room.x)) {
          return;
        }
        var top = at.y + bounds.height + 2;
        if (top + size.y > room.y && at.y - size.y - 2 >= 0) {
          top = at.y - size.y - 2;
        }
        list.style.left = Mathf.Clamp(at.x, 0, Mathf.Max(0, room.x - size.x));
        list.style.top = Mathf.Max(0, top);
        list.style.minWidth = bounds.width;
        list.style.visibility = Visibility.Visible;
      });
    }

    /// <summary>A nine-slice background from one of the game's images (scale 0.5: they are drawn at 2x).</summary>
    public void Nine(VisualElement e, string path, int slice, float scale = 0.5f) =>
        Nine(e, path, slice, slice, slice, slice, scale);

    public void Nine(VisualElement e, string path, int left, int top, int right, int bottom, float scale = 0.5f) {
      var image = Image(path);
      if (image == null) {
        return;
      }
      e.style.backgroundImage = new StyleBackground(image);
      e.style.unitySliceLeft = left;
      e.style.unitySliceTop = top;
      e.style.unitySliceRight = right;
      e.style.unitySliceBottom = bottom;
      e.style.unitySliceScale = scale;
      e.style.backgroundColor = Color.clear;
      e.style.unityBackgroundImageTintColor = Color.white;
    }

    // ------------------------------------------------------------------ boxes

    /// <summary>Dark green with a tan rim (a condition tile, a list row).</summary>
    public void GreenBox(VisualElement e) => Nine(e, Backgrounds + "bg-square-1", 10);

    /// <summary>Dark brown with a tan rim (the root block, the tree in the panel).</summary>
    public void BrownBox(VisualElement e) => Nine(e, Backgrounds + "bg-square-3", 10);

    /// <summary>A tan rim, see-through (an empty slot).</summary>
    public void Frame(VisualElement e) => Nine(e, Backgrounds + "bg-square-frame", 10);

    /// <summary>The game's number field background, with a text cursor that shows on it (the default is dark).</summary>
    public void Input(TextField field) {
      Nine(field, Backgrounds + "bg-input", 8);
      // The field copies the style sheet's dark cursor colour over its own every time its styles are applied, so
      // ours goes on after that. The property is deprecated for that style sheet one, which code can't set.
#pragma warning disable CS0618
      field.textSelection.cursorColor = Color.white;
      field.RegisterCallback<CustomStyleResolvedEvent>(_ => field.textSelection.cursorColor = Color.white);
#pragma warning restore CS0618
    }

    /// <summary>The game's dialog frame (the picker).</summary>
    public void Dialog(VisualElement e) => Nine(e, "UI/Images/Core/border_nontransparent", 60);

    /// <summary>The ribbon the game uses for headers, darkened for white text.</summary>
    public void Ribbon(VisualElement e) {
      Nine(e, "UI/Images/Core/header", 60, 30, 60, 30);
      e.style.unityBackgroundImageTintColor = DarkWood;
    }

    /// <summary>
    /// A window's title on the game's header ribbon, centred on the top edge of <paramref name="frame"/>.
    /// </summary>
    public void TitleRibbon(VisualElement frame, string title) {
      var head = new VisualElement();
      head.style.position = Position.Absolute;
      head.style.left = head.style.right = 0;
      head.style.top = -13;
      head.style.flexDirection = FlexDirection.Row;
      head.style.justifyContent = Justify.Center;
      head.pickingMode = PickingMode.Ignore;
      var ribbon = new VisualElement();
      Ribbon(ribbon);
      Padding(ribbon, 0, 60);
      // The ribbon's image has 30 px top and bottom edges: shorter than 60 px it is squeezed into a strip.
      ribbon.style.minHeight = 60;
      ribbon.style.justifyContent = Justify.Center;
      ribbon.Add(Text(title, Title, Bold));
      head.Add(ribbon);
      frame.Add(head);
    }

    /// <summary>The game's ✕ on the top right corner of <paramref name="frame"/>.</summary>
    public void CloseCorner(VisualElement frame, Action onClick) {
      var close = new Button(() => {
        ClickSound();
        onClick();
      });
      close.AddToClassList("close-button");
      close.style.position = Position.Absolute;
      close.style.top = -2;
      close.style.right = -4;
      frame.Add(close);
    }

    /// <summary>A container's textured background: ALL green, ANY blue, NONE red stripes.</summary>
    public void Group(VisualElement e, GroupKind kind) {
      var image = kind switch {
        GroupKind.All => "bg-3",
        GroupKind.Any or GroupKind.AtLeast => "bg-7",
        _ => "bg-6-striped",
      };
      Nine(e, Backgrounds + image, 12);
      Rimmed(e, Rim, 1, 4);
    }

    /// <summary>A status chip: on (green), off (red) or neither (grey-purple).</summary>
    public void Chip(VisualElement e, bool? on) {
      var image = on switch {
        true => "bg-square-large-2",
        false => "bg-square-large-1",
        _ => "bg-square-large-6",
      };
      Nine(e, Backgrounds + image, 14);
    }

    public static void Rimmed(VisualElement e, Color color, float width, float radius) {
      e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = width;
      e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = color;
      e.style.borderTopLeftRadius = e.style.borderTopRightRadius =
          e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = radius;
    }

    /// <summary>A thinner vertical scroll bar than the game's, <paramref name="width"/> px.</summary>
    public static void ThinScroller(ScrollView scroll, float width) {
      var scroller = scroll.verticalScroller;
      scroller.style.width = scroller.style.minWidth = scroller.style.maxWidth = width;
      // The bar's track and handle fill it (the game's sheet sizes them for its own width).
      foreach (var part in new[] { scroller.slider, scroller.slider.Q("unity-tracker"), scroller.slider.Q("unity-dragger") }) {
        if (part != null) {
          part.style.width = Length.Percent(100);
          part.style.minWidth = 0;
          part.style.left = 0;
          part.style.marginLeft = part.style.marginRight = 0;
        }
      }
    }

    public static void Padding(VisualElement e, float vertical, float horizontal) {
      e.style.paddingTop = e.style.paddingBottom = vertical;
      e.style.paddingLeft = e.style.paddingRight = horizontal;
    }

    // ------------------------------------------------------------------ text

    /// <summary>A label styled only by the game's classes (no inline font or colour).</summary>
    public static Label Text(string text, params string[] classes) {
      var label = new Label(text);
      foreach (var c in classes) {
        label.AddToClassList(c);
      }
      label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
      label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
      label.style.whiteSpace = WhiteSpace.Normal;
      return label;
    }

    // ------------------------------------------------------------------ buttons

    /// <summary>The game's button, darkened, with white text; <paramref name="selected"/> draws its green "active" look.</summary>
    public GameButton Button(string text, Action onClick, bool selected = false) =>
        new(this, text, onClick, selected);

    /// <summary>An action chip ("Recipe: Grilled potatoes"): the game's button in amber, white text.</summary>
    public GameButton Action(string text, Action onClick) {
      var button = new GameButton(this, text, onClick, false) { Tint = Amber, HoverTint = AmberHover };
      return button;
    }

    /// <summary>An image button with its hover image (+, −, ✕, arrows), <paramref name="size"/> px square.</summary>
    public VisualElement Icon(string name, float size, Action<EventBase> onClick, bool bare = false) {
      var normal = Image(Buttons + name);
      var hover = Image(Buttons + name + "-hover") ?? normal;
      var icon = new VisualElement();
      icon.style.width = icon.style.height = size;
      icon.style.flexShrink = 0;
      icon.style.backgroundImage = new StyleBackground(normal);
      icon.RegisterCallback<PointerEnterEvent>(_ => icon.style.backgroundImage = new StyleBackground(hover));
      icon.RegisterCallback<PointerLeaveEvent>(_ => icon.style.backgroundImage = new StyleBackground(normal));
      icon.RegisterCallback<ClickEvent>(e => {
        ClickSound();
        onClick(e);
        e.StopPropagation();
      });
      return icon;
    }

    public VisualElement Plus(float size, Action<bool> onClick) => Icon("plus", size, e => onClick(Shift(e)));

    public VisualElement Minus(float size, Action<bool> onClick) => Icon("minus", size, e => onClick(Shift(e)));

    /// <summary>The ✕ is faint until the pointer is over it, so rows don't look crowded with close buttons.</summary>
    public VisualElement Cross(float size, Action onClick) {
      var cross = Icon("cross-bare", size, _ => onClick());
      cross.style.opacity = 0.5f;
      cross.RegisterCallback<PointerEnterEvent>(_ => cross.style.opacity = 1f);
      cross.RegisterCallback<PointerLeaveEvent>(_ => cross.style.opacity = 0.5f);
      return cross;
    }

    public VisualElement Up(float size, Action onClick) => Icon("arrow-up", size, _ => onClick());

    public VisualElement Down(float size, Action onClick) => Icon("arrow-down", size, _ => onClick());

    private static bool Shift(EventBase e) => e is ClickEvent click && click.shiftKey;

    /// <summary>The game's green checkmark (a rule that sets a setting now), <paramref name="size"/> px square.</summary>
    public VisualElement Checkmark(float size) {
      var mark = new VisualElement();
      mark.style.width = mark.style.height = size;
      mark.style.flexShrink = 0;
      mark.style.backgroundImage = new StyleBackground(Image("UI/Images/Core/success-popup-icon-checkmark"));
      mark.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
      return mark;
    }

    /// <summary>A block's light: the game's round lamp, lit when true, dark when false, faded when unknown.</summary>
    public VisualElement Light(bool? value, float size = 16) {
      var light = new VisualElement();
      light.style.width = light.style.height = size;
      light.style.flexShrink = 0;
      light.style.backgroundImage = new StyleBackground(Image(Buttons + (value == true ? "circle-on" : "circle-off")));
      light.style.opacity = value.HasValue ? 1f : 0.45f;
      if (value == false) {
        light.style.unityBackgroundImageTintColor = new Color(1f, 0.55f, 0.5f);
      }
      return light;
    }
  }

  /// <summary>The game's tan button, made of its images (the game's own button class is internal).</summary>
  public class GameButton : VisualElement {
    private const string Path = "UI/Images/Buttons/button-game";

    private readonly Skin _skin;
    private readonly Label _label;
    private bool _selected;
    private Color _tint = Skin.DarkWood;
    private Color _hoverTint = Skin.DarkWoodHover;

    public GameButton(Skin skin, string text, Action onClick, bool selected) {
      _skin = skin;
      style.flexDirection = FlexDirection.Row;
      style.alignItems = Align.Center;
      style.justifyContent = Justify.Center;
      style.flexShrink = 0;
      style.minHeight = 24;
      Skin.Padding(this, 3, 10);
      _label = Skin.Text(text, Skin.Normal, Skin.Bold);
      _label.style.whiteSpace = WhiteSpace.NoWrap;
      _label.style.unityTextAlign = TextAnchor.MiddleCenter;
      Add(_label);
      Selected = selected;
      if (onClick != null) {
        this.AddManipulator(new Clickable(() => {
          skin.ClickSound();
          onClick();
        }));
      }
      RegisterCallback<PointerEnterEvent>(_ => Paint(true));
      RegisterCallback<PointerLeaveEvent>(_ => Paint(false));
    }

    public string Text {
      get => _label.text;
      set => _label.text = value;
    }

    public Label Label => _label;

    /// <summary>A smaller button (dropdowns and their lists): 22 px tall, tighter sides.</summary>
    public GameButton Compact() {
      style.minHeight = 22;
      Skin.Padding(this, 2, 8);
      return this;
    }

    /// <summary>The colour the button's image is tinted (not selected).</summary>
    public Color Tint {
      get => _tint;
      set {
        _tint = value;
        Paint(false);
      }
    }

    public Color HoverTint {
      get => _hoverTint;
      set {
        _hoverTint = value;
        Paint(false);
      }
    }

    public bool Selected {
      get => _selected;
      set {
        _selected = value;
        Paint(false);
      }
    }

    /// <summary>An icon before the text (goods).</summary>
    public void SetIcon(Sprite sprite, float size) {
      var image = new Image { sprite = sprite };
      image.style.width = image.style.height = size;
      SetIcon(image);
    }

    /// <summary>An element before the text (nothing when null).</summary>
    public void SetIcon(VisualElement icon) {
      if (icon == null) {
        return;
      }
      icon.style.flexShrink = 0;
      icon.style.marginRight = 5;
      icon.pickingMode = PickingMode.Ignore;
      Insert(0, icon);
    }

    private void Paint(bool hover) {
      var image = _selected ? Path + "-active" : Path;
      _skin.Nine(this, image, 14);
      if (!_selected) {
        style.unityBackgroundImageTintColor = hover && enabledSelf ? _hoverTint : _tint;
      }
      style.opacity = enabledSelf ? 1f : 0.5f;
    }

    public new void SetEnabled(bool enabled) {
      base.SetEnabled(enabled);
      Paint(false);
    }
  }
}
