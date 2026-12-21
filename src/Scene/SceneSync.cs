using System;
using System.IO;
using System.Collections.Generic;
namespace DnoCoop.Core {
// V6 extends p103 with a reliable, host-only scene stream. The four-DLL handshake
// rejects mixed builds before any world packets are accepted.
public static class SceneSync {
    public const byte Kind = 91;
    public const byte Begin = 1, TreeRemoved = 2, Corpse = 3, CorpseRemoved = 4, End = 5, BerryRemoved = 6, DecorationRemoved = 7;
    public const byte FairyPose = 8, FairyGone = 9;
    public static bool IsFairy(byte action){return action==FairyPose||action==FairyGone;}
    public static bool IsRemoval(byte action){return action==TreeRemoved||action==BerryRemoved||action==DecorationRemoved;}
    public sealed class Record {
        public byte Action;
        public ulong Id, Version, Actor;
        public int Prefab, Cell = -1, CellFlags, BerryCount, DecorationCount;
        public float X,Y,Z,Qx,Qy,Qz,Qw=1,Sx=1,Sy=1,Sz=1,Animation,Start,Fog,Death;
        public float Loop,HostTime;
        public byte Flags;
        static bool Finite(float v){return !float.IsNaN(v)&&!float.IsInfinity(v);}
        public void Validate() {
            if(Action<Begin||Action>FairyGone||Version==0||Id>1000000)throw new InvalidDataException("Scene identity/header invalid");
            if(Action!=Begin&&Action!=End&&Id==0)throw new InvalidDataException("Scene ID is zero");
            if(Action==Begin&&(BerryCount<0||BerryCount>1000000||DecorationCount<0||DecorationCount>1000000))throw new InvalidDataException("Scene bootstrap counts invalid");
            if(IsFairy(Action)&&Id!=1)throw new InvalidDataException("Invalid fairy singleton");
            if(Action==FairyPose){
                float norm=Qx*Qx+Qy*Qy+Qz*Qz+Qw*Qw;
                if(Prefab==0||!Finite(X)||!Finite(Y)||!Finite(Z)||!Finite(norm)||norm<0.9f||norm>1.1f||
                    !Finite(Animation)||!Finite(Start)||!Finite(HostTime)||(Loop!=0&&Loop!=1)||(Flags&~4)!=0)
                    throw new InvalidDataException("Invalid fairy presentation");
            }
            if(Action==Corpse){
                float[] f={X,Y,Z,Qx,Qy,Qz,Qw,Sx,Sy,Sz,Animation,Start,Fog,Death};
                foreach(float v in f)if(float.IsNaN(v)||float.IsInfinity(v))throw new InvalidDataException("Nonfinite scene state");
                float q=Qx*Qx+Qy*Qy+Qz*Qz+Qw*Qw;
                if(Prefab<=0||q<0.9f||q>1.1f||Fog<0||Fog>1||(Flags&~7)!=0||Math.Abs(Sx)>100||Math.Abs(Sy)>100||Math.Abs(Sz)>100)throw new InvalidDataException("Corpse visual invalid");
            }
            if(IsRemoval(Action)&&Cell < -1)throw new InvalidDataException("Scene cell invalid");
            if(Action==DecorationRemoved&&(Cell!=-1||CellFlags!=0))throw new InvalidDataException("Decoration has no resource map flags");
        }
    }
    public sealed class Decoded { public Packet Header; public Record Value; }
    public sealed class Ledger {
        readonly Dictionary<ulong,ulong> trees=new Dictionary<ulong,ulong>();
        readonly Dictionary<ulong,ulong> berries=new Dictionary<ulong,ulong>();
        readonly Dictionary<ulong,ulong> decorations=new Dictionary<ulong,ulong>();
        readonly Dictionary<ulong,ulong> corpses=new Dictionary<ulong,ulong>();
        readonly HashSet<ulong> deleted=new HashSet<ulong>();
        // The native fairy is a recurring singleton. A newer appearance may follow
        // a departure, but a delayed pose may never undo a newer departure.
        ulong fairyVersion;
        public bool HasFairyState(){return fairyVersion!=0;}
        public bool Started, Complete;
        public bool Accept(Record r) {
            r.Validate();
            if(r.Action==Begin){if(Started)throw new InvalidDataException("Repeated scene baseline");Started=true;return true;}
            if(!Started)throw new InvalidDataException("Scene data before baseline");
            if(r.Action==End){if(Complete)throw new InvalidDataException("Repeated scene baseline end");Complete=true;return true;}
            if(IsFairy(r.Action)){
                if(r.Version<=fairyVersion)return false;
                fairyVersion=r.Version;return true;
            }
            var table=r.Action==TreeRemoved?trees:r.Action==BerryRemoved?berries:r.Action==DecorationRemoved?decorations:corpses;
            ulong v;if(table.TryGetValue(r.Id,out v)&&v>=r.Version)return false;
            if(r.Action==Corpse&&deleted.Contains(r.Id))throw new InvalidDataException("Retired corpse ID reused");
            if(table.Count>=1000000&&!table.ContainsKey(r.Id))throw new InvalidDataException("Scene ledger limit");
            table[r.Id]=r.Version;if(r.Action==CorpseRemoved)deleted.Add(r.Id);return true;
        }
    }
    public static bool IsData(byte[] data){return data!=null&&data.Length>6&&data[6]==Kind;}
    static void Capacity(int value){if(value<2||value>6)throw new ArgumentOutOfRangeException("playerCapacity");}
    public static byte[] Encode(Packet p,Record r,int capacity){
        Capacity(capacity);if(p==null||(byte)p.Kind!=Kind||p.Epoch==0||r==null)throw new InvalidDataException("Invalid scene packet");r.Validate();
        using(var s=new MemoryStream())using(var w=new BinaryWriter(s)){
            w.Write(1129270852u);w.Write((ushort)103);w.Write(Kind);w.Write(p.Epoch);
            w.Write(r.Action);w.Write(r.Id);w.Write(r.Version);
            if(r.Action==Begin){w.Write(r.BerryCount);w.Write(r.DecorationCount);}
            if(IsRemoval(r.Action)){w.Write(r.Cell);w.Write(r.CellFlags);}
            if(r.Action==FairyPose){
                w.Write(r.Prefab);w.Write(r.Flags);w.Write(r.HostTime);
                w.Write(r.X);w.Write(r.Y);w.Write(r.Z);w.Write(r.Qx);w.Write(r.Qy);w.Write(r.Qz);w.Write(r.Qw);
                w.Write(r.Animation);w.Write(r.Start);w.Write(r.Loop);
            }
            if(r.Action==Corpse){w.Write(r.Actor);w.Write(r.Prefab);w.Write(r.Flags);foreach(float v in new[]{r.X,r.Y,r.Z,r.Qx,r.Qy,r.Qz,r.Qw,r.Sx,r.Sy,r.Sz,r.Animation,r.Start,r.Fog,r.Death})w.Write(v);}
            return s.ToArray();
        }
    }
    public static Decoded Decode(byte[] data,int capacity){
        Capacity(capacity);if(data==null||data.Length<28||data.Length>1000)throw new InvalidDataException("Scene packet size invalid");
        using(var s=new MemoryStream(data,false))using(var r=new BinaryReader(s)){
            if(r.ReadUInt32()!=1129270852u||r.ReadUInt16()!=103||r.ReadByte()!=Kind)throw new InvalidDataException("Scene protocol mismatch");
            var p=new Packet{Kind=(MessageKind)Kind,Epoch=r.ReadUInt32()};if(p.Epoch==0)throw new InvalidDataException("Scene epoch is zero");
            var v=new Record{Action=r.ReadByte(),Id=r.ReadUInt64(),Version=r.ReadUInt64()};
            if(v.Action==Begin){v.BerryCount=r.ReadInt32();v.DecorationCount=r.ReadInt32();}
            if(IsRemoval(v.Action)){v.Cell=r.ReadInt32();v.CellFlags=r.ReadInt32();}
            if(v.Action==FairyPose){
                v.Prefab=r.ReadInt32();v.Flags=r.ReadByte();v.HostTime=r.ReadSingle();
                v.X=r.ReadSingle();v.Y=r.ReadSingle();v.Z=r.ReadSingle();
                v.Qx=r.ReadSingle();v.Qy=r.ReadSingle();v.Qz=r.ReadSingle();v.Qw=r.ReadSingle();
                v.Animation=r.ReadSingle();v.Start=r.ReadSingle();v.Loop=r.ReadSingle();
            }
            if(v.Action==Corpse){v.Actor=r.ReadUInt64();v.Prefab=r.ReadInt32();v.Flags=r.ReadByte();v.X=r.ReadSingle();v.Y=r.ReadSingle();v.Z=r.ReadSingle();v.Qx=r.ReadSingle();v.Qy=r.ReadSingle();v.Qz=r.ReadSingle();v.Qw=r.ReadSingle();v.Sx=r.ReadSingle();v.Sy=r.ReadSingle();v.Sz=r.ReadSingle();v.Animation=r.ReadSingle();v.Start=r.ReadSingle();v.Fog=r.ReadSingle();v.Death=r.ReadSingle();}
            v.Validate();if(s.Position!=s.Length)throw new InvalidDataException("Trailing scene data");return new Decoded{Header=p,Value=v};
        }
    }
}
}
