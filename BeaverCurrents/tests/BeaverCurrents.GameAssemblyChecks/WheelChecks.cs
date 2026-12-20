using System.Reflection;
using BeaverCurrents.Water;
using Timberborn.MapIndexSystem;
using Timberborn.WaterSystem;
using UnityEngine;

public class WaterMapStub : DispatchProxy {
    public bool Stacked;
    protected override object Invoke(MethodInfo method, object[] args) => method.Name switch {
        "ColumnCount" => Stacked ? 2 : 1,
        "ColumnFloor" => (object)(byte)16,
        "ColumnCeiling" => (object)(byte)((int)args[0] < 258 * 258 ? 16 : 24),
        _ => throw new InvalidOperationException(method.Name)
    };
}
static partial class Checks {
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
