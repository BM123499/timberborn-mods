using System;
using System.IO;
using System.IO.Compression;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>
  /// The smog in a save: one byte per cell on a square-root scale (faint smog keeps its detail: the smallest step
  /// is 1.5e-5, about 2% at the harmful level), deflated (clean air packs to almost nothing) and base64 text. The
  /// header holds the grid it was taken on; a different grid (map, cell size) restores nothing.
  /// </summary>
  public static class SmogSnapshot {

    private const byte Version = 1;
    private const int HeaderInts = 6;

    public static string Encode(WindGrid grid, float[] concentrations) {
      if (concentrations.Length != grid.CellCount) {
        throw new ArgumentException("concentrations do not match the grid");
      }
      using var output = new MemoryStream();
      using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true)) {
        var header = new byte[1 + 4 * HeaderInts];
        header[0] = Version;
        var ints = Header(grid);
        Buffer.BlockCopy(ints, 0, header, 1, 4 * HeaderInts);
        deflate.Write(header, 0, header.Length);
        var bytes = new byte[concentrations.Length];
        for (var i = 0; i < bytes.Length; i++) {
          bytes[i] = ToByte(concentrations[i]);
        }
        deflate.Write(bytes, 0, bytes.Length);
      }
      return Convert.ToBase64String(output.GetBuffer(), 0, (int) output.Length);
    }

    /// <summary>Fills `concentrations` from a snapshot; false (nothing written) if it is for another grid or broken.</summary>
    public static bool TryDecode(string text, WindGrid grid, float[] concentrations, out string problem) {
      problem = null;
      if (concentrations.Length != grid.CellCount) {
        problem = "concentrations do not match the grid";
        return false;
      }
      try {
        using var input = new MemoryStream(Convert.FromBase64String(text));
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        var header = new byte[1 + 4 * HeaderInts];
        if (!ReadAll(deflate, header) || header[0] != Version) {
          problem = "unknown format";
          return false;
        }
        var saved = new int[HeaderInts];
        Buffer.BlockCopy(header, 1, saved, 0, 4 * HeaderInts);
        var expected = Header(grid);
        for (var k = 0; k < HeaderInts; k++) {
          if (saved[k] != expected[k]) {
            problem = $"saved on another air grid ({string.Join("x", saved)}, now {string.Join("x", expected)})";
            return false;
          }
        }
        var bytes = new byte[grid.CellCount];
        if (!ReadAll(deflate, bytes)) {
          problem = "data cut short";
          return false;
        }
        for (var i = 0; i < bytes.Length; i++) {
          concentrations[i] = FromByte(bytes[i]);
        }
        return true;
      } catch (Exception e) when (e is FormatException || e is InvalidDataException || e is IOException) {
        problem = e.Message;
        return false;
      }
    }

    public static byte ToByte(float concentration) {
      var c = concentration > 0f ? (concentration < 1f ? concentration : 1f) : 0f;
      return (byte) Math.Round(Math.Sqrt(c) * 255.0);
    }

    public static float FromByte(byte value) {
      var s = value / 255f;
      return s * s;
    }

    private static int[] Header(WindGrid g) =>
        new[] { g.MapX, g.MapY, g.MapZ, g.CellSize, g.LayerHeight, g.BaseZ };

    private static bool ReadAll(Stream stream, byte[] buffer) {
      var read = 0;
      while (read < buffer.Length) {
        var n = stream.Read(buffer, read, buffer.Length - read);
        if (n <= 0) {
          return false;
        }
        read += n;
      }
      return true;
    }
  }
}
