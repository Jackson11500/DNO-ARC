using System;
using System.Collections.Generic;
using System.IO;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // In-memory object graph. Handles below are dictionary keys. The only
    // pointer argument read is our caller's stack-local GetValueImpl index.
    static class Native
    {
        internal const string World = "Unity.Entities.World", Node = "UnityEngine.LowLevel.PlayerLoopSystem";
        const string Order = "Unity.Entities.ScriptBehaviourUpdateOrder";
        static readonly string[] Groups = { "Unity.Entities.InitializationSystemGroup",
            "Unity.Entities.SimulationSystemGroup", "Unity.Entities.PresentationSystemGroup" };
        static readonly Dictionary<string,P> types = new Dictionary<string,P>();
        static readonly Dictionary<P,string> names = new Dictionary<P,string>();
        static readonly Dictionary<P,Dictionary<string,P>> objects = new Dictionary<P,Dictionary<string,P>>();
        static readonly Dictionary<P,P[]> arrays = new Dictionary<P,P[]>();
        static readonly Dictionary<P,P> systems = new Dictionary<P,P>();
        static int next;
        static string test;
        static P root, world, wrapper, update;
        public static int Handles, Scans, Wrappers, Elements;
        static int strongType;
        public static bool IsHeldType(P value) { return value == update && strongType > 0; }
        public static readonly HashSet<string> Methods = new HashSet<string>();

        static P Obj()
        {
            var value = new P(++next);
            objects.Add(value, new Dictionary<string,P>());
            return value;
        }
        static P Instance(P type)
        {
            var value = Obj();
            objects[value]["GetType"] = type;
            return value;
        }
        public static P TypeOf(string name)
        {
            P value;
            if (!types.TryGetValue(name, out value))
            {
                types.Add(name, value = Obj());
                names.Add(value, name);
            }
            return value;
        }
        public static P Class(string name) { return TypeOf(name); }
        public static string Text(P value) { return names[value]; }
        public static int Int(P value) { return value.ToInt32(); }
        public static bool Bool(P value) { return value != P.Zero; }
        public static ulong ReadUInt64(P value) { return (ulong)value.ToInt64(); }
        public static P Need(P value, string what)
        {
            if (value == P.Zero) throw new InvalidOperationException("missing " + what);
            return value;
        }
        public static P ExactObject(P value, P type)
        {
            if (Call(value, "GetType") != type) throw new InvalidOperationException("wrong class");
            return value;
        }
        public static P ExactMethod(P klass, string method, bool isStatic, string result, params string[] args)
        {
            string key = Text(klass) + "." + method + (isStatic ? " static " : " ") + result + "(" + string.Join(",", args) + ")";
            if (Methods.Count != 0 && !Methods.Contains(key)) throw new MissingMethodException(key);
            return klass;
        }
        public static string FieldShape(string owner, string field)
        {
            if (test == "shape") return "System.String";
            if (owner != Node) throw new Exception("unexpected field owner");
            switch (field)
            {
                case "type": return "System.Type";
                case "subSystemList": return Node + "[]";
                case "updateDelegate": return Node + "/UpdateFunction";
            }
            throw new Exception(field);
        }

        public sealed class Ref : IDisposable
        {
            public P Value { get; private set; }
            public Ref(P value)
            {
                Value = Need(value, "handle");
                Handles++;
                if (value == update) strongType++;
            }
            public void Dispose()
            {
                if (Value == P.Zero) throw new Exception("double release");
                if (Value == update) strongType--;
                Value = P.Zero;
                Handles--;
            }
        }
        public static P Static(string owner, string method, params P[] args)
        {
            if (owner == "UnityEngine.Object" && method == "CurrentThreadIsMainThread")
                return test == "thread" ? P.Zero : new P(1);
            if (owner == World && method == "get_DefaultGameObjectInjectionWorld")
                return test == "no-world" ? P.Zero : test == "replacement" && Scans > 0 ? Obj() : world;
            if (owner == "UnityEngine.LowLevel.PlayerLoop" && method == "GetCurrentPlayerLoop")
            {
                Scans++;
                return root;
            }
            throw new Exception("unexpected static call " + owner + "." + method);
        }
        public static P Field(P value, string field) { return objects[value][field]; }
        public static unsafe P Call(P value, string method, params P[] args)
        {
            switch (method)
            {
                case "get_FullName": return value;
                case "get_IsCreated": return test == "destroyed" && Scans > 0 ? P.Zero : new P(1);
                case "get_SequenceNumber":
                    return new P(test == "zero" ? 0 : test == "sequence" && Scans > 0 ? 1 : 4294967297L);
                case "get_Version": return new P(test == "version" && Scans > 0 ? 8 : 7);
                case "GetExistingSystemManaged":
                    if (test == "no-system") return P.Zero;
                    if (test == "new-system" && Scans > 0) return Instance(args[0]);
                    return systems[args[0]];
                case "get_Length": return new P(arrays[value].Length);
                case "GetValueImpl":
                    Elements++;
                    return arrays[value][*(int*)args[0]];
                case "get_System": ++Wrappers; break;
            }
            P found;
            if (!objects[value].TryGetValue(method, out found)) throw new Exception("unexpected call: " + method);
            return found;
        }

        static P ArrayOf(params P[] values)
        {
            P array = Obj();
            arrays[array] = values;
            return array;
        }
        static P NewNode(P type, P callback, params P[] children)
        {
            P node = Instance(TypeOf(Node));
            objects[node]["type"] = type;
            objects[node]["updateDelegate"] = callback;
            objects[node]["subSystemList"] = children.Length == 0 ? P.Zero : ArrayOf(children);
            return node;
        }
        static P Group(int i)
        {
            string problem = i == 1 ? test : "";
            P type = TypeOf(Groups[i]), target = Instance(wrapper), method = Obj(), callback = Instance(update);
            if (problem == "delegate-alias")
            {
                var alias = Obj();
                names.Add(alias, names[update]);
                objects[alias]["get_DeclaringType"] = TypeOf(Node);
                objects[callback]["GetType"] = alias;
            }
            P system = systems[type];
            if (problem == "same-type") system = Instance(type);
            if (problem == "wrong-system") system = systems[TypeOf(Groups[0])];
            if (problem == "wrong-world") objects[system]["get_World"] = Obj();
            objects[target]["get_System"] = problem == "empty-system" ? P.Zero : system;
            objects[method]["get_Name"] = TypeOf(problem == "method" ? "OtherUpdate" : "TriggerUpdate");
            objects[method]["get_DeclaringType"] = problem == "wrong-owner" ? Obj() : wrapper;
            objects[callback]["get_Method"] = method;
            objects[callback]["get_Target"] = problem == "static" ? P.Zero :
                problem == "other-target" ? Instance(TypeOf("Other")) : target;
            objects[callback]["GetInvocationList"] = problem == "multicast" ? ArrayOf(callback, callback) :
                problem == "listeners" ? ArrayOf(new P[65]) : problem == "empty-list" ? ArrayOf() : ArrayOf(callback);
            if (problem == "spoof") { type = Obj(); names.Add(type, Groups[i]); }
            if (problem == "unlabeled") type = TypeOf("Unrelated");
            if (problem == "missing") callback = P.Zero;
            P group = NewNode(type, callback);
            if (problem == "children") objects[group]["subSystemList"] = ArrayOf(NewNode(P.Zero, P.Zero));
            return group;
        }

        public static void Build(string scenario)
        {
            if (Handles != 0 || strongType != 0) throw new Exception("previous scan leaked handles");
            types.Clear(); names.Clear(); objects.Clear(); arrays.Clear(); systems.Clear();
            test = scenario;
            next = Handles = Scans = Wrappers = Elements = 0;
            world = Instance(TypeOf(World));
            wrapper = TypeOf(Order + "+DummyDelegateWrapper");
            objects[wrapper]["get_DeclaringType"] = scenario == "fake-wrapper" ? Obj() : TypeOf(Order);
            update = TypeOf(Node + "+UpdateFunction");
            objects[update]["get_DeclaringType"] = scenario == "fake-update" ? Obj() : TypeOf(Node);
            foreach (string group in Groups)
            {
                P type = TypeOf(group), system = Instance(type);
                objects[system]["get_World"] = world;
                systems.Add(type, system);
            }
            var init = NewNode(TypeOf("UnityEngine.PlayerLoop.Initialization"), P.Zero, Group(0));
            var sim = NewNode(TypeOf("UnityEngine.PlayerLoop.Update"), P.Zero, Group(1));
            var display = NewNode(TypeOf("UnityEngine.PlayerLoop.PreLateUpdate"), P.Zero, Group(2));
            var extra = Instance(update);
            objects[extra]["get_Target"] = P.Zero;
            objects[extra]["GetInvocationList"] = ArrayOf(extra);
            var other = NewNode(TypeOf("Other"), extra);
            root = NewNode(P.Zero, P.Zero, init, other, sim, display);
            if (scenario == "order") root = NewNode(P.Zero, P.Zero, display, sim, init);
            if (scenario == "duplicate") root = NewNode(P.Zero, P.Zero, init, sim, display, sim);
            if (scenario == "incomplete") root = NewNode(P.Zero, P.Zero, init, sim);
            if (scenario == "cycle") objects[root]["subSystemList"] = ArrayOf(root);
            if (scenario == "oversize") objects[root]["subSystemList"] = ArrayOf(new P[4096]);
            if (scenario == "null-child") objects[root]["subSystemList"] = ArrayOf(P.Zero);
            if (scenario == "bad-node") objects[root]["GetType"] = TypeOf("Wrong");
        }
    }

    static class TestFrameSchedule
    {
        static int checks;
        static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            ++checks;
            Console.WriteLine("PASS " + label);
        }

        static void Metadata(string path)
        {
            var expected = new HashSet<string> {
                "UnityEngine.LowLevel.PlayerLoopSystem.type System.Type",
                "UnityEngine.LowLevel.PlayerLoopSystem.subSystemList UnityEngine.LowLevel.PlayerLoopSystem[]",
                "UnityEngine.LowLevel.PlayerLoopSystem.updateDelegate UnityEngine.LowLevel.PlayerLoopSystem/UpdateFunction",
                "Unity.Entities.ScriptBehaviourUpdateOrder/DummyDelegateWrapper.get_System Unity.Entities.ComponentSystemBase()",
                "Unity.Entities.ScriptBehaviourUpdateOrder/DummyDelegateWrapper.TriggerUpdate System.Void()",
                "Unity.Entities.World.get_IsCreated System.Boolean()",
                "Unity.Entities.World.get_SequenceNumber System.UInt64()",
                "Unity.Entities.World.get_Version System.Int32()",
                "UnityEngine.Object.CurrentThreadIsMainThread static System.Boolean()",
                "Unity.Entities.InitializationSystemGroup..ctor System.Void()",
                "Unity.Entities.SimulationSystemGroup..ctor System.Void()",
                "Unity.Entities.PresentationSystemGroup..ctor System.Void()"
            };
            foreach (string line in File.ReadLines(path))
            {
                string[] p = line.Split('\t');
                if (p.Length < 6 || (p[0] != "Unity.Entities" && p[0] != "UnityEngine.CoreModule" && p[0] != "mscorlib"))
                    continue;
                string key = p[1] + "." + p[3] + (p[2] == "static method" ? " static " : " ") + p[5];
                if (p[2] == "field") { expected.Remove(key); continue; }
                if (p[4] == "0") key += "()";
                else if (p[4] == "1" && p.Length > 6) key += "(" + p[6].Split(' ')[0] + ")";
                else continue;
                Native.Methods.Add(key);
                expected.Remove(key);
            }
            Check(expected.Count == 0, "metadata lifecycle shapes, missing " + string.Join(", ", expected));
        }

        static void Main(string[] args)
        {
            Console.WriteLine("Runtime " + Environment.Version);
            if (args.Length == 1) Metadata(args[0]);
            Native.Build("ok");
            string result = FrameSchedule.Read();
            Check(result.StartsWith("exactBindings=true") && result.Contains("world=4294967297 version=7") &&
                result.Contains("InitializationSystemGroup=#3@UnityEngine.PlayerLoop.Initialization") &&
                result.Contains("SimulationSystemGroup=#6@UnityEngine.PlayerLoop.Update") &&
                result.Contains("PresentationSystemGroup=#8@UnityEngine.PlayerLoop.PreLateUpdate"),
                "exact delegate targets, traversal order and 64-bit default World sequence");
            Check(Native.Scans == 1 && Native.Wrappers == 3 && Native.Handles == 0, "one snapshot, all targets, no escaped handles");
            Native.Build("ok");
            int observed = 0;
            Check(FrameSchedule.Read(type => {
                ++observed;
                Check(Native.Wrappers == 3 && Native.IsHeldType(type), "actual update type strongly held after all three targets");
            }) == result && observed == 1 && Native.Handles == 0, "one scoped type inspection does not change the report");
            Native.Build("ok");
            bool propagated = false;
            try { FrameSchedule.Read(type => { throw new IOException("type inspection"); }); }
            catch (IOException) { propagated = true; }
            Check(propagated && Native.Handles == 0, "type callback exception releases all strong references");
            Native.Build("zero");
            Check(FrameSchedule.Read().Contains("world=0 ") && Native.Handles == 0, "diagnostic zero sequence requires exact instance");
            foreach (string scenario in new[] {
                "thread","shape","no-world","replacement","destroyed","sequence","version","no-system",
                "new-system","same-type","wrong-system","wrong-world","empty-system","method","wrong-owner",
                "static","other-target","multicast","listeners","empty-list","spoof","unlabeled","missing",
                "children","fake-wrapper","fake-update","delegate-alias","order","duplicate","incomplete","cycle","oversize",
                "null-child","bad-node"
            })
            {
                Native.Build(scenario);
                string text = "";
                FrameSchedule.Inspect(s => text = s);
                Check(text.Contains("exactBindings=false InvalidOperationException") && Native.Handles == 0 &&
                    Native.Elements <= 32 && (scenario != "thread" || Native.Scans == 0), "reject " + scenario + " and release handles");
                if (scenario == "order")
                    Check(text.Contains("PresentationSystemGroup=#3") && text.Contains("InitializationSystemGroup=#7"),
                        "invalid order reported with observed positions");
                if (scenario == "incomplete")
                    Check(text.Contains("PresentationSystemGroup=unseen"), "diagnose missing registration");
                Native.Build(scenario);
                bool refused = false;
                try { FrameSchedule.Read(type => ++observed); }
                catch (InvalidOperationException) { refused = true; }
                if (!refused || observed != 1 || Native.Handles != 0)
                    throw new Exception("type callback escaped invalid registration: " + scenario);
            }
            Check(observed == 1, "invalid snapshots never expose a delegate type");
            Console.WriteLine("Checks passed " + checks);
        }
    }
}
