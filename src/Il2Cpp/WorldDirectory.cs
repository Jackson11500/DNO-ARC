using System;
using System.Collections.Generic;
using System.IO;

namespace DnoCoop.Il2Cpp
{
    // Project only the multiplayer identity directory from a v112 container.
    // Ignored values are structurally checked but not authorized for native use.
    // The field keys and exact record sizes come from the 1.0.223_r audit.
    internal static class WorldDirectory
    {
        sealed class Group
        {
            internal readonly string Name;
            internal readonly int Width, Reference, Object, Mask;

            internal Group(string name, int width, int reference, int obj, int mask = -1)
            {
                Name = name;
                Width = width;
                Reference = reference;
                Object = obj;
                Mask = mask;
            }
        }

        static readonly Dictionary<int,Group> Groups = new Dictionary<int,Group> {
            {13,new Group("buildings",42,1,0,25)},
            {15,new Group("units",90,1,0,17)},
            {16,new Group("citizens",32,1,0)},
            {17,new Group("farms",5,1,0)},
            {32,new Group("treeSaveData",4,0,3)},
            {33,new Group("berryBushSaveData",6,0,3)},
            {34,new Group("corpsesSaveData",5,1,0)},
            {47,new Group("waveHolderSaveData",6,0,-1)},
            {55,new Group("resourcesSourcesSaveData",6,1,0)},
            {57,new Group("enemyCitizenInterestPointsSaveData",5,0,1)},
            {60,new Group("decorationsSaveData",4,1,0)},
            {62,new Group("enemyCitizensSaveData",7,0,3)},
            {63,new Group("caravansSaveDataSaveData",7,0,3)}
        };

        static void Width(WorldPackLimits.Scanner input, int depth, int width)
        {
            if (input.ArrayLength(depth,width) != width)
                throw new InvalidDataException("Unexpected v112 record size");
        }

        static void Entities(WorldPackLimits.Scanner input, int key, Group group,
            List<NativeSaveFacts.Entity> entries, ref int remaining)
        {
            if (input.Nil(2)) return;
            int count = input.ArrayLength(2,remaining);
            remaining -= count;
            for (int i = 0; i < count; ++i)
            {
                Width(input,3,group.Width);
                int id = 0, parent = 0;
                float x=0,z=0;
                int? obj = null, mask = null, root = null;
                bool? enemy = null, ghost = null;
                for (int field = 0; field < group.Width; ++field)
                {
                    if (field == group.Reference) id = input.Integer(4);
                    else if (field == group.Object) obj = input.Integer(4);
                    else if (field == group.Mask) mask = input.Integer(4);
                    else if (key == 17 && field == 2)
                    {
                        Width(input,4,2);
                        x=input.Single(5);
                        z=input.Single(5);
                    }
                    else if (key == 17 && field == 4) parent=input.Integer(4);
                    else if (key == 15 && field == 2) enemy = input.Boolean(4);
                    else if (key == 16 && field == 29) ghost = input.Boolean(4);
                    else if (key == 16 && field == 30) root = input.Integer(4);
                    else input.Skip(4);
                }
                if (key == 60 && id <= 0) continue;
                entries.Add(new NativeSaveFacts.Entity(id,group.Name,obj,enemy,mask,ghost,root,
                    key==17?new NativeSaveFacts.FarmPose(parent,x,z):null));
            }
        }

        internal static NativeSaveFacts Read(byte[] sample)
        {
            return ReadPlain(WorldEnvelope.Unpack(sample));
        }

        internal static NativeSaveFacts ReadPlain(byte[] plain)
        {
            if (plain == null || plain.Length == 0 || plain.Length > WorldPackLimits.MaxBytes)
                throw new InvalidDataException("Invalid world directory size");
            var input = new WorldPackLimits.Scanner(plain,0,plain.Length);
            Width(input,1,83);
            int version = input.Integer(2), seed = input.Integer(2);
            int map = input.Integer(2), difficulty = input.Integer(2);
            int cells = 0, remaining = 500000;
            bool? growth = null;
            int[] perks = new int[0], pickups = null;
            var entries = new List<NativeSaveFacts.Entity>();
            for (int key = 4; key < 83; ++key)
            {
                Group group;
                if (Groups.TryGetValue(key,out group)) Entities(input,key,group,entries,ref remaining);
                else if (key == 9)
                {
                    cells = input.ArrayLength(2,4194304);
                    for (int i = 0; i < cells; ++i) input.Integer(3);
                }
                else if (key == 41)
                {
                    pickups = new int[input.ArrayLength(2,100000)];
                    for (int i = 0; i < pickups.Length; ++i)
                    {
                        Width(input,3,4);
                        pickups[i] = input.Integer(4);
                        for (int j = 1; j < 4; ++j) input.Skip(4);
                    }
                }
                else if (key == 58)
                {
                    if (!input.Nil(2)) throw new InvalidDataException("Unexpected sandbox overrides");
                }
                else if (key == 59)
                {
                    if (!input.Nil(2))
                    {
                        Width(input,2,1);
                        growth = input.Boolean(3);
                    }
                }
                else if (key == 80)
                {
                    if (input.Nil(2)) continue;
                    perks = new int[input.ArrayLength(2,128)];
                    for (int i = 0; i < perks.Length; ++i) perks[i] = input.Integer(3);
                }
                else input.Skip(2);
            }
            input.Finish();
            return new NativeSaveFacts(version,map,difficulty,seed,cells,growth,perks,pickups,entries);
        }
    }
}
