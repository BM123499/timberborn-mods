namespace BeaverBreeze.Core {
  /// <summary>Tunables of the Phase 1 directional sweep.</summary>
  public struct SweepParams {

    /// <summary>
    /// Recovery toward free-stream per TILE travelled downwind (0..1).
    /// Higher = shorter shelter behind obstacles. Converted per cell internally.
    /// </summary>
    public float RecoveryPerTile;

    /// <summary>Free-stream fraction at the bottom of the grid; 1.0 at sky height. (0..1)</summary>
    public float BaseFraction;

    /// <summary>Cells with solidity >= this (0..255) count as solid (wind = 0).</summary>
    public byte SolidThreshold;

    /// <summary>
    /// Contribution of a solid upwind-above/below neighbour, as a fraction of the upwind
    /// same-level value. 0 = spec behaviour (solid neighbours give 0, i.e. ground drag).
    /// </summary>
    public float SolidNeighbourFactor;

    public static SweepParams Default => new() {
        RecoveryPerTile = 0.12f,
        BaseFraction = 0.45f,
        SolidThreshold = 128,
        SolidNeighbourFactor = 0.5f,
    };

  }
}
