using BeaverBreeze.Core;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  public class BuildingAirShapeTests {

    private readonly ITestOutputHelper _out;

    public BuildingAirShapeTests(ITestOutputHelper output) => _out = output;

    /// <summary>Triangles of axis-aligned boxes (grid tiles, z up), outer faces only.</summary>
    private sealed class Mesh {
      public readonly List<float> Positions = new();
      public readonly List<int> Triangles = new();

      public Mesh Box(float x0, float y0, float z0, float x1, float y1, float z1) {
        var b = Positions.Count / 3;
        foreach (var z in new[] { z0, z1 }) {
          foreach (var y in new[] { y0, y1 }) {
            foreach (var x in new[] { x0, x1 }) {
              Positions.AddRange(new[] { x, y, z });
            }
          }
        }
        // Corners: bit 0 = x, bit 1 = y, bit 2 = z.
        int[][] faces = { new[] { 0, 2, 6, 4 }, new[] { 1, 3, 7, 5 }, new[] { 0, 1, 5, 4 }, new[] { 2, 3, 7, 6 },
                          new[] { 0, 1, 3, 2 }, new[] { 4, 5, 7, 6 } };
        foreach (var f in faces) {
          Triangles.AddRange(new[] { b + f[0], b + f[1], b + f[2], b + f[0], b + f[2], b + f[3] });
        }
        return this;
      }

      public byte[] Classify(List<(int, int, int)> tiles, out BuildingAirShape.TileCoverage[] coverage) {
        coverage = BuildingAirShape.Coverage(Positions.ToArray(), Triangles.ToArray(), tiles);
        return BuildingAirShape.Classify(tiles, coverage);
      }
    }

    private static List<(int, int, int)> Tiles(int sx, int sy, int sz) {
      var tiles = new List<(int, int, int)>();
      for (var z = 0; z < sz; z++) {
        for (var y = 0; y < sy; y++) {
          for (var x = 0; x < sx; x++) {
            tiles.Add((x, y, z));
          }
        }
      }
      return tiles;
    }

    [Fact]
    public void ClosedBuilding_IsSolidInside() {
      // A hollow 3x3x2 shell (walls and roof only): the middle tiles have no triangles but are closed in.
      var tiles = Tiles(3, 3, 2);
      var values = new Mesh().Box(0, 0, 0, 3, 3, 2).Classify(tiles, out var coverage);
      var middle = tiles.IndexOf((1, 1, 0));
      _out.WriteLine($"middle coverage x {coverage[middle].X:F2}, y {coverage[middle].Y:F2}, z {coverage[middle].Z:F2}");
      Assert.Equal(0f, coverage[middle].X);
      Assert.All(values, v => Assert.Equal(BuildingAirShape.Solid, v));
    }

    [Fact]
    public void CanopyOnPosts_IsPorous_DeckIsOpen() {
      // 1x1x1: four 0.1-thick corner posts and a thin roof.
      var tiles = Tiles(1, 1, 1);
      var canopy = new Mesh()
          .Box(0, 0, 0, 0.1f, 0.1f, 1).Box(0.9f, 0, 0, 1, 0.1f, 1).Box(0, 0.9f, 0, 0.1f, 1, 1).Box(0.9f, 0.9f, 0, 1, 1, 1)
          .Box(0, 0, 0.9f, 1, 1, 1);
      var value = canopy.Classify(tiles, out var coverage)[0];
      _out.WriteLine($"canopy: across {coverage[0].Across:F2}, from above {coverage[0].Z:F2}, value {value}");
      Assert.InRange(coverage[0].Across, 0.2f, 0.45f);
      Assert.InRange(value, (byte) 40, (byte) 120);
      // A thin deck covers the tile from above only: free air across.
      var deck = new Mesh().Box(0, 0, 0, 1, 1, 0.05f).Classify(tiles, out var deckCoverage)[0];
      Assert.Equal(1f, deckCoverage[0].Z);
      Assert.Equal(0, deck);
    }

    [Fact]
    public void WallAlongTheEdge_BlocksOnlyItsTile() {
      // 2x1x1: one full wall on the outer face at x = 2 (the far edge), nothing else.
      var tiles = Tiles(2, 1, 1);
      var values = new Mesh().Box(1.95f, 0, 0, 2, 1, 1).Classify(tiles, out var coverage);
      Assert.Equal(1f, coverage[1].X);
      Assert.Equal(0f, coverage[0].X);
      Assert.Equal(BuildingAirShape.Solid, values[1]);
      Assert.Equal(0, values[0]);
    }

    [Fact]
    public void OpenShed_BackWallMakesItsTilesSolid() {
      // 3x1x1 shed: back wall at y = 0, roof, open front. A tile is one cell for the air: a wall across it blocks
      // the wind from every side (the grid has no direction-dependent cells).
      var tiles = Tiles(3, 1, 1);
      var values = new Mesh().Box(0, 0, 0, 3, 0.1f, 1).Box(0, 0, 0.9f, 3, 1, 1).Classify(tiles, out var coverage);
      _out.WriteLine($"shed tile: across x {coverage[1].X:F2} y {coverage[1].Y:F2}, value {values[1]}");
      Assert.Equal(1f, coverage[1].Y);  // the back wall faces the wind along y
      Assert.All(values, v => Assert.Equal(BuildingAirShape.Solid, v));  // and blocks it: solid across y
    }
  
    [Fact]
    public void MovingParts_BatteryWeightOnly() {
      Assert.True(BuildingAirShape.IsMovingPart("#Weight.FolktailsMisc"));
      Assert.True(BuildingAirShape.IsMovingPart("#Rope.FolktailsMisc"));
      Assert.False(BuildingAirShape.IsMovingPart("#Floodgate1x1Folktails"));
      Assert.False(BuildingAirShape.IsMovingPart("#ObservatoryDomeMisc"));
      Assert.False(BuildingAirShape.IsMovingPart("GravityBattery.Folktails"));
    }

    [Fact]
    public void GoodsStorage_HalfFull() {
      Assert.True(BuildingAirShape.IsGoodsStorage("LargeWarehouse.Folktails"));
      Assert.True(BuildingAirShape.IsGoodsStorage("SmallPile.IronTeeth"));
      Assert.False(BuildingAirShape.IsGoodsStorage("LargeTank.Folktails"));
      // An empty 1-high pile (nothing in the model): half full covers half of each side.
      var pile = Tiles(2, 2, 1);
      var coverage = BuildingAirShape.Coverage(new float[0], new int[0], pile);
      BuildingAirShape.AddGoods(pile, coverage, 0.5f);
      Assert.All(BuildingAirShape.Classify(pile, coverage), v => Assert.Equal((byte) 128, v));
      // A 2-high open warehouse on posts: the lower level is full of goods (solid), the upper one keeps its model.
      var shed = Tiles(1, 1, 2);
      var mesh = new Mesh().Box(0, 0, 0, 0.1f, 0.1f, 2).Box(0.9f, 0.9f, 0, 1, 1, 2);
      var shedCoverage = BuildingAirShape.Coverage(mesh.Positions.ToArray(), mesh.Triangles.ToArray(), shed);
      var upper = shedCoverage[1].Across;
      BuildingAirShape.AddGoods(shed, shedCoverage, 0.5f);
      var values = BuildingAirShape.Classify(shed, shedCoverage);
      Assert.Equal(BuildingAirShape.Solid, values[0]);
      Assert.Equal(upper, shedCoverage[1].Across);
      Assert.NotEqual(BuildingAirShape.Solid, values[1]);
    }
  }
}
