using System;
using System.Collections.Generic;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>One face flow held fixed in the air flow (a fan). Layout matches the GPU struct (12 bytes).</summary>
  public struct FacePin {
    /// <summary>0 = x face, 1 = y face, 2 = z face.</summary>
    public uint Axis;

    /// <summary>Face index (AirFlowSimulation's face layouts).</summary>
    public uint Face;

    /// <summary>Flow through the face, positive along the axis.</summary>
    public float Flow;
  }

  /// <summary>
  /// Turns fans into pinned face flows for the live air flow (the same flow as the wind, in real speeds).
  /// A fan is a duct: on each of its rows and levels, air goes in through its back face and out through its
  /// front face at the same rate (Speed x the normal part of its direction), so the solver pulls air in
  /// behind and pushes a jet out in front; mass is conserved. A slanted fan (blowing up to 45 degrees off its
  /// normal) also pins the sideways face of each cell in front of it, so the jet leaves at its angle.
  /// Rows whose front cell is solid or off the map blow nothing; with a blocked back the fan still blows,
  /// taking its air from nowhere (a wall-mounted fan).
  /// </summary>
  public static class FanPins {

    public static List<FacePin> Build(WindGrid g, IReadOnlyList<FanJet> jets, List<FacePin> into = null) {
      var pins = into ?? new List<FacePin>();
      pins.Clear();
      bool Open(int cx, int cy, int cz) => g.IsOpenCell(cx, cy, cz);
      uint FaceX(int xf, int cy, int cz) => (uint) g.FaceX(xf, cy, cz);
      uint FaceY(int cx, int yf, int cz) => (uint) g.FaceY(cx, yf, cz);

      foreach (var jet in jets) {
        if (jet.Speed <= 0f) {
          continue;
        }
        jet.Normal(out var nX, out var nY);
        var len = (float) Math.Sqrt(jet.Dx * jet.Dx + jet.Dy * jet.Dy);
        if (len < 1e-6f) {
          continue;
        }
        float dx = jet.Dx / len, dy = jet.Dy / len;
        var alongX = nX != 0;
        var normalPart = alongX ? dx * nX : dy * nY;  // cos of the angle off the normal
        if (normalPart <= 0.05f) {
          continue;
        }
        var width = Math.Max(1, jet.Width);
        var depth = Math.Max(1, jet.Depth);
        var levels = jet.Levels <= 0 ? 2 : jet.Levels;
        var normalFlow = jet.Speed * (alongX ? dx : dy);   // signed, along the normal's axis
        var sideFlow = jet.Speed * (alongX ? dy : dx);     // signed, along the other axis
        var sideways = Math.Abs(sideFlow) > 1e-3f;
        // The outlet sits on a face line (an integer coordinate along the normal): + 0.5 rounds it to that face
        // index. Across, the outlet's first row starts width / 2 before its centre, rounded to a cell the same way.
        var face = (int) Math.Floor((alongX ? jet.Ox : jet.Oy) + 0.5f);
        var first = (int) Math.Floor((alongX ? jet.Oy : jet.Ox) - width * 0.5f + 0.5f);
        var n = alongX ? nX : nY;
        var front = n > 0 ? face : face - 1;               // cell just in front of the outlet
        var backFace = face - n * depth;
        var back = n > 0 ? backFace - 1 : backFace;        // cell just behind the fan
        for (var cz = Math.Max(0, jet.Cz - levels + 1); cz <= Math.Min(g.Nz - 1, jet.Cz); cz++) {
          for (var r = first; r < first + width; r++) {
            int fx = alongX ? front : r, fy = alongX ? r : front;
            if (!Open(fx, fy, cz)) {
              continue;
            }
            pins.Add(new FacePin {
                Axis = alongX ? 0u : 1u, Face = alongX ? FaceX(face, r, cz) : FaceY(r, face, cz), Flow = normalFlow,
            });
            if (Open(alongX ? back : r, alongX ? r : back, cz)) {
              pins.Add(new FacePin {
                  Axis = alongX ? 0u : 1u, Face = alongX ? FaceX(backFace, r, cz) : FaceY(r, backFace, cz),
                  Flow = normalFlow,
              });
            }
            if (sideways) {
              // The face on the leaning side of the front cell, if the cell beyond it is open air.
              var side = sideFlow > 0f ? r + 1 : r - 1;
              var sideFace = sideFlow > 0f ? r + 1 : r;
              if (Open(alongX ? front : side, alongX ? side : front, cz)) {
                pins.Add(new FacePin {
                    Axis = alongX ? 1u : 0u,
                    Face = alongX ? FaceY(front, sideFace, cz) : FaceX(sideFace, front, cz),
                    Flow = sideFlow,
                });
              }
            }
          }
        }
      }
      return pins;
    }
  }
}
