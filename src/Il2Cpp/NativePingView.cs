using System;
using DnoCoop.Runtime;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // A screen-space layer owned entirely by this session. No camera or
    // HUD components are modified. No raycaster or input handler is added.
    internal sealed class NativePingView : IDisposable
    {
        static readonly float[,] colors={
            {1,.8f,.15f},{.2f,.85f,1},{.9f,.4f,1},{.35f,1,.4f},{1,.4f,.2f},{1,.65f,.85f}
        };
        sealed class Glyph
        {
            internal N.Ref root,rect;
            internal N.Ref[] strokes=new N.Ref[6];
            internal bool visible;
        }

        N.Ref layer;
        readonly Glyph[] glyphs=new Glyph[6];

        static P Add(P go,string type)
        {
            return N.Need(N.Call(go,"AddComponent",N.TypeOf(type)),type);
        }

        static void Anchor(P rect,float x,float y)
        {
            N.Pair(rect,"set_anchorMin",x,y);
            N.Pair(rect,"set_anchorMax",x,y);
        }

        static void Stroke(Glyph g,int index,float x,float y,float w,float h)
        {
            P go=N.NewObject("Mark");
            try
            {
                P rect=Add(go,"UnityEngine.RectTransform");
                N.Parent(rect,g.rect.Value);
                Anchor(rect,.5f,.5f);
                N.Pair(rect,"set_offsetMin",x-w*.5f,y-h*.5f);
                N.Pair(rect,"set_offsetMax",x+w*.5f,y+h*.5f);
                var image=g.strokes[index]=new N.Ref(Add(go,"UnityEngine.UI.Image"));
                N.SetInt(image.Value,"set_raycastTarget",0);
            }
            catch { Destroy(go);throw; }
        }

        Glyph Create(int slot)
        {
            if(layer==null)
            {
                layer=new N.Ref(N.NewObject("DNO-ARC team marks"));
                N.SetInt(layer.Value,"SetActive",0);
                Add(layer.Value,"UnityEngine.RectTransform");
                P canvas=Add(layer.Value,"UnityEngine.Canvas");
                if(N.Int(N.Call(canvas,"get_renderMode"))!=0)
                    throw new InvalidOperationException("Expected an overlay canvas");
                N.SetInt(canvas,"set_sortingOrder",10);
                N.SetInt(layer.Value,"SetActive",1);
            }
            var g=glyphs[slot]=new Glyph();
            g.root=new N.Ref(N.NewObject("Player mark "+(slot+1)));
            N.SetInt(g.root.Value,"SetActive",0);
            g.rect=new N.Ref(Add(g.root.Value,"UnityEngine.RectTransform"));
            N.Parent(g.rect.Value,N.Call(layer.Value,"get_transform"));
            // Leave the exact ground intersection unobscured.
            Stroke(g,0,-12,0,9,3);Stroke(g,1,12,0,9,3);
            Stroke(g,2,0,-12,3,9);Stroke(g,3,0,12,3,9);
            Stroke(g,4,0,28,7,7);Stroke(g,5,0,47,7,21);
            return g;
        }

        static float Read(P vector,string member)
        {
            return N.Float(N.ExactObject(N.Field(vector,member),N.Class("System.Single")));
        }

        internal unsafe void Show(PingWire.Mark mark,double left)
        {
            int i=mark.Player;
            P camera=N.Static("UnityEngine.Camera","get_main");
            if(!N.Alive(camera)){Hide(i);return;}
            float* xyz=stackalloc float[3];
            xyz[0]=mark.X;xyz[1]=.35f;xyz[2]=mark.Z;
            int w=N.Int(N.Static("UnityEngine.Screen","get_width"));
            int h=N.Int(N.Static("UnityEngine.Screen","get_height"));
            float x,y,z;
            using(var screen=new N.Ref(N.ExactObject(N.Call(camera,"WorldToScreenPoint",(P)xyz),N.Class("UnityEngine.Vector3"))))
            {
                x=Read(screen.Value,"x");y=Read(screen.Value,"y");z=Read(screen.Value,"z");
            }
            if(!(z>0 && w>0 && h>0 && x>=0 && x<=w && y>=0 && y<=h))
            {Hide(i);return;}
            var glyph=glyphs[i]??Create(i);
            P rect=glyph.rect.Value;
            Anchor(rect,x/w,y/h);
            N.Pair(rect,"set_offsetMin",0,0);
            N.Pair(rect,"set_offsetMax",0,0);
            float alpha=(float)(Math.Min(1,left)*(.84+.16*Math.Cos(left*4*Math.PI)));
            foreach(var part in glyph.strokes)N.Color(part.Value,colors[i,0],colors[i,1],colors[i,2],alpha);
            if(!glyph.visible)N.SetInt(glyph.root.Value,"SetActive",1);
            glyph.visible=true;
        }

        internal void Hide(int i)
        {
            var g=glyphs[i];
            if(g==null || !g.visible)return;
            N.SetInt(g.root.Value,"SetActive",0);
            g.visible=false;
        }

        static void Destroy(P go)
        {
            try
            {
                if(!N.Alive(go))return;
                N.SetInt(go,"SetActive",0);
                N.Static("UnityEngine.Object","Destroy",go);
            }
            catch(Exception) { /* A destroyed Unity scene can already own cleanup. */ }
        }

        public void Dispose()
        {
            for(int i=0;i<glyphs.Length;i++)
            {
                var g=glyphs[i];
                if(g==null)continue;
                glyphs[i]=null;
                if(g.root!=null){Destroy(g.root.Value);g.root.Dispose();}
                if(g.rect!=null)g.rect.Dispose();
                foreach(var stroke in g.strokes)if(stroke!=null)stroke.Dispose();
            }
            if(layer!=null){Destroy(layer.Value);layer.Dispose();layer=null;}
        }
    }
}
