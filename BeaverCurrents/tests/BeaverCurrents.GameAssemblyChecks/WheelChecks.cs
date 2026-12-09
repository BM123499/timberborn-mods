using System.Reflection;
using BeaverCurrents.Water;
using Timberborn.MapIndexSystem;
using Timberborn.WaterSystem;
using UnityEngine;

public class WaterMapStub : DispatchProxy {
    protected override object Invoke(MethodInfo method, object[] args) => method.Name == "ColumnCount" ? 1 : throw new InvalidOperationException(method.Name);
}
static partial class Checks {
    static void WheelLifecycle() {
        int size=258*258;
        var ms=new MapIndexService(null);
        MapSize(ms,258,size);
        var map=new WheelDragMap(ms,DispatchProxy.Create<IThreadSafeWaterMap,WaterMapStub>());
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
        Console.WriteLine("50 two-axis shared and stacked lifecycles and idle activation passed");
    }
}
