using System.Collections.Generic;
using System.Linq;
using Timberborn.BlockSystem;
using Timberborn.Coordinates;
using Timberborn.WaterBuildings;
using UnityEngine;

namespace BeaverLogic.Logic {

  /// <summary>
  /// The game's "Synchronize with adjacent floodgates", for a height a rule sets: the connected gates with the box
  /// ticked follow it, keeping their tops level. A gate whose own rules set its height keeps it; between two such
  /// gates each other one follows the nearer (so none is moved back and forth).
  /// </summary>
  internal static class FloodgateRow {
    public static void Follow(Floodgate source, IBlockService blocks) {
      if (!source.IsSynchronized) {
        return;
      }
      var row = new List<Floodgate> { source };
      var found = new HashSet<Floodgate> { source };
      for (var i = 0; i < row.Count; i++) {
        foreach (var next in Beside(row[i], blocks)) {
          if (found.Add(next)) {
            row.Add(next);
          }
        }
      }
      if (row.Count == 1) {
        return;
      }
      // Spread out from every ruled gate at once; in a fixed order, so all of them agree on who follows whom.
      var ruled = row.Where(HasOwnHeight).Append(source).Distinct()
          .OrderBy(g => Cell(g).x).ThenBy(g => Cell(g).y).ThenBy(g => Cell(g).z).ToList();
      var leader = ruled.ToDictionary(g => g, g => g);
      var queue = new Queue<Floodgate>(ruled);
      while (queue.Count > 0) {
        var gate = queue.Dequeue();
        foreach (var next in Beside(gate, blocks)) {
          if (found.Contains(next) && !leader.ContainsKey(next)) {
            leader[next] = leader[gate];
            queue.Enqueue(next);
          }
        }
      }
      foreach (var pair in leader) {
        if (pair.Value == source && pair.Key != source && !HasOwnHeight(pair.Key)) {
          pair.Key.SetHeight(source.PositionedHeight - Cell(pair.Key).z);
        }
      }
    }

    private static bool HasOwnHeight(Floodgate gate) =>
        gate.GetComponent<LogicBuilding>() is { } logic && logic.ControlsHeight;

    private static Vector3Int Cell(Floodgate gate) => gate.GetComponent<BlockObject>().Coordinates;

    /// <summary>The synchronized gates next to one, found as the game finds them.</summary>
    private static IEnumerable<Floodgate> Beside(Floodgate gate, IBlockService blocks) {
      var cell = Cell(gate);
      foreach (var delta in Deltas.Neighbors4Vector3Int) {
        for (var up = 0; up < gate.MaxHeight; up++) {
          var next = blocks.GetBottomObjectComponentAt<Floodgate>(cell + delta + new Vector3Int(0, 0, up));
          if (next && next.IsSynchronized) {
            yield return next;
          }
        }
      }
    }
  }
}
