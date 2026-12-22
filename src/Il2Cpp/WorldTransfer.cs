using System;
using System.Collections.Generic;
using System.IO;

namespace DnoCoop.Il2Cpp
{
    // Independent precondition on both ends. This cannot replace the
    // verified reader, native materializer, file hashes or replica isolation.
    internal static class WorldTransfer
    {
        // Key 13 stores a ground-plane float2, not a unit's float3. Elevation
        // is supplied by the terrain and is deliberately never guessed here.
        internal struct Building
        {
            internal readonly int Id,Prefab;
            internal readonly float X,Z,Health;
            internal readonly byte Orientation;

            internal Building(int id,int prefab,float x,float z,float health,int orientation)
            {
                if(id<=0 || prefab<=0 || Math.Abs(x)>10000 || Math.Abs(z)>10000 || health<0 ||
                    orientation<0 || orientation>3)
                    throw new InvalidDataException("Invalid frozen building");
                Id=id;Prefab=prefab;X=x;Z=z;Health=health;Orientation=(byte)orientation;
            }
        }

        // Key 35 contains two ground-plane poses, no network model ids.
        // Link identity comes from the two building references.
        internal struct Wall
        {
            internal int A,B,Orientation,ExtraOrientation;
            internal float X,Z,ExtraX,ExtraZ;
            internal bool Extra;
            internal ulong Key {get{return (ulong)Math.Min(A,B)<<32 | (uint)Math.Max(A,B);}}
        }

        // v112 key 50, Utility.UnitQueueCommandItem. These are plain
        // values only. Never execute a checkpoint as a new player order.
        internal struct Order
        {
            internal int Group,Target,Kind,Skill;
            internal float X,Z,DirectionX,DirectionZ;
        }

        // Both peers use the same closed v112 projection. Building the table
        // first allows forward references without keeping a second graph.
        static NativeSaveFacts Inspect(byte[] plain,int[] explored,Action<int,float,float,float,float> unit=null,
            Action<Building> building=null,Action<int,Order[]> orders=null,Action<Wall> wall=null,Action<float> elapsed=null,
            Action<int,int> crewOwner=null)
        {
            WorldSchemaCheck.Verify(plain);
            var facts=WorldDirectory.ReadPlain(plain);
            new Links(facts,unit,building,orders,wall,crewOwner).Validate(plain,explored,elapsed);
            return facts;
        }

        internal static void Check(byte[] frame, NativeSaveFacts expected,Action<int,Order[]> orders=null)
        {
            if (expected == null) throw new InvalidDataException("Missing expected world identity");
            byte[] plain = WorldEnvelope.Unpack(frame);
            if (!expected.Same(Inspect(plain,null,null,null,orders)))
                throw new InvalidDataException("World identity does not match the captured directory");
        }

        static byte[] Unpack(Stream input)
        {
            if (input == null || !input.CanRead || input.CanWrite || !input.CanSeek ||
                input.Position != 0)
                throw new InvalidDataException("Expected the original read-only world");
            long size = input.Length;
            if (size <= 0 || size > WorldPackLimits.MaxBytes)
                throw new InvalidDataException("Invalid world transfer size");
            byte[] frame = new byte[(int)size];
            int at = 0;
            while (at < frame.Length)
            {
                int n = input.Read(frame,at,frame.Length-at);
                if (n <= 0 || n > frame.Length-at)
                    throw new InvalidDataException("Incomplete world transfer");
                at += n;
            }
            if (input.Position != size || input.Length != size)
                throw new InvalidDataException("World changed during preflight");
            return WorldEnvelope.Unpack(frame);
        }

        internal static NativeSaveFacts Read(Stream input)
        {
            byte[] plain;
            return Read(input,out plain);
        }

        internal static NativeSaveFacts Read(Stream input,out byte[] plain,int[] explored=null,
            Action<int,float,float,float,float> unit=null,Action<Building> building=null,Action<int,Order[]> orders=null,Action<Wall> wall=null,Action<float> elapsed=null,
            Action<int,int> crewOwner=null)
        {
            plain=Unpack(input);
            return Inspect(plain,explored,unit,building,orders,wall,elapsed,crewOwner);
        }

        internal static byte[] VerifiedPlain(Stream input,NativeSaveFacts expected,int[] explored)
        {
            if(expected==null)throw new InvalidDataException("Missing expected world identity");
            byte[] plain=Unpack(input);
            if(!expected.Same(Inspect(plain,explored)))
                throw new InvalidDataException("World identity does not match the captured directory");
            return plain;
        }

        internal static void Check(Stream input, NativeSaveFacts expected)
        {
            VerifiedPlain(input,expected,null);
            input.Position = 0;
        }

        sealed class Links
        {
            readonly NativeSaveFacts facts;
            readonly HashSet<int> queues=new HashSet<int>(), overrides=new HashSet<int>(), crew=new HashSet<int>();
            readonly Dictionary<int,int> counts=new Dictionary<int,int>();
            WorldPackLimits.Scanner input;

            readonly Action<int,float,float,float,float> unit;
            readonly Action<Building> building;
            readonly Action<int,Order[]> orders;
            readonly Action<Wall> wall;
            readonly Action<int,int> crewOwner;
            readonly HashSet<ulong> edges=new HashSet<ulong>();
            int orderCount;
            internal Links(NativeSaveFacts facts,Action<int,float,float,float,float> unit,Action<Building> building,
                Action<int,Order[]> orders,Action<Wall> wall,Action<int,int> crewOwner)
            {this.facts=facts;this.unit=unit;this.building=building;this.orders=orders;this.wall=wall;this.crewOwner=crewOwner;}

            static void Require(bool ok)
            {
                if(!ok)throw new InvalidDataException("Invalid binary world reference");
            }

            NativeSaveFacts.Entity Lookup(int id,string kind,string other=null)
            {
                NativeSaveFacts.Entity e;
                if(!facts.References.TryGetValue(id,out e) || (e.Kind!=kind && e.Kind!=other))
                    throw new InvalidDataException("Missing or mistyped binary world reference");
                return e;
            }

            void Crew(int holder,int member)
            {
                var owner=Lookup(holder,"units","buildings");
                var passenger=Lookup(member,"units","citizens");
                Require(holder!=member && crew.Add(member));
                if(owner.Kind!="units")return;
                int n;
                counts.TryGetValue(holder,out n);
                Require(n<7 && (passenger.Kind!="citizens" || (passenger.IsGhostCitizen==true &&
                    (passenger.RootUnitId<=0 || passenger.RootUnitId==holder))));
                counts[holder]=n+1;
                if(crewOwner!=null)crewOwner(holder,member);
            }

            bool RotationPresent()
            {
                Require(input.ArrayLength(4,4)==4);
                bool present=false;
                for(int i=0;i<4;i++)present|=input.Single(5)!=0;
                return present;
            }

            void ReadWall()
            {
                Require(input.ArrayLength(4,2)==2);
                var value=new Wall{X=input.Single(5),Z=input.Single(5)};
                RotationPresent();
                Require(input.ArrayLength(4,2)==2);
                value.ExtraX=input.Single(5);
                value.ExtraZ=input.Single(5);
                bool rotated=RotationPresent();
                value.A=Lookup(input.Integer(4),"buildings").ReferenceId;
                value.B=Lookup(input.Integer(4),"buildings").ReferenceId;
                value.Orientation=input.Integer(4);
                value.ExtraOrientation=input.Integer(4);
                value.Extra=rotated || value.ExtraX!=0 || value.ExtraZ!=0 || value.ExtraOrientation!=0;
                if(value.A==value.B || !edges.Add(value.Key) ||
                    Math.Abs(value.X)>10000 || Math.Abs(value.Z)>10000 ||
                    Math.Abs(value.ExtraX)>10000 || Math.Abs(value.ExtraZ)>10000 ||
                    value.Orientation<0 || value.Orientation>3 || value.ExtraOrientation<0 || value.ExtraOrientation>3)
                    throw new InvalidDataException("Invalid frozen wall");
                if(wall!=null)wall(value);
            }

            Order ReadOrder()
            {
                Require(input.ArrayLength(5,6)==6);
                var value=new Order{Group=input.Integer(6)};
                Require(input.ArrayLength(6,2)==2);
                value.X=input.Single(7);
                value.Z=input.Single(7);
                value.Target=input.Integer(6);
                value.Kind=input.Integer(6);
                value.Skill=input.Integer(6);
                Require(input.ArrayLength(6,2)==2);
                value.DirectionX=input.Single(7);
                value.DirectionZ=input.Single(7);
                NativeSaveFacts.Entity target;
                if(value.Kind<0 || value.Kind>8 || (value.Skill&~0x1ffffffe)!=0 ||
                    Math.Abs(value.X)>10000 || Math.Abs(value.Z)>10000 ||
                    Math.Abs(value.DirectionX)>10000 || Math.Abs(value.DirectionZ)>10000 ||
                    value.Target< -1 || value.Target>0 && (!facts.References.TryGetValue(value.Target,out target) ||
                        target.Kind=="corpsesSaveData"))
                    throw new InvalidDataException("Invalid frozen order");
                return value;
            }

            void Record(int key)
            {
                var type=WorldContract.Root[key].Type.Element;
                Require(input.ArrayLength(3,type.Count)==type.Count);
                if(key==35){ReadWall();return;}
                int holder=0,actor=0,orientation=0;
                bool pose=key==13 || (key==15 && unit!=null);
                float x=0,y=0,z=0,health=0;
                for(int i=0;i<type.Count;i++)
                {
                    string field=type[i].Name;
                    if(pose && field=="referenceId")actor=input.Integer(4);
                    else if(key==13 && field=="orientation")orientation=input.Integer(4);
                    else if(pose && field=="position")
                    {
                        Require(input.ArrayLength(4,3)==(key==13?2:3));
                        x=input.Single(5);
                        if(key==15)y=input.Single(5);
                        z=input.Single(5);
                    }
                    else if(pose && field=="health")health=input.Single(4);
                    else if(key==52 && field=="HolderReferenceId")holder=input.Integer(4);
                    else if(key==52 && field=="CitizenReferenceId")Crew(holder,input.Integer(4));
                    else if(key==39 && field=="ReferenceId")Lookup(input.Integer(4),"buildings");
                    else if(key==39 && field=="CitizenEntityReferenceId")
                    {
                        int id=input.Integer(4);
                        if(id!=-1)Lookup(id,"units","citizens");
                    }
                    else if(key==17 && field=="parentReferenceId")Lookup(input.Integer(4),"buildings");
                    else if(key==77 && field=="referenceId")
                        Require(overrides.Add(Lookup(input.Integer(4),"units","buildings").ReferenceId));
                    else if(key==50 && field=="referenceId")
                    {
                        actor=Lookup(input.Integer(4),"units").ReferenceId;
                        Require(queues.Count<100000 && queues.Add(actor));
                    }
                    else if(key==50 && field=="commands")
                    {
                        int n=input.ArrayLength(4,128);
                        Require(actor>0 && n<=262144-orderCount);
                        orderCount+=n;
                        var list=orders==null?null:new Order[n];
                        for(int j=0;j<n;j++)
                        {
                            var command=ReadOrder();
                            if(list!=null)list[j]=command;
                        }
                        if(orders!=null)orders(actor,list);
                    }
                    else if((key==15 || key==16) && (field=="parentReferenceId" || field=="placeReferenceId" ||
                        field=="workerPlaceReference" || field=="waveReferenceId"))
                    {
                        int id=input.Integer(4);
                        if(id>0)Lookup(id,field=="waveReferenceId"?"waveHolderSaveData":"buildings");
                    }
                    else input.Skip(4);
                }
                if(key==15 && unit!=null)unit(actor,x,y,z,health);
                if(key==13)
                {
                    var saved=new Building(actor,Lookup(actor,"buildings").ObjectId.GetValueOrDefault(),x,z,health,orientation);
                    if(building!=null)building(saved);
                }
            }

            internal void Validate(byte[] plain,int[] explored,Action<float> elapsed)
            {
                foreach(var e in facts.References.Values)
                    if(e.Kind=="citizens" && e.IsGhostCitizen==true && e.RootUnitId>0)
                        Lookup(e.RootUnitId.Value,"units","buildings");
                input=new WorldPackLimits.Scanner(plain,0,plain.Length);
                Require(input.ArrayLength(1,83)==83);
                for(int key=0;key<83;key++)
                {
                    if(key==9 && explored!=null)
                    {
                        Require(explored.Length==facts.FogCells && input.ArrayLength(2,explored.Length)==explored.Length);
                        foreach(int sample in explored)
                            if(input.Integer(3)!=sample)throw new InvalidDataException("Frozen explored grid differs from world");
                    }
                    else if(key==19)
                    {
                        // CurrentSessionTimeSingleton.elapsedTime is scaled game
                        // time. Neither it nor the unscaled value is a tick id.
                        Require(input.ArrayLength(2,7)==7);
                        input.Skip(3);
                        float seconds=input.Single(3);
                        if(seconds<0)throw new InvalidDataException("Invalid session time");
                        if(elapsed!=null)elapsed(seconds);
                        for(int i=2;i<7;i++)input.Skip(3);
                    }
                    else if(key==10 || key==13 || key==15 || key==16 || key==17 || key==35 || key==39 || key==50 || key==52 || key==77)
                    {
                        if(input.Nil(2))continue;
                        int count=input.ArrayLength(2,key==35?32768:500000);
                        for(int i=0;i<count;i++)
                            if(key==10)Lookup(input.Integer(3),"buildings");
                            else Record(key);
                    }
                    else input.Skip(2);
                }
                input.Finish();
            }
        }
    }
}
