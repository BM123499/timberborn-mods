using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;

namespace TimberProfiler.Core {
  /// <summary>
  /// Reads the shape of a method's IL: its size and whether it loops (a branch jumps backwards). A short method
  /// without loops does a small, fixed amount of work per call: a hook costs more than it does, its time is part of
  /// its caller's anyway, and such methods are the ones called millions of times (from any thread), where hooking
  /// and unhooking them is the most dangerous.
  /// </summary>
  public static class IlShape {
    /// <summary>The largest IL of a method without loops that is left untimed (inside its caller's time).</summary>
    public const int ShortMethodBytes = 160;

    private static readonly OpCode[] OneByte = new OpCode[256];
    private static readonly OpCode[] TwoByte = new OpCode[256];
    private static readonly bool[] HasOneByte = new bool[256];
    private static readonly bool[] HasTwoByte = new bool[256];

    static IlShape() {
      foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)) {
        if (!(field.GetValue(null) is OpCode code)) continue;
        var value = (ushort)code.Value;
        if (code.Size == 1) {
          OneByte[value] = code;
          HasOneByte[value] = true;
        } else if ((value >> 8) == 0xFE) {
          TwoByte[value & 0xFF] = code;
          HasTwoByte[value & 0xFF] = true;
        }
      }
    }

    /// <summary>True for a method small enough and without loops to be left inside its caller's time.</summary>
    public static bool IsShortWithoutLoops(byte[] il) =>
        il != null && il.Length <= ShortMethodBytes && !HasLoop(il);

    /// <summary>True when a branch jumps backwards (or the IL cannot be read: treated as possibly looping).</summary>
    public static bool HasLoop(byte[] il) {
      var at = 0;
      while (at < il.Length) {
        var start = at;
        OpCode code;
        if (il[at] == 0xFE) {
          if (at + 1 >= il.Length || !HasTwoByte[il[at + 1]]) return true;
          code = TwoByte[il[at + 1]];
          at += 2;
        } else {
          if (!HasOneByte[il[at]]) return true;
          code = OneByte[il[at]];
          at += 1;
        }
        switch (code.OperandType) {
          case OperandType.InlineNone: break;
          case OperandType.ShortInlineBrTarget: {
            if (at + 1 > il.Length) return true;
            var offset = (sbyte)il[at];
            at += 1;
            if (at + offset <= start) return true;
            break;
          }
          case OperandType.InlineBrTarget: {
            if (at + 4 > il.Length) return true;
            var offset = ReadInt(il, at);
            at += 4;
            if (at + offset <= start) return true;
            break;
          }
          case OperandType.InlineSwitch: {
            if (at + 4 > il.Length) return true;
            var count = ReadInt(il, at);
            at += 4;
            if (count < 0 || at + 4L * count > il.Length) return true;
            var end = at + 4 * count;
            for (var i = 0; i < count; i++) {
              if (end + ReadInt(il, at + 4 * i) <= start) return true;
            }
            at = end;
            break;
          }
          case OperandType.ShortInlineI:
          case OperandType.ShortInlineVar: at += 1; break;
          case OperandType.InlineVar: at += 2; break;
          case OperandType.InlineI8:
          case OperandType.InlineR: at += 8; break;
          default: at += 4; break;
        }
      }
      return at != il.Length;
    }

    private static int ReadInt(IReadOnlyList<byte> il, int at) =>
        il[at] | (il[at + 1] << 8) | (il[at + 2] << 16) | (il[at + 3] << 24);
  }
}
