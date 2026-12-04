using BeaverBreeze.Core;
using Xunit;

namespace BeaverBreeze.Tests {
  public class MeshPiecesTests {

    // A box of height 0..1 (one quad, two triangles) and a leg from 0.96 to 2 standing in it (one triangle),
    // plus a second triangle of the leg with its own vertices at the same positions as the first's.
    private static readonly float[] Positions = {
        0, 0, 0,  1, 0, 0,  1, 1, 0,  0, 1, 0,              // 0-3: box quad
        0.4f, 0.96f, 0.5f,  0.6f, 0.96f, 0.5f,  0.5f, 2, 0.5f,  // 4-6: leg
        0.6f, 0.96f, 0.5f,  0.5f, 2, 0.5f,  0.55f, 2, 0.6f,     // 7-9: leg, sharing positions 5 and 6
    };

    private static readonly int[] Triangles = { 0, 1, 2,  0, 2, 3,  4, 5, 6,  7, 8, 9 };

    [Fact]
    public void Pieces_JoinOnSharedPositions_EvenWithDuplicateVertices() {
      var pieces = new MeshPieces(Positions, Triangles);
      Assert.Equal(2, pieces.Count);
      Assert.Equal(pieces.PieceOfTriangle[0], pieces.PieceOfTriangle[1]);
      Assert.Equal(pieces.PieceOfTriangle[2], pieces.PieceOfTriangle[3]);
      Assert.NotEqual(pieces.PieceOfTriangle[0], pieces.PieceOfTriangle[2]);
    }

    [Fact]
    public void Bounds_CoverEachPiece() {
      var pieces = new MeshPieces(Positions, Triangles);
      var leg = pieces.Bounds[pieces.PieceOfTriangle[2]];
      Assert.Equal(new[] { 0.4f, 0.96f, 0.5f, 0.6f, 2f, 0.6f }, leg);
      var box = pieces.Bounds[pieces.PieceOfTriangle[0]];
      Assert.Equal(1f, box[4]);
    }

    [Fact]
    public void TrianglesWhere_CutsTheBoxFromTheLegThatSinksIntoIt() {
      var pieces = new MeshPieces(Positions, Triangles);
      Assert.Equal(new[] { true, true, false, false }, pieces.TrianglesWhere(b => b[4] <= 1.01f));
    }
  }
}
