using System;
using System.IO;

namespace DnoCoop.Runtime
{
    // Separate presentation envelope on the existing reliable Control channel.
    // No command/world-state authority is granted by this message.
    public static class PingWire
    {
        public const double Lifetime = 6, Cooldown = 1;
        public struct Mark { public uint Epoch, Sequence; public byte Player; public float X, Z; public bool Broadcast; }
        public static bool IsPing(byte[] data) { return data != null && data.Length >= 4 && data[0] == 68 && data[1] == 78 && data[2] == 80 && data[3] == 49; }
        public static bool Position(float x, float z, float halfSize)
        { return halfSize > 0 && halfSize <= 100000 && !float.IsNaN(x) && !float.IsNaN(z) && Math.Abs(x) <= halfSize && Math.Abs(z) <= halfSize; }
        public static byte[] Encode(Mark m)
        {
            using (var stream = new MemoryStream()) using (var w = new BinaryWriter(stream))
            { w.Write(0x31504E44u); w.Write((ushort)1); w.Write((byte)92); w.Write(m.Broadcast); w.Write(m.Epoch); w.Write(m.Sequence); w.Write(m.Player); w.Write(m.X); w.Write(m.Z); return stream.ToArray(); }
        }
        public static bool Decode(byte[] data, out Mark m)
        {
            m = new Mark(); if (!IsPing(data) || data.Length != 25 || data[4] != 1 || data[5] != 0 || data[6] != 92 || data[7] > 1) return false;
            using (var r = new BinaryReader(new MemoryStream(data)))
            { r.ReadBytes(7); m.Broadcast = r.ReadBoolean(); m.Epoch = r.ReadUInt32(); m.Sequence = r.ReadUInt32(); m.Player = r.ReadByte(); m.X = r.ReadSingle(); m.Z = r.ReadSingle(); }
            return m.Player < 6 && m.Sequence != 0 && Position(m.X, m.Z, 100000);
        }
        public sealed class Ledger
        {
            readonly uint[] sequences = new uint[6]; readonly double[] next = new double[6];
            uint epoch;
            public void Reset(uint value) { epoch = value; Array.Clear(sequences, 0, 6); Array.Clear(next, 0, 6); }
            public bool Accept(Mark mark, byte source, bool host, double now, float halfSize)
            {
                if (mark.Epoch != epoch || source >= 6 || mark.Player >= 6 || mark.Sequence == 0 ||
                    !Position(mark.X, mark.Z, halfSize) || (host ? mark.Broadcast || source != mark.Player || source == 0 : !mark.Broadcast || source != 0)) return false;
                int slot = mark.Player;
                if (mark.Sequence <= sequences[slot]) return false;
                sequences[slot] = mark.Sequence;
                if (host && now < next[slot]) return false;
                next[slot] = now + Cooldown; return true;
            }
        }
    }
}
