using System.Diagnostics;
using BeaverCurrents.Water;
using Timberborn.MapIndexSystem;
using Timberborn.WaterSystem;
using UnityEngine;

static partial class Checks {
    // Report one row per workload. The comparison script also checks hashes across builds.
    static void Measure(string name, int side, int calls, Func<uint> sweep, int repeats) {
        uint expected = sweep();
        var times = new double[7];
        var bytes = new long[times.Length];
        for (int sample = 0; sample < times.Length; sample++) {
            long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            for (int n = 0; n < repeats; n++)
                if (sweep() != expected) throw new Exception($"Unstable output: {name}");
            long elapsed = Stopwatch.GetTimestamp() - start;
            bytes[sample] = GC.GetAllocatedBytesForCurrentThread() - before;
            times[sample] = elapsed * 1e9 / Stopwatch.Frequency / repeats / calls;
        }
        Array.Sort(times);
        Array.Sort(bytes);
        if (bytes[3] != 0) throw new Exception($"Recurring allocations: {name}");
        Console.WriteLine(FormattableString.Invariant($"result,{name},{side},{calls},{times[3]:F3},{expected:X8},{bytes[6]}"));
    }

    public static void ScaleBenchmark() {
        OutflowRegression();
        foreach (int side in new[] { 128, 256, 512 }) {
            foreach (string name in new[] { "momentum", "straight", "full" }) {
                using var river = new River(true, name == "full", name == "full", 0, side, name == "straight");
                Measure(name, side, river.Calls, river.Sweep, Math.Max(1, 250000 / river.Calls));
            }
        }
    }

    public static void GroupBenchmark() {
        WheelGroupBoundaries();
        foreach (int side in new[] { 128, 256, 512 }) {
            int stride = side + 2, size = stride * stride;
            var ms = new MapIndexService(null);
            MapSize(ms, stride, size);
            // The game's concrete map avoids DispatchProxy boxing on actual hits.
            var type = Water.GetType("Timberborn.WaterSystem.ThreadSafeWaterMap", true)!;
            var water = (IThreadSafeWaterMap)Activator.CreateInstance(type, ms, null, null, null, null)!;
            type.GetMethod("Load", All)!.Invoke(water, null);
            Set(type, water, "_threadSafeColumnCounts", Enumerable.Repeat((byte)1, size).ToArray());
            foreach (int levels in new[] { 1, 5 })
            foreach (int spacing in new[] { 256, 32, 4 }) {
                var map = new WheelDragMap(ms, water);
                map.Load();
                try {
                    // Select distinct random low cells. Alternate axes, distribute over elevations.
                    var random = new System.Random(913);
                    var cells = Enumerable.Range(0, (side - 1) * (side - 1)).ToArray();
                    random.Shuffle(cells);
                    int count = cells.Length / spacing;
                    for (int k = 0; k < count; k++) {
                        var tile = new Vector3Int(cells[k] % (side - 1), cells[k] / (side - 1), k % levels);
                        map.AddFace(tile, k % 2 == 0 ? WheelDragMap.AxisX : WheelDragMap.AxisY, .125f, 1);
                    }
                    uint Sweep() {
                        uint hash = 2166136261;
                        int hits = 0;
                        for (int y = 1; y < side; y++)
                            for (int x = 1; x < side; x++) {
                                int a = y * stride + x;
                                Face(a, a+1); Face(a+1, a); Face(a, a+stride); Face(a+stride, a);
                            }
                        if (hits != 2 * count) throw new Exception($"Expected {2*count} wheel hits, got {hits}");
                        return hash;
                        void Face(int a, int b) {
                            float loss = map.FaceLoss(a, a, b, b);
                            if (loss > 0) hits++;
                            hash = unchecked((hash ^ BitConverter.SingleToUInt32Bits(loss)) * 16777619);
                        }
                    }
                    int calls = 4 * cells.Length;
                    Measure($"wheel-{levels}-{spacing}", side, calls, Sweep, Math.Max(1, 1000000 / calls));
                } finally {
                    map.Unload();
                }
            }
        }
    }
}
