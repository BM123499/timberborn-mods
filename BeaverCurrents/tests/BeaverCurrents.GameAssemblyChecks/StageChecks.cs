using System.Threading;
using BeaverCurrents.Core;

static partial class Checks {
    delegate void TakeTimer(out long count, out float mean, out float max);

    static void TimerRace(){
        var timer=Mod.GetType("BeaverCurrents.Diagnostics.WaterStepTimer",true)!;
        Set(Mod.GetType("BeaverCurrents.Patches.OutflowPatch",true)!,null,"Diagnostics",true);
        var start=timer.GetMethod("Start",All)!.CreateDelegate<Action>();
        var stop=timer.GetMethod("Stop",All)!.CreateDelegate<Action>();
        var take=timer.GetMethod("Take",All)!.CreateDelegate<TakeTimer>();
        const int expected=500000;
        bool done=false;
        var worker=new Thread(()=>{
            for(int i=0;i<expected;i++){start();stop();}
            Volatile.Write(ref done,true);
        });
        worker.Start();
        long counted=0;
        while(!Volatile.Read(ref done)){
            take(out long n,out _,out _);
            counted+=n;
            Thread.SpinWait(16);
        }
        worker.Join();
        take(out long last,out _,out _);
        Console.WriteLine($"timer stress: {counted+last} reported of {expected} completed, difference {counted+last-expected}");
        start();stop();
        take(out long single,out float mean,out float max);
        Console.WriteLine($"timer serial sanity: {single} sample, mean <= max {mean<=max}");
    }

    static void FrictionRoundoff(){
        var rng=new Random(27);
        int changed=0;
        float max=0;
        for(int i=0;i<100000;i++){
            float n=rng.Next(61)/1000f, wall=rng.Next(61)/1000f, wetted=rng.NextSingle()*10f, depth=rng.NextSingle()*6f, flow=rng.NextSingle()*12f;
            float bedPower=n>0?n*MathF.Sqrt(n):0;
            float oldWall=wetted>0&&wall>0?wetted*wall*MathF.Sqrt(wall):0;
            float sum=bedPower+oldWall, k=sum>0?sum*MathF.Cbrt(sum):0;
            float before=BedFriction.ApplyWithCoefficient(flow,depth,k,.675f);
            float after=BedFriction.Apply(flow,depth,n,.675f,wetted,wall);
            if(before!=after){changed++;max=Math.Max(max,Math.Abs(before-after));}
        }
        Console.WriteLine($"friction old wall multiplication vs staged: {changed} of 100000 differ, max absolute {max:G9}");
    }
}
