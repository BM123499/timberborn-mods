using BeaverLogic.Core.Blocks;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverLogic.UI {

  /// <summary>The carved-wood look of the blocks (colours and small builders), as on the design canvas.</summary>
  internal static class Wood {
    public static readonly Color Board = Hex(0x2b2219);
    public static readonly Color Panel = Hex(0x33271c);
    public static readonly Color Header = Hex(0x3a2c1f);
    public static readonly Color Edge = Hex(0x1d160f);
    public static readonly Color Cream = Hex(0xf6ecd6);
    public static readonly Color Ink = Hex(0x2b1d10);
    public static readonly Color Muted = Hex(0xd8c39b);
    public static readonly Color MutedInk = Hex(0x6b4f30);
    public static readonly Color Tag = Hex(0xe2c79a);
    public static readonly Color Gold = Hex(0xc9a66b);
    public static readonly Color Root = Hex(0x8a4b22);
    public static readonly Color All = Hex(0x6e5530);
    public static readonly Color Any = Hex(0x3f5f72);
    public static readonly Color None = Hex(0x7a3a32);
    public static readonly Color True = Hex(0x5fae55);
    public static readonly Color False = Hex(0xc0503a);
    public static readonly Color Reason = Hex(0xe0705a);
    public static readonly Color Off = Hex(0x7a2f22);
    public static readonly Color On = Hex(0x4f6b4a);

    public static Color Of(GroupKind kind) => kind switch {
      GroupKind.All => All,
      GroupKind.Any => Any,
      _ => None,
    };

    public static Color Hex(int rgb) => new(((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f);

    public static void Border(VisualElement e, float width, Color color, float radius) {
      e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = width;
      e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = color;
      Radius(e, radius);
    }

    public static void Radius(VisualElement e, float radius) {
      e.style.borderTopLeftRadius = e.style.borderTopRightRadius =
          e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = radius;
    }

    public static void Padding(VisualElement e, float vertical, float horizontal) {
      e.style.paddingTop = e.style.paddingBottom = vertical;
      e.style.paddingLeft = e.style.paddingRight = horizontal;
    }

    public static VisualElement Row(float gap = 6) {
      var row = new VisualElement();
      row.style.flexDirection = FlexDirection.Row;
      row.style.alignItems = Align.Center;
      row.style.flexWrap = Wrap.Wrap;
      row.userData = gap;
      return row;
    }

    public static VisualElement Column() {
      var column = new VisualElement();
      column.style.flexDirection = FlexDirection.Column;
      return column;
    }

    /// <summary>Adds <paramref name="child"/> with the parent row's gap before it (UI Toolkit has no gap).</summary>
    public static T Add<T>(VisualElement parent, T child) where T : VisualElement {
      if (parent.childCount > 0) {
        var gap = parent.userData is float g ? g : 6f;
        if (parent.style.flexDirection.value == FlexDirection.Row) {
          child.style.marginLeft = gap;
        } else {
          child.style.marginTop = gap;
        }
      }
      parent.Add(child);
      return child;
    }

    public static Label Text(string text, Color color, int size = 14, bool bold = false) {
      var label = new Label(text);
      label.style.color = color;
      label.style.fontSize = size;
      label.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
      label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
      label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
      label.style.whiteSpace = WhiteSpace.Normal;
      return label;
    }

    public static VisualElement Dot(bool? value) {
      var dot = new VisualElement();
      dot.style.width = dot.style.height = 12;
      dot.style.flexShrink = 0;
      Border(dot, 2, Edge, 6);
      dot.style.backgroundColor = value switch {
        true => True,
        false => False,
        _ => Muted,
      };
      return dot;
    }

    /// <summary>A flat wooden button (the game's own button classes need its stylesheets).</summary>
    public static Button Button(string text, System.Action onClick, Color background, Color color, int size = 13) {
      var button = new Button(onClick) { text = text };
      button.style.backgroundColor = background;
      button.style.color = color;
      button.style.fontSize = size;
      button.style.unityFontStyleAndWeight = FontStyle.Bold;
      button.style.marginLeft = button.style.marginRight = button.style.marginTop = button.style.marginBottom = 0;
      Padding(button, 4, 10);
      Border(button, 2, Edge, 5);
      return button;
    }
  }
}
