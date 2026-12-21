using System;
using System.Collections.Generic;
using Components;
using Components.RawComponents;
using Components.SystemStateComponents;
using Components.Structs;
using Systems.GameStateSystems;
using Systems.InputSystems;
using Systems.InputSystems.PlayerActionGroups;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;
using Utility.EnumsStorage;

namespace DnoCoop.GameAdapter
{
    // DrawMesh only: never add orders, damage, skills or simulation components.
    public sealed class TacticalPresentation : IDisposable
    {
        static readonly Dictionary<World, TacticalPresentation> views = new Dictionary<World, TacticalPresentation>();
        readonly Mesh ring; readonly Material material;
        readonly Vector3[] marks = new Vector3[6]; readonly float[] expires = new float[6];
        readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        static readonly Color[] colors = { new Color(1,.8f,.15f), new Color(.2f,.85f,1), new Color(.9f,.4f,1), new Color(.35f,1,.4f), new Color(1,.4f,.2f), new Color(1,.65f,.85f) };
        static bool warned;
        TacticalPresentation(World w)
        {
            material = new Material(Shader.Find("Sprites/Default")) { renderQueue = 3100 };
            ring = new Mesh { name = "DNO-Coop tactical ring" };
            var vertices = new Vector3[128]; var triangles = new int[384];
            for (int i=0;i<64;i++) {
                float a = i * Mathf.PI * 2 / 64; var v = new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                vertices[i*2] = v; vertices[i*2+1] = v*.98f;
                int p=i*6, n=(i+1)%64*2; triangles[p]=i*2;triangles[p+1]=n;triangles[p+2]=i*2+1;
                triangles[p+3]=i*2+1;triangles[p+4]=n;triangles[p+5]=n+1;
            }
            ring.vertices=vertices;ring.triangles=triangles;ring.RecalculateBounds();
        }
        static TacticalPresentation Get(World world)
        { TacticalPresentation v; if (!views.TryGetValue(world,out v)) views.Add(world,v=new TacticalPresentation(world)); return v; }
        public static float HalfSize() { return GameState.CommonState.playableMapCellSize * GameState.CommonState.cellSize * .5f; }
        public static bool ReadPoint(out float x, out float z)
        {
            var state=PlayerInputSystem.PlayerInputState; x=state.groundPosition.x;z=state.groundPosition.y;
            var events=UnityEngine.EventSystems.EventSystem.current;
            var focus=events==null?null:events.currentSelectedGameObject;
            bool typing=focus!=null && (focus.GetComponent<UnityEngine.UI.InputField>()!=null || focus.GetComponent<TMPro.TMP_InputField>()!=null);
            return Input.GetKeyDown(KeyCode.J) && !state.isOverGui && !state.isOverMinimap && state.isInsidePlayableWorld && !typing && GUIUtility.keyboardControl == 0;
        }
        public static void Ping(World world, byte player, float x, float z)
        {
            if (world==null || !world.IsCreated || player>=6) return;
            try { var v=Get(world);v.marks[player]=new Vector3(x,.35f,z);v.expires[player]=Time.realtimeSinceStartup+6; }
            catch(Exception e) { Warn(e); }
        }
        public static void ClearPings(World world)
        { TacticalPresentation v;if(world!=null && views.TryGetValue(world,out v)) Array.Clear(v.expires,0,6); }
        public static void Draw(World world, bool guest)
        {
            if(world==null || !world.IsCreated) return;
            try { Get(world).Render(guest); } catch(Exception e) { Warn(e); }
        }
        static void Warn(Exception e) { if(!warned) {warned=true;Debug.LogWarning("[DnoCoop tactical] "+e);} }
        void Circle(Vector3 point,float radius,Color color)
        {
            if(!(radius>0) || radius>10000 || float.IsNaN(radius))return;
            properties.SetColor("_Color",color);
            Graphics.DrawMesh(ring,Matrix4x4.TRS(point,Quaternion.identity,new Vector3(radius,1,radius)),material,0,null,0,properties,ShadowCastingMode.Off,false);
        }
        // Selection ranges are drawn by the original AttackRangeDrawSystem.
        // It owns native materials, single-selection rules, settings and skill ranges.
        // Tactical rendering is now reserved exclusively for multiplayer J markers.
        void Render(bool guest)
        {
            float now=Time.realtimeSinceStartup;
            for(int i=0;i<6;i++) if(expires[i]>now) {
                float pulse=3f+Mathf.Repeat(now*2,1)*2.8f;var color=colors[i];color.a=Math.Min(1,expires[i]-now);
                Circle(marks[i],pulse,color);Circle(marks[i],1.4f,color);
                // Stacked rings form a small beacon, visible above low vegetation.
                Circle(marks[i]+Vector3.up*3,.9f,color);Circle(marks[i]+Vector3.up*6,.6f,color);Circle(marks[i]+Vector3.up*9,.35f,color);
            }
        }
        public static void Release(World world)
        { TacticalPresentation v;if(world!=null && views.TryGetValue(world,out v)) { views.Remove(world);v.Dispose(); } }
        public void Dispose() { UnityEngine.Object.Destroy(ring);UnityEngine.Object.Destroy(material); }
        public static bool OfferDisband(int count,int eligible,bool onlyUnits) { return count>1 && eligible>0 && onlyUnits; }
        public static void UnitActions(World world)
        {
            try {
                var m=world.EntityManager;
                if(GameState.PlayerActionState.IsAvailable(PlayerActionType.DismissUnit))return;
                using(var query=m.CreateEntityQuery(ComponentType.ReadOnly<Selected>()))
                using(var selected=query.ToEntityArray(Allocator.TempJob)) {
                    int eligible=0;bool onlyUnits=true;var price=new PriceBaseData();
                    foreach(var e in selected) {
                        if(!m.HasComponent<Unit>(e)||m.HasComponent<Enemy>(e)||m.HasComponent<BuildingBase>(e)){onlyUnits=false;break;}
                        if(!m.HasComponent<Citizen>(e)||!m.HasComponent<UnitBase>(e)||m.HasComponent<Summoned>(e)||m.HasComponent<Dead>(e)||m.HasComponent<DelayedDestroy>(e)||m.HasComponent<Exploded>(e)||m.GetComponentData<UnitBase>(e).GetData().disbandDisabled)continue;
                        eligible++;
                        if(GameState.IsUndead && m.HasComponent<PriceBase>(e)) {var p=m.GetComponentData<PriceBase>(e).Value();price.allowancePrice+=p.allowancePrice;price.spreaderPrice+=p.spreaderPrice;}
                        else price.peoplePrice+=1+(m.HasComponent<GhostCitizenReference>(e)?m.GetBuffer<GhostCitizenReference>(e).Length:0);
                    }
                    if(!OfferDisband(selected.Length,eligible,onlyUnits))return;
                    GameState.SelectedUnitsState.disbandPrice=price;
                    GameState.PlayerActionState.AddAvailable(PlayerActionType.DismissUnit);
                    GameState.UpdateFlag|=GameStateUpdateFlag.SelectedData;
                }
            }catch(Exception e){Warn(e);}
        }
    }
}
