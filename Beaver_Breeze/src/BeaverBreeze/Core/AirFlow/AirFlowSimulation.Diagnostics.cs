using System;
using System.Text;

namespace BeaverBreeze.Core.AirFlow {
  // Checks and reports on the flow: the live service's health check, tests and tools.
  public sealed partial class AirFlowSimulation {

    /// <summary>
    /// True if any checked face flow or reference speed is NaN / infinite (every stride-th value; a bad value
    /// spreads through the whole flow within a few steps, so a sparse check finds it).
    /// </summary>
    public bool HasNonFinite(int stride = 61) {
      foreach (var a in new[] { _fx, _fy, _fz, _refSpeed }) {
        for (var i = 0; i < a.Length; i += stride) {
          if (!float.IsFinite(a[i])) {
            return true;
          }
        }
      }
      return false;
    }

    /// <summary>Count of reference speeds that are NaN / infinite.</summary>
    public int NonFiniteReferenceCount() {
      var n = 0;
      foreach (var v in _refSpeed) {
        if (!float.IsFinite(v)) {
          n++;
        }
      }
      return n;
    }

    /// <summary>Mean |face flow| per axis over every stride-th face.</summary>
    public void MeanAbsFlows(out float x, out float y, out float z, int stride = 61) {
      float Mean(float[] a) {
        double sum = 0;
        var n = 0;
        for (var i = 0; i < a.Length; i += stride) {
          sum += Math.Abs(a[i]);
          n++;
        }
        return n > 0 ? (float) (sum / n) : 0f;
      }
      x = Mean(_fx);
      y = Mean(_fy);
      z = Mean(_fz);
    }

    /// <summary>
    /// Per level, mean |z face flow| over its top faces and mean |x| + |y| face flow; and the strongest z face
    /// (cell coordinates of the cell below it).
    /// </summary>
    public string VerticalReport() {
      var layer = _nx * _ny;
      var sb = new StringBuilder();
      var maxZ = 0f;
      int mx = 0, my = 0, mz = 0;
      for (var cz = 0; cz < _nz; cz++) {
        double z = 0, h = 0;
        for (var i = 0; i < layer; i++) {
          var v = Math.Abs(_fz[layer * (cz + 1) + i]);
          z += v;
          if (v > maxZ) {
            maxZ = v;
            mx = i % _nx;
            my = i / _nx;
            mz = cz;
          }
        }
        for (var i = 0; i < (_nx + 1) * _ny; i++) {
          h += Math.Abs(_fx[(_nx + 1) * _ny * cz + i]);
        }
        for (var i = 0; i < _nx * (_ny + 1); i++) {
          h += Math.Abs(_fy[_nx * (_ny + 1) * cz + i]);
        }
        sb.Append($" {cz}:{z / layer:F2}/{h / layer:F2}");
      }
      return $"max |fz| {maxZ:F2} above cell ({mx}, {my}, {mz}); per level |z|/|xy|:" + sb;
    }

    /// <summary>Net air leaving a cell (0 when mass-conserving).</summary>
    public float Divergence(int cx, int cy, int cz) {
      var g = Grid;
      return _fx[g.FaceX(cx + 1, cy, cz)] - _fx[g.FaceX(cx, cy, cz)]
             + _fy[g.FaceY(cx, cy + 1, cz)] - _fy[g.FaceY(cx, cy, cz)]
             + _fz[g.FaceZ(cx, cy, cz + 1)] - _fz[g.FaceZ(cx, cy, cz)];
    }

    /// <summary>Speeds quantised to bytes over [0, valueScale], in WindGrid cell order.</summary>
    public byte[] SpeedsToBytes(float valueScale) {
      var output = new byte[Grid.CellCount];
      var toByte = 255f / valueScale;
      for (var cz = 0; cz < _nz; cz++) {
        for (var cy = 0; cy < _ny; cy++) {
          for (var cx = 0; cx < _nx; cx++) {
            var q = (int) (Speed(cx, cy, cz) * toByte + 0.5f);
            output[Grid.Index(cx, cy, cz)] = (byte) CoreMath.Clamp(q, 0, 255);
          }
        }
      }
      return output;
    }
  }
}
