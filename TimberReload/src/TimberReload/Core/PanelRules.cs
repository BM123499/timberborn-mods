using System.Collections.Generic;
using System.Linq;

namespace TimberReload.Core
{
    public static class PanelRules
    {
        /// <summary>
        /// Whether the game's input is paused for the panel. A button already held when the pointer arrives belongs to
        /// a drag on the map, which needs to see its release.
        /// </summary>
        public static bool Blocks(bool pointerOver, bool buttonHeld, bool blocking) =>
            pointerOver && (blocking || !buttonHeld);

        public static List<string> ReasonLines(IEnumerable<(string Mod, IReadOnlyList<string> Reasons)> changes,
            int limit) =>
            changes.SelectMany(c => c.Reasons.Select(r => $"{c.Mod}: {r}")).Take(limit).ToList();
    }
}
