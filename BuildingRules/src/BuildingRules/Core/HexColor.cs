namespace BuildingRules.Core {
  /// <summary>Six digit RGB colors stored without a hash, in lowercase.</summary>
  public static class HexColor {
    public static bool TryNormalize(string text, out string hex) {
      hex = null;
      var value = (text ?? "").Trim();
      if (value.StartsWith("#")) value = value.Substring(1);
      if (value.Length != 6) return false;
      foreach (var c in value) {
        if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F')) return false;
      }
      hex = value.ToLowerInvariant();
      return true;
    }
  }
}
