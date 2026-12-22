using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// What <see cref="ContaminationMixing"/> reads around a cell: the last step's flows and depths
  /// (<see cref="IFaceFlows"/>), the contamination, and which neighbours the water can reach.
  /// </summary>
  public interface IMixingCells : IFaceFlows {
    /// <summary>A cell's contamination (0..1).</summary>
    float Contamination(int cell);

    /// <summary>True when water in <paramref name="cell"/> and <paramref name="neighbour"/> touches across their face
    /// (same floor, no gate, no one-way block).</summary>
    bool Connected(int cell, int neighbour);
  }

  /// <summary>
  /// Turbulent mixing of contamination between neighbouring water cells. The game carries contamination with the
  /// water's net flow and spreads it only where the water is nearly still (less than 0.125 m³/s through a face), so
  /// in a river badwater along one bank stays a pure stripe for good. Real currents are turbulent and mix it across:
  /// - where the current shears (a jet's edge, the side of a wake), with the same eddy viscosity as the momentum's
  ///   sideways mixing (<see cref="WaterMomentum.MixingConstant"/>² x the speed difference), divided by the turbulent
  ///   Schmidt number 0.7: matter spreads a little faster than momentum;
  /// - everywhere the water runs over its bed, at Elder/Fischer's transverse rate 0.6 x u* x h, u* the bed's
  ///   friction velocity (√g n V / h^(1/6), Manning). A 10 m wide, 0.5 m deep river at 0.4 m/s spreads a plume by
  ///   about 2.5 m in 120 m, as real ones do.
  /// Each pair of cells trades D x h x dt x the difference (h the shallower depth, D x dt at most 0.125): what one
  /// cell gains the other loses, and nothing overshoots.
  /// </summary>
  public static class ContaminationMixing {

    /// <summary>Turbulent Schmidt number: eddy viscosity / eddy diffusivity in free shear flows.</summary>
    public const float SchmidtNumber = 0.7f;

    /// <summary>Elder/Fischer's transverse mixing coefficient (D = 0.6 u* h).</summary>
    public const float BedCoefficient = 0.6f;

    /// <summary>The most D x dt per face per step: with four faces a cell keeps at least half its own water.</summary>
    public const float MaxPerFace = 0.125f;

    /// <summary>
    /// The eddy diffusivity across a face (m²/s): <paramref name="shear"/> the difference of the two cells' speeds
    /// along the face (m/s), <paramref name="speed"/> their mean speed, <paramref name="depth"/> the shallower depth,
    /// <paramref name="roughness"/> Manning's n of the bed (0 = no bed part).
    /// </summary>
    public static float Diffusivity(float shear, float speed, float depth, float roughness) {
      var shearPart = WaterMomentum.MixingConstant * WaterMomentum.MixingConstant * Math.Abs(shear) / SchmidtNumber;
      var bedPart = 0f;
      if (roughness > 0f && depth > 0f) {
        var frictionVelocity = (float) (Math.Sqrt(WaterMomentum.Gravity) * roughness * Math.Abs(speed)
                                        / Math.Pow(depth, 1.0 / 6.0));
        bedPart = BedCoefficient * frictionVelocity * depth;
      }
      return shearPart + bedPart;
    }

    /// <summary>
    /// The contamination a cell gains from its four neighbours this step (signed). <paramref name="roughness"/>:
    /// Manning's n; <paramref name="dt"/>: the water step (s).
    /// </summary>
    public static float CellChange<T>(in T cells, int cell, int stride, float roughness, float dt)
        where T : IMixingCells {
      var depth = cells.Depth(cell);
      if (!(depth >= WaterMomentum.MinMixingDepth) || !(dt > 0f)) {
        return 0f;
      }
      var own = cells.Contamination(cell);
      var u = WaterMomentum.CellSpeedX(cells, cell);
      var v = WaterMomentum.CellSpeedY(cells, cell, stride);
      // Across an x face the shear is in the speed along y, across a y face in the speed along x.
      return Face(cells, cell, cell - 1, own, depth, u, v, false, stride, roughness, dt)
             + Face(cells, cell, cell + 1, own, depth, u, v, false, stride, roughness, dt)
             + Face(cells, cell, cell - stride, own, depth, u, v, true, stride, roughness, dt)
             + Face(cells, cell, cell + stride, own, depth, u, v, true, stride, roughness, dt);
    }

    private static float Face<T>(in T cells, int cell, int neighbour, float own, float depth, float u, float v,
                                 bool alongY, int stride, float roughness, float dt) where T : IMixingCells {
      var neighbourDepth = cells.Depth(neighbour);
      var faceDepth = Math.Min(depth, neighbourDepth);
      if (!(faceDepth >= WaterMomentum.MinMixingDepth) || !cells.Connected(cell, neighbour)) {
        return 0f;
      }
      var nu = WaterMomentum.CellSpeedX(cells, neighbour);
      var nv = WaterMomentum.CellSpeedY(cells, neighbour, stride);
      var shear = alongY ? nu - u : nv - v;
      var speed = (Hypot(u, v) + Hypot(nu, nv)) / 2f;
      var k = Math.Min(MaxPerFace, Diffusivity(shear, speed, faceDepth, roughness) * dt);
      return k * faceDepth / depth * (cells.Contamination(neighbour) - own);
    }

    private static float Hypot(float a, float b) => (float) Math.Sqrt(a * a + b * b);
  }
}
