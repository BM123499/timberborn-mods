using Timberborn.BlueprintSystem;

namespace BeaverBreeze.Buildings {
  /// <summary>Windbreak hedge: its blocks are porous for the wind (open, but slowing it). Porosity 0..1.</summary>
  public record BreezeWindbreakSpec : ComponentSpec {
    [Serialize]
    public float Porosity { get; init; }
  }

  /// <summary>Thin structure (chimney) that does not block the wind, whatever its block occupations.</summary>
  public record BreezeWindTransparentSpec : ComponentSpec;

  /// <summary>
  /// Powered fan: blows a jet from its front (Direction2D.Down before rotation, turned by the fan's angle)
  /// from its top level down JetLevels levels, as wide as its front. JetLength in tiles, JetSpeed in units of
  /// the average-wind free stream.
  /// </summary>
  public record BreezeFanSpec : ComponentSpec {
    [Serialize]
    public int JetLength { get; init; }

    [Serialize]
    public float JetSpeed { get; init; }

    [Serialize]
    public int JetLevels { get; init; }
  }

  /// <summary>
  /// Powered air scrubber: takes the smog out of the air within Reach tiles of it (SmogService), in proportion to
  /// its power. It blows no air.
  /// </summary>
  public record BreezeScrubberSpec : ComponentSpec {
    [Serialize]
    public int Reach { get; init; }
  }

  /// <summary>Tall chimney: smoke-making buildings touching it along a side vent their smog from its top.</summary>
  public record BreezeChimneySpec : ComponentSpec;
}

namespace System.Runtime.CompilerServices {
  /// <summary>Lets records with init accessors compile on netstandard2.1.</summary>
  internal static class IsExternalInit {
  }
}
