using System;
using System.Collections.Generic;
using TimberReload.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberReload.Game
{
    /// <summary>
    /// Moves the panel and its ribbon together, and remembers where they were left. Each is held wholly inside the
    /// screen without changing that place, so the small ribbon can sit where the panel wouldn't fit.
    /// </summary>
    internal sealed class PanelDrag
    {
        private const string KeyX = "TimberReload.PanelX";
        private const string KeyY = "TimberReload.PanelY";

        private sealed class Part
        {
            public VisualElement Moved;
            public VisualElement[] Outline;
            public Vector2 Shift;
        }

        private readonly VisualElement _screen;
        private readonly List<Part> _parts = new List<Part>();
        private Vector2 _place = new Vector2(PlayerPrefs.GetFloat(KeyX), PlayerPrefs.GetFloat(KeyY));
        private Vector2 _grabbedAt;
        private Vector2 _shiftThen;
        private bool _dragged;

        public PanelDrag(VisualElement screen)
        {
            _screen = screen;
            screen.RegisterCallback<GeometryChangedEvent>(_ => Refresh());
        }

        /// <summary>
        /// <paramref name="moved"/> follows the drag, is taken by <paramref name="handle"/>, and must keep
        /// <paramref name="outline"/> on the screen.
        /// </summary>
        public void Add(VisualElement moved, VisualElement handle, Action clicked, params VisualElement[] outline)
        {
            var part = new Part { Moved = moved, Outline = outline };
            _parts.Add(part);
            handle.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0)
                {
                    return;
                }

                _grabbedAt = e.position;
                _shiftThen = part.Shift;
                _dragged = false;
                handle.CapturePointer(e.pointerId);
                e.StopPropagation();
            });
            handle.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!handle.HasPointerCapture(e.pointerId))
                {
                    return;
                }

                var by = (Vector2)e.position - _grabbedAt;
                _dragged |= DragRules.IsDrag(by.x, by.y);
                if (_dragged)
                {
                    // Where it could actually go, so dragging back from an edge answers at once.
                    _place = Inside(part, _shiftThen + by);
                    Refresh();
                }
            });
            handle.RegisterCallback<PointerUpEvent>(e =>
            {
                if (!handle.HasPointerCapture(e.pointerId))
                {
                    return;
                }

                handle.ReleasePointer(e.pointerId);
                if (!_dragged)
                {
                    clicked?.Invoke();
                    return;
                }

                PlayerPrefs.SetFloat(KeyX, _place.x);
                PlayerPrefs.SetFloat(KeyY, _place.y);
                PlayerPrefs.Save();
            });
            // Opening a card, or showing a part, changes what has to fit.
            foreach (var element in outline)
            {
                element.RegisterCallback<GeometryChangedEvent>(_ => Refresh());
            }
        }

        public void Refresh()
        {
            foreach (var part in _parts)
            {
                part.Shift = Inside(part, _place);
                part.Moved.style.translate = new Translate(part.Shift.x, part.Shift.y);
            }
        }

        // Measured from the layout, which leaves the shift out.
        private Vector2 Inside(Part part, Vector2 shift)
        {
            var room = _screen.layout.size;
            float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
            foreach (var element in part.Outline)
            {
                var size = element.layout.size;
                // Hidden or not laid out yet: there is nothing to measure.
                if (!(size.x > 0) || !(room.x > 0))
                {
                    return shift;
                }

                var at = Vector2.zero;
                for (var e = element; e != null && e != _screen; e = e.parent)
                {
                    at += e.layout.position;
                }

                left = Mathf.Min(left, at.x);
                top = Mathf.Min(top, at.y);
                right = Mathf.Max(right, at.x + size.x);
                bottom = Mathf.Max(bottom, at.y + size.y);
            }

            return new Vector2(DragRules.Clamp(shift.x, left, right - left, room.x),
                DragRules.Clamp(shift.y, top, bottom - top, room.y));
        }
    }
}
