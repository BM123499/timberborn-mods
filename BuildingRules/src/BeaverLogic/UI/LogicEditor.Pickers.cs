using System;
using System.Collections.Generic;
using System.Linq;
using Timberborn.CoreUI;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverLogic.UI {

  public partial class LogicEditor {
    // ---------------------------------------------------------------- picker

    private static VisualElement Icon(Sprite sprite) {
      if (sprite == null) {
        return null;
      }
      var image = new Image { sprite = sprite };
      image.style.width = image.style.height = 24;
      return image;
    }

    /// <summary>At most this many choices open as a dropdown; more (or choices under headings) open the picker window.</summary>
    private const int DropdownMax = 5;

    /// <summary>
    /// A button showing a value with "▾": a click opens its choices, as a dropdown under it when there are a few, else
    /// in the picker window titled <paramref name="title"/>.
    /// </summary>
    private GameButton Choice(string text, string title, Func<IEnumerable<(string, VisualElement, Action)>> choices,
                              bool amber = false) {
      GameButton button = null;
      void Open() => OpenChoices(button, title ?? text, choices());
      button = (amber ? _skin.Action(text + " ▾", Open) : _skin.Button(text + " ▾", Open)).Compact();
      return button;
    }

    private void OpenChoices(VisualElement anchor, string title, IEnumerable<(string Label, VisualElement Icon, Action Pick)> choices) {
      var list = choices.ToList();
      var headed = list.Any(c => c.Pick == null && c.Label.Length > 0);
      if (headed || list.Count(c => c.Pick != null) > DropdownMax) {
        OpenPicker(title, list);
      } else {
        OpenDropdown(anchor, list);
      }
    }

    /// <summary>
    /// A list of choices just under <paramref name="anchor"/> (above it when there is no room below); a click outside
    /// or Escape closes it. A choice with no action is a separator.
    /// </summary>
    private void OpenDropdown(VisualElement anchor, List<(string Label, VisualElement Icon, Action Pick)> choices) {
      ClosePicker();
      var layer = new VisualElement();
      _picker = layer;
      layer.style.position = Position.Absolute;
      layer.style.left = layer.style.right = layer.style.top = layer.style.bottom = 0;
      layer.RegisterCallback<PointerDownEvent>(e => {
        if (e.target == layer) {
          ClosePicker();
        }
      });

      var list = new VisualElement();
      list.style.position = Position.Absolute;
      list.style.visibility = Visibility.Hidden;
      _skin.BrownBox(list);
      Skin.Rimmed(list, Skin.Rim, 1, 4);
      Skin.Padding(list, 3, 3);
      layer.Add(list);
      foreach (var (label, icon, pick) in choices) {
        if (pick == null) {
          var line = new VisualElement();
          line.style.height = 1;
          line.style.marginTop = line.style.marginBottom = 3;
          line.style.backgroundColor = new Color(Skin.Rim.r, Skin.Rim.g, Skin.Rim.b, 0.5f);
          list.Add(line);
          continue;
        }
        var p = pick;
        var item = _skin.Button(label, () => {
          p();
          ClosePicker();
          Render();
        }).Compact();
        item.style.justifyContent = Justify.FlexStart;
        item.style.marginBottom = 2;
        item.Label.style.unityTextAlign = TextAnchor.MiddleLeft;
        if (icon != null) {
          item.SetIcon(icon);
        }
        list.Add(item);
      }

      // Placed once both are laid out: under the anchor, at least as wide, kept inside the window.
      void Place(GeometryChangedEvent _) {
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
      }
      list.RegisterCallback<GeometryChangedEvent>(Place);
      _root.Add(layer);
    }

    /// <summary>
    /// The picker window. With <paramref name="accept"/> (the icon maker, whose picks apply at once and keep it open):
    /// an Accept button under the list closes it, in place of the ✕.
    /// </summary>
    private const int RibbonHeight = 60;

    private void OpenPicker(string title, IEnumerable<(string Label, VisualElement Icon, Action Pick)> choices,
                            string accept = null) {
      ClosePicker();
      var allChoices = choices.ToList();
      _picker = new VisualElement();
      _picker.style.position = Position.Absolute;
      _picker.style.left = _picker.style.right = _picker.style.top = _picker.style.bottom = 0;
      _picker.style.backgroundColor = new Color(0, 0, 0, 0.45f);
      _picker.style.alignItems = Align.Center;
      _picker.style.justifyContent = Justify.Center;
      _picker.style.paddingTop = 36;
      _picker.RegisterCallback<PointerDownEvent>(e => {
        if (e.target == _picker) {
          ClosePicker();
        }
      });

      var box = Layout.Column();
      // PickerColumns columns of 176 + 6 margin, the frame's padding, and the scroll bar.
      box.style.width = PickerColumns * 182 + 2 * 26 + 24;
      // Short enough that the title ribbon, above the frame, stays inside the editor window.
      box.style.maxHeight = 520;
      _skin.Dialog(box);
      Skin.Padding(box, 22, 26);
      _picker.Add(box);
      // The title on the game's header ribbon, centred on the frame's top edge like the game's panels; ✕ closes.
      var head = Layout.Add(box, new VisualElement());
      head.style.flexDirection = FlexDirection.Row;
      head.style.justifyContent = Justify.Center;
      // The ribbon's image has 30 px top and bottom edges: shorter than 60 px it is squeezed into a strip. Its
      // middle sits on the frame's top edge (the frame's padding is 22).
      head.style.marginTop = -22 - RibbonHeight / 2;
      var ribbon = Layout.Add(head, new VisualElement());
      _skin.Ribbon(ribbon);
      Skin.Padding(ribbon, 0, 60);
      ribbon.style.minHeight = RibbonHeight;
      ribbon.style.justifyContent = Justify.Center;
      ribbon.Add(Skin.Text(title, Skin.Title, Skin.Bold));
      // The game's own close button (its "close-button" class, from the stylesheets Skin attaches), on the frame's
      // top right corner like the game's windows.
      var close = new Button(() => {
        _skin.ClickSound();
        ClosePicker();
      });
      close.AddToClassList("close-button");
      close.style.position = Position.Absolute;
      close.style.top = -6;
      close.style.right = -6;
      var scroll = new ScrollView(ScrollViewMode.Vertical);
      scroll.AddToClassList("game-scroll-view");
      scroll.style.marginTop = 16;
      Skin.ThinScroller(scroll, ScrollerWidth);
      var grid = new VisualElement();
      var search = new TextField(_text.T("Picker.Search"));
      search.style.marginTop = 12;
      search.style.minHeight = 26;
      search.tooltip = _text.T("Picker.Search");
      search.RegisterValueChangedCallback(e => ShowChoices(e.newValue));
      box.Add(search);
      box.Add(scroll);
      if (accept != null) {
        var footer = Layout.Add(box, Layout.Row(0));
        footer.style.justifyContent = Justify.FlexEnd;
        footer.style.marginTop = 10;
        Layout.Add(footer, _skin.Button(accept, ClosePicker, selected: true));
      } else {
        // Added last: drawn over the list and first to get the clicks.
        box.Add(close);
      }
      grid.style.flexDirection = FlexDirection.Row;
      grid.style.flexWrap = Wrap.Wrap;
      scroll.Add(grid);
      ShowChoices("");
      _root.Add(_picker);

      void ShowChoices(string query) {
        grid.Clear();
        var searching = !string.IsNullOrWhiteSpace(query);
        foreach (var (label, icon, pick) in allChoices) {
        if (searching && (pick == null || label.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0)) {
          continue;
        }
        if (pick == null) {
          var caption = Caption(label);
          caption.style.width = Length.Percent(100);
          caption.style.marginBottom = 6;
          grid.Add(caption);
          continue;
        }
        var p = pick;
        var selected = label.Length > 0 && label[0] == SelectedMark;
        var item = _skin.Button(selected ? label.Substring(1) : label, () => {
          p();
          ClosePicker();
          Render();
        }, selected);
        item.style.width = 176;
        item.style.minHeight = 34;
        item.style.justifyContent = Justify.FlexStart;
        item.style.marginRight = item.style.marginBottom = 6;
        item.Label.style.whiteSpace = WhiteSpace.Normal;
        item.Label.style.flexShrink = 1;
        item.Label.style.unityTextAlign = TextAnchor.MiddleLeft;
        if (icon != null) {
          item.SetIcon(icon);
        }
        grid.Add(item);
      }
      }
    }

    private void ClosePicker() {
      _picker?.RemoveFromHierarchy();
      _picker = null;
    }

  }
}
