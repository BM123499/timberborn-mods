using System.Collections.Generic;
using Timberborn.BlockSystem;
using Timberborn.Coordinates;
using Timberborn.WaterBuildings;
using UnityEngine;

namespace BuildingRules.Logic {

  /// <summary>
  /// The game's "Synchronize with adjacent floodgates", for a height a rule sets: the connected gates with the box
  /// ticked follow it, keeping their tops level. A gate whose own rules set its height keeps it; between two such
  /// gates each other one follows the nearer (so none is moved back and forth).
  /// </summary>
  internal static class FloodgateRow {
    // Reused by every call (it runs each check): emptied when done, so no gate is kept after a game is left.
    private static readonly List<Floodgate> Row = new();
    private static readonly HashSet<Floodgate> Found = new();
    private static readonly List<Floodgate> Spread = new();
    private static readonly Dictionary<Floodgate, Floodgate> Leader = new();
    private static readonly List<Floodgate> Near = new();
    private static readonly System.Comparison<Floodgate> ByCell = (a, b) => {
      var (p, q) = (Cell(a), Cell(b));
      return p.x != q.x ? p.x.CompareTo(q.x) : p.y != q.y ? p.y.CompareTo(q.y) : p.z.CompareTo(q.z);
    };

    public static void Follow(Floodgate source, IBlockService blocks) {
      if (!source.IsSynchronized) {
        return;
      }
      try {
        Row.Add(source);
        Found.Add(source);
        for (var i = 0; i < Row.Count; i++) {
          Beside(Row[i], blocks);
          foreach (var next in Near) {
            if (Found.Add(next)) {
              Row.Add(next);
            }
          }
        }
        if (Row.Count > 1) {
          Level(source, blocks);
        }
      } finally {
        Row.Clear();
        Found.Clear();
        Spread.Clear();
        Leader.Clear();
        Near.Clear();
      }
    }

    private static void Level(Floodgate source, IBlockService blocks) {
      // Spread out from every ruled gate at once; in a fixed order, so all of them agree on who follows whom.
      foreach (var gate in Row) {
        if (gate == source || HasOwnHeight(gate)) {
          Spread.Add(gate);
        }
      }
      Spread.Sort(ByCell);
      foreach (var gate in Spread) {
        Leader[gate] = gate;
      }
      for (var i = 0; i < Spread.Count; i++) {
        var gate = Spread[i];
        Beside(gate, blocks);
        foreach (var next in Near) {
          if (Found.Contains(next) && !Leader.ContainsKey(next)) {
            Leader[next] = Leader[gate];
            Spread.Add(next);
          }
        }
      }
      foreach (var gate in Spread) {
        if (Leader[gate] == source && gate != source && !HasOwnHeight(gate)) {
          gate.SetHeight(source.PositionedHeight - Cell(gate).z);
        }
      }
    }

    private static bool HasOwnHeight(Floodgate gate) =>
        gate.GetComponent<LogicBuilding>() is { } logic && logic.ControlsHeight;

    private static Vector3Int Cell(Floodgate gate) => gate.GetComponent<BlockObject>().Coordinates;

    /// <summary>Fills <see cref="Near"/> with the synchronized gates next to one, found as the game finds them.</summary>
    private static void Beside(Floodgate gate, IBlockService blocks) {
      Near.Clear();
      var cell = Cell(gate);
      foreach (var delta in Deltas.Neighbors4Vector3Int) {
        for (var up = 0; up < gate.MaxHeight; up++) {
          var next = blocks.GetBottomObjectComponentAt<Floodgate>(cell + delta + new Vector3Int(0, 0, up));
          if (next && next.IsSynchronized) {
            Near.Add(next);
          }
        }
      }
    }
  }
}
