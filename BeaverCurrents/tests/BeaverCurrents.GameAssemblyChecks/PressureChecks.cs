using BeaverCurrents.Core;
using BeaverCurrents.Water;
using Timberborn.Common;
using Timberborn.MapIndexSystem;
using Timberborn.WaterSystem;

static partial class Checks {
    /// <summary>
    /// A steady flow through one face of a 1-tile channel, open to the sky or a full tunnel (the bottom of a U):
    /// the level difference the game's GetOutflow + our friction need to keep the flow, less the one without
    /// friction, against Manning's loss. Water under pressure (Overflow) moves on 1/OverflowPressureFactor of its
    /// level difference, so the friction must be taken from that share too.
    /// </summary>
    static void PressureFriction() {
        const float pressureFactor = 8f, factor = 0.675f, n = 0.025f, flow = 1f;
        const int origin = Stride + 5, target = origin + 1;
        var columnType = Water.GetType("Timberborn.WaterSystem.WaterColumn", true)!;
        var taskType = Water.GetType("Timberborn.WaterSystem.OutflowsUpdateTask", true)!;
        var outType = Water.GetType("Timberborn.WaterSystem.ColumnOutflows", true)!;
        var task = Activator.CreateInstance(taskType)!;
        var map = new MapIndexService(null); MapSize(map, Stride, Size);
        var limits = new ReadOnlyArray<float>(Enumerable.Repeat(-1f, Size * 80).ToArray());
        var directions = new ReadOnlyArray<int>(new int[Size * 80]);
        Set(taskType, task, "_flowLimitCalculator",
            Activator.CreateInstance(Water.GetType("Timberborn.WaterSystem.FlowLimitCalculator", true)!, map)!);
        Set(taskType, task, "_waterFlowRetriever",
            Activator.CreateInstance(Water.GetType("Timberborn.WaterSystem.WaterFlowRetriever", true)!)!);
        Set(taskType, task, "_limitedDirections", directions);
        Set(taskType, task, "_heightLimits", limits);
        Set(taskType, task, "_waterFlowFactor", factor);
        Set(taskType, task, "_overflowPressureFactor", pressureFactor);
        // The face's last flow: the game carries 0.999 of it.
        var outflows = Array.CreateInstance(outType, Size);
        var item = outflows.GetValue(origin)!;
        var right = outType.GetField("RightFlow", All)!;
        var face = right.GetValue(item)!;
        Set(right.FieldType, face, "Index3D", target);
        Set(right.FieldType, face, "Flow", flow);
        right.SetValue(item, face);
        outflows.SetValue(item, origin);
        Set(taskType, task, "_outflows",
            Activator.CreateInstance(typeof(ReadOnlyArray<>).MakeGenericType(outType), outflows)!);
        var get = taskType.GetMethod("GetOutflow", All)!;
        var post = Mod.GetType("BeaverCurrents.Patches.OutflowPatch", true)!.GetMethod("Postfix", All)!
            .CreateDelegate<Post>();

        WaterMomentumState.Strength = 0f;
        typeof(WheelDragMap).GetProperty("Current", All)!.SetValue(null, null);
        WheelDragMap.FlowFactor = factor;
        FrictionState.OpenSkyCeiling = 9;
        FrictionState.Stride = Stride;
        FrictionState.VerticalStride = Size;
        FrictionState.ColumnCount = Size;
        // Only row 1 holds water: rows 0 and 2 are solid banks (no columns), a 1-tile channel.
        var counts = new byte[Size];
        for (int x = 1; x < Stride - 1; x++) counts[Stride + x] = 1;
        FrictionState.ColumnCounts = new ReadOnlyArray<byte>(counts);

        FrictionState.PressureFactor = pressureFactor;
        float ratioOpen = 0f, ratioTunnel = 0f;
        foreach (bool tunnel in new[] { false, true }) {
            byte ceiling = (byte)(tunnel ? 1 : 9);
            object Column(float head, out ReadOnlyWaterColumn read) {
                // Open: the head is depth above 1 m. Tunnel: the column is full, the head is pressure.
                float depth = tunnel ? 1f : 1f + head, overflow = tunnel ? head / pressureFactor : 0f;
                var col = Activator.CreateInstance(columnType, 0, (int)ceiling)!;
                Set(columnType, col, "WaterDepth", depth);
                Set(columnType, col, "Overflow", overflow);
                var box = (object)default(ReadOnlyWaterColumn);
                Set(typeof(ReadOnlyWaterColumn), box, "<Floor>k__BackingField", (byte)0);
                Set(typeof(ReadOnlyWaterColumn), box, "<Ceiling>k__BackingField", ceiling);
                Set(typeof(ReadOnlyWaterColumn), box, "<WaterDepth>k__BackingField", depth);
                Set(typeof(ReadOnlyWaterColumn), box, "<Overflow>k__BackingField", overflow);
                read = (ReadOnlyWaterColumn)box;
                return col;
            }
            float Outflow(float head, bool friction) {
                var reads = new ReadOnlyWaterColumn[Size];
                for (int x = 1; x < Stride - 1; x++) Column(0f, out reads[Stride + x]);
                var a = Column(head, out reads[origin]);
                var b = Column(0f, out reads[target]);
                FrictionState.Columns = new ReadOnlyArray<ReadOnlyWaterColumn>(reads);
                FrictionState.RoughnessSquared = friction ? n * n : 0f;
                float q = (float)get.Invoke(task, new[] { a, origin, origin, b, target, target })!;
                post(origin, origin, target, target, ref q);
                return q;
            }
            // The steady level difference: the head at which the face keeps its flow.
            float Steady(bool friction) {
                float lo = 0f, hi = 64f;
                for (int i = 0; i < 60; i++) {
                    float mid = 0.5f * (lo + hi);
                    if (Outflow(mid, friction) < flow) lo = mid; else hi = mid;
                }
                return 0.5f * (lo + hi);
            }
            float withFriction = Steady(true), without = Steady(false);
            Outflow(withFriction, true);
            float depthAtFace = FrictionState.FaceDepth(origin, target, out var floor, out var roof);
            float walls = FrictionState.FaceWalls(origin, target, floor, depthAtFace) + roof;
            float manning = Friction.HeadLoss(flow, depthAtFace, n, walls);
            float ratio = (withFriction - without) / manning;
            Console.WriteLine($"{(tunnel ? "full tunnel" : "open channel")}: friction loss per face "
                              + $"{withFriction - without:F4} m, Manning {manning:F4} m (x{ratio:F2}); depth {depthAtFace:F2}, walls {walls:F2}");
            if (tunnel) ratioTunnel = ratio; else ratioOpen = ratio;
        }
        if (Math.Abs(ratioOpen - 1f) > 0.05f)
            throw new Exception("open-channel friction no longer matches Manning's loss");
        if (Math.Abs(ratioTunnel - 1f) > 0.05f)
            throw new Exception($"friction under pressure takes {ratioTunnel:F2}x Manning's loss");

        // Our share against the game's own push, for every kind of face: GetOutflow with no carried flow is
        // F x share x difference.
        Set(taskType, task, "_outflows", Activator.CreateInstance(
            typeof(ReadOnlyArray<>).MakeGenericType(outType), Array.CreateInstance(outType, Size))!);
        var random = new Random(1);
        int faces = 0;
        for (int i = 0; i < 20000; i++) {
            var reads = new ReadOnlyWaterColumn[Size];
            object Random(out ReadOnlyWaterColumn read, out float level) {
                int floor = random.Next(0, 3), ceiling = floor + random.Next(1, 5);
                bool full = random.Next(2) == 0;
                float depth = full ? ceiling - floor : 0.1f + (float)random.NextDouble() * (ceiling - floor - 0.1f);
                float overflow = full ? (float)random.NextDouble() : 0f;
                var col = Activator.CreateInstance(columnType, floor, ceiling)!;
                Set(columnType, col, "WaterDepth", depth);
                Set(columnType, col, "Overflow", overflow);
                var box = (object)default(ReadOnlyWaterColumn);
                Set(typeof(ReadOnlyWaterColumn), box, "<Floor>k__BackingField", (byte)floor);
                Set(typeof(ReadOnlyWaterColumn), box, "<Ceiling>k__BackingField", (byte)ceiling);
                Set(typeof(ReadOnlyWaterColumn), box, "<WaterDepth>k__BackingField", depth);
                Set(typeof(ReadOnlyWaterColumn), box, "<Overflow>k__BackingField", overflow);
                read = (ReadOnlyWaterColumn)box;
                level = floor + depth + overflow * pressureFactor;
                return col;
            }
            var a = Random(out reads[origin], out var from);
            var b = Random(out reads[target], out var to);
            // Only faces the game flows over: higher level, open spaces that overlap, no spill threshold.
            if (from - to < 0.01f || reads[target].Ceiling <= reads[origin].Floor
                || reads[target].Floor >= reads[origin].Floor + reads[origin].WaterDepth) continue;
            FrictionState.Columns = new ReadOnlyArray<ReadOnlyWaterColumn>(reads);
            float push = (float)get.Invoke(task, new[] { a, origin, origin, b, target, target })!;
            float game = push / (factor * (from - to));
            float ours = FrictionState.PressureShare(origin, target);
            if (Math.Abs(game - ours) > 1e-4f)
                throw new Exception($"pressure share {ours} differs from the game's {game}");
            faces++;
        }
        Console.WriteLine($"pressure share matches the game's on {faces} random faces");
    }
}
