using System.Threading;
using BeaverCurrents.Core;

static partial class Checks {
    delegate void TakeTimer(out long count, out float mean, out float max, out float median, out float p95, out int samples);

    static void TimerRace(){
        var timer=Mod.GetType("BeaverCurrents.Diagnostics.WaterStepTimer",true)!;
        Set(timer,null,"Enabled",true);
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
            take(out long n,out _,out _,out _,out _,out _);
            counted+=n;
            Thread.SpinWait(16);
        }
        worker.Join();
        take(out long last,out _,out _,out _,out _,out _);
        if(counted+last!=expected)throw new Exception("Timer lost ticks");
        Console.WriteLine($"timer stress: {counted+last} reported of {expected} completed, difference {counted+last-expected}");
        start();stop();
        take(out long single,out float mean,out float max,out var median,out var p95,out var samples);
        if(single!=1 || samples!=1 || mean!=max || median!=max || p95!=max)throw new Exception("Single tick timing");
        Set(timer,null,"Enabled",false);
        start();stop();
        take(out long empty,out _,out _,out median,out p95,out samples);
        if(empty!=0 || samples!=0 || median!=0 || p95!=0)throw new Exception("Disabled timer");
        var record=timer.GetMethod("Record",All)!.CreateDelegate<Action<long>>();
        var second=System.Diagnostics.Stopwatch.Frequency;
        for(int i=20;i>=1;i--)record(i*second);
        take(out var total,out mean,out max,out median,out p95,out samples);
        if(total!=20 || samples!=20 || median!=10500 || p95!=19000 || max!=20000)
            throw new Exception("Timing percentiles");
        for(int i=0;i<2048;i++)record(2*second);
        for(int i=0;i<2048;i++)record(second);
        take(out total,out mean,out max,out median,out p95,out samples);
        if(total!=4096 || samples!=2048 || median!=1000 || p95!=1000 || mean!=1500 || max!=2000)
            throw new Exception("Wrapped timing window");
        Console.WriteLine("Timer empty, single, median, P95 and capacity checks passed");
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
