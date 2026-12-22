using System;
using System.Collections.Generic;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // The replica never updates the fog system. It borrows its two CPU
    // maps and uploads the same authoritative slice to each render buffer.
    internal sealed class NativeFogView : IVisibilityWorld,IDisposable
    {
        const string Fog=FrozenVisibility.Fog, Buffer="UnityEngine.ComputeBuffer";
        readonly NativeWorldBinding binding;
        readonly Action check;
        readonly int cells;
        N.Ref system,history,live;
        bool initialized,closed;

        internal NativeFogView(NativeWorldBinding binding,int cells,Action check)
        {
            this.binding=binding;
            this.check=check;
            this.cells=cells;
            if(cells<1 || cells>4194304 || binding==null || check==null)
                throw new InvalidOperationException("Invalid native fog grid");
            try
            {
                check();
                if(!binding.Matches())throw new InvalidOperationException("Replica fog system changed");
                P type=N.Class(Fog);
                N.ExactMethod(N.Class("Unity.Entities.World"),"GetExistingSystemManaged",false,
                    "Unity.Entities.ComponentSystemBase","System.Type");
                N.ExactMethod(type,"get_World",false,"Unity.Entities.World");
                N.ExactMethod(type,"get_Enabled",false,"System.Boolean");
                N.ExactMethod(type,"RefreshFogOfWarRenderFeature",false,"System.Void");
                P buffer=N.Class(Buffer);
                N.ExactMethod(buffer,"IsValid",false,"System.Boolean");
                N.ExactMethod(buffer,"get_count",false,"System.Int32");
                N.ExactMethod(buffer,"get_stride",false,"System.Int32");
                if(N.FieldShape(Fog,"StaticFogComputeBuffer")!=Buffer || N.FieldShape(Fog,"DynamicFogComputeBuffer")!=Buffer)
                    throw new InvalidOperationException("Invalid native fog buffer");
                system=new N.Ref(N.ExactObject(Current(),type));
                GuardSystem();
                history=new N.Ref(N.ExactObject(N.StaticField(Fog,"StaticFogComputeBuffer"),buffer));
                live=new N.Ref(N.ExactObject(N.StaticField(Fog,"DynamicFogComputeBuffer"),buffer));
                Guard();
            }
            catch {Dispose();throw;}
        }

        P Current()
        {
            return N.Call(binding.Root.Value,"GetExistingSystemManaged",N.TypeOf(Fog));
        }

        void GuardSystem()
        {
            check();
            if(closed || !binding.Matches() || Current()!=system.Value ||
                N.Call(system.Value,"get_World")!=binding.Root.Value || N.Bool(N.Call(system.Value,"get_Enabled")))
                throw new InvalidOperationException("Replica fog system changed");
        }

        bool Valid(P buffer,string field)
        {
            return N.StaticField(Fog,field)==buffer && N.Bool(N.Call(buffer,"IsValid")) &&
                N.Int(N.Call(buffer,"get_count"))==cells && N.Int(N.Call(buffer,"get_stride"))==4;
        }

        void Guard()
        {
            GuardSystem();
            if(history.Value==live.Value || !Valid(history.Value,"StaticFogComputeBuffer") ||
                !Valid(live.Value,"DynamicFogComputeBuffer"))
                throw new InvalidOperationException("Invalid native fog buffer");
        }

        void Begin(int offset,int count)
        {
            if(offset<0 || count<=0 || count>cells || offset>cells-count)
                throw new InvalidOperationException("Invalid native fog grid");
            Guard();
            FrozenVisibility.Complete(cells,Guard);
        }

        void Upload(int offset,int[] explored,int[] visible,bool refresh)
        {
            if(explored==null || visible==null || explored.Length!=visible.Length)
                throw new InvalidOperationException("Invalid native fog grid");
            int count=visible.Length;
            Begin(offset,count);
            using(var a=FrozenVisibility.Slice("FogMapStatic",cells,offset,count))
            using(var b=FrozenVisibility.Slice("FogMapDynamic",cells,offset,count))
            using(var x=N.FogValues(explored))
            using(var y=N.FogValues(visible))
            {
                Guard();
                N.WriteFog(a.Value,history.Value,x.Value,offset,count);
                Guard();
                N.WriteFog(b.Value,live.Value,y.Value,offset,count);
                Guard();
            }
            if(refresh)
            {
                N.Call(system.Value,"RefreshFogOfWarRenderFeature");
                Guard();
            }
        }

        internal void ApplyInitial(int[] explored,int[] visible)
        {
            if(initialized || explored==null || explored.Length!=cells)
                throw new InvalidOperationException("Invalid native fog grid");
            Upload(0,explored,visible,true);
            initialized=true;
        }

        public void PresentVisibility(FogRecord region,bool verifyRenderer)
        {
            if(!initialized || region==null || region.TotalCells!=cells)
                throw new InvalidOperationException("Invalid native fog grid");
            Upload(region.Offset,region.Explored,region.Visible,verifyRenderer);
        }

        public void ReadVisibility(int offset,int count,out IReadOnlyList<int> explored,out IReadOnlyList<int> visible)
        {
            if(!initialized)throw new InvalidOperationException("Invalid native fog grid");
            Begin(offset,count);
            explored=FrozenVisibility.Layer("FogMapStatic",cells,offset,count);
            visible=FrozenVisibility.Layer("FogMapDynamic",cells,offset,count);
            Guard();
        }

        public void Dispose()
        {
            if(closed)return;
            closed=true;
            if(live!=null)live.Dispose();
            if(history!=null)history.Dispose();
            if(system!=null)system.Dispose();
        }
    }
}
