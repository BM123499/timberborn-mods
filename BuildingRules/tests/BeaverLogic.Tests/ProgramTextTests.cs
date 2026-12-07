using BeaverLogic.Core.Blocks;
using Xunit;

namespace BeaverLogic.Tests {
  public class ProgramTextTests {

    private static BlockProgram CanvasProgram() => BlockProgram.WorksWhen(new Group(GroupKind.All,
        new InputsCondition(),
        new MeasureCondition(Measure.OutputStock, "", Direction.Below, 50),
        new Group(GroupKind.None, new SeasonCondition(Season.Badtide | Season.Drought)),
        new Group(GroupKind.Any,
            new MeasureCondition(Measure.DistrictStock, "Plank", Direction.Below, 300, 200) { Latched = false },
            new Group(GroupKind.All, new WireCondition(true), new Group(GroupKind.None)),
            new HoursCondition(6.5f, 18),
            new WorkingHoursCondition(false))));

    [Fact]
    public void WorksWhenRoundTrip() {
      var text = ProgramText.Write(CanvasProgram());
      Assert.Equal(text, ProgramText.Write(ProgramText.Read(text)));
      Assert.StartsWith("v1|W|A(I[],M[OutputStock;;B;50;;1],N(S[6]),Y(M[DistrictStock;Plank;B;300;200;0],", text);
    }

    [Fact]
    public void LatchSurvives() {
      var read = ProgramText.Read(ProgramText.Write(CanvasProgram()));
      var planks = read.AllNodes().OfType<MeasureCondition>().Single(m => m.Good == "Plank");
      Assert.False(planks.Latched);
      Assert.Equal(200f, planks.Restart);
    }

    [Fact]
    public void StatesRoundTripWithOddStateIds() {
      var program = BlockProgram.States("a|b=c",
          new StateRow("1.5", new SeasonCondition(Season.Drought)),
          new StateRow("Recipe;Gear,(x)", null),
          new StateRow("", new Group(GroupKind.Any)));
      var read = ProgramText.Read(ProgramText.Write(program));
      Assert.Equal(ProgramMode.States, read.Mode);
      Assert.Equal("a|b=c", read.Otherwise);
      Assert.Equal(new[] { "1.5", "Recipe;Gear,(x)", "" }, read.Rows.Select(r => r.State));
      Assert.Null(read.Rows[1].Condition);
      Assert.Empty(((Group) read.Rows[2].Condition).Children);
    }

    [Fact]
    public void OddGoodIds() {
      var program = BlockProgram.WorksWhen(new MeasureCondition(Measure.DistrictStock, "Mod.Good;[1]", Direction.Above, 1.25f));
      var read = (MeasureCondition) ProgramText.Read(ProgramText.Write(program)).Root;
      Assert.Equal("Mod.Good;[1]", read.Good);
      Assert.Equal(Direction.Above, read.Direction);
      Assert.Equal(1.25f, read.Threshold);
      Assert.Null(read.Restart);
    }

    [Fact]
    public void NewBlocksRoundTrip() {
      var program = BlockProgram.WorksWhen(new Group(GroupKind.Any,
          new BuildingStateCondition(BuildingState.OutputFull),
          new BuildingStateCondition(BuildingState.NoPower),
          new MeasureCondition(Measure.BatteryCharge, "", Direction.Below, 20, 60),
          new MeasureCondition(Measure.DistrictHomeless, "", Direction.Above, 0)));
      var text = ProgramText.Write(program);
      Assert.Equal("v1|W|Y(B[OutputFull],B[NoPower],M[BatteryCharge;;B;20;60;1],M[DistrictHomeless;;A;0;;1])", text);
      Assert.Equal(text, ProgramText.Write(ProgramText.Read(text)));
      Assert.False(ProgramText.TryRead("v1|W|B[Sleepy]", out _));
    }

    [Fact]
    public void BuildingStates() {
      var readings = new FakeReadings();
      var full = new BuildingStateCondition(BuildingState.OutputFull);
      Assert.False(full.Evaluate(readings, out _));
      readings.States[BuildingState.OutputFull] = true;
      Assert.True(full.Evaluate(readings, out _));
      readings.States[BuildingState.OutputFull] = false;
      Assert.False(full.Evaluate(readings, out _));
    }

    [Fact]
    public void SettingConditionRoundTrip() {
      var program = BlockProgram.WorksWhen(new Group(GroupKind.All,
          new SettingCondition("recipe", "Grill.Potato;odd]id"),
          new SettingCondition("priority", "High")));
      var text = ProgramText.Write(program);
      Assert.Equal("v1|W|A(T[recipe;Grill.Potato%3Bodd%5Did],T[priority;High])", text);
      Assert.Equal(text, ProgramText.Write(ProgramText.Read(text)));
      Assert.False(ProgramText.TryRead("v1|W|T[recipe]", out _));
    }

    [Fact]
    public void SettingStates() {
      var readings = new FakeReadings();
      var recipe = new SettingCondition("recipe", "GrilledPotato");
      Assert.False(recipe.Evaluate(readings, out _));  // no such setting here
      readings.SettingStates["recipe"] = "GrilledChestnut";
      Assert.False(recipe.Evaluate(readings, out _));
      readings.SettingStates["recipe"] = "GrilledPotato";
      Assert.True(recipe.Evaluate(readings, out _));
    }

    [Fact]
    public void SettingRange() {
      var radius = SettingCondition.Range("coreradius", 4, 2);  // put in order
      Assert.Equal(2f, radius.From);
      Assert.Equal(4f, radius.To);
      var text = ProgramText.Write(BlockProgram.WorksWhen(radius));
      Assert.Equal("v1|W|T[coreradius;;2;4]", text);
      var read = (SettingCondition) ProgramText.Read(text).Root;
      Assert.True(read.IsRange);
      Assert.Equal(text, ProgramText.Write(BlockProgram.WorksWhen(read)));

      var readings = new FakeReadings();
      Assert.False(radius.Evaluate(readings, out _));  // no such setting here
      foreach (var (state, inside) in new[] { ("1", false), ("2", true), ("3", true), ("4", true), ("5", false), ("none", false) }) {
        readings.SettingStates["coreradius"] = state;
        Assert.Equal(inside, radius.Evaluate(readings, out _));
      }
      readings.SettingStates["floodgate"] = "0.65";
      Assert.True(SettingCondition.Range("floodgate", 0.5f, 0.65f).Evaluate(readings, out var reading));
      Assert.Equal(0.65f, reading);
    }

    [Fact]
    public void OutletMeasures() {
      var outlet = new MeasureCondition(Measure.OutletContamination, "", Direction.Below, 5);
      var text = ProgramText.Write(BlockProgram.WorksWhen(outlet));
      Assert.Equal(text, ProgramText.Write(ProgramText.Read(text)));
      Assert.True(WaterMeasures.IsWater(Measure.OutletDepth) && WaterMeasures.IsOutlet(Measure.OutletDepth));
      Assert.False(WaterMeasures.IsOutlet(Measure.WaterDepth));
      Assert.Equal(Measure.WaterFlow, WaterMeasures.Base(Measure.OutletFlow));
      Assert.Equal(Measure.OutletFlow, WaterMeasures.Outlet(Measure.WaterFlow));
      Assert.Equal(Measure.DistrictStock, WaterMeasures.Base(Measure.DistrictStock));
    }

    [Fact]
    public void EmptyWorksWhen() {
      Assert.Null(ProgramText.Read("v1|W|").Root);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v2|W|")]
    [InlineData("v1|Q|")]
    [InlineData("v1|W|A(I[]")]
    [InlineData("v1|W|A(I[],)")]
    [InlineData("v1|W|M[Nope;;B;1;;1]")]
    [InlineData("v1|W|M[DistrictStock;;B;x;;1]")]
    [InlineData("v1|W|I[]I[]")]
    [InlineData("v1|S|o|nope")]
    public void BadTextIsRejected(string text) {
      Assert.False(ProgramText.TryRead(text, out _));
    }

    [Fact]
    public void CopyIsDeep() {
      var program = CanvasProgram();
      var copy = ProgramText.Copy(program);
      ((Group) copy.Root).Children.Clear();
      Assert.Equal(4, ((Group) program.Root).Children.Count);
    }

    [Fact]
    public void Validation() {
      var program = BlockProgram.States("x",
          new StateRow("a", null),
          new StateRow("b", new Group(GroupKind.All,
              new MeasureCondition(Measure.DistrictStock, "Gone", Direction.Below, 1),
              new MeasureCondition(Measure.WaterDepth, "", Direction.Below, 1),
              new Group(GroupKind.Any))));
      var issues = Core.Blocks.Validation.Check(program, good => good != "Gone", c => c is not MeasureCondition { Measure: Measure.WaterDepth });
      Assert.Equal(new[] { IssueKind.EmptyRow, IssueKind.UnknownGood, IssueKind.NotForThisBuilding, IssueKind.EmptyGroup },
          issues.Select(i => i.Kind));
      Assert.Equal(0, issues[0].Row);
    }
  }
}
