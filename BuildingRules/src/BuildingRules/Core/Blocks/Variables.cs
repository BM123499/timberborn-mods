using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace BuildingRules.Core.Blocks {

  /// <summary>
  /// How a condition reads a global variable that several buildings set: each building keeps its own value, the
  /// reader combines them.
  /// </summary>
  public enum Combine {
    Total,
    Lowest,
    Highest,
    Average,
    /// <summary>How many buildings set it.</summary>
    Count,
  }

  public static class Combines {
    /// <summary>
    /// The combined value of <paramref name="values"/>. With none: total and count 0, the others null (unreadable).
    /// </summary>
    public static float? Of(Combine combine, IReadOnlyCollection<float> values) {
      if (combine == Combine.Count) {
        return values.Count;
      }
      if (values.Count == 0) {
        return combine == Combine.Total ? 0f : null;
      }
      return combine switch {
        Combine.Total => values.Sum(),
        Combine.Lowest => values.Min(),
        Combine.Highest => values.Max(),
        _ => values.Sum() / values.Count,
      };
    }
  }

  public enum ValueOp {
    /// <summary>Just A.</summary>
    None,
    Add,
    Subtract,
    Multiply,
    Divide,
    Min,
    Max,
  }

  /// <summary>One side of a <see cref="ValueExpr"/>: a number, or a reading (any measure, variables included).</summary>
  public sealed class Operand {
    public float Number;
    /// <summary>Null: <see cref="Number"/>. Its direction, threshold and latch are not used.</summary>
    public MeasureCondition Reading;

    public static Operand Of(float number) => new() { Number = number };

    public static Operand Of(MeasureCondition reading) => new() { Reading = reading };

    public bool IsNumber => Reading == null;

    public float? Value(IReadings readings) => IsNumber ? Number : Reading.ReadValue(readings);
  }

  /// <summary>
  /// The value a variable action sets: "A" or "A op B" (one operation; longer formulas go through local variables),
  /// or <see cref="Keep"/> (an "otherwise" that leaves the variable as it is). As text, tokens with one space
  /// between: a number (invariant culture) or a reading as its block text ("M[…]", <see cref="ProgramText"/>),
  /// and op one of "+ - * / min max".
  /// </summary>
  public sealed class ValueExpr {
    public const string Keep = "keep";

    public Operand A;
    public ValueOp Op;
    /// <summary>Null with <see cref="ValueOp.None"/>.</summary>
    public Operand B;

    public ValueExpr(Operand a, ValueOp op = ValueOp.None, Operand b = null) {
      A = a;
      Op = op;
      B = op == ValueOp.None ? null : b ?? Operand.Of(0);
    }

    public static ValueExpr Of(float number) => new(Operand.Of(number));

    public static bool IsKeep(string state) => state == Keep;

    private static readonly string[] OpTokens = { "", "+", "-", "*", "/", "min", "max" };

    public static string Token(ValueOp op) => OpTokens[(int) op];

    public override string ToString() {
      var sb = new StringBuilder();
      Write(sb, A);
      if (Op != ValueOp.None) {
        sb.Append(' ').Append(Token(Op)).Append(' ');
        Write(sb, B);
      }
      return sb.ToString();
    }

    private static void Write(StringBuilder sb, Operand operand) {
      if (operand.IsNumber) {
        sb.Append(operand.Number.ToString("R", CultureInfo.InvariantCulture));
      } else {
        ProgramText.WriteNode(sb, operand.Reading);
      }
    }

    /// <summary>Reads <see cref="ToString"/>'s text; false for "keep" or text that isn't an expression.</summary>
    public static bool TryParse(string text, out ValueExpr expr) {
      expr = null;
      if (string.IsNullOrEmpty(text) || IsKeep(text)) {
        return false;
      }
      var tokens = text.Split(' ');
      if (tokens.Length != 1 && tokens.Length != 3) {
        return false;
      }
      if (!TryOperand(tokens[0], out var a)) {
        return false;
      }
      if (tokens.Length == 1) {
        expr = new ValueExpr(a);
        return true;
      }
      var op = Array.IndexOf(OpTokens, tokens[1]);
      if (op <= 0 || !TryOperand(tokens[2], out var b)) {
        return false;
      }
      expr = new ValueExpr(a, (ValueOp) op, b);
      return true;
    }

    private static bool TryOperand(string token, out Operand operand) {
      operand = null;
      if (token.StartsWith("M[", StringComparison.Ordinal)) {
        try {
          if (ProgramText.ReadNodeOrEmpty(token) is MeasureCondition m) {
            operand = Operand.Of(m);
            return true;
          }
        } catch (FormatException) {
        }
        return false;
      }
      if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
          && !float.IsNaN(number) && !float.IsInfinity(number)) {
        operand = Operand.Of(number);
        return true;
      }
      return false;
    }

    /// <summary>The value now; null when a side can't be read or the result isn't a number (÷ 0): keep the old one.</summary>
    public float? Evaluate(IReadings readings) {
      var a = A.Value(readings);
      if (a == null) {
        return null;
      }
      if (Op == ValueOp.None) {
        return a;
      }
      var b = B.Value(readings);
      if (b == null) {
        return null;
      }
      float value = Op switch {
        ValueOp.Add => a.Value + b.Value,
        ValueOp.Subtract => a.Value - b.Value,
        ValueOp.Multiply => a.Value * b.Value,
        ValueOp.Divide => b.Value == 0f ? float.NaN : a.Value / b.Value,
        ValueOp.Min => Math.Min(a.Value, b.Value),
        _ => Math.Max(a.Value, b.Value),
      };
      return float.IsNaN(value) || float.IsInfinity(value) ? null : value;
    }

    /// <summary>The readings it uses (for the variables a building reads).</summary>
    public IEnumerable<MeasureCondition> Readings() {
      if (!A.IsNumber) {
        yield return A.Reading;
      }
      if (B is { IsNumber: false }) {
        yield return B.Reading;
      }
    }
  }

  public static class VariableNames {
    /// <summary>The longest name.</summary>
    public const int MaxLength = 24;

    /// <summary>A name as kept: trimmed, one line, at most <see cref="MaxLength"/>; empty when nothing is left.</summary>
    public static string Clean(string name) {
      var one = (name ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
      return one.Length > MaxLength ? one.Substring(0, MaxLength).TrimEnd() : one;
    }
  }
}
