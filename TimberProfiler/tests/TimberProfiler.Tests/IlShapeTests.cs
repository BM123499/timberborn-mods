using System.Reflection;
using System.Runtime.CompilerServices;
using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests {
  public class IlShapeTests {
    private static byte[] Il(string name) =>
        typeof(IlShapeTests).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!
            .GetMethodBody()!.GetILAsByteArray()!;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Straight(byte[] cells, int x, int y, int width) {
      if (x < 0 || y < 0 || x >= width) return false;
      return cells[y * width + x] >= 128;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ForLoop(int[] values) {
      var sum = 0;
      for (var i = 0; i < values.Length; i++) sum += values[i];
      return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WhileLoop(int n) {
      while (n > 1) n = n % 2 == 0 ? n / 2 : 3 * n + 1;
      return n;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Switch(int value) {
      switch (value) {
        case 0: return "zero";
        case 1: return "one";
        case 2: return "two";
        case 3: return "three";
        default: return "many";
      }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long Constants(long a, double b) => a * 1234567890123L + (long)(b * 2.5);

    [Fact]
    public void StraightCodeHasNoLoop() {
      Assert.False(IlShape.HasLoop(Il(nameof(Straight))));
      Assert.False(IlShape.HasLoop(Il(nameof(Switch))));
      Assert.False(IlShape.HasLoop(Il(nameof(Constants))));
      Assert.True(IlShape.IsShortWithoutLoops(Il(nameof(Straight))));
    }

    [Fact]
    public void LoopsAreFound() {
      Assert.True(IlShape.HasLoop(Il(nameof(ForLoop))));
      Assert.True(IlShape.HasLoop(Il(nameof(WhileLoop))));
      Assert.False(IlShape.IsShortWithoutLoops(Il(nameof(ForLoop))));
    }

    [Fact]
    public void LongOrUnreadableCodeIsKept() {
      var longStraight = new byte[IlShape.ShortMethodBytes + 1];  // nop x N
      Assert.False(IlShape.HasLoop(longStraight));
      Assert.False(IlShape.IsShortWithoutLoops(longStraight));
      Assert.True(IlShape.HasLoop(new byte[] { 0x2B }));  // br.s with its operand missing
      Assert.True(IlShape.HasLoop(new byte[] { 0x2B, 0xFE }));  // br.s -2: jumps to itself
      Assert.False(IlShape.IsShortWithoutLoops(null));
    }
  }
}
