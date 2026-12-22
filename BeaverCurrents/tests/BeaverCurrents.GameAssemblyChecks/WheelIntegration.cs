using System.Reflection;
using System.Runtime.CompilerServices;
using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using BeaverCurrents.Water;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockingSystem;
using Timberborn.MapIndexSystem;
using Timberborn.MechanicalSystem;
using Timberborn.WaterSystem;
using UnityEngine;

public class FlowStub : DispatchProxy {
    protected override object Invoke(MethodInfo m, object[] args) {
        if (m.Name=="ColumnCount") return 1;
        if (m.Name=="CellIsUnderwater") return true;
        if (m.Name=="TryGetColumnFloor") {args[1]=0; return true;}
        if (m.Name=="WaterDepth") return .5f;
        if (m.Name=="WaterFlowDirection") return new Vector2(((Vector3Int)args[0]).y==10 ? .25f : .75f,0);
        throw new InvalidOperationException(m.Name);
    }
}
static partial class Checks {
    static void WheelIntegration() {
        var ms=new MapIndexService(null); MapSize(ms,258,258*258);
        var water=DispatchProxy.Create<IThreadSafeWaterMap,FlowStub>();
        var dragMap=new WheelDragMap(ms,water);
        dragMap.Load();
        var wheelSettings = new WaterWheelSection(null,null,null);
        wheelSettings.WheelDragEnabled.Reset();
        wheelSettings.RealisticPowerEnabled.Reset();
        wheelSettings.WheelLoadingPercent.Reset();
        wheelSettings.FullPowerCurrentTenths.Reset();
        wheelSettings.TorqueLimitPercent.Reset();
        wheelSettings.MinOutputPercent.Reset();
        var settings=new CurrentsSettings(null,wheelSettings,null,null,null,null);
        Type wheelType=Mod.GetType("BeaverCurrents.Water.WheelDragComponent",true)!;
        Type serviceType=Mod.GetType("BeaverCurrents.Water.WheelDemandService",true)!;
        var service=Activator.CreateInstance(serviceType);
        object Wheel()=>Activator.CreateInstance(wheelType,dragMap,settings,water,service);
        var wheel=Wheel();
        var cells=(List<Vector3Int>)wheelType.GetField("_grounded",All)!.GetValue(wheel)!;
        cells.Add(new Vector3Int(20,10,0)); cells.Add(new Vector3Int(20,11,0));
        Set(wheelType,wheel,"_direction",Vector2.right);
        Set(wheelType,wheel,"<DemandShare>k__BackingField",1f);
        wheelType.GetMethod("BuildFootprint",All)!.Invoke(wheel,null);
        for(int t=0;t<40;t++) wheelType.GetMethod("MeasureWater",All)!.Invoke(wheel,null);
        foreach(var cell in cells){
            int i=dragMap.Index(cell);
            float loss=0;
            for(int j=i-2;j<=i+1;j++)loss+=dragMap.FaceLoss(j,j,j+1,j+1);
            float speed=cell.y==10?.5f:1.5f;
            float expected=WheelBetz.HeadLoss(WheelBetz.Induction,speed);
            Console.WriteLine($"wheel lane {speed} m/s: applied {loss:F6} m, expected {expected:F6} m");
            if(Math.Abs(loss-expected)>1e-6) throw new Exception("lane drag");
        }
        Set(wheelType,wheel,"_minOutflowKnown",true);
        Set(wheelType,wheel,"_minOutflow",.3f);
        for(int t=0;t<40;t++) wheelType.GetMethod("MeasureWater",All)!.Invoke(wheel,null);
        foreach(var cell in cells){
            int i=dragMap.Index(cell);
            float loss=0;
            for(int j=i-2;j<=i+1;j++)loss+=dragMap.FaceLoss(j,j,j+1,j+1);
            float expected=cell.y==10 ? 0f : WheelBetz.HeadLoss(WheelBetz.Induction,1.5f);
            if(Math.Abs(loss-expected)>1e-6) throw new Exception("slow lane still causes drag");
        }
        Console.WriteLine("slow lane below the wheel's minimum flow has zero drag");
        wheelType.GetMethod("ClearCells",All)!.Invoke(wheel,null);
        if(dragMap.HasWheels)throw new Exception("wheel failed to leave");

        var graph=new MechanicalGraph(null,null,null);
        Set(typeof(MechanicalGraph),graph,"<PowerDemand>k__BackingField",100);
        var nodes=(List<MechanicalNode>)typeof(MechanicalGraph).GetField("_generators",All)!.GetValue(graph)!;
        var blockers=new List<BlockableObject>();
        var baseAsm=typeof(BaseComponent).Assembly;
        var cacheType=baseAsm.GetType("Timberborn.BaseComponentSystem.ComponentCache",true)!;
        var mapType=baseAsm.GetType("Timberborn.BaseComponentSystem.TypeIndexMap",true)!;
        for(int i=0;i<2;i++){
            var node=(MechanicalNode)Activator.CreateInstance(typeof(MechanicalNode),All,null,new object[]{null,null},null);
            var member=Wheel();
            Set(wheelType,member,"_nominalOutput",100);
            Set(wheelType,member,"<AvailableMultiplier>k__BackingField",1f);
            var blocker=new BlockableObject();
            Set(typeof(MechanicalNode),node,"_blockableObject",blocker);
            Set(typeof(MechanicalNode),node,"<Actuals>k__BackingField",new MechanicalNodeActuals());
            Set(typeof(MechanicalNode),node,"_nominalPowerOutput",100);
            Set(typeof(MechanicalNode),node,"_mechanicalNodeSpec",new MechanicalNodeSpec{PowerOutput=100});
            var cache=RuntimeHelpers.GetUninitializedObject(cacheType);
            var typeMap=Activator.CreateInstance(mapType);
            ((Dictionary<Type,object>)mapType.GetField("_typeIndex",All)!.GetValue(typeMap)!)[wheelType]=0;
            Set(cacheType,cache,"_typeIndexMap",typeMap);
            Set(cacheType,cache,"_components",new List<object>{member});
            Set(typeof(BaseComponent),node,"_componentCache",cache);
            nodes.Add(node);
            blockers.Add(blocker);
        }
        for(int t=0;t<3;t++){
            if(t==1) blockers[1].Block(blockers);
            if(t==2) blockers[1].Unblock(blockers);
            foreach(var node in nodes) node.SetOutputMultiplier(1f);
            Set(typeof(MechanicalGraph),graph,"<PowerSupply>k__BackingField",nodes.Sum(n=>n.Actuals.PowerOutput));
            serviceType.GetMethod("Tick")!.Invoke(service,null);
            float s=(float)serviceType.GetMethod("ShareFor")!.Invoke(service,new object[]{graph})!;
            foreach(var node in nodes) node.SetOutputMultiplier(s);
            int supply=nodes.Sum(n=>n.Actuals.PowerOutput);
            Console.WriteLine($"wheel demand phase {t}: share {s:F3}, output {supply} hp");
            if(supply!=100)throw new Exception("available capacity includes blocked wheel");
        }
    }
}
