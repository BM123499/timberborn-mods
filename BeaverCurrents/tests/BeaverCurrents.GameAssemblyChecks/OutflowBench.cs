using System.Diagnostics;
using BeaverCurrents.Water;
using Timberborn.Common;
using Timberborn.MapIndexSystem;
using Timberborn.WaterSystem;
using UnityEngine;

static partial class Checks {
    // Exercise both directions of each face, refreshing the step stamp every sweep.
    // Keep reflection, settings changes and fixture creation outside timed regions.
    sealed class River : IDisposable {
        readonly int Width, N;
        readonly bool straight;
        readonly Post post = Mod.GetType("BeaverCurrents.Patches.OutflowPatch", true)!
            .GetMethod("Postfix", All)!.CreateDelegate<Post>();
        readonly Record record = Momentum.GetMethod("Record", All)!.CreateDelegate<Record>();
        readonly Action next = Momentum.GetMethod("NextStep", All)!.CreateDelegate<Action>();
        readonly WheelDragMap wheels;
        readonly ReadOnlyWaterColumn[] columns;
        readonly float[] inputs;
        public int Calls => (Width - 4) * (Width - 4) * 4;

        public River(bool momentum, bool friction, bool spillways, int levels, int side = 128, bool straight = false) {
            Width = side + 2;
            N = Width * Width;
            columns = new ReadOnlyWaterColumn[N];
            inputs = new float[N];
            this.straight = straight;
            var ms = new MapIndexService(null);
            MapSize(ms, Width, N);
            wheels = new WheelDragMap(ms, null);
            wheels.Load();
            // Keep real occupied elevations outside the measured rows. Wheel hits are
            // checked separately with a water map, avoiding DispatchProxy allocations.
            for (int z = 0; z < levels; z++)
                wheels.AddFace(new Vector3Int(1, 0, z), WheelDragMap.AxisX, .1f, 1);
            var limits = Enumerable.Repeat(-1f, N * 8).ToArray();
            var directions = new int[N * 8];
            var palette = new ReadOnlyWaterColumn[64];
            for (int i = 0; i < palette.Length; i++) {
                object col = default(ReadOnlyWaterColumn);
                void Field(string name, object value) =>
                    Set(typeof(ReadOnlyWaterColumn), col, "<" + name + ">k__BackingField", value);
                Field("Floor", (byte)(i == 1 ? 1 : 0));
                Field("Ceiling", (byte)(i == 2 ? 1 : 8));
                Field("WaterDepth", i == 2 ? 1f : i == 3 ? 0f : i == 4 ? .02f : .8f + i * .007f);
                Field("Overflow", i == 2 ? .15f : 0f);
                palette[i] = (ReadOnlyWaterColumn)col;
            }
            for (int i = 0; i < N; i++) {
                if (straight) {
                    columns[i] = palette[32];
                    inputs[i] = .25f;
                    continue;
                }
                columns[i] = palette[(i * 13 + i / Width) % palette.Length];
                inputs[i] = i % 4 == 0 ? 0 : .05f * (i % 17);
                if (i % 47 == 0) limits[i] = .65f;
                if (i % 67 == 0) directions[i] = 1;
            }
            FrictionState.Columns = new ReadOnlyArray<ReadOnlyWaterColumn>(columns);
            FrictionState.ColumnCounts = new ReadOnlyArray<byte>(Enumerable.Repeat((byte)1, N).ToArray());
            FrictionState.ColumnCount = FrictionState.VerticalStride = WaterMomentumState.VerticalStride = N;
            FrictionState.Stride = WaterMomentumState.Stride = Width;
            FrictionState.OpenSkyCeiling = 8;
            FrictionState.PressureFactor = 8;
            FrictionState.RoughnessSquared = friction ? .025f * .025f : 0;
            WaterMomentumState.Strength = momentum ? 1 : 0;
            WaterMomentumState.Spillways = spillways;
            WaterMomentumState.DeltaTime = .3f;
            WheelDragMap.FlowFactor = .675f;
            WaterMomentumState.HeightLimits = new ReadOnlyArray<float>(limits);
            WaterMomentumState.LimitedDirections = new ReadOnlyArray<int>(directions);
            foreach (var name in new[] { "_read", "_write", "_facesX", "_facesY" })
                Set(Momentum, null, name, Array.CreateInstance(Momentum.GetField(name, All)!.FieldType.GetElementType()!, N));
            Set(Momentum, null, "_step", 2);
        }

        public uint Sweep() {
            for (int i = 0; i < N; i++)
                if (straight) record(i, 0, 0, 0, inputs[i]);
                else if (i % 89 != 0) record(i, .03f, 0, .1f, inputs[i]);
            next();
            uint hash = 2166136261;
            for (int y = 2; y < Width - 2; y++)
                for (int x = 2; x < Width - 2; x++) {
                    int a = x + y * Width;
                    Face(a, a+1); Face(a+1, a); Face(a, a+Width); Face(a+Width, a);
                }
            return hash;
            void Face(int a, int b) {
                float q = inputs[a];
                post(a, a, b, b, ref q);
                hash = unchecked((hash ^ BitConverter.SingleToUInt32Bits(q)) * 16777619);
            }
        }

        public void Dispose() {
            wheels.Unload();
            WaterMomentumState.Spillways = false;
        }
    }

    static void OutflowRegression() {
        // Pre-optimization Release results (3b9548a) for every momentum/friction/spillway combination.
        uint[] expected = { 0x800396BC, 0xB67E68A2, 0xD4F9D847, 0xBC02A3B2,
                            0x7F73D4D3, 0xB3936FE1, 0x128E2B1D, 0xC323F08C };
        for (int i = 0; i < 8; i++) {
            using var river = new River((i & 1) != 0, (i & 2) != 0, (i & 4) != 0, 0);
            var hash = river.Sweep();
            Console.WriteLine($"flow {i}: {hash:X8}");
            if (hash != expected[i] || river.Sweep() != hash) throw new Exception("Unstable outflow");
        }
    }

    delegate void CacheCounts(out long hits, out long misses);

    static void CacheDiagnostics() {
        var patch = Mod.GetType("BeaverCurrents.Patches.OutflowPatch", true)!;
        var take = patch.GetMethod("TakeCacheCounts", All)!.CreateDelegate<CacheCounts>();
        take(out long hits, out long misses);
        if (hits != 0 || misses != 0) throw new Exception("Cache counters active without diagnostics");
        using var river = new River(true, true, true, 0);
        Set(patch, null, "Diagnostics", true);
        try {
            var expected = river.Sweep();
            take(out hits, out misses);
            if (hits <= 0 || misses <= 0 || hits + misses > river.Calls)
                throw new Exception("Invalid momentum cache counts");
            Console.WriteLine($"Momentum cache: {hits} hits, {misses} misses");
            take(out hits, out misses);
            if (hits != 0 || misses != 0) throw new Exception("Counters failed to reset");
            WaterMomentumState.Strength = 0;
            FrictionState.RoughnessSquared = 0;
            WaterMomentumState.Spillways = false;
            if (river.Sweep() != 0x800396BC) throw new Exception("Disabled settings still affect water");
            WaterMomentumState.Strength = 1;
            FrictionState.RoughnessSquared = .025f * .025f;
            WaterMomentumState.Spillways = true;
            if (river.Sweep() != expected) throw new Exception("Stale face after reactivation");
        } finally {
            Set(patch, null, "Diagnostics", false);
            take(out _, out _);
        }
    }

    public static void Benchmark() {
        OutflowRegression();
        foreach (var (name, m, f, s, levels) in new[] {
            ("minimal",false,false,false,0), ("friction",false,true,false,0),
            ("momentum",true,false,false,0), ("both",true,true,false,0),
            ("spillways",false,true,true,0), ("full",true,true,true,0),
            ("level1",true,true,true,1), ("level5",true,true,true,5),
            ("level10",true,true,true,10), ("level20",true,true,true,20)
        }) {
            using var river = new River(m, f, s, levels);
            uint hash = river.Sweep();
            var samples = new double[11];
            var allocations = new long[samples.Length];
            const int repeats = 5;
            for (int i = 0; i < samples.Length; i++) {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int j = 0; j < repeats; j++)
                    if (river.Sweep() != hash) throw new Exception("Flow drift");
                long elapsed = Stopwatch.GetTimestamp() - start;
                allocations[i] = GC.GetAllocatedBytesForCurrentThread() - before;
                samples[i] = elapsed * 1e9 / Stopwatch.Frequency / repeats / river.Calls;
            }
            Array.Sort(samples);
            Array.Sort(allocations);
            Console.WriteLine($"{name,-10} {samples[5]:F2} ns/call incl. buffer setup, hash {hash:X8}, " +
                              $"allocated bytes/batch median {allocations[5]} max {allocations[^1]}");
            if (allocations[5] != 0) throw new Exception("Recurring allocations in outflow sweep");
        }
    }
}
