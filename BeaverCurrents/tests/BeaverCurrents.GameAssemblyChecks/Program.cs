using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using BeaverCurrents.Core;
using BeaverCurrents.Water;
using Timberborn.Common;
using Timberborn.MapIndexSystem;
using Timberborn.WaterSystem;
using UnityEngine;

class Program {
    static void Main(string[] args) {
        string steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam/steamapps");
        AssemblyLoadContext.Default.Resolving += (ctx, name) => {
            foreach (var dir in new[] { "common/Timberborn/Timberborn_Data/Managed", "workshop/content/1062090/3284904751", "workshop/content/1062090/3283831040/version-1.1/Scripts" }) {
                var path = Path.Combine(steam, dir, name.Name + ".dll");
                if (File.Exists(path)) return ctx.LoadFromAssemblyPath(Path.GetFullPath(path));
            }
            return null;
        };
        try {
            if (args.Contains("--groups")) Checks.GroupBenchmark();
            else if (args.Contains("--scale")) Checks.ScaleBenchmark();
            else if (args.Contains("--bench")) Checks.Benchmark();
            else Checks.Run();
        } catch (Exception e) {
            Console.Error.WriteLine(e);
            Environment.ExitCode = 1;
        }
    }
}

static partial class Checks {
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    const int Stride = 14, Size = Stride * 4;
    static Type Momentum => typeof(WaterMomentumState);
    static readonly Assembly Mod = typeof(WaterMomentum).Assembly;
    static readonly Assembly Water = typeof(ReadOnlyWaterColumn).Assembly;
    static void Set(Type t, object o, string f, object value) => t.GetField(f,All)!.SetValue(o,value);
    static void MapSize(MapIndexService map,int stride,int size) {
        Set(typeof(MapIndexService),map,"<Stride>k__BackingField",stride);
        Set(typeof(MapIndexService),map,"<VerticalStride>k__BackingField",size);
        Set(typeof(MapIndexService),map,"<MaxIndex>k__BackingField",size);
    }
    delegate void Post(int origin, int index3D, int target, int targetIndex3D, ref float result);
    delegate void Record(int cell,float bottom,float left,float top,float right);
    static void Lanes(string label, bool separate, float first, float second) {

        var columnType = Water.GetType("Timberborn.WaterSystem.WaterColumn",true)!;
        var columns = Array.CreateInstance(columnType, Size);
        var readCols = new ReadOnlyWaterColumn[Size];
        for (int y=1;y<=2;y++) for (int x=1;x<Stride-1;x++) {
            int i=y*Stride+x, floor=separate && y==2 ? 3 : 0, ceiling=separate && y==1 ? 2 : 8;
            var col = Activator.CreateInstance(columnType,floor,ceiling);
            Set(columnType,col,"WaterDepth",1f);
            columns.SetValue(col,i);
            var ro = (object)default(ReadOnlyWaterColumn);
            Set(typeof(ReadOnlyWaterColumn),ro,"<Floor>k__BackingField",(byte)floor);
            Set(typeof(ReadOnlyWaterColumn),ro,"<Ceiling>k__BackingField",(byte)ceiling);
            Set(typeof(ReadOnlyWaterColumn),ro,"<WaterDepth>k__BackingField",1f);
            readCols[i]=(ReadOnlyWaterColumn)ro;
        }
        FrictionState.Columns = new ReadOnlyArray<ReadOnlyWaterColumn>(readCols);
        FrictionState.ColumnCount=Size;
        FrictionState.Roughness=0;
        FrictionState.RoughnessSquared=0;
        WaterMomentumState.Stride=Stride; WaterMomentumState.VerticalStride=Size;
        WaterMomentumState.Strength=1; WaterMomentumState.DeltaTime=.3f;
        WheelDragMap.FlowFactor=.675f;
        var limits = new ReadOnlyArray<float>(Enumerable.Repeat(-1f,Size*8).ToArray());
        var directions = new ReadOnlyArray<int>(new int[Size*8]);
        WaterMomentumState.HeightLimits=limits; WaterMomentumState.LimitedDirections=directions;
        foreach (string f in new[]{"_read","_write","_facesX","_facesY"}) Set(Momentum,null,f,Array.CreateInstance(Momentum.GetField(f,All)!.FieldType.GetElementType()!,Size));

        Set(Momentum,null,"_step",2);
        var record=Momentum.GetMethod("Record",All)!.CreateDelegate<Record>();
        var next=Momentum.GetMethod("NextStep",All)!.CreateDelegate<Action>();
        var post=Mod.GetType("BeaverCurrents.Patches.OutflowPatch",true)!.GetMethod("Postfix",All)!.CreateDelegate<Post>();
        var taskType=Water.GetType("Timberborn.WaterSystem.OutflowsUpdateTask",true)!;
        var task=Activator.CreateInstance(taskType);
        var map=new MapIndexService(null); MapSize(map,Stride,Size);
        Set(taskType,task,"_flowLimitCalculator",Activator.CreateInstance(Water.GetType("Timberborn.WaterSystem.FlowLimitCalculator",true)!,map));
        Set(taskType,task,"_waterFlowRetriever",Activator.CreateInstance(Water.GetType("Timberborn.WaterSystem.WaterFlowRetriever",true)!));
        Set(taskType,task,"_limitedDirections",directions); Set(taskType,task,"_heightLimits",limits);
        Set(taskType,task,"_waterFlowFactor",.675f); Set(taskType,task,"_overflowPressureFactor",1f);
        var outType=Water.GetType("Timberborn.WaterSystem.ColumnOutflows",true)!;
        var outflows=Array.CreateInstance(outType,Size);
        Set(taskType,task,"_outflows",Activator.CreateInstance(typeof(ReadOnlyArray<>).MakeGenericType(outType),outflows));
        var get=taskType.GetMethod("GetOutflow",All)!;
        float[] plus={Math.Max(first,0),Math.Max(second,0)}, minus={Math.Max(-first,0),Math.Max(-second,0)};
        var contamType=Water.GetType("Timberborn.WaterSystem.SimulateContaminationTask",true)!;
        var contam=Activator.CreateInstance(contamType);
        Set(contamType,contam,"_flowLimitCalculator",taskType.GetField("_flowLimitCalculator",All)!.GetValue(task));
        Set(contamType,contam,"_limitedDirections",directions);
        Set(contamType,contam,"_heightLimits",limits);
        Set(contamType,contam,"_waterColumns",Activator.CreateInstance(typeof(ReadOnlyArray<>).MakeGenericType(columnType),columns));
        Set(contamType,contam,"_diffusionDepthLimit",.1d);
        Set(contamType,contam,"_diffusionOutflowLimit",.125d);
        var canDiffuse=contamType.GetMethod("CanDiffuse",All)!;
        int mismatches=0, eligible=0;
        for (int tick=1;tick<=100;tick++) {
            for(int y=1;y<=2;y++) for(int x=1;x<Stride-1;x++){
                int i=y*Stride+x,l=y-1;
                record(i,0,minus[l],0,plus[l]);
                var item=outflows.GetValue(i);
                foreach(var (field,other,q) in new[]{("RightFlow",i+1,Math.Max(0,plus[l]-.8f*minus[l])),("LeftFlow",i-1,Math.Max(0,minus[l]-.8f*plus[l]))}){
                    var face=outType.GetField(field,All)!; var val=face.GetValue(item);
                    Set(face.FieldType,val,"Index3D",other); Set(face.FieldType,val,"Flow",q);
                    face.SetValue(item,val);
                }
                outflows.SetValue(item,i);
            }
            next();
            if (tick == 1) {
                var snapshot = Momentum.GetNestedType("LastFlows", All)!.GetMethod("Capture", All)!
                    .Invoke(null, new object[]{Stride})!;
                var edge = Mod.GetType("BeaverCurrents.Overlay.WaterFlowOverlay", true)!
                    .GetMethod("BalancedEdge", All)!;
                for (int lane = 0; lane < 2; lane++) {
                    int from = (lane + 1) * Stride + 6;
                    float actual = (float)edge.Invoke(null, new object[]{snapshot, from, from + 1, WaterMomentumState.Right})!;
                    float expected = StillWater.BalancedNetFlow(plus[lane], minus[lane], .8f);
                    if (Math.Abs(actual - expected) > 1e-6f) throw new Exception("overlay edge does not use balanced flow");
                }
            }
            for(int l=0;l<2;l++){
                int i=(l+1)*Stride+6,j=i+1;
                float Dir(int a,int b){
                    float q=(float)get.Invoke(task,new object[]{columns.GetValue(a),a,a,columns.GetValue(b),b,b})!;
                    post(a,a,b,b,ref q);
                    return Math.Max(0,q);
                }
                plus[l]=Dir(i,j); minus[l]=Dir(j,i);
                // Every cell on a periodic lane has both a forward exit and a backward exit.
                var scale=Math.Min(1,1/(.3f*(plus[l]+minus[l])));
                plus[l]*=scale; minus[l]*=scale;
                var raw=plus[l]-minus[l];
                var balanced=Math.Max(0,plus[l]-.8f*minus[l])-Math.Max(0,minus[l]-.8f*plus[l]);
                                bool actual=balanced!=0 && (bool)canDiffuse.Invoke(contam,new object[]{columns.GetValue(i),i,i,j,j,balanced,1})!;
                bool marker=StillWater.Classify(new[]{balanced,balanced,0f,0f},new[]{0f,0f,0f,0f})==StillWater.Kind.Mixing;
                eligible++;
                if(marker!=actual) { mismatches++; if(mismatches==1)Console.WriteLine($"{label} step {tick} raw {raw:F6} balanced {balanced:F6}"); }
            }
            if(tick==1||tick==10||tick==100)Console.WriteLine($"{label} step {tick}: A {plus[0]:F6}/{minus[0]:F6}, B {plus[1]:F6}/{minus[1]:F6}, net total {plus.Sum()-minus.Sum():F6}, decay-only {(first+second)*Math.Pow(.999,tick):F6}");
        }
        Console.WriteLine($"{label} diffusion classification mismatches {mismatches}/{eligible}");
        if (mismatches != 0) throw new Exception("contamination classification disagrees with the game");
    }
    static void Bench(){
        foreach(int heights in new[]{0,1,10,20}){
            int size=258*258;
            var ms=new MapIndexService(null);MapSize(ms,258,size);
            var map=new WheelDragMap(ms,null);
            Set(typeof(WheelDragMap),map,"_size",size);
            long start=GC.GetAllocatedBytesForCurrentThread();
            for(int z=0;z<heights;z++){
                var at=new Vector3Int(1,1,z);
                map.AddFace(at,WheelDragMap.AxisX,.1f,1);
                map.AddFace(at,WheelDragMap.AxisX,-.1f,-1);
            }
            long allocated=GC.GetAllocatedBytesForCurrentThread()-start;
            int retained=((int[])typeof(WheelDragMap).GetField("_used",All)!.GetValue(map)!).Length;
            double Eval(){
                var watch=Stopwatch.StartNew();
                float sum=0;
                for(int repeat=0;repeat<20;repeat++)for(int cell=0;cell<size-1;cell++)sum+=map.FaceLoss(cell,cell,cell+1,cell+1);
                if(sum!=0)throw new Exception("face left nonzero");
                return watch.Elapsed.TotalMilliseconds;
            }
            Eval();
            double[] samples=Enumerable.Range(0,5).Select(_=>Eval()).Order().ToArray();
            Console.WriteLine($"heights {heights}, retained {retained}, allocations {allocated/1048576d:F2} MiB, {20*(size-1)} empty face queries median {samples[2]:F1} ms");
        }
    }
    public static void Run(){
        Lanes("open",false,1,0);
        Lanes("uniform control",false,.5f,.5f);
        Lanes("sealed separate levels",true,1,0);
        Lanes("threshold example",false,.28f,-1.01f);
        CeilingFriction();
        PressureFriction();
        FrictionRoundoff();
        OutflowRegression();
        CacheDiagnostics();
        Bench();
        WheelIntegration();
        Geometry();
        TimerRace();
        WheelLifecycle();
        WheelGroupBoundaries();
    }
}
