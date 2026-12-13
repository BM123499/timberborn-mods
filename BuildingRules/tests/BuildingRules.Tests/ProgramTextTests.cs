using System;
using BuildingRules.Core.Blocks;
using Xunit;

namespace BuildingRules.Tests {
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
    public void CountedGroupsAndNewComparisonsRoundTrip() {
      var between = new MeasureCondition(Measure.DistrictStock, "Plank", Direction.Between, 10) { Upper = 40 };
      var group = new Group(GroupKind.AtLeast, between,
          new MeasureCondition(Measure.DistrictStock, "Plank", Direction.AtMost, 5, 2),
          new MeasureCondition(Measure.DistrictStock, "Plank", Direction.Exactly, 3),
          new MeasureCondition(Measure.DistrictStock, "Plank", Direction.Different, 3),
          new MeasureCondition(Measure.DistrictStock, "Plank", Direction.Outside, 1) { Upper = 8 },
          new Group(GroupKind.AtMost)) { Count = 2 };
      var text = ProgramText.Write(BlockProgram.WorksWhen(group));
      Assert.Contains("L(2,M[", text);
      Assert.Contains("U(1)", text);
      Assert.Contains(";R;10;40;", text);
      Assert.Contains(";O;1;8;", text);
      Assert.Equal(text, ProgramText.Write(ProgramText.Read(text)));
    }

    [Theory]
    [InlineData(Direction.Below, 5, false)]
    [InlineData(Direction.AtMost, 5, true)]
    [InlineData(Direction.Above, 5, false)]
    [InlineData(Direction.AtLeast, 5, true)]
    [InlineData(Direction.Exactly, 5, true)]
    [InlineData(Direction.Exactly, 5.1f, false)]
    [InlineData(Direction.Between, 5, true)]
    [InlineData(Direction.Different, 5, false)]
    [InlineData(Direction.Different, 6, true)]
    [InlineData(Direction.Outside, 5, false)]
    [InlineData(Direction.Outside, 10, true)]
    public void Comparisons(Direction direction, float value, bool expected) {
      var condition = new MeasureCondition(Measure.DistrictStock, "Plank", direction, 5) { Upper = 9 };
      var readings = new FakeReadings();
      readings.Values[(Measure.DistrictStock, "Plank")] = value;
      Assert.Equal(expected, condition.Evaluate(readings, out _));
    }

    [Fact]
    public void TrueAndFalseRoundTrip() {
      var program = BlockProgram.WorksWhen(new Group(GroupKind.Any, new ConstantCondition(true), new ConstantCondition(false)));
      var text = ProgramText.Write(program);
      Assert.Contains("C[1]", text);
      Assert.Contains("C[0]", text);
      Assert.Equal(text, ProgramText.Write(ProgramText.Read(text)));
    }

    [Fact]
    public void WorksWhenRoundTrip() {
      var text = ProgramText.Write(CanvasProgram());
      Assert.Equal(text, ProgramText.Write(ProgramText.Read(text)));
      Assert.StartsWith("v1|W|A(I[],M[OutputStock;;B;50;;1],N(S[6]),Y(M[DistrictStock;Plank;B;300;200;0],", text);
    }

    [Fact]
    public void WireStatesRoundTrip() {
      foreach (var (wire, text) in new[] { (new WireCondition(false), "X[0]"), (new WireCondition(true), "X[1]"),
                                           (new WireCondition(false, notWired: true), "X[2]") }) {
        var written = ProgramText.Write(BlockProgram.WorksWhen(wire));
        Assert.EndsWith(text, written);
        var read = (WireCondition)ProgramText.Read(written).AllNodes().Single(n => n is WireCondition);
        Assert.Equal(wire.On, read.On);
        Assert.Equal(wire.NotWired, read.NotWired);
      }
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
    public void ReadyToCollectRoundTrip() {
      var program = BlockProgram.WorksWhen(new Group(GroupKind.All,
          new MeasureCondition(Measure.ReadyToCollect, "Blueberry", Direction.Below, 20, 40),
          new MeasureCondition(Measure.ReadyToCollect, "", Direction.Above, 5)));
      var text = ProgramText.Write(program);
      Assert.Equal(text, ProgramText.Write(ProgramText.Read(text)));
      var read = ProgramText.Read(text).AllNodes().OfType<MeasureCondition>().ToList();
      Assert.Equal(Measure.ReadyToCollect, read[0].Measure);
      Assert.Equal("Blueberry", read[0].Good);
      Assert.Equal(40f, read[0].Restart);
      Assert.Equal("", read[1].Good);
    }

    [Fact]
    public void ProductivityAndProgressRoundTrip() {
      var program = BlockProgram.WorksWhen(new Group(GroupKind.Any,
          new MeasureCondition(Measure.Productivity, "", Direction.Below, 50, 70),
          new MeasureCondition(Measure.ProductionProgress, "", Direction.Above, 90)));
      var text = ProgramText.Write(program);
      Assert.Equal(text, ProgramText.Write(ProgramText.Read(text)));
      var read = ProgramText.Read(text).AllNodes().OfType<MeasureCondition>().ToList();
      Assert.Equal(Measure.Productivity, read[0].Measure);
      Assert.Equal(70f, read[0].Restart);
      Assert.Equal(Measure.ProductionProgress, read[1].Measure);
      Assert.Equal(Direction.Above, read[1].Direction);
    }

    [Fact]
    public void ProgressAndGreatestDepthRoundTrip() {
      var measures = new[] { Measure.ConstructionProgress, Measure.BreedingProgress, Measure.GreatestWaterDepth };
      var program = BlockProgram.WorksWhen(new Group(GroupKind.Any,
          measures.Select(m => (Node) new MeasureCondition(m, "", Direction.AtLeast, 100)).ToArray()));
      var text = ProgramText.Write(program);
      var read = ProgramText.Read(text).AllNodes().OfType<MeasureCondition>().ToList();
      Assert.Equal(measures, read.Select(c => c.Measure));
      Assert.Equal(text, ProgramText.Write(ProgramText.Read(text)));
    }

    [Fact]
    public void PopulationAndBuildingCountsRoundTrip() {
      var measures = Enum.GetValues<Measure>().Where(m => m >= Measure.DistrictPopulation).ToArray();
      var program = BlockProgram.WorksWhen(new Group(GroupKind.Any,
          measures.Select(m => (Node) new MeasureCondition(m, "", Direction.Above, 1) {
              District = DistrictMeasures.IsDistrict(m) ? DistrictScope.All : DistrictScope.Own,
          }).ToArray()));
      var read = ProgramText.Read(ProgramText.Write(program)).AllNodes().OfType<MeasureCondition>().ToList();
      Assert.Equal(measures, read.Select(c => c.Measure));
      Assert.All(read.Where(c => DistrictMeasures.IsDistrict(c.Measure)), c => Assert.True(c.District.IsAll));
    }

    [Fact]
    public void SignalConditionRoundTripsAndNeedsItsSource() {
      var signal = new SignalCondition { Id = "a1", Name = "Lever; 1]", On = false };
      var text = ProgramText.Write(BlockProgram.WorksWhen(new Group(GroupKind.All, signal)));
      var read = Assert.Single(ProgramText.Read(text).AllNodes().OfType<SignalCondition>());
      Assert.Equal((signal.Id, signal.Name, signal.On), (read.Id, read.Name, read.On));
      var readings = new FakeReadings();
      Assert.False(read.Evaluate(readings, out _));  // gone: not "off" either
      readings.Signals["a1"] = false;
      Assert.True(read.Evaluate(readings, out _));
      readings.Signals["a1"] = true;
      Assert.False(read.Evaluate(readings, out _));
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
    public void DistrictScopeAndDays() {
      var net = new MeasureCondition(Measure.DistrictNet, "Plank", Direction.Below, -5) { District = DistrictScope.All, Days = 3 };
      var text = ProgramText.Write(BlockProgram.WorksWhen(net));
      Assert.Equal("v1|W|M[DistrictNet;Plank;B;-5;;1;all;3]", text);
      var read = (MeasureCondition) ProgramText.Read(text).Root;
      Assert.Equal(DistrictScope.All, read.District);
      Assert.Equal(3, read.Days);
      Assert.Equal(text, ProgramText.Write(BlockProgram.WorksWhen(read)));
      // Defaults keep the old form.
      Assert.Equal("v1|W|M[DistrictStock;Plank;B;5;;1]",
          ProgramText.Write(BlockProgram.WorksWhen(new MeasureCondition(Measure.DistrictStock, "Plank", Direction.Below, 5))));
      Assert.False(ProgramText.TryRead("v1|W|M[DistrictNet;Plank;B;1;;1;all;0]", out _));
      Assert.False(ProgramText.TryRead("v1|W|M[DistrictNet;Plank;B;1;;1;all;31]", out _));
      Assert.False(ProgramText.TryRead("v1|W|M[DistrictNet;Plank;B;1;;1;all]", out _));

      // The scope reaches the readings for district measures only; days for daily ones only.
      var readings = new FakeReadings().Set(Measure.DistrictNet, "Plank", -8).Set(Measure.WaterDepth, "", 1);
      Assert.True(net.Evaluate(readings, out var reading));
      Assert.Equal(-8f, reading);
      Assert.Equal((DistrictScope.All, 3), readings.LastAsked);
      new MeasureCondition(Measure.DistrictStock, "Plank", Direction.Below, 5) { District = DistrictScope.All, Days = 3 }.Evaluate(readings, out _);
      Assert.Equal((DistrictScope.All, 1), readings.LastAsked);
      new MeasureCondition(Measure.WaterDepth, "", Direction.Below, 5) { District = DistrictScope.All, Days = 3 }.Evaluate(readings, out _);
      Assert.Equal((DistrictScope.Own, 1), readings.LastAsked);
    }

    [Fact]
    public void NamedDistrict() {
      var ironwood = DistrictScope.Named("5f1c-guid", "Iron;wood: [north]");
      var stock = new MeasureCondition(Measure.DistrictStock, "Plank", Direction.Below, 5) { District = ironwood };
      var text = ProgramText.Write(BlockProgram.WorksWhen(stock));
      Assert.Equal("v1|W|M[DistrictStock;Plank;B;5;;1;d:5f1c-guid:Iron%3Bwood%3A%20%5Bnorth%5D;1]", text);
      var read = (MeasureCondition) ProgramText.Read(text).Root;
      Assert.Equal(ironwood, read.District);
      Assert.True(read.District.IsNamed);
      Assert.Equal(text, ProgramText.Write(BlockProgram.WorksWhen(read)));
      // A name alone (typed by hand) is enough.
      Assert.Equal("North", ((MeasureCondition) ProgramText.Read("v1|W|M[DistrictStock;Plank;B;5;;1;d::North;1]").Root).District.Name);
      Assert.False(ProgramText.TryRead("v1|W|M[DistrictStock;Plank;B;5;;1;d::;1]", out _));
      Assert.False(ProgramText.TryRead("v1|W|M[DistrictStock;Plank;B;5;;1;elsewhere;1]", out _));

      var readings = new FakeReadings().Set(Measure.DistrictStock, "Plank", 2);
      Assert.True(stock.Evaluate(readings, out _));
      Assert.Equal((ironwood, 1), readings.LastAsked);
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
