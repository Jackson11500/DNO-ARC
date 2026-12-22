using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnoCoop.Il2Cpp;
using N = DnoCoop.Il2Cpp.Native;

namespace Doorstop
{
    internal static class Entrypoint
    {
        internal static readonly List<string> Events = new List<string>();
        internal static string Fingerprint() { return new string('C', 64); }
        internal static void CancelObservation() { Events.Add("cancel-observation"); }
        internal static bool Supported,Refuse;
        internal static int Cancellations;
        internal static Room Transferred;
        internal static NativeMatch PrepareMatch(bool host,IntPtr menu)
        {
            return Supported?new NativeMatch{Host=host}:null;
        }
        internal static void EnterMatch(NativeMatch match,ref Room room)
        {
            if(Refuse || match==null || match.Host!=room.IsHost || !room.Started || Transferred!=null)
                throw new InvalidOperationException("Handoff denied");
            Transferred=room;
            room=null;
        }
        internal static void CancelMatch(NativeMatch match)
        {
            if(match!=null)++Cancellations;
        }
        internal static void InspectLobby() { Events.Add("inspect-lobby"); }
        internal static void Log(string text) { Events.Add(text); }
    }
}

namespace DnoCoop.Il2Cpp
{
    internal static class SaveList
    {
        internal static string[] Read(string directory) { return Enumerable.Range(1,9).Select(i=>"Save"+i).ToArray(); }
    }
    internal sealed class NativeMatch
    {
        internal bool Host;
        internal static void ConfigureRoom(NativeMatch match,Room room,Func<int,int,MapCatalog.Selection> source)
        {
            room.ConfigureSelectionOnly(source);
        }
    }
    internal static class NativeLobby
    {
        internal static void Configure(Room room, Func<IntPtr> menu, MapCatalog.Map[] maps) {}
        internal static void Inspect(IntPtr menu, Room room) {}
    }
    internal static class MapCatalog
    {
        internal static bool Fail, Large;
        internal sealed class Difficulty { internal int Index; internal string Name; }
        internal sealed class Perk
        {
            internal int Id,Price;
            internal string Title,Description;
        }
        internal sealed class PerkSet
        {
            internal static readonly PerkSet Empty=new PerkSet();
            internal int Points;
            internal Perk[] Items=new Perk[0];
        }
        internal sealed class Map { internal PerkSet Bonuses=PerkSet.Empty; internal int Id, Mode=2; internal string Title, Group=""; internal Difficulty[] Difficulties; }
        internal static string ModeName(int mode) { return new[]{"全部","战役","无尽","教学","挑战","沙盒"}[mode]; }
        internal static bool DlcInstalled(){ return true; }
        internal static Map[] ReadOfficial(IntPtr menu,Action<string> log,Action<Map,IntPtr> configure)
        {
            var result=Read(menu);
            foreach(var m in result) configure(m,new IntPtr(m.Id));
            return result;
        }
        internal static PerkSet ReadPerks(IntPtr mission,int mode,Action<int,IntPtr> icons,bool presentation,Dictionary<string,string> translations)
        {
            if(mission.ToInt32()!=11)return PerkSet.Empty;
            icons(100,Native.TestIcon);
            icons(101,Native.TestIcon);
            return new PerkSet { Points=3,Items=Enumerable.Range(0,8).Select(i=>new Perk{
                Id=100+i,Price=i%3+1,Title="开局科技 "+i,Description="加成说明 "+i}).ToArray() };
        }
        internal sealed class Selection { internal int Map, Difficulty; internal uint Revision; }
        internal static Map[] Read(IntPtr menu)
        {
            if (Fail) throw new InvalidDataException("unavailable");
            if(Large)
            {
                var choices=Enumerable.Range(0,8).Select(i=>new Difficulty { Index=10-i,Name="档位"+i }).ToArray();
                return Enumerable.Range(0,51).Select(i=>new Map{Id=i,Title="路线"+i,Mode=1,Difficulties=choices}).ToArray();
            }
            var diff = new[] { new Difficulty{Index=4,Name="难度五"},new Difficulty{Index=1,Name="难度二"} };
            return new[] { new Map{Id=11,Title="第一张地图",Difficulties=diff},
                new Map{Id=20,Title="第二张地图",Mode=1,Group="本体战役",Difficulties=diff},
                new Map{Id=-32,Title="第三张地图",Mode=4,Group="惊涛",Difficulties=diff} };
        }
        internal static Selection Resolve(Map[] maps,int id,int diff)
        {
            if (!maps.Any(m=>m.Id==id && m.Difficulties.Any(d=>d.Index==diff))) throw new InvalidDataException();
            return new Selection{Map=id,Difficulty=diff};
        }
    }
    // Records the menu's requests. Never opens a socket or accepts a real player.
    internal sealed class Room : IDisposable
    {
        internal static int Opened, Closed;
        internal static Room Last;
        internal static bool RejectNext;
        internal readonly string Directory, Name, Build;
        internal string CopyAddress { get { return "127.0.0.1"; } }
        internal string CopyCode { get { return Hosting?"345612":Code; } }
        internal string PlayerLabel(int index) { return "Member " + index; }
        internal string Address, Code;
        internal int Port, Ticks;
        internal bool Hosting, Drop;
        internal bool MissingRules;
        internal bool HasRules { get { return Selection != null && !MissingRules; } }
        internal int[] SelectedPerks=new int[0];
        internal void TogglePerk(uint revision,int id)
        {
            if(revision!=Selection.Revision)throw new Exception("stale perk");
            SelectedPerks=SelectedPerks.Contains(id) ? SelectedPerks.Where(p=>p!=id).ToArray():
                SelectedPerks.Concat(new[]{id}).OrderBy(p=>p).ToArray();
            Selection.Revision++;Ready=false;
        }
        internal int Seed;
        internal bool Growing;
        internal void EditRules(uint revision,int value,bool growing)
        {
            if (!Joined || revision!=Selection.Revision) throw new Exception("Bad rules");
            Seed=value; Growing=growing; Selection.Revision++; Ready=false;
        }
        internal bool IsHost { get { return Hosting; } }
        internal bool Joined { get { return Hosting || Ticks > 1; } }
        internal bool Ready {get;private set;}
        internal bool Started;
        internal bool CanStart;
        internal int Starts;
        internal void Start(uint revision)
        {
            if(!CanStart || revision!=Selection.Revision)throw new Exception("unsafe start");
            ++Starts;
        }
        internal bool PendingEdit {get {return false;} }
        internal string EditStatus {get {return "";} }
        internal MapCatalog.Selection Selection {get;private set;}
        Func<int,int,MapCatalog.Selection> resolve;
        internal void ConfigureSelectionOnly(Func<int,int,MapCatalog.Selection> source) { resolve = source; }
        internal void Select(int map,int difficulty,uint expected)
        {
            if (expected != (Selection == null ? 0u : Selection.Revision)) throw new Exception("Stale selection");
            if(Selection==null || Selection.Map!=map)SelectedPerks=new int[0];
            Selection = resolve(map,difficulty);
            Selection.Revision = expected + 1;
            Ready = false;
        }
        internal void SetReady(uint revision,bool ready)
        {
            if (Hosting || !Joined || revision != Selection.Revision) throw new Exception("Unexpected confirmation");
            Ready = ready;
        }
        internal bool Active { get; private set; }
        bool disposed;

        internal Room(string directory, string name, string fingerprint)
        {
            if (Opened != Closed) throw new Exception("Overlapping room instances");
            ++Opened;
            Directory = directory;
            Name = name;
            Build = fingerprint;
            Last = this;
        }
        internal void Host(int port) { Hosting = true; Port = port; Active = true; }
        internal void Join(string address, int port, string code)
        {
            if (RejectNext)
            {
                RejectNext = false;
                throw new InvalidDataException("Rejected fixture request");
            }
            Address = address; Port = port; Code = code; Active = true;
        }
        internal string Status() { return Drop ? "fixture disconnected" : Hosting ? "fixture host" : Joined ? "fixture guest" : "connecting"; }
        internal void Tick()
        {
            if (disposed) throw new Exception("Polled disposed room");
            ++Ticks;
            if (!Hosting && Ticks == 2) Select(11,4,0);
            if (Drop) Active = false;
        }
        public void Dispose()
        {
            if (disposed) throw new Exception("Duplicate room disposal");
            ++Closed;
            Active = false;
            disposed = true;
        }
    }
}

static class TestMenu
{
    const string Entry = "DnoCoop multiplayer";
    const string Lobby = "DnoCoop lobby";
    static int checks;

    static void Check(bool ok, string detail)
    {
        if (!ok) throw new Exception(detail);
        Console.WriteLine("PASS " + detail);
        ++checks;
    }

    static void NotAttached(string root, string detail)
    {
        Check(Menu.TryAttach(root) == null && N.Handles == 0 && N.Destroyed.Count == 0, detail);
        N.Reset();
    }

    static void Press(Menu menu, string button)
    {
        N.Press(button);
        if (!menu.Tick()) throw new Exception("Unexpected detach on " + button);
    }

    static bool Controls(bool active)
    {
        return N.Enabled("Host") == !active && N.Enabled("Join") == !active && N.Enabled("Leave") == active
            && N.Enabled("Back") && N.FieldsEnabled(!active)
            && N.Shown("Connection form") != active && N.Shown("Cooperative room") == active;
    }

    static void Main()
    {
        Console.WriteLine("Managed Menu.cs control flow only. No Unity, native libraries, game process or UDP.");
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixture-" + Guid.NewGuid().ToString("N"));
        N.Reset();
        N.MissingMenu = true; NotAttached(root, "wait for main menu");
        N.InGame = true; NotAttached(root, "skip gameplay");
        N.InEditor = true; NotAttached(root, "skip map editor");
        N.Hidden = true; NotAttached(root, "skip inactive menu");
        N.MissingOptions = true; NotAttached(root, "wait for options template");
        N.MissingFont = true; NotAttached(root, "wait for template font");

        using (var menu = Menu.TryAttach(root))
        {
            Check(menu != null && menu.Tick() && N.Shown(Entry) && N.Label("多人游戏") && Room.Opened == 0,
                "entry visible on idle main menu, no automatic connection");
            Press(menu, Entry);
            Check(N.Shown(Lobby) && N.Label("创建房间") && N.Label("加入游戏") && !N.Shown("Join") && Controls(false)
                && N.Read(0) == "玩家" && N.Read(1) == "27180" && Room.Opened == 0, "default fields and buttons");
            Check(Doorstop.Entrypoint.Events.Contains("inspect-lobby"),"observe frames only after opening multiplayer");
            Check(Menu.PageScale(1080,.5f)==2f && Menu.PageScale(2160,1)==2f &&
                Menu.PageScale(1080,1)==1f && Menu.PageScale(720,1)==.8f &&
                Menu.PageScale(0,0)==1f && Menu.PageScale(1080,float.NaN)==1f,"bounded native page scale");
            Check(N.HasFont("多人游戏",24) && N.HasFont("多人游戏",76) &&
                N.HasFont("创建房间",42) && N.HasFont("昵称",42),"scale lobby but preserve native entry");
            int handles = N.Handles;
            N.Edit(0, "   房主甲  ");
            N.Edit(1, "2abc");
            Press(menu, "Host");
            Check(N.Label("请填写正确的端口号。") && Room.Opened == 0 && Controls(false), "invalid port stays editable");
            N.Edit(1, "21345");
            Press(menu, "Host");
            var host = Room.Last;
            Check(host.Hosting && host.Directory == root && host.Name == "房主甲" && host.Port == 21345
                && host.Build == Doorstop.Entrypoint.Fingerprint() && Controls(true) && N.Label("fixture host"),
                "host request carries form inputs and locks fields");
            Check(menu.Tick() && host.Ticks == 2 && Room.Opened == 1, "poll active room without replaying click");
            Check(N.Label("合作房间   ·   房间已创建") && !N.Shown("Host") && N.Label("第一张地图")
                && N.Label("难度五") && !N.Enabled("Confirm selection"), "host enters separate room with original difficulty index");
            Check(N.Shown("Player panel") && N.Label("Member 5") && !N.Shown("Map settings"),"six slots on overview");
            Press(menu,"Copy address");
            Check(N.Clipboard=="127.0.0.1","copy host IP on user click");
            Press(menu,"Copy code");
            Check(N.Clipboard=="345612","copy protected room code on user click");
            host.CanStart=true;menu.Tick();
            Check(N.Label("开始游戏") && N.Enabled("Confirm selection"),"host uses shared launch action");
            Press(menu,"Confirm selection");
            Check(host.Starts==1,"host launches from current revision");
            host.CanStart=false;menu.Tick();
            Press(menu,"Saves");
            for(int i=0;i<200 && !N.Enabled("Later saves");i++)
            { System.Threading.Thread.Sleep(2);menu.Tick(); }
            Check(N.Shown("Checkpoint list") && !N.Shown("Player panel") && N.Enabled("Later saves"),"local saves paged separately");
            Press(menu,"Later saves");
            Check(!N.Enabled("Later saves") && N.Enabled("Earlier saves"),"bounded final checkpoint page");
            Press(menu,"Settings");
            N.Edit(4,"2222");
            Press(menu,"Apply seed");
            Check(host.Seed==2222 && N.Read(4)=="2222","host updates explicit endless seed");
            Press(menu,"Health rule");
            Check(host.Growing && N.Label("敌军生命值递增"),"host changes health rule");
            Press(menu,"Maps");
            Check(N.Shown("Scrollable content") && N.Label("第二张地图   ·   本体战役") && !N.Shown("Apply seed"),"map list replaces settings");
            N.Edit(5,"不存在");menu.Tick();
            Check(N.Label("无匹配的关卡") && !N.Shown("Map row 0"),"filter hides stale rows");
            N.Edit(5,"第二");menu.Tick();
            Press(menu,"Map bonuses");
            Check(N.Shown("Bonus settings") && N.Label("开局科技 0") && N.Label("加成说明 0") &&
                N.Label("已用点数  0 / 3     已选 0 项") && N.IconSets>0 && !N.Shown("Basic settings") , "map shortcut opens localized perk cards with sprite");
            host.MissingRules=true;host.Selection.Revision++;menu.Tick();
            Check(!N.Shown("Perk card 0") && N.Label("原版无尽规则暂不可用"),"missing native rules hide unusable cards");
            host.MissingRules=false;host.Selection.Revision++;menu.Tick();
            Check(N.Handles==handles+1,"shared icon holds one native handle per room");
            Press(menu,"Perk card 0");Press(menu,"Perk card 1");
            Check(host.SelectedPerks.SequenceEqual(new[]{100,101}) && N.Label("已用点数  3 / 3     已选 2 项") &&
                !N.Enabled("Perk card 2") && N.Enabled("Perk card 0"),"budget disables only unaffordable choices");
            Press(menu,"Later perks");
            Check(N.Label("开局科技 7") && !N.Shown("Perk card 2") && !N.Enabled("Later perks"),"perk paging clears inactive rows");
            Press(menu,"Earlier perks"); Press(menu,"Perk card 0");
            Check(host.SelectedPerks.SequenceEqual(new[]{101}) && N.Enabled("Perk card 3"),"refund re-enables affordable choices");
            Press(menu,"Basic options");
            Check(host.Seed==2222 && host.Growing && N.Shown("Apply seed") && !N.Shown("Bonus settings"),"rule settings survive perks");
            Press(menu,"Maps");
            Press(menu,"Map row 0");
            Check(host.SelectedPerks.Length==0 && N.Label("开局加成  ·  无"),"map change clears previous perk choices");
            Press(menu,"Map bonuses");
            Check(N.Label("本关没有可选的开局加成") && !N.Shown("Perk card 0"),"map without perks shows no old cards");
            Press(menu,"Basic options");Press(menu,"Maps");
            Check(host.Selection.Map==20 && N.Shown("Choose map") && N.Label("已选   ·   第二张地图   ·   本体战役"),"map selection stays on filtered list");
            Check(!N.Enabled("Next map") && N.Label("难度五"),"single hit cannot step outside results");
            int scroll=N.ScrollResets;
            Press(menu,"Map difficulty 1");
            Check(host.Selection.Difficulty==1 && N.Read(5)=="第二" && N.Shown("Choose map") &&
                N.ScrollResets==scroll,"inline real difficulty index keeps search and scroll");
            uint revision=host.Selection.Revision;
            Press(menu,"Map row 0");
            Check(host.Selection.Revision==revision && host.Selection.Difficulty==1,"current map keeps settings");
            Press(menu,"Map difficulty 0");
            N.Edit(5,"");menu.Tick();
            Press(menu,"Map mode 4");
            Check(N.Label("第三张地图   ·   惊涛") && !N.Shown("Map row 1"),"mode limits visible results");
            Press(menu,"Next map");
            Check(host.Selection.Map==-32 && !N.Enabled("Next map"),"map step uses filtered result");
            Press(menu,"Map mode 0");
            N.Edit(5,"-32"); menu.Tick();
            Check(N.Shown("Map row 0") && !N.Shown("Map row 1"),"search signed mission ID");
            N.Edit(5,"战役");menu.Tick();
            Press(menu,"Map row 0");
            Check(host.Selection.Map==20 && N.Shown("Choose map"),"search mode in Chinese");
            Press(menu,"Maps");
            N.Edit(5,"");menu.Tick();
            Press(menu,"Previous map");menu.Tick();
            Press(menu,"Next map");
            Press(menu,"Overview");
            Check(host.Selection.Map == 20 && N.Label("第二张地图"), "host selects next map");
            Press(menu,"Settings");
            Press(menu,"Next difficulty");
            Check(host.Selection.Difficulty == 1 && N.Label("难度二"), "native order preserves actual difficulty index");
            Press(menu, "Leave");
            Check(!host.Active && Room.Closed == 1 && N.Shown(Lobby) && Controls(false)
                && N.Label("已离开房间"), "leave releases room and keeps form visible");
            Press(menu,"Join tab");
            Check(N.Shown("Join") && !N.Shown("Host"),"switch to original join page");
            N.Edit(0, "队友乙");
            N.Edit(1, "32100");
            N.Edit(2, " 127.0.0.1 ");
            N.Edit(3, "012345");
            Room.RejectNext = true;
            Press(menu, "Join");
            Check(N.Label("Rejected fixture request") && Controls(false) && Room.Opened == Room.Closed,
                "failed join disposes partial room and unlocks form");
            Press(menu, "Join");
            var guest = Room.Last;
            Check(N.Label("合作房间   ·   正在连接") && !N.Enabled("Next map"), "pending join cannot edit selection");
            Check(menu.Tick() && N.Label("合作房间   ·   已加入"), "roster handshake opens guest room");
            Check(N.Shown("Copy address") && N.Shown("Copy code"),"guest has same room sharing controls");
            Press(menu,"Copy code");
            Check(N.Clipboard=="012345","guest copies only its own supplied room code");
            Press(menu,"Settings");
            N.Edit(4,"-1");
            Press(menu,"Apply seed");
            Check(guest.Seed==0 && !guest.Ready,"invalid seed rejected");
            N.Edit(4,"1337");
            Press(menu,"Confirm selection");
            Check(!guest.Ready,"guest cannot confirm unsent local seed");
            Press(menu,"Apply seed");
            Check(guest.Seed==1337 && !guest.Ready,"guest applies seed before confirmation");
            Press(menu,"Confirm selection");
            Check(guest.Ready && N.Label("取消确认"), "confirm displayed selection");
            N.Edit(4,"999");
            Press(menu,"Starting perks");Press(menu,"Perk card 2");
            Check(N.Read(4)=="999" && guest.Seed==1337,"perk edits preserve a private seed draft");
            Check(!guest.Ready && guest.SelectedPerks.SequenceEqual(new[]{102}) && N.Label("已选  3 点"),"guest toggles and clears confirmation");
            N.Press("Perk card 2");
            guest.Selection.Revision++;
            menu.Tick();
            Check(guest.SelectedPerks.Length==1,"stale perk click ignored");
            Check(N.Read(4)=="999","remote revision alone does not discard draft");
            guest.Seed=322;guest.Selection.Revision++;menu.Tick();
            Check(N.Read(4)=="322","real room seed change refreshes field");
            Press(menu,"Basic options");Press(menu,"Confirm selection");
            guest.CanStart=true;menu.Tick();
            Check(N.Label("开始游戏") && N.Enabled("Confirm selection"),"guest uses shared launch action");
            Press(menu,"Confirm selection");
            Check(guest.Starts==1,"guest launches from current revision");
            guest.CanStart=false;menu.Tick();
            Press(menu,"Settings");
            Press(menu,"Next difficulty");
            Check(!guest.Ready && guest.Selection.Difficulty == 1 && N.Label("确认选图"), "guest change resets confirmation");
            Press(menu,"Overview");
            Check(!guest.Hosting && guest.Name == "队友乙" && guest.Address == "127.0.0.1"
                && guest.Port == 32100 && guest.Code == "012345" && N.Label("fixture guest") && Controls(true),
                "join trims address and preserves leading zero in code");
            guest.Drop = true;
            Check(menu.Tick() && N.Label("fixture disconnected") && Controls(false) && Room.Opened == Room.Closed,
                "room failure preserved while controls become available");
            N.Edit(3, "");
            Press(menu, "Join");
            Check(Room.Last.Active && Room.Last.Code == "" && Controls(true), "retry without code");
            Press(menu, "Back");
            Check(!N.Shown(Lobby) && N.Shown(Entry) && Room.Opened == Room.Closed, "back closes active room");
            Press(menu, Entry);
            Check(N.Shown(Lobby) && N.Handles == handles && Controls(false) && N.Read(0) == "队友乙",
                "reopen reuses controls and typed values");
            Press(menu,"Create tab");
            Press(menu, "Host");
            N.InGame = true;
            Check(!menu.Tick(), "transition to gameplay requests detach");
        }
        Check(N.Destroyed.SequenceEqual(new[] { Lobby, Entry }) && N.Handles == 0 && Room.Opened == Room.Closed,
            "dispose releases active room, both owned roots and all references");
        Check(Doorstop.Entrypoint.Events.Contains("cancel-observation"), "cancel observation on exit");
        Check(!Doorstop.Entrypoint.Events.Any(e => e.Contains("012345")), "join code absent from menu log");

        N.Reset();
        string config = Directory.CreateDirectory(Path.Combine(root, "BepInEx", "config")).FullName;
        string path = Path.Combine(config, "DnoCoop.Host.ini");
        File.WriteAllText(path, "Port=31415");
        using (var menu = Menu.TryAttach(root))
        {
            Press(menu, Entry);
            Check(N.Read(1) == "31415" && File.ReadAllText(path) == "Port=31415", "read saved host port without rewriting");
            MapCatalog.Fail = true;
            Press(menu, "Host");
            MapCatalog.Fail = false;
            Check(Controls(true) && !N.Enabled("Next map") && N.Label("fixture host"), "catalog failure still displays live room and roster");
            N.RemoveExternally(Lobby);
            Check(!menu.Tick(), "destroyed lobby requests detach");
        }
        Check(N.Handles == 0 && Room.Opened == Room.Closed && N.Destroyed.SequenceEqual(new[] { Entry }),
            "detach skips destroyed root and releases room");

        N.Reset();
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        using (var menu = Menu.TryAttach(root))
        {
            Press(menu, Entry);
            Check(N.Shown(Lobby) && N.Read(1) == "27180" && Controls(false), "locked port history falls back to default");
        }
        Check(File.ReadAllText(path) == "Port=31415", "locked port history remains unchanged");

        N.Reset();
        using (var menu = Menu.TryAttach(root))
        {
            N.InEditor = true;
            Check(!menu.Tick(), "transition to editor requests detach");
        }
        Check(N.Handles == 0 && N.Destroyed.SequenceEqual(new[] { Entry }), "dispose before opening lobby");
        N.Reset();
        MapCatalog.Large=true;
        using(var menu=Menu.TryAttach(root))
        {
            Press(menu,Entry);Press(menu,"Host");Press(menu,"Maps");
            var host=Room.Last;
            Check(N.Label("1 / 3   ·   51 张") && N.Enabled("Next page") && N.Shown("Map row 23"),"bounded first page");
            Press(menu,"Next page");Press(menu,"Next page");
            Check(!N.Enabled("Next page") && !N.Shown("Map row 3") && N.Shown("Map row 2"),"last page removes old controls");
            Press(menu,"Map row 2");
            Check(host.Selection.Map==50 && N.Shown("More difficulties"),"last row targets real map");
            Press(menu,"More difficulties");Press(menu,"Map difficulty 1");
            Check(host.Selection.Difficulty==3 && !N.Shown("Map difficulty 2"),"extra difficulty page uses original index");
            Press(menu,"Next map");
            Check(host.Selection.Map==0 && host.Selection.Difficulty==3 && N.Label("1 / 3   ·   51 张"),"navigation wraps and preserves compatible difficulty");
            N.Press("Map row 1");
            host.Select(7,4,host.Selection.Revision);
            menu.Tick();
            Check(host.Selection.Map==7,"stale row click discarded after revision change");
            Press(menu,"Map mode 4");Check(N.Label("无匹配的关卡"),"empty category");
            Press(menu,"Map mode 0");Check(N.Shown("Map row 0"),"all restores results");
        }
        MapCatalog.Large=false;
        Check(N.Handles==0 && Room.Opened==Room.Closed,"large lists reuse and release controls");
        Doorstop.Entrypoint.Supported=true;
        foreach(bool host in new[]{true,false})
        {
            N.Reset();
            using(var menu=Menu.TryAttach(root))
            {
                Press(menu,Entry);
                if(host)Press(menu,"Host");
                else
                {
                    Press(menu,"Join tab");Press(menu,"Join");menu.Tick();
                    Check(N.Label("准备"),"guest can ready in a playable room");
                    Press(menu,"Confirm selection");
                }
                Room.Last.CanStart=true;menu.Tick();
                Press(menu,"Confirm selection");
                Check(Room.Last.Starts==1 && Doorstop.Entrypoint.Transferred==null,
                    "local request waits for network commit host="+host);
                Room.Last.Started=true;
                Check(!menu.Tick() && Doorstop.Entrypoint.Transferred==Room.Last,"committed room detaches host="+host);
            }
            Check(Room.Last.Active && N.Handles==0 && Doorstop.Entrypoint.Cancellations==0,
                "disposed menu releases sprites and keeps transport alive host="+host);
            Doorstop.Entrypoint.Transferred.Dispose();
            Doorstop.Entrypoint.Transferred=null;
        }
        N.Reset();
        using(var menu=Menu.TryAttach(root))
        {
            Press(menu,Entry);Press(menu,"Host");
            Doorstop.Entrypoint.Refuse=Room.Last.Started=true;
            Check(menu.Tick() && !Room.Last.Active && Doorstop.Entrypoint.Transferred==null &&
                Doorstop.Entrypoint.Cancellations==1 && Controls(false),"lost backend releases room and keeps menu");
            Press(menu,"Host");Press(menu,"Leave");
            Check(Doorstop.Entrypoint.Cancellations==2,"ordinary leave releases unused adapter");
        }
        Check(Room.Opened==Room.Closed && N.Handles==0,"no leaks across handoff and refusal");
        Console.WriteLine("Checks passed " + checks);
    }
}
