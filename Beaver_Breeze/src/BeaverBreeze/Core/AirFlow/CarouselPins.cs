using System;
using System.Collections.Generic;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>A spinning carousel's air, in grid cells (all bounds inclusive).</summary>
  public struct CarouselSpin {
    /// <summary>The carousel's footprint in cells.</summary>
    public int X0, Y0, X1, Y1;

    /// <summary>The levels of its spinning top, in cells.</summary>
    public int Z0, Z1;

    /// <summary>Air dragged along the rim, counterclockwise seen from above (average-wind units).</summary>
    public float Swirl;

    /// <summary>Air flung out of the middle of each side (average-wind units).</summary>
    public float Outward;

    /// <summary>The weather's wind alone at the carousel (grid x, y; average-wind units), added to every pin.</summary>
    public float WindX, WindY;
  }

  /// <summary>
  /// A spinning carousel as pinned face flows, added to the fans' (FanPins): a swirl around its rim (the faces
  /// between neighbouring rim cells, a closed loop) and a gentle outward puff out of the middle cells of each
  /// side (their outer faces), on the levels of its spinning top. The cells' other faces stay free, so the solver
  /// feeds the puff from above and from the middle. Every pin carries the weather's wind through it plus the
  /// carousel's push: the carousel adds to the wind and never holds it back. A face already pinned (a fan, a
  /// neighbouring carousel) keeps its pin.
  ///
  /// The push fades as the weather's wind grows (Fade): a ride's breeze is felt in still air, and in wind the
  /// pinned rim would otherwise blow through it like a fan and speed up the air behind it.
  /// </summary>
  public static class CarouselPins {

    /// <summary>Weather wind (average-wind units) at which a carousel's breeze is gone.</summary>
    public const float FadeAtWind = 1f;

    /// <summary>Share of a carousel's breeze left in the weather's wind of this speed: 1 in calm, 0 at FadeAtWind.</summary>
    public static float Fade(float windSpeed) => CoreMath.Clamp01(1f - windSpeed / FadeAtWind);

    /// <summary>Adds the carousels' pins to the fans' (a face already pinned keeps its pin).</summary>
    public static void Add(WindGrid g, IReadOnlyList<CarouselSpin> spins, List<FacePin> pins) {
      if (spins.Count == 0) {
        return;
      }
      var taken = new HashSet<(uint, uint)>();
      foreach (var p in pins) {
        taken.Add((p.Axis, p.Face));
      }
      foreach (var spin in spins) {
        Add(g, spin, pins, taken);
      }
    }

    public static void Add(WindGrid g, in CarouselSpin s, List<FacePin> pins) => Add(g, new[] { s }, pins);

    private static void Add(WindGrid g, in CarouselSpin s, List<FacePin> pins, HashSet<(uint, uint)> taken) {
      if (s.X1 <= s.X0 || s.Y1 <= s.Y0) {
        return;  // under 2 cells across: no rim to swirl around
      }
      var fade = Fade((float) Math.Sqrt(s.WindX * s.WindX + s.WindY * s.WindY));
      var swirl = s.Swirl * fade;
      var outward = s.Outward * fade;
      if (swirl <= 1e-3f && outward <= 1e-3f) {
        return;
      }
      bool Open(int cx, int cy, int cz) => g.IsOpenCell(cx, cy, cz);
      void PinX(int xf, int cy, int cz, float flow) {
        var face = (uint) g.FaceX(xf, cy, cz);
        if (taken.Add((0u, face))) {
          pins.Add(new FacePin { Axis = 0u, Face = face, Flow = flow });
        }
      }
      void PinY(int cx, int yf, int cz, float flow) {
        var face = (uint) g.FaceY(cx, yf, cz);
        if (taken.Add((1u, face))) {
          pins.Add(new FacePin { Axis = 1u, Face = face, Flow = flow });
        }
      }
      // With 2 cells on a side there is no middle: the whole side puffs.
      var midX0 = s.X1 - s.X0 >= 2 ? s.X0 + 1 : s.X0;
      var midX1 = s.X1 - s.X0 >= 2 ? s.X1 - 1 : s.X1;
      var midY0 = s.Y1 - s.Y0 >= 2 ? s.Y0 + 1 : s.Y0;
      var midY1 = s.Y1 - s.Y0 >= 2 ? s.Y1 - 1 : s.Y1;
      for (var cz = Math.Max(0, s.Z0); cz <= Math.Min(g.Nz - 1, s.Z1); cz++) {
        // Swirl, counterclockwise: +x along the low-y side, +y up the high-x side, -x along the high-y side,
        // -y down the low-x side.
        for (var x = s.X0; x < s.X1; x++) {
          if (Open(x, s.Y0, cz) && Open(x + 1, s.Y0, cz)) {
            PinX(x + 1, s.Y0, cz, s.WindX + swirl);
          }
          if (Open(x, s.Y1, cz) && Open(x + 1, s.Y1, cz)) {
            PinX(x + 1, s.Y1, cz, s.WindX - swirl);
          }
        }
        for (var y = s.Y0; y < s.Y1; y++) {
          if (Open(s.X1, y, cz) && Open(s.X1, y + 1, cz)) {
            PinY(s.X1, y + 1, cz, s.WindY + swirl);
          }
          if (Open(s.X0, y, cz) && Open(s.X0, y + 1, cz)) {
            PinY(s.X0, y + 1, cz, s.WindY - swirl);
          }
        }
        if (outward <= 1e-3f) {
          continue;
        }
        for (var y = midY0; y <= midY1; y++) {
          if (Open(s.X0, y, cz) && Open(s.X0 - 1, y, cz)) {
            PinX(s.X0, y, cz, s.WindX - outward);
          }
          if (Open(s.X1, y, cz) && Open(s.X1 + 1, y, cz)) {
            PinX(s.X1 + 1, y, cz, s.WindX + outward);
          }
        }
        for (var x = midX0; x <= midX1; x++) {
          if (Open(x, s.Y0, cz) && Open(x, s.Y0 - 1, cz)) {
            PinY(x, s.Y0, cz, s.WindY - outward);
          }
          if (Open(x, s.Y1, cz) && Open(x, s.Y1 + 1, cz)) {
            PinY(x, s.Y1 + 1, cz, s.WindY + outward);
          }
        }
      }
    }
  }
}
