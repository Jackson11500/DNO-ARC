using System;
using System.Collections.Generic;
using DnoCoop.Core;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class BattleUnits
    {
        internal ulong TowerHolder(ITownWorld map,GarrisonTower tower,ulong token)
        {
            return battle.TowerHolder(map,tower,token,UnitGeneration);
        }

        internal void VerifyOccupant(GarrisonUnit unit,ulong holder)
        {
            battle.VerifyOccupant(unit,UnitGeneration(unit.Id),holder);
        }
    }

    internal sealed partial class NativeBattle
    {
        const string TowerToPlace="Components.TowerPlaceReference",PlaceToTower="Components.PlaceTowerReference",
            PlaceInfo="Components.PlaceElementsMetadata",Place="Components.PlaceElement",
            UnitSize="Utility.EnumsStorage.UnitTowerSize",SeatError="Tower entity mismatch";
        NativeReadBuffer places;
        NativeComponents seats;

        static void SeatCheck(bool ok)
        {
            if(!ok)throw new InvalidOperationException(SeatError);
        }

        void PrepareSeats()
        {
            if(seats!=null)return;
            SeatCheck(N.FieldShape(TowerToPlace,"Value")==Entity && N.FieldShape(PlaceToTower,"Value")==Entity &&
                N.FieldShape(PlaceInfo,"UnitTowerSize")==UnitSize && N.FieldShape(UnitSize,"value__")=="System.Byte" &&
                N.FieldShape(PlaceInfo,"UnitOnTowerCount")=="System.Int32" &&
                N.FieldShape(Place,"Unit")==Entity && N.FieldShape(Place,"Place")==Vector &&
                N.FieldShape(Tower,"PlacesHolder")==Entity && N.FieldShape(Tower,"PositionIndex")=="System.Int32");
            seats=new NativeComponents(new[]{BuildingBase,TowerToPlace,PlaceToTower,PlaceInfo,Place,Parent,Prefab});
        }

        internal ulong TowerHolder(ITownWorld map,GarrisonTower tower,ulong token,Func<ulong,ulong> generation)
        {
            check();
            SeatCheck(host && !disposed && token!=0);
            PrepareSeats();
            P owner=currentWorld();
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
            using(var copy=map.ReadBuildingEntity(tower.Id,token))
            {
                SeatCheck(copy!=null);
                P m=manager.Value,e=N.ExactObject(copy.Value,N.Class(Entity));
                int version=N.Int(N.ValueCall(m,"get_Version"));
                Action bound=delegate {
                    check();
                    SeatCheck(!disposed && currentWorld()==owner && map.BuildingToken(tower.Id,0)==token &&
                        N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==owner &&
                        N.ValueCall(m,"get_World")==owner && N.Int(N.ValueCall(m,"get_Version"))==version &&
                        N.ReadUInt64(N.Field(e,"m_RawData"))==token && N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))));
                };
                bound();
                SeatCheck(seats.Has(m,e,BuildingBase) && !seats.Has(m,e,Parent) && !seats.Has(m,e,Prefab) &&
                    seats.Has(m,e,TowerToPlace));
                using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
                using(var forward=seats.Read(debug.Value,e,TowerToPlace,SeatError))
                using(var holder=Field(forward.Value,"Value",Entity))
                {
                    P h=holder.Value;
                    ulong handle=N.ReadUInt64(N.Field(h,"m_RawData"));
                    Action current=delegate {
                        bound();
                        SeatCheck(handle!=0 && handle!=token && N.ReadUInt64(N.Field(h,"m_RawData"))==handle &&
                            N.Bool(N.ValueCall(m,"Exists",N.Unbox(h))));
                    };
                    current();
                    SeatCheck(!seats.Has(m,h,Prefab) && seats.Has(m,h,PlaceToTower) &&
                        seats.Has(m,h,PlaceInfo) && seats.Has(m,h,Place));
                    int expected;
                    using(var back=seats.Read(debug.Value,h,PlaceToTower,SeatError))
                    using(var building=Field(back.Value,"Value",Entity))
                    using(var info=seats.Read(debug.Value,h,PlaceInfo,SeatError))
                    using(var size=Field(info.Value,"UnitTowerSize",UnitSize))
                    {
                        SeatCheck(N.ReadUInt64(N.Field(building.Value,"m_RawData"))==token &&
                            N.ComponentByte(N.Field(size.Value,"value__"))==tower.Size);
                        expected=N.Int(N.ExactObject(N.Field(info.Value,"UnitOnTowerCount"),N.Class("System.Int32")));
                        SeatCheck(expected>=0 && expected<=tower.Slots.Length);
                    }
                    if(places==null)places=new NativeReadBuffer(Place);
                    int index=0,count=0;
                    int total=places.Read(m,h,tower.Slots.Length,current,box=>{
                        var slot=tower.Slots[index++];
                        using(var unit=Field(box,"Unit",Entity))
                        using(var point=Field(box,"Place",Vector))
                        {
                            ulong raw=N.ReadUInt64(N.Field(unit.Value,"m_RawData"));
                            SeatCheck(slot.Unit==0?raw==0:raw!=0 && raw==generation(slot.Unit) &&
                                N.Bool(N.ValueCall(m,"Exists",N.Unbox(unit.Value))));
                            SeatCheck(Read(point.Value,"x")==slot.X && Read(point.Value,"y")==slot.Y &&
                                Read(point.Value,"z")==slot.Z);
                            if(raw!=0)++count;
                        }
                    });
                    SeatCheck(total==tower.Slots.Length && count==expected);
                    return handle;
                }
            }
        }

        internal void VerifyOccupant(GarrisonUnit unit,ulong token,ulong holder)
        {
            check();
            SeatCheck(host && !disposed && token!=0);
            using(var actor=new Actor(this,unit.Id,token))
            {
                SeatCheck(actor.Exists && !actor.Has(Enemy) && actor.Has(Tower)==(unit.Tower!=0));
                if(unit.Tower!=0)
                using(var seat=actor.Copy(Tower))
                using(var place=Field(seat.Value,"PlacesHolder",Entity))
                    SeatCheck(holder!=0 && N.ReadUInt64(N.Field(place.Value,"m_RawData"))==holder &&
                        N.Int(N.ExactObject(N.Field(seat.Value,"PositionIndex"),N.Class("System.Int32")))==unit.Slot);
                SeatCheck(actor.Current());
            }
            check();
        }
    }
}
