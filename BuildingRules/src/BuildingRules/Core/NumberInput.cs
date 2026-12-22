using System;
using System.Globalization;
using System.Text;

namespace BuildingRules.Core {

  /// <summary>Numbers typed by players into the editor: "1,5", "0.3 m", "1 200", "7:30", "18h".</summary>
  public static class NumberInput {

    /// <summary>
    /// A typed value. Units and spaces are ignored. A whole-number value treats "," and "." as thousands separators
    /// ("1,200" = 1200); otherwise either is the decimal mark ("0,3" = "0.3").
    /// </summary>
    public static bool TryParse(string text, bool whole, out float value) {
      value = 0f;
      var digits = new StringBuilder();
      var seenMark = false;
      foreach (var ch in text ?? "") {
        if (ch >= '0' && ch <= '9') {
          digits.Append(ch);
        } else if (ch is '.' or ',') {
          if (whole) {
            continue;
          }
          if (seenMark) {
            return false;
          }
          seenMark = true;
          digits.Append('.');
        } else if (ch == '-' && digits.Length == 0) {
          digits.Append('-');
        } else if (char.IsWhiteSpace(ch) || char.IsLetter(ch) || ch is '%' or '³' or '/' or '°') {
          continue;
        } else {
          return false;
        }
      }
      return float.TryParse(digits.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
             && !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>A time of day: "7", "7:30", "07h30", "7.5" (= 7:30). Returns hours, 0 to under 24.</summary>
    public static bool TryParseHours(string text, out float hours) {
      hours = 0f;
      text = (text ?? "").Trim().ToLowerInvariant();
      var sep = text.IndexOfAny(new[] { ':', 'h' });
      if (sep >= 0) {
        var h = text.Substring(0, sep).Trim();
        var m = text.Substring(sep + 1).Trim();
        if (!int.TryParse(h, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hh)) {
          return false;
        }
        var mm = 0;
        if (m.Length > 0 && !int.TryParse(m, NumberStyles.Integer, CultureInfo.InvariantCulture, out mm)) {
          return false;
        }
        if (hh < 0 || hh > 24 || mm < 0 || mm >= 60) {
          return false;
        }
        hours = (hh + mm / 60f) % 24f;
        return true;
      }
      if (!TryParse(text, false, out var value) || value < 0f || value > 24f) {
        return false;
      }
      hours = value % 24f;
      return true;
    }

    /// <summary>Clamps to [0, max] and rounds to the shown precision (0 or 2 decimals).</summary>
    public static float Tidy(float value, float max, int decimals) => Tidy(value, 0f, max, decimals);

    /// <summary>Clamps to [min, max] and rounds to the shown precision (0 or 2 decimals).</summary>
    public static float Tidy(float value, float min, float max, int decimals) {
      value = Math.Max(min, Math.Min(max, value));
      // Through decimal: 0.35f is 0.3499999 as a double and would round down.
      return (float) Math.Round((decimal) value, decimals, MidpointRounding.AwayFromZero);
    }
  }
}
