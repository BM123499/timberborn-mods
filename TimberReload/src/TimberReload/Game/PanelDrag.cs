using TimberReload.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberReload.Game
{
    /// <summary>Moves the panel by its title, and remembers where it was left.</summary>
    internal sealed class PanelDrag
    {
        private const string KeyX = "TimberReload.PanelX";
        private const string KeyY = "TimberReload.PanelY";

        private readonly VisualElement _handle;
        private readonly VisualElement _screen;
        private readonly VisualElement[] _moved;
        private Vector2 _offset = new Vector2(PlayerPrefs.GetFloat(KeyX), PlayerPrefs.GetFloat(KeyY));
        private Vector2 _grabbedAt;
        private Vector2 _offsetThen;

        public PanelDrag(VisualElement handle, VisualElement screen, params VisualElement[] moved)
        {
            _handle = handle;
            _screen = screen;
            _moved = moved;
            handle.RegisterCallback<PointerDownEvent>(Grab);
            handle.RegisterCallback<PointerMoveEvent>(Move);
            handle.RegisterCallback<PointerUpEvent>(Drop);
            // The screen may be smaller than where it was left.
            handle.RegisterCallback<GeometryChangedEvent>(_ => Apply(_offset));
            Translate();
        }

        private void Grab(PointerDownEvent e)
        {
            if (e.button != 0)
            {
                return;
            }

            _grabbedAt = e.position;
            _offsetThen = _offset;
            _handle.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        private void Move(PointerMoveEvent e)
        {
            if (_handle.HasPointerCapture(e.pointerId))
            {
                Apply(_offsetThen + ((Vector2)e.position - _grabbedAt));
            }
        }

        private void Drop(PointerUpEvent e)
        {
            if (!_handle.HasPointerCapture(e.pointerId))
            {
                return;
            }

            _handle.ReleasePointer(e.pointerId);
            PlayerPrefs.SetFloat(KeyX, _offset.x);
            PlayerPrefs.SetFloat(KeyY, _offset.y);
            PlayerPrefs.Save();
        }

        private void Apply(Vector2 offset)
        {
            var handle = _handle.worldBound;
            var screen = _screen.worldBound;
            // Not laid out yet: there is nothing to measure.
            if (handle.width > 0 && screen.width > 0)
            {
                offset.x = DragRules.Clamp(offset.x, handle.x - _offset.x - screen.x, handle.width, screen.width);
                offset.y = DragRules.Clamp(offset.y, handle.y - _offset.y - screen.y, handle.height, screen.height);
            }

            _offset = offset;
            Translate();
        }

        private void Translate()
        {
            foreach (var element in _moved)
            {
                element.style.translate = new Translate(_offset.x, _offset.y);
            }
        }
    }
}
