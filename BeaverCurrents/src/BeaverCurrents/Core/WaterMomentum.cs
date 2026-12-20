using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// The last water step's flows and depths around a face, as <see cref="WaterMomentum"/> reads them. Cells are the
  /// game's 2D column indices (x + 1, y + stride); a face is named by the cell on its low side: the x face of cell c
  /// lies between c and c + 1, its y face between c and c + stride. Unknown, dry or off-map: 0.
  /// </summary>
  public interface IFaceFlows {
    /// <summary>The flow through the x face of a cell, towards +x (m³/s per metre of face).</summary>
    float FlowX(int cell);
    /// <summary>The flow through the y face of a cell, towards +y.</summary>
    float FlowY(int cell);
    /// <summary>The water depth of a cell (m).</summary>
    float Depth(int cell);

    /// <summary>Wetted height shared by the two parallel faces named by their low cells.</summary>
    float MixingDepth(int cell, int neighbour, int next);
  }

  /// <summary>
  /// Momentum for the game's water: the advection term of the shallow-water equations, semi-Lagrangian
  /// (docs/momentum.html). The game sets each face's flow to 0.999 x its own last flow + F x the level difference,
  /// so water only feels the slope at each face and spreads out wherever it can. With momentum the flow carried
  /// over is the one found upstream: the face traced back along the current for one water step, sampled from the
  /// faces of the same direction around that point. Moving water keeps going: a jet crosses a lake, a bend throws
  /// the current to the outer bank, still water forms behind an island. A sample of the other sign carries
  /// nothing (a face is never reversed), and speeds are capped, so the trace stays within two tiles.
  /// </summary>
  public static class WaterMomentum {

    /// <summary>The game's carry-over of a face's last flow, each water step.</summary>
    public const float Carry = 0.999f;

    /// <summary>The fastest speed used to trace the water back (m/s).</summary>
    public const float MaxSpeed = 4f;

    /// <summary>Cells shallower than this have no speed of their own (m).</summary>
    public const float MinCellDepth = 0.05f;

    /// <summary>Real gravity (m/s²).</summary>
    public const float Gravity = 9.81f;

    /// <summary>
    /// The share of full momentum that matches the game's weak slope push (0..1). Each step the game adds
    /// F x the level difference to a face's flow (F = <paramref name="flowFactor"/>, 0.675); real water at depth h
    /// gets g h dt x the level difference (2.9 h at dt 0.3 s). Momentum is scaled by the ratio, F / (g h dt), at most
    /// 1 (0.23 at 1 m deep, 0.46 at 0.5 m), so the water needs about the real head (v²/2g) to speed up. Unscaled,
    /// it needed ~4-5x that and flooded channel heads.
    /// </summary>
    public static float GravityShare(float faceDepth, float flowFactor, float dt) {
      var real = Gravity * Math.Max(MinCellDepth, faceDepth) * dt;
      return real > 0f && flowFactor > 0f ? Math.Min(1f, flowFactor / real) : 0f;
    }

    /// <summary>
    /// An x face's upstream flow (<see cref="CarriedX{T}"/>) and sideways mixing (<see cref="MixingX{T}"/>) together,
    /// reading the face's own flow once. Both are signed along +x and don't depend on which side asks.
    /// </summary>
    public static void FaceX<T>(in T flows, int cell, int stride, float faceDepth, float dt, out float carried,
                                out float mixing) where T : IFaceFlows {
      FaceX(in flows, cell, stride, flows.FlowX(cell), faceDepth, dt, out carried, out mixing);
    }

    internal static void FaceX<T>(in T flows, int cell, int stride, float q, float faceDepth, float dt,
                                 out float carried, out float mixing) where T : IFaceFlows {
      carried = TraceX(flows, cell, stride, q, faceDepth, dt);
      mixing = MixX(flows, cell, stride, q, faceDepth, dt);
    }

    /// <summary>A y face's upstream flow and sideways mixing together; as <see cref="FaceX{T}"/>.</summary>
    public static void FaceY<T>(in T flows, int cell, int stride, float faceDepth, float dt, out float carried,
                                out float mixing) where T : IFaceFlows {
      FaceY(in flows, cell, stride, flows.FlowY(cell), faceDepth, dt, out carried, out mixing);
    }

    internal static void FaceY<T>(in T flows, int cell, int stride, float q, float faceDepth, float dt,
                                 out float carried, out float mixing) where T : IFaceFlows {
      carried = TraceY(flows, cell, stride, q, faceDepth, dt);
      mixing = MixY(flows, cell, stride, q, faceDepth, dt);
    }

    /// <summary>
    /// The flow carried over to an x face (towards +x) from upstream. <paramref name="cell"/>: the face's low cell;
    /// <paramref name="faceDepth"/>: the water's depth at the face (m); <paramref name="dt"/>: the water step (s).
    /// </summary>
    public static float CarriedX<T>(in T flows, int cell, int stride, float faceDepth, float dt) where T : IFaceFlows =>
        TraceX(flows, cell, stride, flows.FlowX(cell), faceDepth, dt);

    /// <summary>The flow carried over to a y face (towards +y) from upstream; as <see cref="CarriedX{T}"/>.</summary>
    public static float CarriedY<T>(in T flows, int cell, int stride, float faceDepth, float dt) where T : IFaceFlows =>
        TraceY(flows, cell, stride, flows.FlowY(cell), faceDepth, dt);

    // The trace. Tiles are 1 m, so a speed (m/s) x dt (s) is an offset in tiles: the water now at the face was
    // (-u dt, -v dt) tiles away one step ago. Along the face's own direction the speed is its flow over its depth;
    // across it, the mean of the two cells beside the face. The flow there is sampled bilinearly from the four
    // faces of the same direction around that point (SampleX / SampleY).
    private static float TraceX<T>(in T flows, int cell, int stride, float q, float faceDepth, float dt)
        where T : IFaceFlows {
      var u = Clamp(q / Math.Max(MinCellDepth, faceDepth));
      var v = Clamp((CellSpeedY(flows, cell, stride) + CellSpeedY(flows, cell + 1, stride)) / 2f);
      return Keep(SampleX(flows, cell, stride, -u * dt, -v * dt), q);
    }

    private static float TraceY<T>(in T flows, int cell, int stride, float q, float faceDepth, float dt)
        where T : IFaceFlows {
      var v = Clamp(q / Math.Max(MinCellDepth, faceDepth));
      var u = Clamp((CellSpeedX(flows, cell) + CellSpeedX(flows, cell + stride)) / 2f);
      return Keep(SampleY(flows, cell, stride, -u * dt, -v * dt), q);
    }

    /// <summary>
    /// How much a face's new outflow changes (m³/s per metre): the game carries over 0.999 x its own last outflow
    /// (<paramref name="ownOutflow"/>, ≥ 0); with momentum it carries the upstream flow in its direction instead
    /// (<paramref name="carried"/>, signed along +x / +y; <paramref name="towardsPlus"/>: this outflow goes that
    /// way), blended by <paramref name="strength"/> (0 = the game, 1 = full momentum).
    /// </summary>
    public static float Correction(float carried, bool towardsPlus, float ownOutflow, float strength) {
      var along = towardsPlus ? carried : -carried;
      return Carry * Math.Max(0f, Math.Min(1f, strength)) * (Math.Max(0f, along) - Math.Max(0f, ownOutflow));
    }

    /// <summary>
    /// Strength of the sideways mixing (a Smagorinsky-type constant over 1-tile cells): a face's eddy viscosity is
    /// C² x the speed difference to its neighbour (m²/s per m/s). 0.4 makes a jet into still water widen as real
    /// plane jets do (half-width +0.1 tile per tile travelled); a uniform current is unchanged.
    /// </summary>
    public const float MixingConstant = 0.4f;

    /// <summary>The most of a speed difference mixed away in one step (keeps the explicit exchange stable).</summary>
    public const float MaxMixing = 0.2f;

    /// <summary>Faces shallower than this neither give nor take in the sideways mixing (m).</summary>
    public const float MinMixingDepth = 0.1f;

    /// <summary>
    /// Sideways mixing of an x face (towards +x, m³/s per metre gained this step): turbulence trades momentum with the
    /// parallel x faces beside it (±y), so fast water drags slow water along and is slowed by it. A jet widens and its
    /// core slows, the edge of a wake fills in. Each pair trades k x shared wetted height x (their speed difference),
    /// k = <see cref="MixingConstant"/>² x |speed difference| x dt, at most <see cref="MaxMixing"/>: what one face
    /// gains, the other loses. A dry or wall face beside it trades nothing (the bed friction brakes the current, not
    /// the bank).
    /// </summary>
    public static float MixingX<T>(in T flows, int cell, int stride, float faceDepth, float dt) where T : IFaceFlows =>
        MixX(flows, cell, stride, flows.FlowX(cell), faceDepth, dt);

    /// <summary>Sideways mixing of a y face (towards +y) with the y faces beside it (±x); as <see cref="MixingX{T}"/>.</summary>
    public static float MixingY<T>(in T flows, int cell, int stride, float faceDepth, float dt) where T : IFaceFlows =>
        MixY(flows, cell, stride, flows.FlowY(cell), faceDepth, dt);

    private static float MixX<T>(in T flows, int cell, int stride, float q, float faceDepth, float dt)
        where T : IFaceFlows {
      if (!(faceDepth >= MinMixingDepth) || !(dt > 0f)) {
        return 0f;
      }
      var minus = flows.FlowX(cell - stride);
      var plus = flows.FlowX(cell + stride);
      // No velocity difference when all three parallel flows are zero. A still face
      // beside a moving one must still exchange momentum.
      if (q == 0f && minus == 0f && plus == 0f) {
        return 0f;
      }
      var u = Clamp(q / faceDepth);
      return MixWith(u, minus, FaceDepth(flows, cell - stride, 1),
                     flows.MixingDepth(cell, cell - stride, 1), dt)
             + MixWith(u, plus, FaceDepth(flows, cell + stride, 1),
                       flows.MixingDepth(cell, cell + stride, 1), dt);
    }

    private static float MixY<T>(in T flows, int cell, int stride, float q, float faceDepth, float dt)
        where T : IFaceFlows {
      if (!(faceDepth >= MinMixingDepth) || !(dt > 0f)) {
        return 0f;
      }
      var minus = flows.FlowY(cell - 1);
      var plus = flows.FlowY(cell + 1);
      // No velocity difference when all three parallel flows are zero. A still face
      // beside a moving one must still exchange momentum.
      if (q == 0f && minus == 0f && plus == 0f) {
        return 0f;
      }
      var v = Clamp(q / faceDepth);
      return MixWith(v, minus, FaceDepth(flows, cell - 1, stride),
                     flows.MixingDepth(cell, cell - 1, stride), dt)
             + MixWith(v, plus, FaceDepth(flows, cell + 1, stride),
                       flows.MixingDepth(cell, cell + 1, stride), dt);
    }

    /// <summary>
    /// How much the mixing changes an outflow (m³/s per metre): <paramref name="mixing"/> is signed along +x / +y;
    /// <paramref name="towardsPlus"/>: this outflow goes that way. Scaled by the momentum setting, at most 1: more
    /// momentum carries jets farther, but mixes no harder than real water.
    /// </summary>
    public static float MixingChange(float mixing, bool towardsPlus, float strength, float outward, float inward) {
      var net = Math.Max(0f, outward) - Math.Max(0f, inward);
      var change = (towardsPlus ? mixing : -mixing) * Math.Max(0f, Math.Min(1f, strength));
      return Math.Max(0f, net + change) - Math.Max(0f, net);
    }

    /// <summary>The water span common to two open channels, in metres.</summary>
    public static float SharedWaterDepth(float lowerFloor, float lowerSurface, float upperFloor, float upperSurface) =>
        Math.Max(0f, Math.Min(lowerSurface, upperSurface) - Math.Max(lowerFloor, upperFloor));

    /// <summary>The flow a face of speed <paramref name="u"/> and depth <paramref name="h"/> gains from a neighbour.</summary>
    private static float MixWith(float u, float neighbourFlow, float neighbourDepth, float sharedDepth, float dt) {
      if (!(sharedDepth > 0f) || !(neighbourDepth >= MinMixingDepth)) {
        return 0f;
      }
      var du = Clamp(neighbourFlow / neighbourDepth) - u;
      var k = Math.Min(MaxMixing, MixingConstant * MixingConstant * Math.Abs(du) * dt);
      return k * sharedDepth * du;
    }

    /// <summary>The water's depth at the face between a cell and the next one (+1 for x, +stride for y): the deeper side.</summary>
    private static float FaceDepth<T>(in T flows, int cell, int next) where T : IFaceFlows {
      var a = flows.Depth(cell);
      var b = flows.Depth(cell + next);
      return a > b ? a : b;
    }

    /// <summary>A cell's speed along x (m/s): the mean of its two x faces over its depth; 0 when shallower than 5 cm.</summary>
    public static float CellSpeedX<T>(in T flows, int cell) where T : IFaceFlows {
      var h = flows.Depth(cell);
      return h > MinCellDepth ? (flows.FlowX(cell - 1) + flows.FlowX(cell)) / 2f / h : 0f;
    }

    /// <summary>A cell's speed along y (m/s), as <see cref="CellSpeedX{T}"/>.</summary>
    public static float CellSpeedY<T>(in T flows, int cell, int stride) where T : IFaceFlows {
      var h = flows.Depth(cell);
      return h > MinCellDepth ? (flows.FlowY(cell - stride) + flows.FlowY(cell)) / 2f / h : 0f;
    }

    /// <summary>The x-face flow at an offset (tiles) from the x face of <paramref name="cell"/>, bilinear.</summary>
    public static float SampleX<T>(in T flows, int cell, int stride, float dx, float dy) where T : IFaceFlows {
      Split(dx, out var i0, out var fx);
      Split(dy, out var j0, out var fy);
      var c = cell + i0 + j0 * stride;
      // On an exact grid line only one row or column contributes to the sample.
      if (fy == 0f) {
        return fx == 0f ? flows.FlowX(c) : Lerp(flows.FlowX(c), flows.FlowX(c + 1), fx);
      }
      if (fx == 0f) {
        return Lerp(flows.FlowX(c), flows.FlowX(c + stride), fy);
      }
      return Lerp(Lerp(flows.FlowX(c), flows.FlowX(c + 1), fx),
                  Lerp(flows.FlowX(c + stride), flows.FlowX(c + stride + 1), fx), fy);
    }

    /// <summary>The y-face flow at an offset (tiles) from the y face of <paramref name="cell"/>, bilinear.</summary>
    public static float SampleY<T>(in T flows, int cell, int stride, float dx, float dy) where T : IFaceFlows {
      Split(dx, out var i0, out var fx);
      Split(dy, out var j0, out var fy);
      var c = cell + i0 + j0 * stride;
      // On an exact grid line only one row or column contributes to the sample.
      if (fy == 0f) {
        return fx == 0f ? flows.FlowY(c) : Lerp(flows.FlowY(c), flows.FlowY(c + 1), fx);
      }
      if (fx == 0f) {
        return Lerp(flows.FlowY(c), flows.FlowY(c + stride), fy);
      }
      return Lerp(Lerp(flows.FlowY(c), flows.FlowY(c + 1), fx),
                  Lerp(flows.FlowY(c + stride), flows.FlowY(c + stride + 1), fx), fy);
    }

    /// <summary>
    /// The lip height over which a fall's carried flow fades in (m): 0 at a drowned ledge, full at this height, so a
    /// pool rising to the lip loses the fall's push smoothly. Longer fades let the foot fill up to the lip and lose
    /// the jet.
    /// </summary>
    public const float FallFadeIn = 0.05f;

    /// <summary>The fastest a falling stream hits the water below (m/s): a ~3 m fall from a fast brink.</summary>
    public const float MaxFallSpeed = 8f;

    /// <summary>
    /// The flow carried out of the foot of a fall, along the fall (m³/s per metre, ≥ 0). Faces between floors keep
    /// the game's flow, so the trace alone would carry on only the falling flow <paramref name="fallFlow"/>, as if
    /// the water had stopped at the edge. Real water lands at v = √(v_brink² + 2 g drop) (Rand's toe speed) and keeps
    /// its momentum flux q v: the face carries the flow with that flux at the landing tile's depth h, √(q v h), at
    /// most <see cref="MaxSpeed"/> x h. The landing tile's own depth (not the face's deeper side) keeps a cushion of
    /// water under the falling sheet, as real falls do.
    /// A drowned ledge (<paramref name="lipAbovePool"/> ≤ 0: the pool at or above the higher tile's floor) carries
    /// nothing: there a tiny level difference makes a flow whose √(q v h) is many times q, and a still pond spins
    /// itself into a whirlpool. Above the lip the carried flow fades in over <see cref="FallFadeIn"/>.
    /// <paramref name="brinkDepth"/>: the water's depth on the higher tile; <paramref name="dropToSurface"/>: its level
    /// above the pool's (m; ≤ 0, nothing); <paramref name="footDepth"/>: the landing tile's depth (m).
    /// </summary>
    public static float FallCarried(float fallFlow, float brinkDepth, float dropToSurface, float footDepth,
                                    float lipAbovePool) {
      if (!(fallFlow > 0f) || !(dropToSurface > 0f) || !(footDepth > 0f) || !(lipAbovePool > 0f)) {
        return 0f;
      }
      var brinkSpeed = fallFlow / Math.Max(MinCellDepth, brinkDepth);
      var speed = Math.Min(MaxFallSpeed, (float) Math.Sqrt(brinkSpeed * brinkSpeed + 2f * Gravity * dropToSurface));
      var carried = (float) Math.Sqrt(fallFlow * speed * Math.Max(MinCellDepth, footDepth));
      var fade = lipAbovePool < FallFadeIn ? lipAbovePool / FallFadeIn : 1f;
      return fade * Math.Min(MaxSpeed * footDepth, carried);
    }

    /// <summary>The upstream sample if it doesn't reverse the face's last flow, else nothing.</summary>
    private static float Keep(float sample, float last) => sample * last >= 0f ? sample : 0f;

    private static void Split(float offset, out int whole, out float fraction) {
      var f = (float) Math.Floor(offset);
      whole = (int) f;
      fraction = offset - f;
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float Clamp(float speed) =>
        float.IsNaN(speed) ? 0f : speed < -MaxSpeed ? -MaxSpeed : speed > MaxSpeed ? MaxSpeed : speed;
  }
}
