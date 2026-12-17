using System;
using System.Collections.Generic;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>
  /// Keeps fans from pumping a sealed space. A pin on a face between an open cell and a solid one (a fan body)
  /// puts air into the open cell's space or takes it out. In a space that reaches no map edge and no sky, any
  /// surplus would raise (or lower) the pressure without limit, so there the larger side is scaled down to the
  /// smaller. A fan inside with open space behind it already takes in what it blows out and is unchanged, as are an
  /// intake and an extract fan together. A surplus of air blown in (a fan with its back to a wall) is drawn back
  /// through the open faces beside and above the blowing building; if it has none (a fan set into a wall), the
  /// surplus side is scaled down instead. Open air is left alone (a wall-mounted fan still blows, taking its air
  /// from nowhere).
  /// </summary>
  internal sealed class PinBalance {

    private const int Vented = 1;  // region id of everything that reaches a map edge or the sky

    private int[] _region;  // per cell: 0 = not visited
    private readonly List<int> _visited = new();
    private readonly Stack<int> _stack = new();

    /// <summary>The pins with sealed spaces balanced: the given array if nothing needed scaling.</summary>
    public FacePin[] Apply(WindGrid g, bool[] solid, FacePin[] pins) {
      // Per pin: the sealed region it fills or drains (0 = neither) and the flow into it.
      int[] regions = null;
      float[] into = null;
      var next = Vented + 1;
      var buildings = new Dictionary<int, List<int>>();  // per region: the solid cells blowing into it
      for (var k = 0; k < pins.Length; k++) {
        if (!Boundary(g, solid, pins[k], out var cell, out var wall, out var sign)) {
          continue;
        }
        _region ??= new int[g.CellCount];
        var region = _region[cell] != 0 ? _region[cell] : Fill(g, solid, cell, next++);
        if (region != Vented) {
          regions ??= new int[pins.Length];
          into ??= new float[pins.Length];
          regions[k] = region;
          into[k] = sign * pins[k].Flow;
          if (into[k] > 0f) {
            if (!buildings.TryGetValue(region, out var cells)) {
              buildings[region] = cells = new List<int>();
            }
            cells.Add(wall);
          }
        }
      }
      if (regions == null) {
        ClearRegions();
        return pins;
      }
      var totals = new Dictionary<int, (float In, float Out)>();
      for (var k = 0; k < pins.Length; k++) {
        if (regions[k] != 0) {
          totals.TryGetValue(regions[k], out var t);
          totals[regions[k]] = (t.In + Math.Max(0f, into[k]), t.Out + Math.Max(0f, -into[k]));
        }
      }
      var balanced = (FacePin[]) pins.Clone();
      var intakes = new List<FacePin>();
      var taken = new HashSet<(uint, uint)>();
      foreach (var pin in pins) {
        taken.Add((pin.Axis, pin.Face));
      }
      foreach (var region in new List<int>(totals.Keys)) {
        var (i, o) = totals[region];
        if (i <= o || !buildings.TryGetValue(region, out var cells)) {
          continue;
        }
        var first = intakes.Count;
        foreach (var wall in cells) {
          AddIntakes(g, wall, region, taken, intakes);
        }
        var count = intakes.Count - first;
        if (count == 0) {
          continue;
        }
        for (var n = first; n < intakes.Count; n++) {
          var pin = intakes[n];
          pin.Flow *= (i - o) / count;
          intakes[n] = pin;
        }
        totals[region] = (i, i);
      }
      for (var k = 0; k < pins.Length; k++) {
        if (regions[k] == 0) {
          continue;
        }
        var (i, o) = totals[regions[k]];
        var side = into[k] > 0f ? i : o;
        if (side > 0f) {
          balanced[k].Flow *= Math.Min(i, o) / side;
        }
      }
      ClearRegions();
      if (intakes.Count == 0) {
        return balanced;
      }
      intakes.InsertRange(0, balanced);
      return intakes.ToArray();
    }

    private void ClearRegions() {
      foreach (var i in _visited) {
        _region[i] = 0;
      }
      _visited.Clear();
    }

    // The faces between a solid cell and the region's air beside and above it, as pins drawing air into it
    // (flow 1 or -1, to be scaled by the caller).
    private void AddIntakes(WindGrid g, int wall, int region, HashSet<(uint, uint)> taken, List<FacePin> into) {
      int nx = g.Nx, ny = g.Ny, layer = nx * ny;
      int x = wall % nx, y = wall / nx % ny, z = wall / layer;
      void Add(bool inMap, int cell, uint axis, int face, float sign) {
        if (inMap && _region[cell] == region && taken.Add((axis, (uint) face))) {
          into.Add(new FacePin { Axis = axis, Face = (uint) face, Flow = sign });
        }
      }
      Add(x > 0, wall - 1, 0u, g.FaceX(x, y, z), 1f);
      Add(x < nx - 1, wall + 1, 0u, g.FaceX(x + 1, y, z), -1f);
      Add(y > 0, wall - nx, 1u, g.FaceY(x, y, z), 1f);
      Add(y < ny - 1, wall + nx, 1u, g.FaceY(x, y + 1, z), -1f);
      Add(z < g.Nz - 1, wall + layer, 2u, g.FaceZ(x, y, z + 1), -1f);
    }

    // Whether exactly one side of the pin's face is open: that cell, the solid one, and the sign of a positive flow
    // into the open cell.
    // Faces on the map border count as open on the outside, so they never need balancing.
    private static bool Boundary(WindGrid g, bool[] solid, in FacePin pin, out int cell, out int wall,
                                 out float sign) {
      int nx = g.Nx, ny = g.Ny, nz = g.Nz;
      var face = (int) pin.Face;
      int x, y, z, dx = 0, dy = 0, dz = 0;
      if (pin.Axis == 0u) {
        x = face % (nx + 1);
        y = face / (nx + 1) % ny;
        z = face / (nx + 1) / ny;
        dx = 1;
      } else if (pin.Axis == 1u) {
        x = face % nx;
        y = face / nx % (ny + 1);
        z = face / nx / (ny + 1);
        dy = 1;
      } else {
        x = face % nx;
        y = face / nx % ny;
        z = face / nx / ny;
        dz = 1;
      }
      cell = wall = 0;
      sign = 0f;
      if (x - dx < 0 || y - dy < 0 || z - dz < 0 || x >= nx || y >= ny || z >= nz) {
        return false;
      }
      var after = g.Index(x, y, z);
      var before = g.Index(x - dx, y - dy, z - dz);
      if (solid[after] == solid[before]) {
        return false;
      }
      cell = solid[after] ? before : after;
      wall = solid[after] ? after : before;
      sign = solid[after] ? -1f : 1f;
      return true;
    }

    // Marks the open space around `start` with `id`, or with Vented as soon as it turns out to reach outside.
    private int Fill(WindGrid g, bool[] solid, int start, int id) {
      int nx = g.Nx, ny = g.Ny, nz = g.Nz, layer = nx * ny;
      var first = _visited.Count;
      var vented = false;
      _stack.Clear();
      Visit(start);
      while (!vented && _stack.Count > 0) {
        var i = _stack.Pop();
        int x = i % nx, y = i / nx % ny, z = i / layer;
        if (x == 0 || y == 0 || x == nx - 1 || y == ny - 1 || z == nz - 1) {
          vented = true;
          break;
        }
        Visit(i - 1);
        Visit(i + 1);
        Visit(i - nx);
        Visit(i + nx);
        if (z > 0) {
          Visit(i - layer);
        }
        Visit(i + layer);  // pushed last: up is tried first, the short way out of open air
      }
      if (vented) {
        for (var v = first; v < _visited.Count; v++) {
          _region[_visited[v]] = Vented;
        }
        return Vented;
      }
      return id;

      void Visit(int i) {
        if (solid[i]) {
          return;
        }
        if (_region[i] == Vented) {
          vented = true;
        } else if (_region[i] == 0) {
          _region[i] = id;
          _visited.Add(i);
          _stack.Push(i);
        }
      }
    }

  }
}
