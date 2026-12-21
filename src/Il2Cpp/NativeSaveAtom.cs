using System;
using System.IO;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Leaf construction only. Names and formatter numbers come from the
    // locally audited schema, never from a packet or user-supplied type name.
    // This does not validate world identities, object IDs or gameplay state.
    internal static class NativeSaveAtom
    {
        const string E="Utility.EnumsStorage.", S="ScriptableObjectDefinitions.";
        internal const string Id="Door407.DOTS.Core.Runtime.Components.ObjectId";
        const string U="Unity.Mathematics.", I32="System.Int32", U8="System.Byte", I16="System.Int16";

        // v112 field defaults and System.FlagsAttribute on the enum itself.
        // Only flags can combine declared bits. Do not infer this from a
        // name, storage width, or the observation that values are powers of 2.
        internal static string Storage(string declaredType,int value)
        {
            switch(declaredType)
            {
                case I32: return I32;
                case U8: return value>=0 && value<=byte.MaxValue ? U8 : null;
                case I16: return value>=short.MinValue && value<=short.MaxValue ? I16 : null;
                case "System.UInt16": return value>=0 && value<=ushort.MaxValue ? declaredType : null;
            }
            if(value<0)return null;
            switch(declaredType)
            {
                case E+"FogOfWarAchievementType": return (value & ~0x7fffff)==0 ? I32 : null;
                case E+"GlobalMapCellFlags": return (value & ~0xfffff)==0 ? I32 : null;
                case E+"UnitSkillType": return (value & ~0x1ffffffe)==0 ? I32 : null;
                case E+"UnitSkillAddType": return (value & ~7)==0 ? I32 : null;
                case E+"ConstructionState": return (value & ~15)==0 ? U8 : null;
                case S+"TwitchPollType": return (value & ~0x1fff)==0 ? I16 : null;
                case S+"WaveSide": return (value & ~0x1e)==0 ? U8 : null;
                case "Components.EnemyTriggerSpawnerType":
                    return value==1 || value==2 || value==4 ? U8 : null;
                case "Components.EnemySpawnerType":
                case S+"MissionConfiguration/GameFaction": return value<=1 ? I32 : null;
                case E+"UnitQueueCommandType": return value<=8 ? I32 : null;
                case S+"EventTriggerType": return value<=10 ? I32 : null;
                case E+"UnitFaction": return value<=12 ? I32 : null;
                case E+"ResourceType": return value<=13 ? U8 : null;
                case E+"CitizenType": return value<=14 ? U8 : null;
                case E+"PathRequestStatus":
                case E+"TimeSpeed": return value<=4 ? U8 : null;
                case E+"OrientationType":
                case E+"UnitTowerSize":
                case S+"DisasterType":
                case S+"WavesMode":
                case S+"WaveNotificationType": return value<=3 ? U8 : null;
                case S+"RepeatType": return value<=2 ? U8 : null;
                case S+"WaveType":
                case S+"PredictionMode":
                case S+"HealthIncreaseMode": return value<=1 ? U8 : null;
                default: return null;
            }
        }

        internal static bool ValidInteger(string declaredType,int value) { return Storage(declaredType,value)!=null; }
        internal static N.Ref BoxInteger(string declaredType,int value) { return N.AtomInteger(declaredType,value); }
        internal static N.Ref BoxBoolean(bool value) { return N.AtomBoolean(value); }
        internal static N.Ref BoxSingle(float value) { return N.AtomSingle(value); }

        static void Check(bool ok)
        {
            if(!ok)throw new InvalidDataException("Invalid v112 save atom");
        }

        static readonly string[] Names={
            Id,U+"float2",U+"bool4",U+"float3",U+"float4",U+"int2",U+"int4",
            U+"float2x3",null,U+"quaternion",U+"int3"
        };
        static readonly string[] Fields={"x","y","z","w"};
        static readonly string[] Columns={"c0","c1","c2"};
        static readonly int[] Widths={0,2,4,3,4,2,4,3,0,1,3};

        static void Validate(int code,object payload)
        {
            Check(code>=0 && code<Names.Length && Names[code]!=null);
            if(code==0) { Check(payload is int); return; }
            Check(payload!=null && payload.GetType()==typeof(object[]));
            var fields=(object[])payload;
            Check(fields.Length==Widths[code]);
            foreach(object v in fields)
            {
                switch(code)
                {
                    case 2: Check(v is bool); break;
                    case 5: case 6: case 10: Check(v is int); break;
                    case 7: Validate(1,v); break;
                    case 9: Validate(4,v); break;
                    default: Check(v is float && !float.IsNaN((float)v) && !float.IsInfinity((float)v)); break;
                }
            }
        }

        // Empty boxes plus checked named fields also cover float2x3, whose
        // three-column constructor is absent in the audited game metadata.
        static void Fill(int code,P box,object[] fields)
        {
            for(int i=0;i<Widths[code];i++)
            {
                object v=fields[i];
                switch(code)
                {
                    case 7: case 9:
                        using(var part=BoxCustom(code==7 ? 1 : 4,v))
                            N.PutValue(box,code==7 ? Columns[i] : "value",part.Value);
                        break;
                    case 2: N.PutBool(box,Fields[i],(bool)v); break;
                    case 5: case 6: case 10: N.PutInt(box,Fields[i],(int)v); break;
                    default: N.PutFloat(box,Fields[i],(float)v); break;
                }
            }
        }

        // Formatter 8 is MessagePack binary. Its non-empty representation
        // is unverified. Neither strings nor arbitrary memory are accepted.
        internal static N.Ref BoxCustom(int formatter,object payload)
        {
            Validate(formatter,payload);
            if(formatter==0)return N.AtomObjectId((int)payload);
            var result=new N.Ref(N.EmptyBox(N.Class(Names[formatter])));
            try { Fill(formatter,result.Value,(object[])payload); return result; }
            catch { result.Dispose(); throw; }
        }
    }

    internal static unsafe partial class Native
    {
        // Only local, correctly typed scalar storage crosses the runtime API.
        // An enum must be an actual Enum with the checked backing class.
        internal static Ref AtomInteger(string type,int value)
        {
            string width=NativeSaveAtom.Storage(type,value);
            if(width==null)throw new InvalidDataException("Unknown or out-of-range save integer");
            P k=Class(type);
            ValueClass(k);
            if(width!=type && (il2cpp_class_get_parent(k)!=Class("System.Enum") ||
                FieldShape(type,"value__")!=width))
                throw new InvalidOperationException("Unexpected save enum backing type");
            P boxed;
            switch(width)
            {
                case "System.Byte":
                    byte b=checked((byte)value);
                    boxed=il2cpp_value_box(k,(P)(&b));
                    break;
                case "System.Int16":
                    short s=checked((short)value);
                    boxed=il2cpp_value_box(k,(P)(&s));
                    break;
                case "System.UInt16":
                    ushort u=checked((ushort)value);
                    boxed=il2cpp_value_box(k,(P)(&u));
                    break;
                case "System.Int32":
                    boxed=il2cpp_value_box(k,(P)(&value));
                    break;
                default: throw new InvalidOperationException("Unexpected save scalar width");
            }
            return new Ref(ExactObject(boxed,k));
        }

        internal static Ref AtomBoolean(bool value)
        {
            P k=Class("System.Boolean");
            byte raw=(byte)(value ? 1 : 0);
            return new Ref(ExactObject(il2cpp_value_box(k,(P)(&raw)),k));
        }

        internal static Ref AtomSingle(float value)
        {
            if(float.IsNaN(value) || float.IsInfinity(value))throw new InvalidDataException("Non-finite save scalar");
            P k=Class("System.Single");
            return new Ref(ExactObject(il2cpp_value_box(k,(P)(&value)),k));
        }

        internal static Ref AtomObjectId(int value)
        {
            P k=Class(NativeSaveAtom.Id), number=Class("System.Int32");
            P ctor=ExactMethod(k,".ctor",false,"System.Void","System.Int32");
            if(ParameterClass(ctor,0)!=number || FieldShape(NativeSaveAtom.Id,"value")!="System.Int32")
                throw new InvalidOperationException("Unexpected ObjectId signature");
            var box=new Ref(EmptyBox(k));
            try
            {
                P error;
                P* args=stackalloc P[1];
                args[0]=(P)(&value);
                il2cpp_runtime_invoke(ctor,Unbox(box.Value),args,out error);
                if(error!=P.Zero || Int(ExactObject(Field(box.Value,"value"),number))!=value)
                    throw new InvalidOperationException("ObjectId construction failed");
                return box;
            }
            catch { box.Dispose(); throw; }
        }
    }
}
