using System;
using System.Collections;
using System.Collections.Generic;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // FogSender owns the scan cursor and wire versions. Lend it page-backed
    // lists for one synchronous scan only. Never retain a NativeArray view.
    internal sealed class NativeFogSource : IDisposable
    {
        internal const int PageCells=FogRecord.CellsPerRegion*512;
        readonly NativeWorldBinding binding;
        readonly Action check;
        readonly int cells;
        readonly Grid explored,visible;
        N.FogPage full,tail;
        bool active,closed;

        sealed class Grid : IReadOnlyList<int>
        {
            readonly NativeFogSource source;
            readonly string field;
            int[] data,last,page;
            int start;

            internal Grid(NativeFogSource source,string field)
            {
                this.source=source;
                this.field=field;
            }
            internal void Invalidate(){page=null;}
            public int Count {get{return source.cells;}}
            public int this[int index]
            {
                get
                {
                    if(!source.active || index<0 || index>=Count)
                        throw new InvalidOperationException("Invalid native fog grid");
                    if(page==null || index<start || index-start>=page.Length)
                    {
                        int offset=index/PageCells*PageCells;
                        int n=Math.Min(PageCells,Count-offset);
                        if(n==PageCells){if(data==null)data=new int[n];}
                        else if(last==null)last=new int[n];
                        int[] target=n==PageCells?data:last;
                        source.Read(field,offset,target);
                        start=offset;
                        page=target;
                    }
                    return page[index-start];
                }
            }
            public IEnumerator<int> GetEnumerator(){for(int i=0;i<Count;i++)yield return this[i];}
            IEnumerator IEnumerable.GetEnumerator(){return GetEnumerator();}
        }

        internal NativeFogSource(NativeWorldBinding binding,int cells,Action check)
        {
            if(binding==null || cells<1 || cells>4194304 || check==null)
                throw new InvalidOperationException("Invalid native fog grid");
            this.binding=binding;
            this.check=check;
            this.cells=cells;
            explored=new Grid(this,"FogMapStatic");
            visible=new Grid(this,"FogMapDynamic");
            N.ExactMethod(N.Class("Unity.Entities.World"),"GetExistingSystemManaged",false,
                "Unity.Entities.ComponentSystemBase","System.Type");
            N.ExactMethod(N.Class(FrozenVisibility.Fog),"get_World",false,"Unity.Entities.World");
        }

        void Guard()
        {
            check();
            if(closed || !active || !binding.Matches())throw new InvalidOperationException("Host fog system changed");
            const string fog=FrozenVisibility.Fog;
            P world=binding.Root.Value;
            P system=N.ExactObject(N.Call(world,"GetExistingSystemManaged",N.TypeOf(fog)),N.Class(fog));
            if(N.Call(system,"get_World")!=world)throw new InvalidOperationException("Host fog system changed");
        }

        void Read(string field,int offset,int[] page)
        {
            Guard();
            using(var slice=FrozenVisibility.Slice(field,cells,offset,page.Length))
            {
                if(page.Length==PageCells)
                {
                    if(full==null)full=new N.FogPage(slice.Value,page.Length);
                    full.Read(slice.Value,page);
                }
                else
                {
                    if(tail==null)tail=new N.FogPage(slice.Value,page.Length);
                    tail.Read(slice.Value,page);
                }
            }
            Guard();
        }

        internal IReadOnlyList<FogRecord> Capture(FogSender sender,int credits)
        {
            if(closed || active || sender==null || sender.TotalCells!=cells || credits<=0)
                throw new InvalidOperationException("Invalid native fog grid");
            active=true;
            try
            {
                FrozenVisibility.Complete(cells,Guard);
                var regions=sender.Capture(explored,visible,credits);
                Guard();
                return regions;
            }
            finally
            {
                explored.Invalidate();
                visible.Invalidate();
                active=false;
            }
        }

        public void Dispose()
        {
            if(closed)return;
            closed=true;
            if(full!=null)full.Dispose();
            if(tail!=null)tail.Dispose();
        }
    }
}
