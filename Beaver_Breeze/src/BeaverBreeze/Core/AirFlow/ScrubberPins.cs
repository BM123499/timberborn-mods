using System.Collections.Generic;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>An air scrubber in grid cells (bounds inclusive): the cells its building fills.</summary>
  public struct ScrubberDraw {
    public int Cx, Cy;

    /// <summary>The levels it fills, in cells.</summary>
    public int Z0, Z1;

    /// <summary>Air drawn in through each open side face on each level (average-wind units).</summary>
    public float Speed;
  }

  /// <summary>
  /// An air scrubber as pinned face flows, added to the fans': air is drawn in through each side face that has open
  /// air beyond it (a side blocked by a wall, a building or the map's edge draws nothing) on every level of the
  /// building, and all of it leaves through one pinned face on the roof (flux conserved: the roof face's speed is
  /// the intakes' total, scaled by the face areas). A roof that is blocked draws nothing at all. A face already
  /// pinned keeps its pin. The smog in the scrubber's own cells is removed by SmogService, so what leaves is clean.
  /// </summary>
  public static class ScrubberPins {

    /// <summary>The open cells beside the scrubber it draws air from (one per open side and level).</summary>
    public static void Intakes(WindGrid g, in ScrubberDraw s, List<(int X, int Y, int Z)> cells) {
      cells.Clear();
      if (!Fits(g, s) || !RoofOpen(g, s)) {
        return;
      }
      for (var cz = s.Z0; cz <= s.Z1; cz++) {
        foreach (var (dx, dy) in Sides) {
          if (g.IsOpenCell(s.Cx + dx, s.Cy + dy, cz)) {
            cells.Add((s.Cx + dx, s.Cy + dy, cz));
          }
        }
      }
    }

    private static readonly (int, int)[] Sides = { (-1, 0), (1, 0), (0, -1), (0, 1) };

    private static bool Fits(WindGrid g, in ScrubberDraw s) {
      if (s.Z1 < s.Z0 || s.Z0 < 0) {
        return false;
      }
      for (var cz = s.Z0; cz <= s.Z1; cz++) {
        if (!g.IsOpenCell(s.Cx, s.Cy, cz)) {
          return false;  // its own cells must be air (the building is wind-transparent)
        }
      }
      return true;
    }

    /// <summary>The air above the roof (or the sky, when the building reaches the top of the grid).</summary>
    private static bool RoofOpen(WindGrid g, in ScrubberDraw s) => s.Z1 + 1 >= g.Nz || g.IsOpenCell(s.Cx, s.Cy, s.Z1 + 1);

    public static void Add(WindGrid g, IReadOnlyList<ScrubberDraw> scrubbers, List<FacePin> pins) {
      if (scrubbers.Count == 0) {
        return;
      }
      var taken = new HashSet<(uint, uint)>();
      foreach (var p in pins) {
        taken.Add((p.Axis, p.Face));
      }
      var intakes = new List<(int X, int Y, int Z)>();
      foreach (var s in scrubbers) {
        if (s.Speed <= 0f) {
          continue;
        }
        Intakes(g, s, intakes);
        if (intakes.Count == 0) {
          continue;
        }
        foreach (var (x, y, z) in intakes) {
          var dx = x - s.Cx;
          var dy = y - s.Cy;
          // The face between the neighbour and the scrubber's cell, flowing toward the scrubber.
          var axis = dx != 0 ? 0u : 1u;
          var face = (uint) (dx != 0 ? g.FaceX(dx < 0 ? s.Cx : s.Cx + 1, s.Cy, z)
                                      : g.FaceY(s.Cx, dy < 0 ? s.Cy : s.Cy + 1, z));
          if (taken.Add((axis, face))) {
            pins.Add(new FacePin { Axis = axis, Face = face, Flow = (dx + dy) < 0 ? s.Speed : -s.Speed });
          }
        }
        var up = intakes.Count * s.Speed * g.LayerHeight / g.CellSize;
        var roof = (uint) g.FaceZ(s.Cx, s.Cy, s.Z1 + 1);
        if (taken.Add((2u, roof))) {
          pins.Add(new FacePin { Axis = 2u, Face = roof, Flow = up });
        }
      }
    }
  }
}
