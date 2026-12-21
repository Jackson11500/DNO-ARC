using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.Core;
using DnoCoop.Transport;
using DnoCoop.GameAdapter;
using Unity.Entities;
using UnityEngine;

namespace DnoCoop.Runtime
{
    public static class TacticalSession
    {
        sealed class State
        {
            public State() {}
            internal World World; internal uint Epoch, Sequence; internal double Next;
            internal int Frame=-1; internal readonly PingWire.Ledger Ledger=new PingWire.Ledger();
        }
        static readonly ConditionalWeakTable<object,State> states=new ConditionalWeakTable<object,State>();
        static readonly Dictionary<string,PropertyInfo> properties=new Dictionary<string,PropertyInfo>();
        static readonly Dictionary<string,FieldInfo> fields=new Dictionary<string,FieldInfo>();
        static bool warned;
        static object Property(object session,string name)
        { PropertyInfo p;if(!properties.TryGetValue(name,out p))properties.Add(name,p=session.GetType().GetProperty(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance));return p.GetValue(session,null); }
        static object Field(object session,string name)
        { FieldInfo f;if(!fields.TryGetValue(name,out f))fields.Add(name,f=session.GetType().GetField(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance));return f.GetValue(session); }
        static bool Flag(object session,string name) { return (bool)Property(session,name); }
        static bool Ready(object session)
        { return Flag(session,"Running")&&!Flag(session,"Failed")&&!Flag(session,"PeerUnavailable")&&!Flag(session,"Recovering")&&!Flag(session,"MapTransitionActive")&&!Flag(session,"ClosingSession")&&!Flag(session,"InCampaignNode")&&Field(session,"pendingDisconnect")==null&&Field(session,"pendingFailure")==null; }
        static void Warn(Exception e) {if(!warned){warned=true;Debug.LogWarning("[DnoCoop ping] "+e);}}
        public static void Frame(object session,World world)
        {
            try {
                var s=states.GetOrCreateValue(session);uint epoch=(uint)Property(session,"WorldEpoch");
                var bridge=Field(session,"bridge") as NetworkWorld;
                if(bridge==null || !bridge.OwnsWorld(world))return;
                if(s.World!=world || s.Epoch!=epoch) {
                    TacticalPresentation.ClearPings(s.World);s.World=world;s.Epoch=epoch;s.Sequence=0;s.Next=0;s.Ledger.Reset(epoch);
                }
                if(!Ready(session))TacticalPresentation.ClearPings(world);
            } catch(Exception e){Warn(e);}
        }
        public static void Input(object session)
        {
            try {
                State s;if(!states.TryGetValue(session,out s)||s.World==null||!s.World.IsCreated||!Ready(session)||!Flag(session,"AcceptsWorldInput"))return;
                if(s.Frame==Time.frameCount)return;s.Frame=Time.frameCount;
                float x,z;if(!TacticalPresentation.ReadPoint(out x,out z))return;
                double now=Time.realtimeSinceStartup;if(now<s.Next||!PingWire.Position(x,z,TacticalPresentation.HalfSize()))return;
                s.Next=now+PingWire.Cooldown;
                bool host=Flag(session,"IsHost");byte slot=(byte)Field(session,"localSlot");
                var mark=new PingWire.Mark {Epoch=s.Epoch,Sequence=++s.Sequence,Player=slot,X=x,Z=z,Broadcast=host};
                var transport=(UdpTransport)Field(session,"transport");
                if(host)TacticalPresentation.Ping(s.World,slot,x,z);
                transport.TrySend(Channel.Control,PingWire.Encode(mark));
            } catch(Exception e){Warn(e);}
        }
        // Hooked before the original Protocol.Decode in the authenticated transport callback.
        // Unknown bytes still follow the original parser. Ping failures never abort gameplay.
        public static bool Receive(object session,Channel channel,byte[] bytes)
        {
            if(!PingWire.IsPing(bytes))return false;
            try {
                State s;PingWire.Mark mark;
                if(channel!=Channel.Control||!states.TryGetValue(session,out s)||s.World==null||!s.World.IsCreated||!Ready(session)||
                    s.Epoch!=(uint)Property(session,"WorldEpoch")||!PingWire.Decode(bytes,out mark))return true;
                bool host=Flag(session,"IsHost");var transport=(UdpTransport)Field(session,"transport");
                // Guest has exactly one authenticated host connection; SourceSlot is only
                // meaningful on the host (including all six party seats).
                if(!s.Ledger.Accept(mark,host?transport.SourceSlot:(byte)0,host,Time.realtimeSinceStartup,TacticalPresentation.HalfSize()))return true;
                TacticalPresentation.Ping(s.World,mark.Player,mark.X,mark.Z);
                if(host){mark.Broadcast=true;transport.TrySend(Channel.Control,PingWire.Encode(mark));}
            } catch(Exception e){Warn(e);}
            return true;
        }
        public static void Release(object session)
        { State s;if(states.TryGetValue(session,out s)){TacticalPresentation.ClearPings(s.World);states.Remove(session);} }
        public static void UnitActions(object plugin,ComponentSystemBase system)
        {
            try {
                if(plugin==null)return;var session=Field(plugin,"networkSession");
                if(session==null||Flag(session,"IsHost")||!Ready(session))return;
                var bridge=Field(session,"bridge") as NetworkWorld;
                if(bridge!=null&&bridge.OwnsWorld(system.World))TacticalPresentation.UnitActions(system.World);
            }catch(Exception e){Warn(e);}
        }
    }
}
