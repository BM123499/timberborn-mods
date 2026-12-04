using Timberborn.BlockSystem;
using Timberborn.TemplateSystem;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// A windmill's rotor in the wind grid: its whole footprint on its top levels. The large windmill's rotor
  /// is twice the small one's (its top two levels against one), as its power is twice: every rotor tile then
  /// makes the same power in the same wind (LocalWindService, WindmillPower).
  /// </summary>
  public static class WindmillRotor {

    private const string LargePrefix = "LargeWindTurbine";

    /// <summary>Levels of the rotor, from the top down.</summary>
    public static int Levels(BlockObject blockObject) =>
        blockObject.TryGetComponent<TemplateSpec>(out var template)
        && template.TemplateName != null
        && template.TemplateName.StartsWith(LargePrefix, System.StringComparison.Ordinal)
            ? 2
            : 1;
  }
}
