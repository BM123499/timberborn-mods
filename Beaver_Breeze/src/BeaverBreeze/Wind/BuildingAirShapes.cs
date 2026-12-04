using System.Collections.Generic;
using BeaverBreeze.Core;
using Timberborn.BlockSystem;
using Timberborn.Buildings;
using Timberborn.Coordinates;
using Timberborn.TemplateSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// The air shape of buildings from their finished 3D models (BuildingAirShape): per block, solid, porous (a drag)
  /// or open. Measured once per building type, orientation and flip, from the first finished building of that
  /// kind, in tiles relative to the building's Coordinates; null when the model cannot be read (the caller then
  /// falls back to the blocks' occupations). Main thread (reads meshes).
  /// </summary>
  internal sealed class BuildingAirShapes {

    private readonly Dictionary<(string, Orientation, FlipMode), Dictionary<Vector3Int, byte>> _shapes = new();

    /// <summary>Building types measured so far (for the log).</summary>
    public int Count => _shapes.Count;

    public Dictionary<Vector3Int, byte> Of(BlockObject blockObject) {
      // Our own buildings (fan, chimney) keep their block rules: the fan jets are tuned to a solid body.
      if (!blockObject.TryGetComponent<TemplateSpec>(out var template) || template.TemplateName == null
          || template.TemplateName.StartsWith("Breeze", System.StringComparison.Ordinal)) {
        return null;
      }
      var key = (template.TemplateName, blockObject.Orientation, blockObject.FlipMode);
      if (!_shapes.TryGetValue(key, out var shape)) {
        _shapes[key] = shape = Measure(blockObject, template.TemplateName);
      }
      return shape;
    }

    private static Dictionary<Vector3Int, byte> Measure(BlockObject blockObject, string name) {
      using var perf = Diagnostics.BreezePerf.AirShapes.Measure();
      var model = blockObject.GetComponent<BuildingModel>()?.FinishedModel;
      if (model == null) {
        return null;
      }
      var anchor = blockObject.Coordinates;
      var tiles = new List<(int x, int y, int z)>();
      foreach (var coordinates in blockObject.PositionedBlocks.GetAllCoordinates()) {
        if (blockObject.PositionedBlocks.TryGetBlock(coordinates, out var block) && !block.Underground) {
          var c = coordinates - anchor;
          tiles.Add((c.x, c.y, c.z));
        }
      }
      if (tiles.Count == 0) {
        return null;
      }
      var positions = new List<float>();
      var triangles = new List<int>();
      var unreadable = 0;
      Collect(model.transform, model.transform, anchor, positions, triangles, ref unreadable);
      if (triangles.Count == 0) {
        Debug.Log($"[BeaverBreeze] Air shape of {name}: no readable model ({unreadable} unreadable meshes), "
                  + "using its blocks");
        return null;
      }
      var coverage = BuildingAirShape.Coverage(positions.ToArray(), triangles.ToArray(), tiles);
      var goods = BuildingAirShape.IsGoodsStorage(name);
      if (goods) {
        BuildingAirShape.AddGoods(tiles, coverage, BuildingAirShape.TypicalGoodsFill);
      }
      var values = BuildingAirShape.Classify(tiles, coverage);
      var shape = new Dictionary<Vector3Int, byte>(tiles.Count);
      int solid = 0, open = 0;
      for (var i = 0; i < tiles.Count; i++) {
        shape[new Vector3Int(tiles[i].x, tiles[i].y, tiles[i].z)] = values[i];
        solid += values[i] == BuildingAirShape.Solid ? 1 : 0;
        open += values[i] == 0 ? 1 : 0;
      }
      Debug.Log($"[BeaverBreeze] Air shape of {name} ({blockObject.Orientation}, {blockObject.FlipMode}): "
                + $"{solid} solid, {tiles.Count - solid - open} porous, {open} open tiles"
                + (goods ? $" (goods {BuildingAirShape.TypicalGoodsFill:P0} full)" : "")
                + (unreadable > 0 ? $" ({unreadable} unreadable meshes skipped)" : ""));
      return shape;
    }

    /// <summary>Triangles of the active meshes under root, in grid tiles relative to anchor (x, y, z up).</summary>
    private static void Collect(Transform t, Transform root, Vector3Int anchor, List<float> positions,
                                List<int> triangles, ref int unreadable) {
      if (t != root && (!t.gameObject.activeSelf || BuildingAirShape.IsMovingPart(t.name))) {
        return;
      }
      var mesh = t.GetComponent<MeshFilter>()?.sharedMesh ?? t.GetComponent<SkinnedMeshRenderer>()?.sharedMesh;
      if (mesh != null && !mesh.isReadable) {
        unreadable++;
      } else if (mesh != null) {
        var start = positions.Count / 3;
        foreach (var v in mesh.vertices) {
          var grid = CoordinateSystem.WorldToGrid(t.TransformPoint(v));
          positions.Add(grid.x - anchor.x);
          positions.Add(grid.y - anchor.y);
          positions.Add(grid.z - anchor.z);
        }
        foreach (var index in mesh.triangles) {
          triangles.Add(start + index);
        }
      }
      for (var i = 0; i < t.childCount; i++) {
        Collect(t.GetChild(i), root, anchor, positions, triangles, ref unreadable);
      }
    }
  }
}
