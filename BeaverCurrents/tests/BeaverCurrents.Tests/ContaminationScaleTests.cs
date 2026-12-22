using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class ContaminationScaleTests {

    [Fact]
    public void OverlayBandsReadAsTenPercentSteps() {
      Assert.Equal(-1, ContaminationScale.Band(0f));
      Assert.Equal(-1, ContaminationScale.Band(0.009f));
      Assert.Equal(0, ContaminationScale.Band(0.05f));
      Assert.Equal(3, ContaminationScale.Band(0.35f));
      Assert.Equal(9, ContaminationScale.Band(0.95f));
      Assert.Equal(9, ContaminationScale.Band(1f));
      Assert.Equal(0f, ContaminationScale.Position(0f));
      Assert.Equal(1f, ContaminationScale.Position(1f));
    }
  }
}
