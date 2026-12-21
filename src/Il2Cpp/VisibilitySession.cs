using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    // Complete the native fog dependency before lending the lists. The
    // replica updates only the two display grids and their renderer binding.
    internal interface IVisibilityWorld
    {
        void ReadVisibility(out IReadOnlyList<int> explored,out IReadOnlyList<int> visible);
        void PresentVisibility(FogRecord region,bool verifyRenderer);
    }

    internal sealed class VisibilitySession
    {
        readonly uint epoch;
        readonly int cells;
        readonly IVisibilityWorld world;
        readonly Action check;
        readonly SessionTrace trace;
        readonly FogSender sender;
        readonly FogVersions versions;
        readonly Queue<FogRecord> pending=new Queue<FogRecord>();

        internal VisibilitySession(bool host,uint epoch,MapReplica baseline,IVisibilityWorld world,
            Action check,SessionTrace trace)
        {
            this.epoch=epoch;
            this.world=world;
            this.check=check;
            this.trace=trace;
            cells=baseline.Explored.Length;
            if(host)sender=new FogSender(baseline.Explored,baseline.Visible);
            else versions=new FogVersions(cells);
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

        void Read(out IReadOnlyList<int> explored,out IReadOnlyList<int> visible)
        {
            check();
            world.ReadVisibility(out explored,out visible);
            if(explored==null || visible==null || explored.Count!=cells || visible.Count!=cells)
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
                Read(out explored,out visible);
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
                    world.PresentVisibility(new FogRecord { Version=region.Version,TotalCells=cells,
                        Offset=region.Offset, Explored=(int[])region.Explored.Clone(),
                        Visible=(int[])region.Visible.Clone() },trace.FogRegions==0);
                    Read(out explored,out visible);
                    for(int i=0;i<region.Visible.Length;i++)
                        if(explored[region.Offset+i]!=region.Explored[i] || visible[region.Offset+i]!=region.Visible[i])
                            throw new InvalidOperationException("Visibility display mismatch");
                    Record(region);
                }
            }
            check();
        }
    }
}
