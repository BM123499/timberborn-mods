using System.Reflection;
using BeaverCurrents.Water;
using Timberborn.MapIndexSystem;
using Timberborn.WaterSystem;
using UnityEngine;

public class WaterMapStub : DispatchProxy {
    public bool Stacked;
    public int VerticalStride = 258 * 258;
    protected override object Invoke(MethodInfo method, object[] args) => method.Name switch {
        "ColumnCount" => Stacked ? 2 : 1,
        "ColumnFloor" => (object)(byte)16,
        "ColumnCeiling" => (object)(byte)((int)args[0] < VerticalStride ? 16 : 24),
        _ => throw new InvalidOperationException(method.Name)
    };
}
static partial class Checks {
    static void WheelGroupBoundaries() {
        // With a 23-index padded row, 31/32 and 63/64 are real adjacent cells, not margins.
        // Include boundaries inside the former 32-index blocks and a 256-tile map.
        CheckBlocks(23, 24, 27, 31, 35, 63, 511);
        CheckBlocks(258, 258, 263, 287, 319);
    }

    static void CheckBlocks(int stride, int rows, params int[] boundaries) {
        int size = stride * rows;
        var ms = new MapIndexService(null);
        MapSize(ms, stride, size);
        var water = DispatchProxy.Create<IThreadSafeWaterMap,WaterMapStub>();
        var stub = (WaterMapStub)water;
        stub.VerticalStride = size;
        stub.Stacked = true;
        var map = new WheelDragMap(ms, water);
        var post = Mod.GetType("BeaverCurrents.Patches.OutflowPatch", true)!
            .GetMethod("Postfix", All)!.CreateDelegate<Post>();
        var oldFactor = WheelDragMap.FlowFactor;
        var oldRoughness = FrictionState.RoughnessSquared;
        var oldCount = FrictionState.ColumnCount;
        var oldMomentum = WaterMomentumState.Strength;
        var oldSpillways = WaterMomentumState.Spillways;
        map.Load();
        try {
            // Isolate wheel drag from pressure, friction, spillways and current history.
            WheelDragMap.FlowFactor = .675f;
            FrictionState.RoughnessSquared = WaterMomentumState.Strength = 0;
            FrictionState.ColumnCount = 0;
            WaterMomentumState.Spillways = false;
            foreach (var low in boundaries) {
                var cell = new Vector3Int(low % stride - 1, low / stride - 1, 15);
                if (map.Index(cell) != low || low % 4 != 3 || cell.x < 0 || cell.x + 2 >= stride - 2)
                    throw new Exception("Invalid wheel boundary fixture");
                var upper = new Vector3Int(cell.x, cell.y, 16);
                var next = new Vector3Int(cell.x + 1, cell.y, 15);
                // Register only the lower group first. Using the upstream tile as the
                // lookup key would incorrectly skip the reverse flow here.
                map.AddFace(cell, WheelDragMap.AxisX, .25f, 1);
                Expect(low, 1, 0, .25f);
                Expect(low + 1, 1, 0, 0);
                Expect(low, stride, 0, 0);
                map.AddFace(upper, WheelDragMap.AxisX, .125f, 1);
                map.AddFace(cell, WheelDragMap.AxisX, .5f, 1);
                Expect(low, 1, 0, .75f);
                Expect(low, 1, size, .125f);
                map.AddFace(next, WheelDragMap.AxisX, .375f, 1);
                map.AddFace(cell, WheelDragMap.AxisX, -.5f, -1);
                Expect(low, 1, 0, .25f);
                Expect(low + 1, 1, 0, .375f);
                map.AddFace(cell, WheelDragMap.AxisX, -.25f, -1);
                Expect(low, 1, 0, 0);
                Expect(low, 1, size, .125f);
                map.AddFace(upper, WheelDragMap.AxisX, -.125f, -1);
                Expect(low, 1, size, 0);
                Expect(low + 1, 1, 0, .375f);
                map.AddFace(next, WheelDragMap.AxisX, -.375f, -1);
                // A row-stride connection can cross several groups. Skip the bottom margin.
                if (cell.y + 1 < rows - 2) {
                    map.AddFace(cell, WheelDragMap.AxisY, .5f, 1);
                    Expect(low, stride, 0, .5f);
                    Expect(low, 1, 0, 0);
                    map.AddFace(cell, WheelDragMap.AxisY, -.5f, -1);
                    Expect(low, stride, 0, 0);
                }
                if (map.HasWheels) throw new Exception($"Wheel retained at {low}");
                Console.WriteLine($"Wheel boundary {low}/{low+1} (stride {stride}) passed");
            }
        } finally {
            map.Unload();
            WheelDragMap.FlowFactor = oldFactor;
            FrictionState.RoughnessSquared = oldRoughness;
            FrictionState.ColumnCount = oldCount;
            WaterMomentumState.Strength = oldMomentum;
            WaterMomentumState.Spillways = oldSpillways;
        }

        void Expect(int low, int offset, int level, float expected) {
            Check(low, low + offset);
            Check(low + offset, low);
            void Check(int from, int to) {
                float loss = map.FaceLoss(from, from + level, to, to + level);
                float flow = 1f;
                post(from, from + level, to, to + level, ref flow);
                if (loss != expected || flow != 1f - .675f * expected)
                    throw new Exception($"Face {from}->{to} slot {level/size}: expected loss {expected}, got {loss}, flow {flow}");
            }
        }
    }

    static void WheelLifecycle() {
        int size=258*258;
        var ms=new MapIndexService(null);
        MapSize(ms,258,size);
        var water=DispatchProxy.Create<IThreadSafeWaterMap,WaterMapStub>();
        var map=new WheelDragMap(ms,water);
        map.Load();
        var tile=new Vector3Int(20,20,15);
        var upstairs=new Vector3Int(tile.x,tile.y,tile.z+1);
        var i=map.Index(tile);
        void Delta(Vector3Int v, float loss, int change){
            map.AddFace(v,WheelDragMap.AxisX,loss,change);
            map.AddFace(v,WheelDragMap.AxisY,loss,change);
            map.AddTile(v,loss,change);
        }
        void Expect(float want){
            if (Math.Abs(map.FaceLoss(i+1,i+1,i,i)-want)>1e-5 ||
                Math.Abs(map.FaceLoss(i+258,i+258,i,i)-want)>1e-5) throw new Exception("Reverse drag changed");
            if(Math.Abs(map.LossAt(i)-want)>1e-5 || Math.Abs(map.FaceLoss(i,i,i+1,i+1)-want)>1e-5 ||
               Math.Abs(map.FaceLoss(i,i,i+258,i+258)-want)>1e-5) throw new Exception("Unexpected loss");
        }
        for(int lap=0;lap<50;lap++){
            Delta(tile,.25f,1); Delta(tile,.5f,1); Delta(upstairs,.125f,1); Expect(.875f);
            Delta(tile,.125f,0); Expect(1f);
            Delta(tile,-.375f,-1); Expect(.625f);
            Delta(tile,-.5f,-1); Expect(.125f);
            Delta(upstairs,-.125f,-1); Expect(0);
            if(map.HasWheels)throw new Exception("wheel level retained");
        }
        Delta(tile,0,1);
        if(!map.HasWheels) throw new Exception("idle wheel no longer registered");
        Delta(tile,.5f,0); Expect(.5f);
        Delta(tile,-.5f,-1); Expect(0);
        var adjacent = new Vector3Int(tile.x + 1, tile.y, tile.z);
        Delta(tile, .5f, 1);
        Delta(adjacent, .25f, 1);
        Delta(tile, -.5f, -1);
        Expect(0);
        if (map.FaceLoss(i+1,i+1,i+2,i+2) != .25f) throw new Exception("Neighbor drag lost");
        Delta(adjacent, -.25f, -1);
        ((WaterMapStub)water).Stacked = true;
        Delta(tile, .5f, 1);
        Delta(upstairs, .25f, 1);
        if (map.FaceLoss(i,i,i+1,i+1) != .5f ||
            map.FaceLoss(i,i+size,i+1,i+1+size) != .25f)
            throw new Exception("Drag crossed a stacked water boundary");
        Delta(tile, -.5f, -1);
        Delta(upstairs, -.25f, -1);
        map.Unload();
        Console.WriteLine("50 two-axis shared and stacked lifecycles and idle activation passed");
    }
}
