using System;
using DnoCoop.Core;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class BattleUnits
    {
        internal void VerifyWall(ITownWorld map,ulong id,ulong token,int expected,Action<ulong,ulong,ulong> read)
        {
            battle.VerifyWall(map,id,token,expected,read);
        }
    }

    internal sealed partial class NativeBattle
    {
        const string WallGroup="Components.WallMergeGroup";
        NativeReadBuffer wallBuffer;
        NativeComponents wallTypes;

        static void WallIdentity(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Wall entity mismatch");
        }

        static ulong WallReference(P manager,P item,string name,bool optional)
        {
            using(var value=Field(item,name,Entity))
            {
                ulong token=N.ReadUInt64(N.Field(value.Value,"m_RawData"));
                WallIdentity(token==0?optional:N.Bool(N.ValueCall(manager,"Exists",N.Unbox(value.Value))));
                return token;
            }
        }

        // Read both endpoint buffers on the host. A replica must never
        // need the construction jobs or their live merge components.
        internal void VerifyWall(ITownWorld map,ulong id,ulong token,int expected,Action<ulong,ulong,ulong> read)
        {
            check();
            WallIdentity(host && !disposed && id!=0 && token!=0 && expected>=0 &&
                expected<=WallLinkRecord.MaxLinksPerBuilding);
            if(wallTypes==null)
            {
                foreach(string field in new[]{"TargetEntity","MergeEntity","AdditionalMergeEntity"})
                    WallIdentity(N.FieldShape(WallGroup,field)==Entity);
                wallTypes=new NativeComponents(new[]{WallGroup,BuildingBase,Prefab,Parent});
            }
            P owner=currentWorld();
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
            using(var copy=map.ReadBuildingEntity(id,token))
            {
                WallIdentity(copy!=null);
                P m=manager.Value,e=N.ExactObject(copy.Value,N.Class(Entity));
                int version=N.Int(N.ValueCall(m,"get_Version"));
                Action guard=delegate {
                    check();
                    WallIdentity(!disposed && currentWorld()==owner && map.BuildingToken(id,0)==token &&
                        N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==owner &&
                        N.ValueCall(m,"get_World")==owner && N.Int(N.ValueCall(m,"get_Version"))==version &&
                        N.ReadUInt64(N.Field(e,"m_RawData"))==token && N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))));
                };
                guard();
                WallIdentity(wallTypes.Has(m,e,BuildingBase) && !wallTypes.Has(m,e,Parent) && !wallTypes.Has(m,e,Prefab));
                if(wallTypes.Has(m,e,WallGroup))
                {
                    if(wallBuffer==null)wallBuffer=new NativeReadBuffer(WallGroup);
                    int count=wallBuffer.Read(m,e,WallLinkRecord.MaxLinksPerBuilding,guard,item=>{
                        ulong target=WallReference(m,item,"TargetEntity",false);
                        ulong primary=WallReference(m,item,"MergeEntity",false);
                        ulong secondary=WallReference(m,item,"AdditionalMergeEntity",true);
                        WallIdentity(target!=token && primary!=target && primary!=token &&
                            secondary!=primary && secondary!=target && secondary!=token);
                        read(target,primary,secondary);
                    });
                    WallIdentity(count==expected);
                }
                else WallIdentity(expected==0);
                guard();
            }
        }
    }
}
