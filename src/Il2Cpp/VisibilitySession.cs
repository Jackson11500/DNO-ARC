using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using DnoCoop.Transport;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Complete the native fog dependency before lending the lists. The
    // replica updates only the two display grids and their renderer binding.
    internal interface IVisibilitySource
    {
        void ReadVisibility(int offset,int count,out IReadOnlyList<int> explored,out IReadOnlyList<int> visible);
    }

    internal interface IVisibilityWorld : IVisibilitySource
    {
        void PresentVisibility(FogRecord region,bool verifyRenderer);
    }

    // Only read the game's published maps on a frozen host. Neither the
    // compute buffers nor the jobs' working double buffers are transferable.
    internal sealed class FrozenVisibility
    {
        internal const string Fog="Systems.FogOfWarCalculationSystem", Job="Unity.Jobs.JobHandle",
            ArrayShape="Unity.Collections.NativeArray`1<System.Int32>";
        readonly int[] explored,visible;

        internal FrozenVisibility(MapReplica baseline,bool host)
        {
            // PrepareReplica borrows mutable arrays. Never accept its own
            // changes as evidence of agreement with the received world.
            explored=host?baseline.Explored:(int[])baseline.Explored.Clone();
            visible=host?baseline.Visible:(int[])baseline.Visible.Clone();
        }

        // A subarray is a borrowed view. Releasing the box must never call
        // NativeArray.Dispose on the original allocation or on the slice.
        internal static unsafe N.Ref Slice(string field,int cells,int offset,int count)
        {
            if(cells<1 || cells>4194304 || offset<0 || count<1 || count>cells || offset>cells-count ||
                N.FieldShape(Fog,field)!=ArrayShape)throw new InvalidOperationException("Invalid native fog grid");
            using(var map=new N.Ref(N.StaticField(Fog,field)))
            {
                P value=map.Value,type=N.ObjectClass(value);
                if(N.BoxShape(value)!=ArrayShape)throw new InvalidOperationException("Invalid native fog grid");
                N.ValueClass(type);
                N.ExactMethod(type,"get_IsCreated",false,"System.Boolean");
                N.ExactMethod(type,"get_Length",false,"System.Int32");
                N.ExactMethod(type,"ToArray",false,"System.Int32[]");
                if(!N.Bool(N.ValueCall(value,"get_IsCreated")) || N.Int(N.ValueCall(value,"get_Length"))!=cells)
                    throw new InvalidOperationException("Invalid native fog grid");
                if(count==cells)return new N.Ref(value);
                N.ExactMethod(type,"GetSubArray",false,ArrayShape,"System.Int32","System.Int32");
                var slice=new N.Ref(N.ExactObject(N.ValueCall(value,"GetSubArray",(P)(&offset),(P)(&count)),type));
                try
                {
                    if(!N.Bool(N.ValueCall(slice.Value,"get_IsCreated")) || N.Int(N.ValueCall(slice.Value,"get_Length"))!=count)
                        throw new InvalidOperationException("Invalid native fog grid");
                    return slice;
                }
                catch {slice.Dispose();throw;}
            }
        }

        internal static int[] Layer(string field,int cells,int offset,int count)
        {
            using(var slice=Slice(field,cells,offset,count))
            using(var copy=new N.Ref(N.ValueCall(slice.Value,"ToArray")))
                return N.CopyFog(copy.Value,count);
        }

        internal static void Complete(int cells,Action check)
        {
            check();
            if(cells<1 || cells>4194304 || N.FieldShape(Fog,"FogMapDynamicDependency")!=Job)
                throw new InvalidOperationException("Invalid native fog dependency");
            P job=N.Class(Job);
            N.ValueClass(job);
            N.ExactMethod(job,"Complete",false,"System.Void");
            N.ExactMethod(job,"get_IsCompleted",false,"System.Boolean");
            using(var fence=new N.Ref(N.ExactObject(N.StaticField(Fog,"FogMapDynamicDependency"),job)))
            {
                N.ValueCall(fence.Value,"Complete");
                if(!N.Bool(N.ValueCall(fence.Value,"get_IsCompleted")))
                    throw new InvalidOperationException("Invalid native fog dependency");
            }
            check();
        }

        static void ReadHost(int cells,Action check,out int[] history,out int[] live)
        {
            Complete(cells,check);
            history=Layer("FogMapStatic",cells,0,cells);
            live=Layer("FogMapDynamic",cells,0,cells);
            check();
        }

        internal static void Capture(MapReplica baseline,int cells,Action check)
        {
            if(baseline==null || baseline.Explored!=null || baseline.Visible!=null)
                throw new InvalidOperationException("Duplicate opening fog source");
            int[] history,live;
            ReadHost(cells,check,out history,out live);
            baseline.Explored=history;
            baseline.Visible=live;
        }

        internal void Apply(MapReplica offered,NativeFogView view,SessionTrace trace)
        {
            Compare("hello","explored",explored,offered.Explored,trace);
            Compare("hello","visible",visible,offered.Visible,trace);
            trace.Mark("bind-frozen-fog",new {cells=visible.Length});
            view.ApplyInitial(explored,visible);
            trace.Mark("frozen-fog-uploaded",new {cells=visible.Length});
        }

        internal void Verify(string phase,bool host,IVisibilitySource world,Action check,SessionTrace trace)
        {
            IReadOnlyList<int> history,live;
            trace.Mark("check-frozen-fog",new {phase,cells=visible.Length});
            if(host)
            {
                int[] a,b;
                ReadHost(visible.Length,check,out a,out b);
                history=a;
                live=b;
            }
            else
            {
                check();
                world.ReadVisibility(0,visible.Length,out history,out live);
                check();
            }
            Compare(phase,"explored",explored,history,trace);
            Compare(phase,"visible",visible,live,trace);
            check();
            trace.Mark("frozen-fog-verified",new {phase,cells=visible.Length});
        }

        static void Compare(string phase,string layer,int[] expected,IReadOnlyList<int> actual,SessionTrace trace)
        {
            bool match=actual!=null && actual.Count==expected.Length;
            if(match)
            {
                for(int i=0;i<expected.Length;i++)
                    if(expected[i]!=actual[i]){match=false;break;}
            }
            if(match)return;
            trace.Event("frozen-fog-failed",new {phase,layer,cells=expected.Length,received=actual==null?-1:actual.Count});
            throw new InvalidOperationException("Frozen visibility changed");
        }
    }

    internal sealed class VisibilitySession
    {
        readonly uint epoch;
        readonly int cells;
        readonly IVisibilitySource world;
        readonly IVisibilityWorld display;
        readonly Action check;
        readonly SessionTrace trace;
        readonly FogSender sender;
        readonly FogVersions versions;
        readonly Queue<FogRecord> pending=new Queue<FogRecord>();

        internal VisibilitySession(bool host,uint epoch,MapReplica baseline,IVisibilitySource world,
            Action check,SessionTrace trace)
        {
            this.epoch=epoch;
            this.world=world;
            this.check=check;
            this.trace=trace;
            cells=baseline.Explored.Length;
            if(host)sender=new FogSender(baseline.Explored,baseline.Visible);
            else
            {
                display=world as IVisibilityWorld;
                if(display==null)throw new InvalidOperationException("Replica fog system changed");
                versions=new FogVersions(cells);
            }
        }

        internal bool Receive(Channel channel,Packet p)
        {
            if(p.Kind!=MessageKind.Fog)return false;
            if(versions==null || p.Epoch!=epoch || channel!=Channel.Bootstrap || p.Fog==null ||
                p.Fog.TotalCells!=cells || pending.Count>=1024)
                throw new InvalidDataException("Invalid visibility update");
            if(versions.Accept(p.Fog))pending.Enqueue(p.Fog);
            else ++trace.SkippedFog;
            return true;
        }

        void Record(FogRecord region)
        {
            ++trace.FogRegions;
            if((trace.FogRegions==1 || trace.FogRegions%64==0) && trace.Sample(4))
                trace.Event(sender!=null?"fog-publish":"fog-apply",new {
                    region.Version,region.Offset, cells=region.Visible.Length, total=cells });
        }

        void Read(int offset,int count,out IReadOnlyList<int> explored,out IReadOnlyList<int> visible)
        {
            check();
            world.ReadVisibility(offset,count,out explored,out visible);
            if(explored==null || visible==null || explored.Count!=count || visible.Count!=count)
                throw new InvalidDataException("Invalid visibility update");
            check();
        }

        internal void Boundary(UdpTransport transport)
        {
            IReadOnlyList<int> explored,visible;
            if(sender!=null)
            {
                int credits=128-transport.ReliableQueued(Channel.Bootstrap);
                if(credits<=0)return;
                Read(0,cells,out explored,out visible);
                foreach(var region in sender.Capture(explored,visible,credits))
                {
                    transport.Send(Channel.Bootstrap,Protocol.Encode(new Packet {
                        Kind=MessageKind.Fog,Epoch=epoch,Fog=region },6));
                    Record(region);
                }
            }
            else
            {
                int budget=64;
                while(pending.Count>0 && budget-- > 0)
                {
                    check();
                    var region=pending.Dequeue();
                    // Compare the rendered data to the original packet, even
                    // if a binding retains or mutates its own staging arrays.
                    display.PresentVisibility(new FogRecord { Version=region.Version,TotalCells=cells,
                        Offset=region.Offset, Explored=(int[])region.Explored.Clone(),
                        Visible=(int[])region.Visible.Clone() },trace.FogRegions==0);
                    Read(region.Offset,region.Visible.Length,out explored,out visible);
                    for(int i=0;i<region.Visible.Length;i++)
                        if(explored[i]!=region.Explored[i] || visible[i]!=region.Visible[i])
                            throw new InvalidOperationException("Visibility display mismatch");
                    Record(region);
                }
            }
            check();
        }
    }
}
