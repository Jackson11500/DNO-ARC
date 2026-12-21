using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.Core;
using DnoCoop.GameAdapter;

class TestMovieTraffic
{
    static int checks, jit, native;
    static void Check(bool ok, string what) { if (!ok) throw new Exception(what); checks++; }
    static bool Begin(ref MovieTraffic b, double t, ulong movie = 23, uint epoch = 2, int births = 0,
        int crew = 0, ulong next = 307, int count = 300, float clock = 71f)
    {
        return b.Begin(epoch, movie, t, ActorCaptureSlice.Full, next, count, births, crew, clock);
    }
    static void Gates()
    {
        for (int i = 0; i < 10; i++)
        {
            var b = new MovieTraffic();
            Check(Begin(ref b, 0) && Begin(ref b, .85) && Begin(ref b, 1.24) && !b.Reduced, "first frames");
            Check(Begin(ref b, 1.255) && b.Reduced, "enter");
            Check(!Begin(ref b, 1.26), "no due actor bucket");
            Check(Begin(ref b, i == 0 ? .5 : i == 1 ? 4 : 1.27, i == 2 ? 0UL : i == 3 ? 77UL : 23UL,
                i == 4 ? 3U : 2U, i == 5 ? 1 : 0, i == 6 ? 1 : 0, i == 7 ? 311UL : 307UL,
                i == 8 ? 299 : 300, i == 9 ? 72f : 71f) && !b.Reduced, "resume guard " + i);
            var full = ActorCaptureSlice.Full;
            Check(MovieTraffic.Includes(ref full, 17, ref b), "original slice on resume");
        }
        var budget = new MovieTraffic();
        Check(budget.Interpolate(0, 0) && budget.Interpolate(0, 0), "normal interpolation");
        Check(budget.Interpolate(2, 1) && !budget.Interpolate(2, 1.18) && budget.Interpolate(2, 1.21), "frozen interpolation");
        Check(budget.Interpolate(3, 1.22) && budget.Interpolate(3, .2) && budget.Interpolate(0, .21), "exit, clock and movie changes");
        var h = new InterestScheduler();
        var state = new StateRecord { Id = 1000, X = 600 };
        Begin(ref budget, 1); Begin(ref budget, 2); Begin(ref budget, 2.4);
        Check(MovieTraffic.Send(h, state, 2.4, ref budget), "first observation");
        state.Version++;
        Check(!MovieTraffic.Send(h, state, 3.6, ref budget), "unchanged");
        state.Health = 11;
        Check(MovieTraffic.Send(h, state, 3.7, ref budget), "changed");
        state.Health = 9;
        Check(!MovieTraffic.Send(h, state, 3.71, ref budget), "distance still limits updates");
        Check(MovieTraffic.Send(h, state, 4.3, ref budget), "changed state retained");
        Check(MovieTraffic.Send(h, state, 13.5, ref budget), "bounded refresh");
        Begin(ref budget, 2.5, 0);
        Check(!MovieTraffic.Send(h, state, 14.49, ref budget) && MovieTraffic.Send(h, state, 14.51, ref budget), "original refresh after exit");
        try { MovieTraffic.Send(h, state, 0, ref budget); throw new Exception("time regression accepted"); }
        catch (InvalidOperationException) { checks++; }
    }
    static int Flush(List<StateRecord> records)
    {
        if (records.Count == 0) return 0;
        var data = Protocol.Encode(new Packet { Kind=MessageKind.States, Epoch=2, States=records.ToArray() }, 6);
        records.Clear();
        return data.Length;
    }
    // Same static actor count as the 12-15 host, two seconds warmup then
    // twenty seconds measured. Only managed selection, scheduling and encoding.
    static void Measure(int hz, int count)
    {
        var schedule = new ActorCaptureSchedule();
        var reference = new InterestScheduler();
        var optimized = new InterestScheduler();
        var b = new MovieTraffic();
        var normal = new List<StateRecord>(9); var reduced = new List<StateRecord>(9);
        long baselineBytes=0, movieBytes=0, baselineReads=0, movieReads=0;
        double[] sent = new double[count+1];
        int frames = 0;
        for (int tick=0; tick < 22*hz; tick++)
        {
            double now = tick/(double)hz;
            var slice = schedule.Take(now, count >= 1000);
            if (b.Interpolate(17, now) && tick>=2*hz) frames++;
            if (slice.Count == 0) continue;
            bool run = b.Begin(2,17,now,slice,(ulong)count+1,count,0,0,80);
            bool measure = tick>=2*hz;
            for (ulong id=1;id<=(ulong)count;id++)
            {
                if (!slice.Contains(id)) continue;
                var state=new StateRecord { Id=id,Version=(ulong)tick+1, RotationW=1, Health=100, BarFill=1 };
                double time = slice.SampleTime(id, now);
                if(measure) baselineReads++;
                if(reference.ShouldSend(state,time) && measure)
                {
                    normal.Add(state);
                    if(normal.Count==9) baselineBytes+=Flush(normal);
                }
                if(!run || !MovieTraffic.Includes(ref slice,id,ref b)) continue;
                if(measure) movieReads++;
                if(MovieTraffic.Send(optimized,state,time,ref b))
                {
                    if (sent[id]>0 && time-sent[id]>10.1) throw new Exception("refresh starvation");
                    sent[id]=time;
                    if(measure) {
                        reduced.Add(state);
                        if(reduced.Count==9) movieBytes+=Flush(reduced);
                    }
                }
            }
            baselineBytes+=Flush(normal); movieBytes+=Flush(reduced);
        }
        Check(optimized.Count==count && sent.Skip(1).All(t=>t>=11.9), "all actors refreshed");
        Check(movieBytes>0 && movieBytes*4 < baselineBytes, "unchanged traffic");
        Check(movieReads>0 && movieReads*4 < baselineReads, "state reads");
        Check(frames<=101 && frames>=65, "interpolation budget");
        Console.WriteLine("actors={0} syntheticHz={1} seconds=20 reads={2}->{3} payloadBytes={4}->{5} interpolationPasses={6}->{7}",
            count,hz,baselineReads,movieReads,baselineBytes,movieBytes,20*hz,frames);
    }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s,e) => {
            string file=new AssemblyName(e.Name).Name+".dll";
            foreach (var dir in args) if(File.Exists(Path.Combine(dir,file))) return Assembly.LoadFrom(Path.Combine(dir,file));
            return null;
        };
        try
        {
            Gates();
            Measure(20,11877); Measure(60,11877); Measure(60,468);
            var asm=typeof(MovieTraffic).Assembly;
            var flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
            var world=asm.GetType("DnoCoop.GameAdapter.NetworkWorld",true);
            foreach (var m in new[] {world.GetMethod("Render",flags),
                world.GetNestedTypes(flags).Single(x=>x.Name.StartsWith("<CaptureSlice>")).GetMethod("MoveNext",flags),
                asm.GetType("DnoCoop.GameAdapter.CinematicWorld",true).GetMethod("ActiveTrafficMovie",flags) })
            {
                try { RuntimeHelpers.PrepareMethod(m.MethodHandle); jit++; }
                catch(System.Security.SecurityException ex){ if(!ex.Message.Contains("ECall")) throw; native++; }
            }
            Console.WriteLine("PASS movie traffic: {0} checks, {1} JIT, {2} Unity ECall boundaries. No Unity rendering or sockets.",checks,jit,native);
        }
        catch(Exception e) { Console.WriteLine(e.GetType().Name+" "+e.Message+" "+e.StackTrace); Environment.ExitCode=1; }
    }
}
