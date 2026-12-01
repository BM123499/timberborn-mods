namespace BeaverBreeze.Core.AirFlow {
  /// <summary>Tunables of the water-like air-flow model.</summary>
  public struct AirFlowParams {

    /// <summary>Flow change per step per unit of pressure difference across a face (like water's flow factor).</summary>
    public float PressureToFlow;

    /// <summary>Pressure change per step per unit of net outflow (like water depth change).</summary>
    public float FlowToPressure;

    /// <summary>
    /// Fraction per step that each face flow relaxes toward the reference (sweep) flow.
    /// Higher = closer to the sweep, settles faster; lower = more pressure-driven redistribution.
    /// </summary>
    public float Relaxation;

    /// <summary>Settled when the largest pressure change in a step is below this.</summary>
    public float SettleTolerance;

    /// <summary>Upper bound on steps when settling (warm-up / offline precompute).</summary>
    public int MaxSettleSteps;

    /// <summary>
    /// Semi-Lagrangian advection: how far (in cells, per step, per unit speed) face flows are carried
    /// along the wind before the pressure update. 0 = pure pipe model (no momentum transport, no vortices).
    /// The backtrace is clamped to one cell (stability).
    /// </summary>
    public float Advection;

    /// <summary>
    /// Advect only every N-th step, with an N times longer backtrace (cheaper, but N > 1 leaves more
    /// divergence and can destabilise the flow; keep 1 unless profiling says otherwise).
    /// Other steps still apply wall friction.
    /// </summary>
    public int AdvectEvery;

    /// <summary>Fraction per step removed from face flows that run along a solid surface (ground, walls, roofs).</summary>
    public float WallFriction;

    public static AirFlowParams Default => new() {
        PressureToFlow = 0.25f,
        FlowToPressure = 0.25f,
        Relaxation = 0.05f,
        SettleTolerance = 1e-4f,
        MaxSettleSteps = 3000,
        Advection = 0.5f,
        AdvectEvery = 1,
        WallFriction = 0f,
    };

    /// <summary>The pure pipe model (no advection, no wall friction).</summary>
    public static AirFlowParams PipeOnly {
      get {
        var p = Default;
        p.Advection = 0f;
        p.WallFriction = 0f;
        return p;
      }
    }

  }
}
