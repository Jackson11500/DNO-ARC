using System;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // One read-only snapshot on an already attached Unity main thread.
    // This checks registration, not execution, ordering within an ECS group,
    // safe mutation points or permission to launch a replica.
    internal sealed class FrameSchedule : IDisposable
    {
        const string World = "Unity.Entities.World";
        const string Loop = "UnityEngine.LowLevel.PlayerLoop";
        const string Node = Loop + "System";
        const string Order = "Unity.Entities.ScriptBehaviourUpdateOrder";
        const string Wrapper = Order + "/DummyDelegateWrapper";
        const string Update = Node + "/UpdateFunction";
        const int MaxDepth = 16, MaxNodes = 4096, MaxCalls = 4096, MaxListeners = 64;
        static readonly string[] Groups = {
            "Unity.Entities.InitializationSystemGroup",
            "Unity.Entities.SimulationSystemGroup",
            "Unity.Entities.PresentationSystemGroup"
        };

        readonly N.Ref[] expected = new N.Ref[3];
        readonly int[] positions = new int[3];
        readonly string[] parents = new string[3];
        N.Ref world, delegateType;
        int nodes, calls, version;
        ulong sequence;

        FrameSchedule() { }

        static void Require(bool value, string reason)
        {
            if (!value) throw new InvalidOperationException(reason);
        }

        static void CheckContract()
        {
            N.ExactMethod(N.Class(Loop), "GetCurrentPlayerLoop", true, Node);
            N.ExactMethod(N.Class(World), "get_DefaultGameObjectInjectionWorld", true, World);
            N.ExactMethod(N.Class(World), "get_IsCreated", false, "System.Boolean");
            N.ExactMethod(N.Class(World), "get_SequenceNumber", false, "System.UInt64");
            N.ExactMethod(N.Class(World), "get_Version", false, "System.Int32");
            N.ExactMethod(N.Class(World), "GetExistingSystemManaged", false,
                "Unity.Entities.ComponentSystemBase", "System.Type");
            N.ExactMethod(N.Class("Unity.Entities.ComponentSystemBase"), "get_World", false, World);
            N.ExactMethod(N.Class("System.Array"), "get_Length", false, "System.Int32");
            N.ExactMethod(N.Class("System.Array"), "GetValueImpl", false, "System.Object", "System.Int32");
            N.ExactMethod(N.Class("System.Delegate"), "GetInvocationList", false, "System.Delegate[]");
            N.ExactMethod(N.Class("System.Delegate"), "get_Target", false, "System.Object");
            N.ExactMethod(N.Class("System.Delegate"), "get_Method", false, "System.Reflection.MethodInfo");
            Require(N.FieldShape(Node, "type") == "System.Type" &&
                N.FieldShape(Node, "subSystemList") == Node + "[]" &&
                N.FieldShape(Node, "updateDelegate") == Update, "PlayerLoopSystem layout contract differs");
        }

        static string FullName(P type)
        {
            return N.Text(N.Call(type, "get_FullName")).Replace('+', '/');
        }

        static unsafe P Element(P array, int index)
        {
            // GetValueImpl returns a boxed value for PlayerLoopSystem[].
            return N.Need(N.Call(array, "GetValueImpl", (P)(&index)), "loop array element");
        }

        static int Count(P array, int remaining)
        {
            int count = N.Int(N.Call(array, "get_Length"));
            Require(count >= 0 && count <= remaining, "PlayerLoop array budget exceeded");
            return count;
        }

        P Existing(int i)
        {
            P value = N.Call(world.Value, "GetExistingSystemManaged", N.TypeOf(Groups[i]));
            Require(value != P.Zero, "missing default " + Groups[i]);
            return N.ExactObject(value, N.Class(Groups[i]));
        }

        void CheckWorld()
        {
            Require(N.Static(World, "get_DefaultGameObjectInjectionWorld") == world.Value &&
                N.Bool(N.Call(world.Value, "get_IsCreated")) &&
                N.ReadUInt64(N.Call(world.Value, "get_SequenceNumber")) == sequence &&
                N.Int(N.Call(world.Value, "get_Version")) == version, "default World changed during scan");
            for (int i = 0; i < Groups.Length; ++i)
                Require(Existing(i) == expected[i].Value &&
                    N.Call(expected[i].Value, "get_World") == world.Value, "default group replaced: " + Groups[i]);
        }

        int Index(P type)
        {
            for (int i = 0; i < Groups.Length; ++i)
                if (type == N.TypeOf(Groups[i])) return i;
            return -1;
        }

        void Listener(P listener, int label, int count)
        {
            using (var target = Optional(N.Call(listener, "get_Target")))
            {
                if (target == null)
                {
                    Require(label < 0, "group has static or missing delegate target");
                    return;
                }
                P type = N.Call(target.Value, "GetType");
                if (FullName(type) != Wrapper || N.Call(type, "get_DeclaringType") != N.TypeOf(Order))
                {
                    Require(label < 0, "group delegate is not an ECS wrapper");
                    return;
                }
                using (var system = new N.Ref(N.Call(target.Value, "get_System")))
                {
                    int actual = Index(N.Call(system.Value, "GetType"));
                    if (actual < 0 && label < 0) return;
                    Require(label >= 0 && actual == label, "mislabeled ECS group delegate");
                    Require(count == 1, "multicast ECS group delegate");
                    Require(system.Value == expected[label].Value &&
                        N.Call(system.Value, "get_World") == world.Value, "foreign ECS group " + Groups[label]);
                    using (var method = new N.Ref(N.Call(listener, "get_Method")))
                        Require(N.Call(method.Value, "get_DeclaringType") == type &&
                            N.Text(N.Call(method.Value, "get_Name")) == "TriggerUpdate", "unexpected ECS wrapper method");
                }
            }
        }

        static N.Ref Optional(P value) { return value == P.Zero ? null : new N.Ref(value); }

        void Visit(P value, int depth, string parent)
        {
            Require(depth <= MaxDepth && ++nodes <= MaxNodes, "PlayerLoop depth or node limit");
            using (var node = new N.Ref(N.ExactObject(value, N.Class(Node))))
            {
                P type = N.Field(node.Value, "type");
                int label = type == P.Zero ? -1 : Index(type);
                string name = type == P.Zero ? "(root)" : FullName(type);
                if (label < 0)
                    Require(Array.IndexOf(Groups, name) < 0, "group type identity mismatch");
                else
                {
                    Require(positions[label] == 0, "duplicate " + name);
                    positions[label] = nodes;
                    parents[label] = parent.Length <= 128 ? parent : parent.Substring(0, 128);
                }
                using (var callback = Optional(N.Field(node.Value, "updateDelegate")))
                {
                    if (callback == null) Require(label < 0, "missing delegate for " + name);
                    else
                    {
                        using (var kind = new N.Ref(N.Call(callback.Value, "GetType")))
                        {
                            Require(FullName(kind.Value) == Update && N.Call(kind.Value, "get_DeclaringType") == N.TypeOf(Node),
                                "unexpected update delegate type");
                            if (label >= 0)
                            {
                                if (delegateType == null) delegateType = new N.Ref(kind.Value);
                                else Require(delegateType.Value == kind.Value, "ECS delegate type identity mismatch");
                            }
                        }
                        using (var list = new N.Ref(N.Call(callback.Value, "GetInvocationList")))
                        {
                            int count = Count(list.Value, Math.Min(MaxListeners, MaxCalls - calls));
                            Require(count > 0, "empty delegate list");
                            calls += count;
                            for (int i = 0; i < count; ++i)
                                using (var listener = new N.Ref(Element(list.Value, i)))
                                    Listener(listener.Value, label, count);
                        }
                    }
                }
                using (var children = Optional(N.Field(node.Value, "subSystemList")))
                {
                    if (children == null) return;
                    int count = Count(children.Value, MaxNodes - nodes);
                    Require(label < 0 || count == 0, "ECS update is not a leaf");
                    for (int i = 0; i < count; ++i)
                        Visit(Element(children.Value, i), depth + 1, name);
                }
            }
        }

        string Snapshot()
        {
            Require(N.Bool(N.Static("UnityEngine.Object", "CurrentThreadIsMainThread")), "Unity main thread required");
            CheckContract();
            world = new N.Ref(N.Need(N.Static(World, "get_DefaultGameObjectInjectionWorld"), "default World"));
            Require(N.Bool(N.Call(world.Value, "get_IsCreated")), "default World unavailable");
            sequence = N.ReadUInt64(N.Call(world.Value, "get_SequenceNumber"));
            version = N.Int(N.Call(world.Value, "get_Version"));
            for (int i = 0; i < Groups.Length; ++i) expected[i] = new N.Ref(Existing(i));
            CheckWorld();
            Visit(N.Static(Loop, "GetCurrentPlayerLoop"), 0, "(none)");
            CheckWorld();
            for (int i = 0; i < Groups.Length; ++i)
                Require(positions[i] != 0, "unregistered " + Groups[i]);
            Require(positions[0] < positions[1] && positions[1] < positions[2], "unexpected order");
            return "exactBindings=true" + Summary();
        }

        string Summary()
        {
            if (nodes == 0) return "";
            string detail = " world=" + sequence + " version=" + version + " nodes=" + nodes + " listeners=" + calls;
            for (int i = 0; i < Groups.Length; ++i)
                detail += " " + Groups[i].Substring("Unity.Entities.".Length) + "=" +
                    (positions[i] == 0 ? "unseen" : "#" + positions[i] + "@" + parents[i]);
            return detail;
        }

        internal static string Read() { return Read(null); }

        // The callback borrows the actual UpdateFunction System.Type only
        // during this call. Never keep the pointer or invoke a game update.
        internal static string Read(Action<P> checkDelegateType)
        {
            using (var probe = new FrameSchedule())
            {
                string result = probe.Snapshot();
                if (checkDelegateType != null)
                {
                    checkDelegateType(N.Need(probe.delegateType.Value, "UpdateFunction type"));
                    probe.CheckWorld();
                }
                return result;
            }
        }

        internal static void Inspect(Action<string> log)
        {
            string result;
            using (var probe = new FrameSchedule())
            {
                try { result = probe.Snapshot(); }
                catch (Exception ex) { result = "exactBindings=false " + ex.GetType().Name + " " + ex.Message + probe.Summary(); }
            }
            log("Unity PlayerLoop registration " + result);
        }

        public void Dispose()
        {
            if (delegateType != null) delegateType.Dispose();
            for (int i = expected.Length - 1; i >= 0; --i)
                if (expected[i] != null) expected[i].Dispose();
            if (world != null) world.Dispose();
        }
    }
}
