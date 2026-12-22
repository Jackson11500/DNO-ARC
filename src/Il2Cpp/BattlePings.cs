using System;
using DnoCoop.Core;
using DnoCoop.Runtime;
using DnoCoop.Transport;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // One fixed slot per sealed participant. Pings never create an order or
    // touch a simulation component. Only the host rebroadcasts accepted marks.
    internal sealed class BattlePings : IDisposable
    {
        readonly byte local,mask;
        readonly uint epoch;
        readonly SessionTrace trace;
        readonly PingWire.Ledger ledger=new PingWire.Ledger();
        readonly PingWire.Mark[] last=new PingWire.Mark[6];
        readonly double[] expires=new double[6];
        readonly NativePingView view=new NativePingView();
        readonly Func<byte[],bool> send;
        int dirty,visible,key;
        int? frame;
        double next;
        float half;
        uint sequence;
        bool stopped,inputFailed,displayFailed;

        internal BattlePings(uint epoch,byte local,byte mask,SessionTrace trace,Func<byte[],bool> send)
        {
            if(local>=6 || (mask&1)==0 || (mask&(1<<local))==0 || (mask&~63)!=0)
                throw new InvalidOperationException("Invalid ping roster");
            this.local=local;this.mask=mask;this.epoch=epoch;
            this.trace=trace;this.send=send;
            ledger.Reset(epoch);
        }

        void Note(string action,byte player,uint seq)
        {
            if(trace!=null && trace.Sample(6))trace.Event(action,new {player,seq});
        }

        void Warn(string phase,Exception e)
        {
            if(trace!=null)trace.Event("ping-disabled",new {phase,error=e.GetType().Name});
        }

        void Add(PingWire.Mark mark,double now)
        {
            last[mark.Player]=mark;
            expires[mark.Player]=now+PingWire.Lifetime;
            dirty|=1<<mark.Player;
        }

        // Poll may run inside a transport callback. Defer both rendering
        // and echo to the owner thread after Poll has completed.
        internal bool Receive(Channel channel,byte source,byte[] bytes,double now)
        {
            PingWire.Mark mark;
            if(stopped || channel!=Channel.Control || !PingWire.Decode(bytes,out mark) ||
                (mask&(1<<mark.Player))==0 || !ledger.Accept(mark,source,local==0,now,half))return false;
            Add(mark,now);
            Note("ping-receive",mark.Player,mark.Sequence);
            return true;
        }

        internal void Prepare()
        {
            if(stopped || half>0)return;
            try
            {
                const string state="Systems.GameStateSystems.CommonState";
                using(var box=new N.Ref(N.ExactObject(N.StaticField("Systems.GameStateSystems.GameState","CommonState"),N.Class(state))))
                {
                    int width=N.Int(N.ExactObject(N.Field(box.Value,"playableMapCellSize"),N.Class("System.Int32")));
                    int size=N.Int(N.ExactObject(N.Field(box.Value,"cellSize"),N.Class("System.Int32")));
                    if(width<=0 || size<=0 || (long)width*size>200000)
                        throw new InvalidOperationException("Invalid playable bounds");
                    half=.5f*width*size;
                }
            }
            catch(Exception e){stopped=true;Warn("bounds",e);}
        }

        static bool Flag(P state,string field)
        {
            return N.Bool(N.ExactObject(N.Field(state,field),N.Class("System.Boolean")));
        }

        unsafe bool Read(out float x,out float z)
        {
            x=z=0;
            int current=N.Int(N.Static("UnityEngine.Time","get_frameCount"));
            if(frame==current)return false;
            frame=current;
            const string devices="DNO.Input.PlayerDevices";
            if(key==0)
            {
                N.ExactMethod(N.Class(devices),"GetKeyDown",true,"System.Boolean","UnityEngine.KeyCode");
                key=N.EnumInt("UnityEngine.KeyCode","J");
                if(key<=0)throw new InvalidOperationException("Missing key");
            }
            int code=key;
            if(!N.Bool(N.Static(devices,"GetKeyDown",(P)(&code))) ||
                N.Int(N.Static("UnityEngine.GUIUtility","get_keyboardControl"))!=0)return false;
            P events=N.Static("UnityEngine.EventSystems.EventSystem","get_current");
            P focus=N.Alive(events)?N.Call(events,"get_currentSelectedGameObject"):P.Zero;
            if(N.Alive(focus) && (N.Alive(N.Call(focus,"GetComponent",N.TypeOf("UnityEngine.UI.InputField"))) ||
                N.Alive(N.Call(focus,"GetComponent",N.TypeOf("TMPro.TMP_InputField")))))return false;
            const string type="Systems.InputSystems.PlayerInputState";
            using(var state=new N.Ref(N.ExactObject(N.StaticField("Systems.InputSystems.PlayerInputSystem","PlayerInputState"),N.Class(type))))
            {
                if(Flag(state.Value,"isOverGui") || Flag(state.Value,"isOverMinimap") ||
                    !Flag(state.Value,"isInsidePlayableWorld"))return false;
                using(var point=new N.Ref(N.ExactObject(N.Field(state.Value,"groundPosition"),N.Class("Unity.Mathematics.float2"))))
                {
                    x=N.Float(N.ExactObject(N.Field(point.Value,"x"),N.Class("System.Single")));
                    z=N.Float(N.ExactObject(N.Field(point.Value,"y"),N.Class("System.Single")));
                }
            }
            return PingWire.Position(x,z,half);
        }

        internal void Boundary(double now,bool controls)
        {
            if(stopped || half<=0)return;
            if(controls && !inputFailed && now>=next && sequence<uint.MaxValue)
            {
                try
                {
                    float x,z;
                    if(Read(out x,out z))
                    {
                        next=now+PingWire.Cooldown;
                        var mark=new PingWire.Mark{Player=local,Sequence=++sequence,Epoch=epoch,X=x,Z=z,Broadcast=local==0};
                        if(local==0)Add(mark,now);
                        else Send(mark);
                    }
                }
                catch(Exception e){inputFailed=true;Warn("input",e);}
            }
            if((dirty|visible)==0)return;
            for(int i=0;i<6;++i)
            {
                int bit=1<<i;
                if(((visible|dirty)&bit)==0)continue;
                double left=expires[i]-now;
                if(left>0 && (dirty&bit)!=0 && local==0)
                {
                    var echo=last[i];echo.Broadcast=true;
                    Send(echo);
                }
                if(displayFailed)continue;
                try
                {
                    if(left>0){view.Show(last[i],left);visible|=bit;}
                    else if((visible&bit)!=0){view.Hide(i);visible&=~bit;}
                }
                catch(Exception e){displayFailed=true;visible=0;Warn("display",e);view.Dispose();}
            }
            dirty=0;
        }

        void Send(PingWire.Mark mark)
        {
            Note(send(PingWire.Encode(mark))?"ping-send":"ping-dropped",mark.Player,mark.Sequence);
        }

        public void Dispose(){stopped=true;view.Dispose();}
    }
}
