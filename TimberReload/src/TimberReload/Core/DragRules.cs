using System;

namespace TimberReload.Core
{
    public static class DragRules
    {
        /// <summary>
        /// How far the panel may be moved along one axis so that its handle, at <paramref name="start"/> when not
        /// moved, stays within <paramref name="room"/>.
        /// </summary>
        public static float Clamp(float offset, float start, float size, float room) =>
            Math.Max(-start, Math.Min(offset, room - start - size));
    }
}
