using System;

namespace TimberReload.Core
{
    public static class DragRules
    {
        /// <summary>Whether a press that moved this far was a drag rather than a click.</summary>
        public static bool IsDrag(float x, float y) => x * x + y * y > 16;

        /// <summary>
        /// How far the panel may be moved along one axis so that what spans <paramref name="size"/> from <paramref name="start"/> when not
        /// moved, stays within <paramref name="room"/>.
        /// </summary>
        public static float Clamp(float offset, float start, float size, float room) =>
            Math.Max(-start, Math.Min(offset, room - start - size));
    }
}
