using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.Core;
using DnoCoop.GameAdapter;

class TestTargeting
{
    static int checks, jit, unity;
    static void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            foreach (string dir in args)
            {
                string file = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(file)) return Assembly.LoadFrom(file);
            }
            return null;
        };
        try { Run(); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }

    static CommandEnvelope Order(Operation op)
    {
        var order = new CommandEnvelope { Epoch = 7, Sequence = 15, Operation = op,
            Targets = new ulong[] { 20, 12, 13, 25 }, Target = op == Operation.AttackTarget ? 71UL : 0 };
        if (op == Operation.AttackMove)
        {
            order.X = -6; order.Z = 32; order.DirectionX = -1;
            order.Mode = CommandMode.Append;
            order.Formation = new FormationPlan { Width = 3, ReferenceCount = 4, Density = .5f,
                Groups = new[] { new FormationGroup { ObjectId = 5 }, new FormationGroup { ObjectId = 4, Align = true },
                    new FormationGroup { ObjectId = 3 } } };
        }
        return order;
    }

    static int Group(ulong id) { return id == 20 ? 3 : id == 25 ? 5 : 4; }

    static void Orders()
    {
        Check(UnitTargeting.Priority(0) == Operation.Defend, "nearest");
        Check(UnitTargeting.Priority(1) == Operation.DefendPriority, "strongest");
        foreach (int v in new[] { -1, 2, 3, 4, 256, int.MaxValue })
            Check(UnitTargeting.Priority(v) == 0, "separate stop / hold / unknown " + v);
        foreach (Operation op in new[] { Operation.Defend, Operation.DefendPriority, Operation.AttackMove, Operation.AttackTarget })
        for (int mask = 0; mask < 16; mask++)
        {
            var order = Order(op);
            var original = order.Freeze();
            var expected = order.Targets.Where((id, n) => (mask & (1 << n)) != 0).ToArray();
            int commits = 0;
            var result = UnitTargeting.WithSurvivors(order, id => expected.Contains(id), Group, c => {
                commits++;
                Protocol.ValidateCommand(c);
                Check(c.Targets.SequenceEqual(expected), "selected live IDs and order");
                Check(c.Target == original.Target && c.Operation == original.Operation && c.Epoch == original.Epoch &&
                    c.Sequence == original.Sequence && c.Mode == original.Mode, "preserve target and command identity");
                if (op == Operation.AttackMove)
                {
                    Check(c.Formation.Groups.SequenceEqual(original.Formation.Groups.Where(g => expected.Any(id => Group(id) == g.ObjectId))),
                        "retain exactly surviving formation groups in original order");
                    Check(c.X == -6 && c.Z == 32 && c.DirectionX == -1 && c.Formation.Width == 3 &&
                        c.Formation.ReferenceCount == 4 && c.Formation.Density == .5f, "formation, direction and point");
                }
                return new CommandResult { Code = ResultCode.Committed, Applied = expected.Length };
            });
            Check(commits == (mask == 0 ? 0 : 1), "no duplicate host commits");
            Check(result.Code == (mask == 0 ? ResultCode.InvalidTarget : mask == 15 ? ResultCode.Committed : ResultCode.Partial) &&
                result.Applied == expected.Length, "truthful result");
            Check(order.Targets.SequenceEqual(original.Targets) &&
                (order.Formation == null || order.Formation.Groups.SequenceEqual(original.Formation.Groups)), "no changes to sequenced input");
        }
        Func<CommandEnvelope, CommandResult> never = c => { throw new Exception("unexpected commit"); };
        var bad = UnitTargeting.WithSurvivors(Order(Operation.AttackMove), id => id == 20, id => 99, never);
        Check(bad.Code == ResultCode.InvalidTarget, "never invent a formation group");
        var rejected = UnitTargeting.WithSurvivors(Order(Operation.AttackTarget), id => id == 20, Group,
            c => new CommandResult { Code = ResultCode.UnsupportedState });
        Check(rejected.Code == ResultCode.UnsupportedState, "original rejection kept");
        var malformed = Order(Operation.DefendPriority);
        malformed.Targets[1] = malformed.Targets[0];
        try { UnitTargeting.WithSurvivors(malformed, id => false, Group, never); throw new Exception("duplicate target accepted"); }
        catch (InvalidDataException) { checks++; }
    }

    static void Construction()
    {
        for (int i = 0; i < 32; i++)
            Check(ConstructionRotation.CanRoute((i & 1) != 0, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0, (i & 16) != 0)
                == (i == 7), "only active map preview");
        foreach (int recipe in new[] { 1203498604, 743312883, 42 })
        for (byte direction = 0; direction < 4; direction++)
        {
            var order = new CommandEnvelope { Sequence = 1, Epoch = 9, Operation = Operation.Build, X = 16, Z = -6,
                Build = new BuildRequest { ObjectId = recipe, Orientation = direction } };
            var data = Protocol.Encode(new Packet { Kind = MessageKind.Command, Epoch = 9, Command = order }, 6);
            order.Build.Orientation = (byte)((direction + 1) % 4);
            var copy = Protocol.Decode(data, 6).Command;
            Check(copy.Build.ObjectId == recipe && copy.Build.Orientation == direction &&
                copy.X == 16 && copy.Z == -6, "build coordinates and orientation retained on wire");
        }
    }

    static void Prepare(MethodInfo method)
    {
        try { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; }
        catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; unity++; }
    }
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    static void PrepareHelper(Type type)
    {
        foreach (var method in type.GetMethods(Flags)) Prepare(method);
        foreach (var nested in type.GetNestedTypes(Flags)) PrepareHelper(nested);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        Orders(); Construction();
        PrepareHelper(typeof(UnitTargeting)); PrepareHelper(typeof(ConstructionRotation));
        foreach (string entry in new[] { "NetworkWorld.CaptureDefenseInput", "NetworkWorld.CommitDefense",
            "NetworkWorld.CaptureInput", "NetworkWorld.Commit", "LocalConstructionPreview.BeginInputFrame",
            "LocalConstructionPreview.Consume", "ConstructionCommandAdapter.SupportsGeometry",
            "ConstructionCommandAdapter.CheckResolved", "ConstructionCommandAdapter.CheckFixedPlacement",
            "ConstructionCommandAdapter.CheckPreview", "ConstructionCommandAdapter.Commit" })
        {
            var pair = entry.Split('.');
            Prepare(typeof(UnitTargeting).Assembly.GetType("DnoCoop.GameAdapter." + pair[0], true).GetMethod(pair[1], Flags));
        }
        Console.WriteLine("PASS targeting, rotation and construction: " + checks + " checks, " + jit +
            " JIT, " + unity + " Unity ECall boundaries. No in-game ECS or UI exercised.");
    }
}
