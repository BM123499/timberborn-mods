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
            float n=rng.Next(61)/1000f, wetted=rng.NextSingle()*10f, depth=rng.NextSingle()*6f, flow=rng.NextSingle()*12f;
            // One roughness for bed and walls: K = n² (1 + w)^(4/3), worked out exactly.
            double k=(double)n*n*Math.Pow(1+wetted,4.0/3.0), h=Math.Max(Friction.MinDepth,depth);
            double a=.675*k/Math.Pow(h,10.0/3.0);
            double exact=n>0?2*flow/(1+Math.Sqrt(1+4*a*flow)):flow;
            float after=Friction.Apply(flow,depth,n,.675f,wetted);
            double error=Math.Abs(after-exact)/Math.Max(1e-6,exact);
            if(error>1e-5)changed++;
            max=(float)Math.Max(max,error);
        }
        Console.WriteLine($"one-roughness friction vs exact: {changed} of 100000 off by more than 1e-5, max relative {max:G3}");
        if(changed!=0)throw new Exception("friction differs from Manning with one roughness");
    }
}
