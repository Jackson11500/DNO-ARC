using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DnoCoop.Core;
using DnoCoop.GameAdapter;

class TestPauseOperations
{
    static int checks;
    static void Check(bool value, string why) { if (!value) throw new Exception(why); checks++; }
    static void Reject(Action action, string why) { try { action(); } catch (InvalidOperationException) { checks++; return; } throw new Exception(why); }
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            foreach (var dir in args) { var p = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(p)) return Assembly.LoadFrom(p); } return null;
        };
        try { Run(); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)] static void Run()
    {
        var command = new CommandEnvelope { Operation = Operation.ManageBuilding, Sequence = 42,
            Targets = new ulong[] { 71, 72, 73 }, Management = new BuildingManagementRequest { Action = BuildingAction.Demolish } };
        foreach (BuildingAction action in Enum.GetValues(typeof(BuildingAction)))
            foreach (byte speed in new byte[] { 0, 1, 2, 4, 255 })
            {
                command.Management.Action = action;
                Check(PauseOperations.Requested(command, speed) == (action == BuildingAction.Demolish && speed == 0), "only explicit paused demolition enters native bridge");
            }
        command.Management.Action = BuildingAction.Demolish;
        command.Operation = Operation.Move; Check(!PauseOperations.Requested(command, 0), "other operation never enters");
        command.Operation = Operation.ManageBuilding; Check(!PauseOperations.Requested(null, 0), "null never enters");
        var result = new CommandResult { Code = ResultCode.Partial, Applied = 2, Orders = new[] {
            new OrderResult { Building = 73, Ticket = 42, Code = ResultCode.Committed },
            new OrderResult { Building = 72, Ticket = 42, Code = ResultCode.InvalidTarget },
            new OrderResult { Building = 71, Ticket = 42, Code = ResultCode.Committed } } };
        Check(PauseOperations.Accepted(result, command).SequenceEqual(new ulong[] { 71, 73 }), "only accepted current orders, retaining requested order");
        result.Orders[2].Ticket = 41; Reject(() => PauseOperations.Accepted(result, command), "old ticket must fail closed");
        result.Orders[2].Ticket = 42; result.Orders[2].Building = 90; Reject(() => PauseOperations.Accepted(result, command), "foreign target must fail closed");
        result.Applied = 0; Check(PauseOperations.Accepted(result, command).Length == 0, "failed command cannot process old requests");
        Fixture();
        var native = new PauseOperations.Bindings();
        var jobs = typeof(PauseOperations.Bindings).GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(Func<,,>)).ToArray();
        Check(jobs.Length == 12 && jobs.All(f => f.GetValue(native) != null), "all twelve real native preparations bind before world mutation");
        int jit = 0, unity = 0;
        foreach (var type in new[] { typeof(PauseOperations), typeof(NativeLimitedJob) })
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            { try { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; } catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; unity++; } }
        Console.WriteLine("PASS PauseOperations: " + checks + " managed order/filter/IL rewrite assertions; 12 real native bindings; " + jit + " JIT, " + unity + " Unity ECall boundaries. Native ECS jobs not executed.");
    }

    static void Fixture()
    {
        var clone = typeof(NativeLimitedJob).GetMethod("Clone", BindingFlags.NonPublic | BindingFlags.Static);
        var from = typeof(Scheduler).GetMethod("Schedule"); var to = typeof(Scheduler).GetMethod("Limited");
        var method = typeof(Preparation).GetMethod("Prepare", BindingFlags.NonPublic | BindingFlags.Instance);
        var emitted = (DynamicMethod)clone.Invoke(null, new object[] { method, from, to, typeof(int[]) });
        var owner = new Preparation();
        foreach (int mode in new[] { -1, 0, 1, 2, 3, 9 })
        {
            Scheduler.Last = null;
            var result = (int)emitted.Invoke(null, new object[] { owner, mode, 7, new[] { 2, 9 } });
            Check(Scheduler.Last.SequenceEqual(new[] { 2 }), "query intersects explicit target array, unrelated and missing entities never run");
            Check(result == 100 + owner.Last + 7, "native instance fields, branches, switch and dependency retained");
        }
        var refMethod = typeof(Preparation).GetMethod("ByRef", BindingFlags.NonPublic | BindingFlags.Static);
        var refClone = (DynamicMethod)clone.Invoke(null, new object[] { refMethod, from, to, typeof(int[]) });
        var args = new object[] { 3, new[] { 1 } }; var value = (int)refClone.Invoke(null, args);
        Check((int)args[0] == 4 && value == 108, "by-ref argument semantics retained");
        try { clone.Invoke(null, new object[] { typeof(Preparation).GetMethod("Duplicate"), from, to, typeof(int[]) }); throw new Exception("duplicate schedule accepted"); }
        catch (TargetInvocationException e) { Check(e.InnerException is InvalidOperationException, "multiple scheduling calls rejected before execution"); }
    }
    public static class Scheduler
    {
        public static int[] Last;
        public static int Schedule(int job, int[] query, int dependency) { Last = query; return job + dependency; }
        public static int Limited(int job, int[] query, int[] limit, int dependency) { Last = query.Where(limit.Contains).ToArray(); return 100 * Last.Length + job + dependency; }
    }
    public class Preparation
    {
        public int Last;
        int Prepare(int mode, int dependency)
        {
            switch (mode) { case 0: Last = 10; break; case 1: Last = 20; break; case 2: Last = 30; break; case 3: Last = 40; break; default: Last = mode < 0 ? -2 : 60; break; }
            return Scheduler.Schedule(Last, new[] { 1, 2, 3 }, dependency);
        }
        static int ByRef(ref int value) { value++; return Scheduler.Schedule(value, new[] { 1, 2 }, value); }
        public static int Duplicate() { return Scheduler.Schedule(1, new[] { 1 }, 0) + Scheduler.Schedule(2, new[] { 1 }, 0); }
    }
}
