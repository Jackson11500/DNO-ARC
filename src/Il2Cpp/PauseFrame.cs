using System;
using System.IO;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    // Control shares ordering with TimeState. Ordinary State datagrams remain
    // replaceable. The independent reliable World stream is joined by the
    // cumulative birth and retirement counters before any display mutation.
    internal sealed class PauseFrame
    {
        const uint Magic=0x46504E44; // DNPF
        const byte Page=241, Receipt=242; // distinct from p103 party reductions
        const int Header=51, Batch=8, Limit=100000;
        internal struct Stamp
        {
            internal ulong Clock,Tick,Revision;
            internal int Count,Births,Retired;
            internal bool Same(Stamp other)
            {
                return Clock==other.Clock && Tick==other.Tick && Revision==other.Revision &&
                    Count==other.Count && Births==other.Births && Retired==other.Retired;
            }
        }

        readonly bool host;
        readonly uint epoch;
        readonly int members;
        readonly SessionTrace trace;
        readonly Action check;
        readonly IWorldHooks hooks;
        readonly BattleUnits units;
        readonly UnitMotion motion;
        Stamp stamp;
        StateRecord[] states;
        int cursor, receipts;
        bool sent;
        ulong version, last;
        double deadline;
        internal bool Pending { get { return version!=0; } }
        internal bool Sending { get { return host && states!=null; } }

        internal PauseFrame(bool host,uint epoch,int members,SessionTrace trace,Action check,
            IWorldHooks hooks,BattleUnits units,UnitMotion motion)
        {
            this.host=host;
            this.epoch=epoch;
            this.members=members;
            this.trace=trace;
            this.check=check;
            this.hooks=hooks;
            this.units=units;
            this.motion=motion;
        }

        static void Require(bool ok)
        {
            if(!ok) throw new InvalidDataException("Invalid pause envelope");
        }

        internal static bool IsFrame(byte[] bytes)
        {
            return bytes!=null && bytes.Length>=4 && bytes[0]=='D' && bytes[1]=='N' &&
                bytes[2]=='P' && bytes[3]=='F';
        }

        internal static byte[] Encode(uint epoch,Stamp key,StateRecord[] values,int start)
        {
            using(var buffer=new MemoryStream())
            using(var writer=new BinaryWriter(buffer))
            {
                writer.Write(Magic);
                writer.Write((ushort)1);
                writer.Write(values==null?Receipt:Page);
                writer.Write(epoch);
                writer.Write(key.Clock);
                writer.Write(key.Tick);
                writer.Write(key.Revision);
                writer.Write(key.Count);
                writer.Write(key.Births);
                writer.Write(key.Retired);
                writer.Write(start);
                if(values!=null && values.Length!=0)
                {
                    int size=Math.Min(Batch,values.Length-start);
                    var slice=new StateRecord[size];
                    Array.Copy(values,start,slice,0,size);
                    writer.Write(Protocol.Encode(new Packet { Kind=MessageKind.States,Epoch=epoch,States=slice },6));
                }
                Require(buffer.Length<=1000);
                return buffer.ToArray();
            }
        }

        internal void Receive(Channel channel,int slot,byte[] bytes)
        {
            Require(channel==Channel.Control && bytes.Length>=Header && bytes.Length<=1000 &&
                slot>=0 && slot<6 && (members & (1<<slot))!=0);
            using(var reader=new BinaryReader(new MemoryStream(bytes,false)))
            {
                Require(reader.ReadUInt32()==Magic && reader.ReadUInt16()==1 &&
                    reader.ReadByte()==(host?Receipt:Page) && reader.ReadUInt32()==epoch);
                var key=new Stamp { Clock=reader.ReadUInt64(),Tick=reader.ReadUInt64(),
                    Revision=reader.ReadUInt64(),Count=reader.ReadInt32(),
                    Births=reader.ReadInt32(),Retired=reader.ReadInt32() };
                int offset=reader.ReadInt32();
                Require(key.Clock>1 && key.Clock>last && key.Revision>1 && key.Tick!=ulong.MaxValue &&
                    key.Count>=0 && key.Count<=Limit && key.Births>=0 && key.Births<=Limit &&
                    key.Retired>=0 && key.Retired<=Limit);
                if(host)
                {
                    if(!sent || !Pending || !key.Same(stamp) || offset!=key.Count ||
                        bytes.Length!=Header || (receipts & (1<<slot))!=0)
                        throw new InvalidDataException("Invalid pause receipt");
                    receipts|=1<<slot;
                    if(trace.Sample(1)) trace.Event("pause-ack",new { slot,version,receipts,members });
                    return;
                }
                Require(key.Clock==version || !Pending);
                if(states==null)
                {
                    Require(offset==0);
                    stamp=key;
                    states=new StateRecord[key.Count];
                }
                else Require(stamp.Same(key) && offset==cursor && cursor<states.Length);
                if(key.Count==0) { Require(bytes.Length==Header); return; }
                Require(bytes.Length>Header);
                var packet=Protocol.Decode(reader.ReadBytes(bytes.Length-Header),6);
                Require(packet.Epoch==epoch && packet.Kind==MessageKind.States &&
                    packet.States.Length==Math.Min(Batch,key.Count-cursor));
                foreach(var state in packet.States)
                {
                    Require(state.Version==key.Revision);
                    states[cursor++]=state;
                }
            }
        }

        internal void Pause(ulong clock,ulong tick,double now)
        {
            Require(!Pending && clock>last && clock>1 && (states==null || stamp.Clock==clock));
            version=clock;
            deadline=now+60;
            if(host)
            {
                stamp=new Stamp { Clock=clock,Tick=tick };
                trace.PauseTick=tick;
            }
            if(trace.Sample(1)) trace.Event("pause-wait",new { version,members });
        }

        void CheckFence()
        {
            check();
            if(!hooks.SchedulingFrozen || (host && hooks.CompletedTick!=stamp.Tick) ||
                (!host && hooks.SimulatedSteps!=0))
                throw new InvalidOperationException("Pause frame mismatch");
        }

        void Complete()
        {
            if(trace.Sample(1)) trace.Event("pause-aligned",new { version,stamp.Revision,stamp.Count,receipts });
            last=version;
            version=0;
            states=null;
            sent=false;
            cursor=receipts=0;
        }

        internal void Boundary(UdpTransport transport,SessionTimeState clock,double now)
        {
            if(!Pending) { Require(states==null); return; }
            if(!clock.Paused || clock.Version!=version) throw new InvalidOperationException("Pause frame mismatch");
            if(now>deadline)
            {
                trace.Event("pause-timeout",new { version,cursor,stamp.Count,receipts,members });
                throw new TimeoutException("Pause acknowledgement timeout");
            }
            CheckFence();
            if(!units.Settled) return;
            if(host)
            {
                if(states==null)
                {
                    states=motion.CapturePause(out stamp.Revision);
                    units.ValidatePause(states);
                    stamp.Count=states.Length;
                    stamp.Births=checked((int)units.Births);
                    stamp.Retired=checked((int)units.Retirements);
                    CheckFence();
                }
                int budget=Math.Min(32,128-transport.ReliableQueued(Channel.Control));
                while(!sent && budget-- > 0)
                {
                    transport.Send(Channel.Control,Encode(epoch,stamp,states,cursor));
                    cursor+=Math.Min(Batch,states.Length-cursor);
                    sent=cursor==states.Length;
                }
                if(sent && receipts==members) Complete();
                return;
            }
            if(states==null || cursor<states.Length) return;
            Require(stamp.Clock==version && stamp.Tick>=hooks.CompletedTick &&
                units.Births==stamp.Births && units.Retirements<=stamp.Retired);
            if(units.Retirements<stamp.Retired) return;
            trace.PauseTick=stamp.Tick;
            units.ValidatePause(states);
            motion.DisplayPause(states,stamp.Revision);
            CheckFence();
            hooks.SetPresentationTick(stamp.Tick);
            CheckFence();
            if(hooks.CompletedTick!=stamp.Tick) throw new InvalidOperationException("Pause frame mismatch");
            transport.Send(Channel.Control,Encode(epoch,stamp,null,cursor));
            Complete();
        }
    }
}
