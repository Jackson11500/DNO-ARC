using System;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class NativeBattle
    {
        const string SessionTime="Components.SingletonComponents.CurrentSessionTimeSingleton";
        NativeComponents timeTypes;
        N.SingletonReader timeLookup;
        N.Ref timeEntity;
        int timeVersion;
        ulong timeToken;

        static void ClockCheck(bool valid)
        {
            if(!valid)throw new InvalidOperationException("Native clock binding changed");
        }

        // Cache the identity, never the component value or an EntityQuery.
        // A structural change requires a new singleton lookup in this world.
        void BindTime(P manager,int version)
        {
            if(timeTypes==null)
            {
                ClockCheck(N.FieldShape(SessionTime,"elapsedTime")=="System.Single");
                N.ExactMethod(N.Class("Unity.Entities.EntityQuery"),"GetSingletonEntity",false,Entity);
                timeLookup=new N.SingletonReader();
                timeTypes=new NativeComponents(new[]{SessionTime,Prefab});
            }
            if(timeEntity!=null && timeVersion==version)return;
            P query=timeLookup.Open(manager,SessionTime);
            N.Ref owner=null;
            try
            {
                owner=new N.Ref(query);
                ClockCheck(N.Int(N.ValueCall(owner.Value,"CalculateEntityCount"))==1);
                using(var candidate=new N.Ref(N.ExactObject(N.ValueCall(owner.Value,"GetSingletonEntity"),N.Class(Entity))))
                {
                    ulong raw=N.ReadUInt64(N.Field(candidate.Value,"m_RawData"));
                    ClockCheck(raw!=0 && (timeEntity==null || raw==timeToken));
                    if(timeEntity==null)timeEntity=new N.Ref(candidate.Value);
                    timeToken=raw;timeVersion=version;
                }
            }
            finally
            {
                try {N.ValueCall(query,"Dispose");}
                finally {if(owner!=null)owner.Dispose();}
            }
        }

        const string SpeedType="Utility.EnumsStorage.TimeSpeed";
        N.Ref timeSetter;
        bool queuePaused=true;

        // One local Entity for both the initial pause and subsequent playback.
        // All values are freshly boxed. Neither player can supply an entity,
        // elapsed time or a raw game enum over the network.
        void WithClock(Action<P,P,P,P,Action> use)
        {
            check();
            P origin=currentWorld();
            ClockCheck(!disposed && origin!=P.Zero && N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==origin);
            using(var manager=new N.Ref(N.ExactObject(N.Call(origin,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                ClockCheck(N.ValueCall(m,"get_World")==origin);
                BindTime(m,version);
                P e=timeEntity.Value;
                Action fence=()=>{
                    check();
                    ClockCheck(!disposed && currentWorld()==origin && N.ValueCall(m,"get_World")==origin &&
                        N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==origin &&
                        N.Int(N.ValueCall(m,"get_Version"))==version && N.ReadUInt64(N.Field(e,"m_RawData"))==timeToken &&
                        N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))));
                };
                fence();
                ClockCheck(!timeTypes.Has(m,e,Prefab) && timeTypes.Has(m,e,SessionTime));
                using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
                using(var copy=timeTypes.Read(debug.Value,e,SessionTime,"Native clock binding changed"))
                {
                    use(m,e,debug.Value,copy.Value,fence);
                    fence();
                }
            }
        }

        internal float ReadElapsed(bool openingCheck)
        {
            ClockCheck(host || openingCheck);
            float now=0;
            WithClock((m,e,debug,copy,fence)=>{
                now=N.Float(N.ExactObject(N.Field(copy,"elapsedTime"),N.Class("System.Single")));
            });
            return now;
        }

        static string Speed(int value)
        {
            switch(value)
            {
                case 0:return "Pause";
                case 1:return "FirstSpeed";
                case 2:return "SecondSpeed";
                case 4:return "ThirdSpeed";
                default:throw new InvalidOperationException("Unknown playback speed");
            }
        }

        static int ReadSpeed(P copy,string field)
        {
            P speed=N.ExactObject(N.Field(copy,field),N.Class(SpeedType));
            byte raw=N.ComponentByte(N.Field(speed,"value__"));
            foreach(int value in new[]{0,1,2,4})
                if(raw==N.EnumByte(SpeedType,Speed(value)))return value;
            throw new InvalidOperationException("Unknown opening playback speed");
        }

        internal bool OpeningPauseHeld()
        {
            // The game's RunGame call may initialize the speed after we
            // have already applied the first pause. Observe fresh ECS data.
            ClockCheck(timeSetter!=null);
            bool held=false;
            WithClock((m,e,debug,copy,fence)=>{
                int speed=ReadSpeed(copy,"timeSpeed");
                int previous=ReadSpeed(copy,"lastTimeSpeed");
                held=speed==0 && previous==1;
            });
            return held;
        }

        static void PutSpeed(P copy,string field,int value)
        {
            string name=Speed(value);
            using(var speed=new N.Ref(N.ExactObject(N.StaticField(SpeedType,name),N.Class(SpeedType))))
                N.PutValue(copy,field,speed.Value);
            P written=N.ExactObject(N.Field(copy,field),N.Class(SpeedType));
            ClockCheck(N.ComponentByte(N.Field(written,"value__"))==N.EnumByte(SpeedType,name));
        }

        // The host root gate alone authorizes simulation. The guest receives
        // the same view of pause/speed and still skips all simulation roots.
        internal void ApplyTime(SessionTimeState state)
        {
            state.Validate();
            WithClock((m,e,debug,copy,fence)=>{
                if(timeSetter==null)
                {
                    ClockCheck(N.FieldShape(SessionTime,"timeSpeed")==SpeedType &&
                        N.FieldShape(SessionTime,"lastTimeSpeed")==SpeedType &&
                        N.FieldShape(SessionTime,"dirty")=="System.Boolean" &&
                        N.FieldShape(SpeedType,"value__")=="System.Byte");
                    var values=new System.Collections.Generic.HashSet<int>();
                    foreach(int speed in new[]{0,1,2,4})ClockCheck(values.Add(N.EnumByte(SpeedType,Speed(speed))));
                    timeSetter=NativeLoad.TimeSetter();
                }
                PutSpeed(copy,"timeSpeed",state.Speed);
                PutSpeed(copy,"lastTimeSpeed",state.LastSpeed);
                N.PutBool(copy,"dirty",true);
                ClockCheck(N.Bool(N.ExactObject(N.Field(copy,"dirty"),N.Class("System.Boolean"))));
                NativeLoad.WriteTime(timeSetter,m,e,copy,fence);
                using(var actual=timeTypes.Read(debug,e,SessionTime,"Missing clock after speed change"))
                    ClockCheck(N.Bool(N.Static("System.Object","Equals",copy,actual.Value)));
            });
            queuePaused=state.Paused;
        }
    }
}
