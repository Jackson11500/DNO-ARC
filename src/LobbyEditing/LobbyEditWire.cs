using System;
using System.IO;
using DnoCoop.Core;

namespace DnoCoop.Transport
{
    // A bounded envelope on the existing reliable Control channel. The original
    // Selection codec remains the sole serializer of starting options.
    public static class LobbyEditWire
    {
        public const int MaxBytes = 800;
        public const byte Map = 1, Options = 2, Result = 3;
        public sealed class Message
        {
            public byte Kind, Code;
            public uint Id, Revision, Epoch;
            public int MapId, Difficulty;
            public LobbySelection Selection;
        }
        public static bool IsEdit(byte[] b) { return b != null && b.Length >= 4 && b[0] == 68 && b[1] == 78 && b[2] == 69 && b[3] == 49; }
        public static byte[] Encode(Message m)
        {
            if (m == null || m.Id == 0 || m.Revision == 0 || m.Epoch == 0 || m.Epoch == uint.MaxValue) throw new InvalidDataException("大厅请求标识无效");
            using (var s = new MemoryStream()) using (var w = new BinaryWriter(s))
            {
                w.Write(0x31454E44u); w.Write((ushort)1); w.Write((byte)93); w.Write(m.Kind); w.Write(m.Id); w.Write(m.Revision); w.Write(m.Epoch);
                if (m.Kind == Map) { if (m.Difficulty < 0 || m.Difficulty > 255) throw new InvalidDataException("地图难度无效"); w.Write(m.MapId); w.Write(m.Difficulty); }
                else if (m.Kind == Options)
                {
                    if (m.Selection == null || m.Selection.Revision != m.Revision || m.Selection.Epoch != m.Epoch) throw new InvalidDataException("设置请求版本不一致");
                    var payload = LobbyWire.Encode(new LobbyPacket { Kind = LobbyMessage.Selection, Selection = m.Selection });
                    w.Write((ushort)payload.Length); w.Write(payload);
                }
                else if (m.Kind == Result) { if (m.Code > 8) throw new InvalidDataException("未知大厅回复"); w.Write(m.Code); }
                else throw new InvalidDataException("未知大厅请求");
                if (s.Length > MaxBytes) throw new InvalidDataException("大厅请求过大");
                return s.ToArray();
            }
        }
        public static bool Decode(byte[] b, out Message m)
        {
            m = null;
            if (!IsEdit(b) || b.Length < 21 || b.Length > MaxBytes || b[4] != 1 || b[5] != 0 || b[6] != 93) return false;
            try
            {
                using (var s = new MemoryStream(b)) using (var r = new BinaryReader(s))
                {
                    r.ReadBytes(7); var x = new Message { Kind = r.ReadByte(), Id = r.ReadUInt32(), Revision = r.ReadUInt32(), Epoch = r.ReadUInt32() };
                    if (x.Id == 0 || x.Revision == 0 || x.Epoch == 0 || x.Epoch == uint.MaxValue) return false;
                    if (x.Kind == Map) { x.MapId = r.ReadInt32(); x.Difficulty = r.ReadInt32(); if (x.Difficulty < 0 || x.Difficulty > 255) return false; }
                    else if (x.Kind == Options)
                    {
                        int n = r.ReadUInt16(); if (n < 7 || n > 768 || n != s.Length - s.Position) return false;
                        var p = LobbyWire.Decode(r.ReadBytes(n)); if (p.Kind != LobbyMessage.Selection || p.Selection == null) return false;
                        x.Selection = p.Selection;
                        if (x.Selection.Revision != x.Revision || x.Selection.Epoch != x.Epoch) return false;
                    }
                    else if (x.Kind == Result) { x.Code = r.ReadByte(); if (x.Code > 8) return false; }
                    else return false;
                    if (s.Position != s.Length) return false; m = x; return true;
                }
            }
            catch (IOException) { return false; }
            catch (ArgumentException) { return false; }
            catch (OverflowException) { return false; }
        }
        public static string Status(byte code)
        {
            switch (code)
            {
                case 0: return "房间设置已同步，修改后请重新准备。";
                case 1: return "房间设置已变化，请按最新内容重新选择。";
                case 2: return "正在开始或重返对局，暂不能修改。";
                case 3: return "该请求已处理，请按最新内容操作。";
                case 4: return "操作过快，请稍后重试。";
                case 5: return "房主未接受该地图或设置，请检查地图、难度和能力点数。";
                case 6: return "房间尚未就绪，请稍后重试。";
                case 7: return "等待房主确认修改…";
                default: return "暂未收到房主回复，请确认连接后重试。";
            }
        }
        public static bool SameBase(LobbySelection a, LobbySelection b)
        {
            return a != null && b != null && a.Revision == b.Revision && a.Epoch == b.Epoch && a.Map == b.Map && a.Difficulty == b.Difficulty && a.Kind == b.Kind && a.Rejoin == b.Rejoin && a.CheckpointHash == b.CheckpointHash && a.MapContentHash == b.MapContentHash;
        }
    }
}
