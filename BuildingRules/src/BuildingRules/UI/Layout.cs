using UnityEngine.UIElements;

namespace BuildingRules.UI {

  /// <summary>Rows and columns with a gap between children (UI Toolkit has no gap). The look is <see cref="Skin"/>.</summary>
  internal static class Layout {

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

    /// <summary>Adds <paramref name="child"/> with the parent's gap before it.</summary>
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
  }
}
