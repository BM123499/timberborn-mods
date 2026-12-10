using System;
using UnityEngine.UIElements;

namespace TimberProfiler.UI {
  /// <summary>
  /// Refills a list's children in order, reusing each child of the same kind: the list is never emptied, so its
  /// scroll view keeps its height and scroll position while the panel refreshes.
  /// </summary>
  internal sealed class ElementPool {
    private readonly VisualElement _parent;
    private int _cursor;

    public ElementPool(VisualElement parent) {
      _parent = parent;
    }

    public int Count => _cursor;

    public void Begin() => _cursor = 0;

    public T Take<T>(string kind, Func<T> make) where T : VisualElement {
      if (_cursor < _parent.childCount) {
        var existing = _parent[_cursor];
        if (existing.userData as string == kind && existing is T reused) {
          _cursor++;
          return reused;
        }
        while (_parent.childCount > _cursor) _parent.RemoveAt(_parent.childCount - 1);
      }
      var element = make();
      element.userData = kind;
      _parent.Add(element);
      _cursor++;
      return element;
    }

    /// <summary>Removes the children not taken since <see cref="Begin"/>.</summary>
    public void End() {
      while (_parent.childCount > _cursor) _parent.RemoveAt(_parent.childCount - 1);
    }
  }
}
