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

    public static AirFlowParams Default => new() {
        PressureToFlow = 0.25f,
        FlowToPressure = 0.25f,
        Relaxation = 0.05f,
        SettleTolerance = 1e-4f,
        MaxSettleSteps = 3000,
    };

  }
}
