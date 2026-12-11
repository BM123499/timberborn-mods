using BeaverCurrents.Core;
using BeaverCurrents.Water;
using Timberborn.Common;
using Timberborn.WaterSystem;

static partial class Checks {
    static void CeilingFriction() {
        ReadOnlyWaterColumn Column(byte ceiling) {
            var box = (object)default(ReadOnlyWaterColumn);
            Set(typeof(ReadOnlyWaterColumn), box, "<Floor>k__BackingField", (byte)2);
            Set(typeof(ReadOnlyWaterColumn), box, "<Ceiling>k__BackingField", ceiling);
            Set(typeof(ReadOnlyWaterColumn), box, "<WaterDepth>k__BackingField", 1f);
            return (ReadOnlyWaterColumn)box;
        }
        var columns = new[] { Column(3), Column(3) };
        BedFrictionState.Columns = new ReadOnlyArray<ReadOnlyWaterColumn>(columns);
        BedFrictionState.ColumnCount = columns.Length;
        BedFrictionState.OpenSkyCeiling = 9;
        BedFrictionState.Stride = 14;
        BedFrictionState.VerticalStride = 56;
        BedFrictionState.ColumnCounts = new ReadOnlyArray<byte>(Array.Empty<byte>());
        const float n = 0.03f, factor = 0.675f;
        BedFrictionState.BedPower = BedFriction.Power(n);
        BedFrictionState.WallPower = BedFriction.Power(n);
        BedFrictionState.BedCoefficient = BedFriction.Coefficient(n, 0f, 0f);
        WheelDragMap.FlowFactor = factor;
        var drag = Mod.GetType("BeaverCurrents.Patches.OutflowPatch", true)!
            .GetMethod("DragAndFriction", All)!.CreateDelegate<Post>();

        void Check(float expectedPerimeter) {
            float depth = BedFrictionState.FaceDepth(0, 1, out var floor, out var ceiling);
            if (floor != 2 || depth != 1f || ceiling != expectedPerimeter)
                throw new Exception("incorrect ceiling contact at a water face");
            float result = 1f;
            drag(0, 0, 1, 1, ref result);
            float expected = BedFriction.Apply(1f, 1f, n, factor, expectedPerimeter, n);
            if (Math.Abs(result - expected) > 1e-6f)
                throw new Exception("ceiling drag was not applied to the outflow");
        }

        Check(1f);
        columns[1] = Column(9);
        Check(0.5f);
        columns[0] = Column(9);
        Check(0f);
        Console.WriteLine("covered, half-covered and open-sky faces have the expected ceiling drag");
    }
}
