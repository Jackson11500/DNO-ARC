using System;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static unsafe partial class Native
    {
        // Only locally chosen, zero-initialized value records. Never take
        // a type, capacity or field name from a network packet.
        internal static Ref LayoutArray(string name)
        {
            P klass = Class(name);
            ValueClass(klass);
            return new Ref(Need(il2cpp_array_new(klass,(UIntPtr)1u),"empty layout record"));
        }
    }

    internal static partial class NativeSaveCodec
    {
        static void Record(P root, string member, string type)
        {
            Field(Save,member,type + "[]");
            using (var row = N.LayoutArray(type))
            {
                Require(Length(row.Value,1) == 1,"invalid layout array");
                N.PutReference(root,member,row.Value);
                Require(N.Field(root,member) == row.Value,"sample assignment failed");
            }
        }

        // Nullable<T> boxes as T. Delegate the assignment to the runtime
        // instead of guessing a native field offset or nullable layout.
        static void Optional(P target, string type, string field, string inner, P value)
        {
            Field(type,field,"System.Nullable`1<" + inner + ">");
            using (var name = new N.Ref(N.StringValue(field)))
            using (var info = new N.Ref(N.Call(N.TypeOf(type),"GetField",name.Value)))
            {
                N.Call(info.Value,"SetValue",target,N.ExactObject(value,N.Class(inner)));
                N.ExactObject(N.Field(target,field),N.Class(inner));
            }
        }

        static void AddFlight(P root)
        {
            const string market = "Utility.MarketSaveData", flight = "Components.AirshipFlight";
            N.ExactMethod(N.Class("System.Type"),"GetField",false,"System.Reflection.FieldInfo","System.String");
            N.ExactMethod(N.Class("System.Reflection.FieldInfo"),"SetValue",false,"System.Void","System.Object","System.Object");
            using (var m = new N.Ref(N.EmptyBox(N.Class(market))))
            using (var f = new N.Ref(N.EmptyBox(N.Class(flight))))
            {
                Optional(m.Value,market,"airshipFlight",flight,f.Value);
                Optional(root,Save,"marketSaveData",market,m.Value);
                N.ExactObject(N.Field(N.Field(root,"marketSaveData"),"airshipFlight"),N.Class(flight));
            }
        }

        internal static void InspectLayout(Action<string> log, Action<P> seed = null, Action<byte[]> roundTrip = null)
        {
            string stage = "thread", message;
            byte[] verifiedSample = null;
            try
            {
                Require(N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")),"wrong thread");
                stage = "writer";
                WriterContract();
                N.ExactMethod(N.Class(Save),".ctor",false,"System.Void");
                int capacity = Math.Min(65536,N.Int(N.StaticField(Codec,"MaximumFileBytes")));
                Require(capacity > 0,"invalid sample limit");
                byte[] sample;
                bool flight = false;
                using (var buffer = new N.SaveBuffer(capacity))
                {
                    int length;
                    stage = "container";
                    using (var root = new N.Ref(N.ExactObject(N.New(Save),N.Class(Save))))
                    {
                        stage = "records";
                        Record(root.Value,"manaCounter","Utility.ManaCounterSaveData");
                        Record(root.Value,"buildings","Utility.BuildingSaveData");
                        Record(root.Value,"units","Utility.UnitSaveData");
                        Record(root.Value,"pickableResourcesSaveData","Utility.PickableResourcesSaveData");
                        stage = "flight";
                        try { AddFlight(root.Value); flight = true; }
                        catch (Exception)
                        {
                            // A failed optional assignment may have changed the
                            // container. Do not encode a partially assigned value.
                            Require(N.Field(root.Value,"marketSaveData") == P.Zero,"partial market");
                        }
                        stage = "seed";
                        if (seed != null) seed(root.Value);
                        stage = "write";
                        length = WithStream(buffer.Value,capacity,true,
                            stream => N.Static(Codec,"WriteGame",stream,root.Value));
                    }
                    stage = "copy";
                    sample = buffer.Copy(length);
                }
                stage = "envelope";
                byte[] plain = WorldEnvelope.Unpack(sample);
                stage = "shape";
                var result = WorldSchemaCheck.Inspect(plain);
                verifiedSample = plain;
                message = "Native layout sample (synthetic): bytes=" + sample.Length +
                    " flight=" + flight + " records=" + result.Records + " opaqueTypes=" + result.OpaqueTypes +
                    " formatters=" + result.Formatters;
            }
            catch (Exception e)
            {
                message = "Native layout unavailable: stage=" + stage + " error=" + e.GetType().Name;
            }
            log(message);
            if (verifiedSample != null && roundTrip != null) roundTrip(verifiedSample);
        }
    }
}
