namespace BeaverBreeze.Core.Lbm {
  /// <summary>Tunables of the Lattice Boltzmann wind solver (coarse map + fine patches).</summary>
  public struct LbmParams {

    // --- Physics ---------------------------------------------------------------------------

    /// <summary>Free-stream speed at sky height, lattice units. Must stay well below ~0.1 (Mach limit).</summary>
    public float FreeStreamSpeed;

    /// <summary>Base BGK relaxation time (> 0.5). Effective tau grows with the Smagorinsky model.</summary>
    public float Tau;

    /// <summary>Smagorinsky constant for the turbulence (LES) model; 0 disables it.</summary>
    public float Smagorinsky;

    /// <summary>Coarse cells at least this solid (0..1) are walls (bounce-back).</summary>
    public float WallThreshold;

    /// <summary>Momentum removed per step in a partially solid coarse cell = solid fraction x this.</summary>
    public float PorosityDrag;

    // --- Run length (in "passes": time for the free stream to cross the domain once) --------

    public float CoarseWarmupPasses;
    public float CoarseAveragePasses;
    public float FineWarmupPasses;
    public float FineAveragePasses;

    // --- Multi-resolution --------------------------------------------------------------------

    /// <summary>Coarse cube size in tiles (cubic: also in levels).</summary>
    public int CoarseCellSize;

    /// <summary>Refinement block size in tiles (fine patch core, full height).</summary>
    public int PatchSize;

    /// <summary>Extra tiles simulated around each patch core and discarded (keeps boundary artefacts out).</summary>
    public int PatchMargin;

    /// <summary>Tiles over which fine results blend into coarse ones at a refined/unrefined border.</summary>
    public int BlendWidth;

    /// <summary>Partially solid coarse cells a block needs to be refined.</summary>
    public int RefineThreshold;

    /// <summary>Cap on the number of refined blocks (highest complexity first); 0 = coarse only.</summary>
    public int MaxPatches;

    /// <summary>Stored speeds are quantised to bytes over [0, ValueScale] (gaps can exceed free stream).</summary>
    public float ValueScale;

    public static LbmParams Default => new() {
        FreeStreamSpeed = 0.08f,
        Tau = 0.52f,
        Smagorinsky = 0.16f,
        WallThreshold = 0.9f,
        PorosityDrag = 0.05f,
        CoarseWarmupPasses = 2f,
        CoarseAveragePasses = 1f,
        FineWarmupPasses = 1f,
        FineAveragePasses = 1f,
        CoarseCellSize = 4,
        PatchSize = 32,
        PatchMargin = 8,
        BlendWidth = 4,
        RefineThreshold = 8,
        MaxPatches = 64,
        ValueScale = 2f,
    };

  }
}
