using System.Collections.Generic;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>An upward jet out of a flat roof, in grid cells (bounds inclusive): a wind tunnel's.</summary>
  public struct UpJet {
    /// <summary>The cells over the roof the air goes up through.</summary>
    public int X0, Y0, X1, Y1;

    /// <summary>Index of the z face the jet leaves by: the face between cell Face - 1 (the building) and Face (open air).</summary>
    public int Face;

    /// <summary>Flow up through each face (average-wind units).</summary>
    public float Speed;
  }

  /// <summary>
  /// An upward jet as pinned z faces, added to the fans' (FanPins): the same air as a fan makes, out of a roof
  /// instead of a side. Each face with open air above it is pinned at the jet's speed; the cell below is the
  /// building (solid), so, like a fan set into a wall, the air comes from nowhere and the balance of sealed
  /// spaces (PinBalance) treats it like any other pin. A face already pinned keeps its pin.
  /// </summary>
  public static class UpJetPins {

    public static void Add(WindGrid g, IReadOnlyList<UpJet> jets, List<FacePin> pins) {
      if (jets.Count == 0) {
        return;
      }
      var taken = new HashSet<(uint, uint)>();
      foreach (var p in pins) {
        taken.Add((p.Axis, p.Face));
      }
      foreach (var jet in jets) {
        if (jet.Speed <= 0f || jet.Face < 1 || jet.Face >= g.Nz) {
          continue;
        }
        for (var cy = jet.Y0; cy <= jet.Y1; cy++) {
          for (var cx = jet.X0; cx <= jet.X1; cx++) {
            if (cx < 0 || cy < 0 || cx >= g.Nx || cy >= g.Ny || !g.IsOpenCell(cx, cy, jet.Face)) {
              continue;
            }
            var face = (uint) g.FaceZ(cx, cy, jet.Face);
            if (taken.Add((2u, face))) {
              pins.Add(new FacePin { Axis = 2u, Face = face, Flow = jet.Speed });
            }
          }
        }
      }
    }
  }
}
