using System;
using System.IO;
using System.Linq;

// In-memory checks for the 1.0.223 metadata fixture. No temporary game data.
static class TestMetadata112
{
    static void Check(bool ok, string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    static void Reject(byte[] bytes, string reason)
    {
        try { new Metadata112(bytes); }
        catch (InvalidDataException) { return; }
        throw new Exception("Accepted " + reason);
    }

    static void Corrupt(byte[] bytes, int offset, string reason)
    {
        int previous = BitConverter.ToInt32(bytes,offset);
        BitConverter.GetBytes(Int32.MaxValue).CopyTo(bytes,offset);
        try { Reject(bytes,reason); }
        finally { BitConverter.GetBytes(previous).CopyTo(bytes,offset); }
    }

    static int Main(string[] args)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(args[0]);
            var meta = new Metadata112(bytes);
            int members = 0;
            foreach (var t in meta.Definitions)
                foreach (var row in meta.Members(t))
                {
                    Check(row.Length==7 && row[3].Length>0,"member row");
                    ++members;
                }
            Check(members == meta.MethodCount+meta.FieldCount, "member totals");
            Func<string,string,bool> has = (key,pattern)=>meta.Members(meta.Definitions.Single(t=>t.Key==key))
                .Any(r=>String.Join("|",r.Skip(2)).StartsWith(pattern,StringComparison.Ordinal));
            Check(has("DNO.Main:UI.Profiles","static method|Init|1|System.Boolean|ScriptableObjectDefinitions.CommonConfigurationDefinition commonConfiguration"), "profile initializer");
            Check(has("DNO.Main:Systems.SaveLoadSystem","method|ProcessSave|0|System.Void|"), "save system");
            Check(has("DNO.Main:Systems.FairyCheatSystem/SpawnFairyJob","method|Execute|"), "nested type");
            Check(has("Unity.Transforms:Unity.Transforms.LocalTransform","field|Position|"), "transform field");
            Check(has("Unity.Transforms:Unity.Transforms.LocalTransform","static method|FromPositionRotationScale|3|Unity.Transforms.LocalTransform|Unity.Mathematics.float3 position, Unity.Mathematics.quaternion rotation, System.Single scale"), "transform constructor");
            Check(has("Door407.DOTS.Core.Runtime.Components:Door407.DOTS.Core.Runtime.Components.ObjectId","field|value|"), "object ID field");
            Console.WriteLine("PASS "+members+" member rows, type ownership, nested job, profile, save, transform and ObjectId checks");
            Reject(new byte[547],"truncated header");
            Corrupt(bytes,0,"magic");
            Corrupt(bytes,4,"version");
            Corrupt(bytes,8+12*2,"string offset");
            Corrupt(bytes,8+12*20+4,"type size");
            Corrupt(bytes,BitConverter.ToInt32(bytes,8+12*20),"invalid name");
            Corrupt(bytes,BitConverter.ToInt32(bytes,8+12*23)+10,"image type range");
            Corrupt(bytes,BitConverter.ToInt32(bytes,8+12*6)+4,"method owner");
            Corrupt(bytes,BitConverter.ToInt32(bytes,8+12*6)+18,"signature index");
            Corrupt(bytes,BitConverter.ToInt32(bytes,8+12*16),"child type");
            Console.WriteLine("PASS 10 malformed v112 inputs rejected in memory");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
