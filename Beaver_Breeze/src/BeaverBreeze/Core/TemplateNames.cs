namespace BeaverBreeze.Core {
  /// <summary>Template names of the game's buildings ("Smelter.IronTeeth": the base name, then the faction).</summary>
  public static class TemplateNames {

    /// <summary>The name before the faction suffix ("Smelter" for "Smelter.IronTeeth"); "" for null.</summary>
    public static string BaseName(string templateName) {
      if (string.IsNullOrEmpty(templateName)) {
        return "";
      }
      var dot = templateName.IndexOf('.');
      return dot >= 0 ? templateName.Substring(0, dot) : templateName;
    }
  }
}
