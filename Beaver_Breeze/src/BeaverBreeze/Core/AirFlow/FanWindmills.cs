using System;
using System.Collections.Generic;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>
  /// Balance rule for fans in the air flow: each fan lends its strength to at most one windmill. In the solved
  /// air a fan's air also reaches windmills beside, behind (suction) or past another windmill, so without this
  /// rule one fan could raise several windmills to the cap and pay for itself.
  /// Each fan is paired with the rotor near it where the fan adds the most air (the air's speed above the
  /// wind alone), greedily over all pairs (most first); a rotor is paired with at most one fan.
  /// Rotors within reach of a fan but not paired are reported too: they may not gain from fans.
  /// </summary>
  public static class FanWindmills {

    /// <summary>Added speed (average-wind units) below which a rotor doesn't count as fed by a fan.</summary>
    public const float MinSpeed = 0.05f;

    /// <summary>Extra reach (cells) beyond a jet's length and the fan's depth, for rotors fed from the side.</summary>
    public const int ExtraReach = 4;

    /// <param name="rotorCells">Cell indices of windmill rotors.</param>
    /// <param name="addedAt">Speed the fans add at a cell index (the air's speed above the wind alone).</param>
    /// <param name="granted">Filled with the rotor cells that may take a fan's strength.</param>
    /// <param name="near">Filled with the rotor cells within reach of a fan (granted ones included).</param>
    public static void Assign(WindGrid g, IReadOnlyList<FanJet> jets, IReadOnlyCollection<int> rotorCells,
                              Func<int, float> addedAt, HashSet<int> granted, HashSet<int> near) {
      granted.Clear();
      near.Clear();
      if (jets.Count == 0 || rotorCells.Count == 0) {
        return;
      }
      var layer = g.Nx * g.Ny;
      var pairs = new List<(float speed, int fan, int rotor)>();
      foreach (var rotor in rotorCells) {
        var rest = rotor % layer;
        float cx = rest % g.Nx + 0.5f, cy = rest / g.Nx + 0.5f;
        var speed = float.NaN;
        for (var f = 0; f < jets.Count; f++) {
          var jet = jets[f];
          var reach = jet.Length + Math.Max(1, jet.Depth) + ExtraReach;
          float dx = cx - jet.Ox, dy = cy - jet.Oy;
          if (dx * dx + dy * dy > reach * reach) {
            continue;
          }
          near.Add(rotor);
          if (float.IsNaN(speed)) {
            speed = addedAt(rotor);
          }
          if (speed >= MinSpeed) {
            pairs.Add((speed, f, rotor));
          }
        }
      }
      pairs.Sort((a, b) => b.speed.CompareTo(a.speed));
      var fanUsed = new bool[jets.Count];
      foreach (var (_, fan, rotor) in pairs) {
        if (fanUsed[fan] || granted.Contains(rotor)) {
          continue;
        }
        fanUsed[fan] = true;
        granted.Add(rotor);
      }
    }
  }
}
