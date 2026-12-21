using System;
using System.IO;
using System.Text;

namespace DnoCoop.Runtime
{
    public static class PresenceWire
    {
        public const byte Sample = 1, Hello = 2, Roster = 3, Probe = 4, Echo = 5;
        public const double Interval = .1, Lifetime = 3;
        public sealed class Packet
        {
            public byte Kind, Player, Flags, Mask;
            public bool Broadcast;
            public uint Epoch, Sequence;
            public ulong Token;
            public float[] Coordinates;
            public string Name;
            public string[] Names;
            public int[] Latencies;
            public ulong[] Tokens;
        }
        public static bool IsPresence(byte[] data)
        { return data != null && data.Length >= 4 && data[0] == 68 && data[1] == 78 && data[2] == 86 && data[3] == 49; }
        public static bool NameValid(string name)
        {
            if (name == null || name.Length > 24 || Encoding.UTF8.GetByteCount(name) > 72) return false;
            foreach (char c in name) if (char.IsControl(c) || c == '<' || c == '>') return false;
            return true;
        }
        public static string DisplayName(string name)
        {
            var result = new StringBuilder();
            name = name ?? "";
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i]; if (char.IsControl(c) || c == '<' || c == '>' || char.IsLowSurrogate(c)) continue;
                string scalar = c.ToString();
                if (char.IsHighSurrogate(c)) { if (i + 1 >= name.Length || !char.IsLowSurrogate(name[i + 1])) continue; scalar += name[++i]; }
                if (result.Length + scalar.Length > 24 || Encoding.UTF8.GetByteCount(result.ToString() + scalar) > 72) break;
                result.Append(scalar);
            }
            string value = result.ToString().Trim(); return value.Length == 0 ? "玩家" : value;
        }
        static void Name(BinaryWriter w, string name)
        { if (!NameValid(name)) throw new InvalidDataException("Invalid presence name"); var bytes = Encoding.UTF8.GetBytes(name); w.Write((byte)bytes.Length); w.Write(bytes); }
        static string Name(BinaryReader r)
        {
            int count = r.ReadByte(); if (count > 72) throw new InvalidDataException();
            var bytes = r.ReadBytes(count); if (bytes.Length != count) throw new EndOfStreamException();
            string name = new UTF8Encoding(false, true).GetString(bytes);
            if (!NameValid(name)) throw new InvalidDataException(); return name;
        }
        public static bool Position(float x, float z, float limit)
        { return limit > 0 && limit <= 100000 && !float.IsNaN(x) && !float.IsNaN(z) && Math.Abs(x) <= limit && Math.Abs(z) <= limit; }
        public static bool CoordinatesValid(float[] values, byte flags, float halfSize)
        {
            if (values == null || values.Length != 10 || flags > 3 || halfSize <= 0 || halfSize > 100000 || float.IsNaN(halfSize)) return false;
            float viewLimit = Math.Min(100000, halfSize * 4 + 512);
            for (int i = 0; i < 10; i += 2)
                if (!Position(values[i], values[i + 1], i == 0 ? halfSize : viewLimit)) return false;
            return true;
        }
        public static byte[] Encode(Packet p)
        {
            using (var stream = new MemoryStream()) using (var w = new BinaryWriter(stream))
            {
                w.Write(0x31564E44u); w.Write((byte)1); w.Write(p.Kind); w.Write(p.Broadcast); w.Write(p.Player);
                w.Write(p.Epoch); w.Write(p.Sequence); w.Write(p.Token);
                if (p.Kind == Sample) { w.Write(p.Flags); foreach (float value in p.Coordinates) w.Write(value); }
                else if (p.Kind == Hello) Name(w, p.Name);
                else if (p.Kind == Roster) { w.Write(p.Mask); for (int i = 0; i < 6; i++) { Name(w, p.Names[i]); w.Write(p.Latencies[i]); w.Write(p.Tokens[i]); } }
                else if (p.Kind != Probe && p.Kind != Echo) throw new InvalidDataException();
                return stream.ToArray();
            }
        }
        public static bool Decode(byte[] bytes, out Packet p)
        {
            p = null; if (!IsPresence(bytes) || bytes.Length < 24 || bytes.Length > 576 || bytes[4] != 1 || bytes[6] > 1) return false;
            try
            {
                using (var stream = new MemoryStream(bytes)) using (var r = new BinaryReader(stream))
                {
                    r.ReadUInt32(); r.ReadByte(); var value = new Packet { Kind = r.ReadByte(), Broadcast = r.ReadBoolean(), Player = r.ReadByte(), Epoch = r.ReadUInt32(), Sequence = r.ReadUInt32(), Token = r.ReadUInt64() };
                    if (value.Player >= 6 || value.Epoch == 0 || value.Sequence == 0 || value.Token == 0) return false;
                    if (value.Kind == Sample) { value.Flags = r.ReadByte(); value.Coordinates = new float[10]; for (int i = 0; i < 10; i++) value.Coordinates[i] = r.ReadSingle(); if (!CoordinatesValid(value.Coordinates, value.Flags, 100000)) return false; }
                    else if (value.Kind == Hello) { value.Name = Name(r); if (value.Name.Length == 0) return false; }
                    else if (value.Kind == Roster)
                    {
                        value.Mask = r.ReadByte(); if (value.Mask > 63 || (value.Mask & 1) == 0) return false;
                        value.Names = new string[6]; value.Latencies = new int[6]; value.Tokens = new ulong[6];
                        for (int i = 0; i < 6; i++) { value.Names[i] = Name(r); value.Latencies[i] = r.ReadInt32(); value.Tokens[i] = r.ReadUInt64(); if (value.Latencies[i] < -1 || value.Latencies[i] > 60000) return false; }
                    }
                    else if (value.Kind != Probe && value.Kind != Echo) return false;
                    if (stream.Position != stream.Length) return false; p = value; return true;
                }
            }
            catch (IOException) { return false; } catch (DecoderFallbackException) { return false; }
        }
        public static bool Source(Packet p, uint epoch, byte source, bool host)
        {
            if (p == null || p.Epoch != epoch || p.Player >= 6 || source >= 6) return false;
            return host ? !p.Broadcast && source > 0 && source == p.Player && (p.Kind == Sample || p.Kind == Hello || p.Kind == Echo)
                : p.Broadcast && source == 0 && (p.Kind == Sample || p.Kind == Roster || p.Kind == Probe);
        }
        public sealed class Ledger
        {
            readonly uint[] sequence = new uint[6]; readonly double[] next = new double[6]; readonly ulong[] generation = new ulong[6];
            public void Clear(byte slot) { sequence[slot] = 0; next[slot] = 0; generation[slot] = 0; }
            public void Identify(byte slot, ulong token) { if (generation[slot] != token) { Clear(slot); generation[slot] = token; } }
            public bool Accept(Packet p, bool host, double now, float halfSize)
            {
                int slot = p.Player;
                if (slot >= 6 || p.Kind != Sample || p.Token == 0 || !CoordinatesValid(p.Coordinates, p.Flags, halfSize)) return false;
                // Only authenticated Hello (host) or authoritative Roster (guest)
                // can change identity. A delayed sample cannot revive a prior occupant.
                if (generation[slot] != p.Token) return false;
                if (p.Sequence <= sequence[slot]) return false;
                sequence[slot] = p.Sequence;
                if (host && now < next[slot]) return false;
                next[slot] = now + .08; return true;
            }
        }
    }
}
