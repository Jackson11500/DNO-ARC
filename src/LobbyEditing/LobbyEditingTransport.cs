using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using DnoCoop.Core;

namespace DnoCoop.Transport
{
    public static class LobbyEditingTransport
    {
        sealed class Context
        {
            public bool CloseOnReceiveError;
            public Action<int, int> Map;
            public Action<GameStartOptions> Options;
            public Action<uint> Start;
            public readonly uint[] Seen = new uint[6];
            public readonly double[] Next = new double[6];
            public uint Sequence, Pending;
            public double Sent;
            public string Status = "";
            public int Version;
        }
        static readonly Dictionary<LobbyConnection, Context> contexts = new Dictionary<LobbyConnection, Context>();
        static readonly HashSet<UdpTransport> retired = new HashSet<UdpTransport>();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static FieldInfo hostField, transportField, membersField;
        static void Bind()
        {
            if (hostField != null) return;
            var t = typeof(LobbyConnection); var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var h = t.GetField("host", flags); var p = t.GetField("transport", flags); var m = t.GetField("members", flags);
            if (h == null || p == null || m == null) throw new MissingFieldException("大厅编辑绑定不匹配");
            transportField = p; membersField = m; hostField = h;
        }
        static Context Get(LobbyConnection c) { Context x; if (!contexts.TryGetValue(c, out x)) contexts.Add(c, x = new Context()); return x; }
        static bool Host(LobbyConnection c) { Bind(); return (bool)hostField.GetValue(c); }
        static UdpTransport Transport(LobbyConnection c) { Bind(); return (UdpTransport)transportField.GetValue(c); }
        static void SetStatus(Context x, byte code) { x.Status = LobbyEditWire.Status(code); x.Version++; }
        // The IL2CPP guest discards the lobby after a receive error. Stop
        // normally so the host receives the disconnect even when our Hello
        // has not yet been flushed. Other callers retain p103's forced reset.
        public static void CloseGuestOnReceiveError(LobbyConnection c)
        {
            if (c == null || Host(c)) throw new InvalidOperationException("Guest lobby required");
            Get(c).CloseOnReceiveError = true;
        }
        public static void AbortReceive(UdpTransport transport, LobbyConnection c)
        {
            Context x;
            if (contexts.TryGetValue(c, out x) && x.CloseOnReceiveError) transport.Dispose();
            else transport.Disconnect();
        }
        public static void Configure(LobbyConnection c, Action<int, int> map, Action<GameStartOptions> options)
        { if (c == null) return; var x = Get(c); x.Map = map; x.Options = options; }
        public static void ConfigureStart(LobbyConnection c, Action<uint> start)
        {
            if(c==null || !Host(c) || start==null)throw new InvalidOperationException("Invalid start receiver");
            Get(c).Start=start;
        }
        public static bool Pending(LobbyConnection c) { Tick(c); Context x; return c != null && contexts.TryGetValue(c, out x) && x.Pending != 0; }
        public static string Status(LobbyConnection c) { Context x; return c != null && contexts.TryGetValue(c, out x) ? x.Status : ""; }
        public static int Version(LobbyConnection c) { Context x; return c != null && contexts.TryGetValue(c, out x) ? x.Version : 0; }
        public static void Tick(LobbyConnection c)
        {
            Context x; if (c != null && contexts.TryGetValue(c, out x) && x.Pending != 0 && clock.Elapsed.TotalSeconds - x.Sent > 8)
            { x.Pending = 0; SetStatus(x, 8); }
        }
        public static bool CanEdit(LobbyConnection c)
        {
            if (c == null || !c.Connected || !c.State.Validated || c.Error.Length != 0 || c.State.Started || c.State.HandedOff) return false;
            var s = c.State.Selection; return s != null && !s.Rejoin;
        }
        static void Request(LobbyConnection c, LobbyEditWire.Message m)
        {
            if (c == null || Host(c) || !CanEdit(c)) throw new InvalidOperationException("房间尚未就绪或已经开始");
            var x = Get(c); Tick(c); if (x.Pending != 0) return;
            m.Id = checked(++x.Sequence); var bytes = m.Kind==StartKind ? StartBytes(m) : LobbyEditWire.Encode(m);
            var t = Transport(c); if (t == null) throw new InvalidOperationException("大厅连接已关闭");
            x.Pending = m.Id; x.Sent = clock.Elapsed.TotalSeconds; SetStatus(x, 7);
            t.Send(Channel.Control, bytes);
        }
        // DNE1 extension. Only a configured game lobby handles Start. The
        // revision, epoch, roster and original sender checks all still apply.
        const byte StartKind=4;
        static byte[] StartBytes(LobbyEditWire.Message value)
        {
            using(var buffer=new MemoryStream())
            using(var writer=new BinaryWriter(buffer))
            {
                writer.Write(0x31454E44u); writer.Write((ushort)1); writer.Write((byte)93);
                writer.Write(StartKind); writer.Write(value.Id); writer.Write(value.Revision);
                writer.Write(value.Epoch); writer.Write(value.Code);
                return buffer.ToArray();
            }
        }
        static bool StartMessage(byte[] bytes,out LobbyEditWire.Message m)
        {
            m=null;
            if(bytes.Length!=21 || !LobbyEditWire.IsEdit(bytes) || bytes[4]!=1 || bytes[5]!=0 ||
                bytes[6]!=93 || bytes[7]!=StartKind)return false;
            using(var reader=new BinaryReader(new MemoryStream(bytes,false)))
            {
                reader.ReadBytes(8);
                m=new LobbyEditWire.Message{Kind=StartKind,Id=reader.ReadUInt32(),Revision=reader.ReadUInt32(),
                    Epoch=reader.ReadUInt32(),Code=reader.ReadByte()};
                return m.Id!=0 && m.Revision!=0 && m.Epoch!=0 && m.Epoch!=uint.MaxValue &&
                    m.Code>1 && m.Code<64 && (m.Code&1)!=0;
            }
        }
        public static void RequestStart(LobbyConnection c)
        {
            var s=c.State.Selection;
            if(s==null || !c.State.Ready || c.Roster==null || c.Roster.OccupiedMask!=c.Roster.ReadyMask)
                throw new InvalidOperationException("当前地图尚未全员准备。");
            Request(c,new LobbyEditWire.Message{Kind=StartKind,Revision=s.Revision,Epoch=s.Epoch,
                Code=c.Roster.OccupiedMask});
        }
        public static void RequestMap(LobbyConnection c, int map, int difficulty)
        { var s = c.State.Selection; if (s == null) throw new InvalidOperationException("请先等待地图同步"); Request(c, new LobbyEditWire.Message { Kind = LobbyEditWire.Map, Revision = s.Revision, Epoch = s.Epoch, MapId = map, Difficulty = difficulty }); }
        public static void RequestOptions(LobbyConnection c, GameStartOptions options)
        {
            var s = c.State.Selection; if (s == null || s.Kind != LobbyEntryKind.Map || s.Rejoin) throw new InvalidOperationException("当前关卡不能修改开局设置");
            s.Options = options.Freeze(); Request(c, new LobbyEditWire.Message { Kind = LobbyEditWire.Options, Revision = s.Revision, Epoch = s.Epoch, Selection = s });
        }
        static bool Authenticated(LobbyConnection c, UdpTransport t, byte slot)
        {
            if (slot < 1 || slot > 5 || !c.State.Validated) return false;
            if (!t.PartyHost) return slot == 1;
            LobbyState state; return ((Dictionary<byte, LobbyState>)membersField.GetValue(c)).TryGetValue(slot, out state) && state.Validated;
        }
        static void Reply(UdpTransport t, byte slot, LobbyEditWire.Message request, byte code)
        {
            var b = LobbyEditWire.Encode(new LobbyEditWire.Message { Kind = LobbyEditWire.Result, Id = request.Id, Revision = request.Revision, Epoch = request.Epoch, Code = code });
            if (t.PartyHost) t.SendTo(slot, Channel.Control, b); else t.Send(Channel.Control, b);
        }
        public static bool Receive(LobbyConnection c, Channel channel, byte[] bytes)
        {
            if (!LobbyEditWire.IsEdit(bytes)) return false;
            // Old requests arriving after launch are not world/session messages.
            if (channel != Channel.Control || c.State.HandedOff || c.Error.Length != 0) return true;
            LobbyEditWire.Message m; if (!StartMessage(bytes,out m) && !LobbyEditWire.Decode(bytes, out m)) return true;
            var t = Transport(c); if (t == null) return true;
            var x = Get(c);
            if (!Host(c))
            {
                if (c.State.Validated && m.Kind == LobbyEditWire.Result && m.Id == x.Pending)
                { x.Pending = 0; SetStatus(x, m.Code); }
                return true;
            }
            byte slot = t.SourceSlot;
            if (!Authenticated(c, t, slot) || m.Kind == LobbyEditWire.Result) return true;
            byte code = 0; var current = c.State.Selection;
            if (m.Id <= x.Seen[slot]) code = 3;
            else
            {
                x.Seen[slot] = m.Id;
                if (c.State.Started || c.State.HandedOff || current == null || current.Rejoin) code = 2;
                else if (m.Revision != current.Revision || m.Epoch != current.Epoch) code = 1;
                else if (clock.Elapsed.TotalSeconds < x.Next[slot]) code = 4;
                else if (x.Map == null || x.Options == null) code = 6;
                else
                {
                    x.Next[slot] = clock.Elapsed.TotalSeconds + .1;
                    try
                    {
                        if(m.Kind==StartKind)
                        {
                            if(x.Start==null || c.Roster==null || c.Roster.OccupiedMask!=m.Code ||
                                c.Roster.ReadyMask!=m.Code || (m.Code & (1<<slot))==0)code=6;
                            else x.Start(m.Revision);
                        }
                        else if (m.Kind == LobbyEditWire.Map) x.Map(m.MapId, m.Difficulty);
                        else if (m.Kind == LobbyEditWire.Options && current.Kind == LobbyEntryKind.Map && LobbyEditWire.SameBase(current, m.Selection)) x.Options(m.Selection.Options.Freeze());
                        else code = 5;
                    }
                    catch (Exception) { code = 5; }
                }
            }
            Reply(t, slot, m, code); return true;
        }
        public static void ForgetMember(LobbyConnection c, byte slot)
        { Context x; if (slot < 6 && contexts.TryGetValue(c, out x)) { x.Seen[slot] = 0; x.Next[slot] = 0; } }
        public static void Release(LobbyConnection c) { if (c != null) contexts.Remove(c); }
        public static void Detach(LobbyConnection c)
        { if (!c.State.HandedOff || (!c.Connected && !c.State.SoloStart) || c.Error.Length != 0) return; var t = Transport(c); if (t == null) return; retired.Add(t); Release(c); }
        public static bool IgnoreRetired(UdpTransport t, byte[] bytes) { return retired.Contains(t) && LobbyEditWire.IsEdit(bytes); }
        public static void ReleaseTransport(UdpTransport t) { retired.Remove(t); }
    }
}
