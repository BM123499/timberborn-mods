using BeaverBreeze.Core;
using Xunit;

namespace BeaverBreeze.Tests {
  public class FootprintsTests {

    // A 2x4 building at x 60-61, y 140-143, and a 1x1 chimney placed around it.
    private static bool Touches(int x, int y) => Footprints.ShareSide(60, 140, 61, 143, x, y, x, y);

    [Fact]
    public void SideContact_Counts() {
      Assert.True(Touches(62, 141));  // east side
      Assert.True(Touches(59, 143));  // west side, last row
      Assert.True(Touches(60, 139));  // south side
      Assert.True(Touches(61, 144));  // north side
    }

    [Fact]
    public void CornerContact_DoesNotCount() {
      Assert.False(Touches(62, 139));
      Assert.False(Touches(59, 144));
    }

    [Fact]
    public void GapOrOverlap_DoesNotCount() {
      Assert.False(Touches(63, 141));  // one tile away
      Assert.False(Touches(61, 141));  // inside the building
    }

    [Fact]
    public void IsSymmetric() {
      Assert.True(Footprints.ShareSide(62, 141, 62, 141, 60, 140, 61, 143));
      Assert.True(Footprints.ShareSide(62, 141, 62, 141, 63, 140, 64, 143));
    }
  }
}
