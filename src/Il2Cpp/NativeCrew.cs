using System;
using System.Collections.Generic;
using DnoCoop.Core;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class NativeBattle
    {
        const string GhostCitizen="Components.RawComponents.GhostCitizen";
        const string CrewError="Native crew changed";

        static void CheckCrew(bool valid)
        {
            if(!valid)throw new InvalidOperationException(CrewError);
        }

        // Read existing citizens through the local index, not a second
        // lookup by prefab. Never invent a GhostCitizen to repair a mismatch.
        void VerifyCrew(List<SpawnRecord> passengers,Actor vehicle,ulong holder,HashSet<ulong> losses=null)
        {
            check();
            CheckCrew(host && !disposed && opening!=null && passengers.Count>=1 && passengers.Count<=7);
            bool released=vehicle==null;
            P root=currentWorld();
            using(var manager=new N.Ref(N.ExactObject(N.Call(root,"get_EntityManager"),N.Class(Manager))))
            using(var debug=new N.Ref(N.ExactObject(N.ValueCall(manager.Value,"get_Debug"),N.Class(Debug))))
            using(var types=new NativeComponents(new[]{Citizen,BuildingId,Prefab,Enemy,GhostCitizen,Dead,Dying}))
            {
                P m=manager.Value;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                Action guard=delegate {
                    check();
                    CheckCrew(!disposed && root==currentWorld() && N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==root &&
                        N.ValueCall(m,"get_World")==root && N.Int(N.ValueCall(m,"get_Version"))==version &&
                        (released || vehicle.Current()));
                };
                guard();
                if(losses!=null)
                {
                    // A missing network binding alone is not proof of death.
                    using(var original=opening.Find(passengers[0].CrewOwner,holder,"units"))
                    {
                        CheckCrew(original!=null && N.ReadUInt64(N.Field(original.Value,"m_RawData"))==holder &&
                            (!N.Bool(N.ValueCall(m,"Exists",N.Unbox(original.Value))) || types.Has(m,original.Value,Dead)));
                        guard();
                    }
                }
                var expected=new HashSet<ulong>();
                foreach(var passenger in passengers)
                {
                    ulong token;
                    using(var citizen=opening.Citizen(passenger.State.Id,out token))
                    {
                        guard();
                        P e=citizen.Value;
                        CheckCrew(token!=holder && expected.Add(token) && N.ReadUInt64(N.Field(e,"m_RawData"))==token);
                        bool exists=N.Bool(N.ValueCall(m,"Exists",N.Unbox(e)));
                        if(losses!=null && losses.Contains(passenger.State.Id))
                        {
                            CheckCrew(!exists || types.Has(m,e,Dead));
                            guard();
                            continue;
                        }
                        CheckCrew(exists && types.Has(m,e,Citizen) &&
                            !types.Has(m,e,Prefab) && !types.Has(m,e,Enemy) && !types.Has(m,e,Dead) &&
                            !types.Has(m,e,Dying) && types.Has(m,e,GhostCitizen)!=released && types.Has(m,e,BuildingId));
                        using(var identity=types.Read(debug.Value,e,BuildingId,CrewError))
                            CheckCrew(N.Int(N.ExactObject(N.Field(identity.Value,"value"),N.Class("System.Int32")))==passenger.ObjectId);
                        if(!released)
                        {
                            using(var membership=types.Read(debug.Value,e,GhostCitizen,CrewError))
                            using(var owner=Field(membership.Value,"rootUnit",Entity))
                                CheckCrew(N.ReadUInt64(N.Field(owner.Value,"m_RawData"))==holder);
                        }
                        guard();
                    }
                }
                if(released)return;
                using(var reader=new NativeReadBuffer(Crew))
                    reader.Read(m,vehicle.Value,7,guard,entry=>{
                        using(var member=Field(entry,"ghost",Entity))
                            CheckCrew(expected.Remove(N.ReadUInt64(N.Field(member.Value,"m_RawData"))));
                    });
                CheckCrew(expected.Count==0);
                guard();
            }
        }

        internal void VerifyReleased(List<SpawnRecord> passengers,ulong token,HashSet<ulong> losses=null)
        {
            VerifyCrew(passengers,null,token,losses);
        }
    }
}
