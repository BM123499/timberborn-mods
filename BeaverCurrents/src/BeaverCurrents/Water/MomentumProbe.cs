using System;

namespace BeaverCurrents.Water {
  /// <summary>
  /// What momentum did to each face in the last water steps, for the momentum overlay (dev mode, Alt+J;
  /// <see cref="Overlay.WaterFlowOverlay"/>). Written by <see cref="Patches.OutflowPatch"/> on the water threads only
  /// while <see cref="On"/>: nothing is recorded otherwise. Same layout and rules as the flow record
  /// (<see cref="WaterMomentumState"/>): 2D column index x 4 directions, each call writes only its own entries, each
  /// entry carries the step that wrote it. Read on the main thread without locks: a dev view, a torn read is harmless.
  /// </summary>
  internal static class MomentumProbe {

    /// <summary>What momentum did to a face.</summary>
    public const byte None = 0, Applied = 1, Fall = 2, LeftToGame = 3;

    public static volatile bool On;

    private static volatile float[] _change = Array.Empty<float>();
    private static volatile byte[] _kind = Array.Empty<byte>();
    private static volatile int[] _step = Array.Empty<int>();

    /// <summary>Makes the buffers fit the map (main thread, before <see cref="On"/>).</summary>
    public static void Ensure(int size) {
      if (_step.Length == size) {
        return;
      }
      _change = new float[size];
      _kind = new byte[size];
      _step = new int[size];
    }

    public static void Release() {
      On = false;
      _step = Array.Empty<int>();
      _kind = Array.Empty<byte>();
      _change = Array.Empty<float>();
    }

    /// <summary>A face's change by momentum this step (m³/s per metre; + = more outflow) and its kind (water threads).</summary>
    public static void Write(int cell, int direction, float change, byte kind) {
      var changes = _change;
      var kinds = _kind;
      var steps = _step;
      var i = cell * 4 + direction;
      if ((uint) i < (uint) steps.Length && steps.Length == kinds.Length && steps.Length == changes.Length) {
        changes[i] = change;
        kinds[i] = kind;
        steps[i] = WaterMomentumState.Step;
      }
    }

    /// <summary>A face's last record, if written in the current or the last water step; else <see cref="None"/>.</summary>
    public static byte Read(int cell, int direction, out float change) {
      var changes = _change;
      var kinds = _kind;
      var steps = _step;
      var i = cell * 4 + direction;
      change = 0f;
      if ((uint) i >= (uint) steps.Length || steps.Length != kinds.Length || steps.Length != changes.Length
          || steps[i] < WaterMomentumState.Step - 1) {
        return None;
      }
      change = changes[i];
      return kinds[i];
    }
  }
}
