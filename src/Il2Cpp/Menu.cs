using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Doorstop;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // All controls are native uGUI objects. A Toggle with no group latches a
    // click until the next poll, without delegates crossing the two runtimes.
    internal sealed partial class Menu : IDisposable
    {
        readonly List<N.Ref> handles = new List<N.Ref>();
        readonly string directory;
        N.Ref owner, font, entry, page, open, host, join, back, leave, status;
        N.Ref nickname, port, address, code, seed, applySeed, growth, growthLabel;
        N.Ref formPanel, roomPanel, roomTitle, rosterLabel, mapLabel, difficultyLabel, messageLabel;
        N.Ref prevMap, nextMap, prevLevel, nextLevel, confirm, confirmLabel;
        MapCatalog.Map[] maps;
        uint displayedRevision;
        int? displayedSeed, seedMap;
        bool confirmed, canEdit, canLaunch;
        string lastRoster, lastMessage, selectionError;
        Room room;
        NativeMatch prepared;
        bool visible, connected;
        string lastStatus;
        float pageScale = 1f;

        // Match CooperativeNativePage. The main menu entry already uses the
        // options button's native font size and is created before BuildPage.
        internal static float PageScale(int screenHeight,float canvasScale)
        {
            if (screenHeight <= 0 || float.IsNaN(canvasScale) || float.IsInfinity(canvasScale)) return 1f;
            return Math.Max(.8f,Math.Min(2f,screenHeight / (1080f * Math.Max(.1f,canvasScale))));
        }

        Menu(string directory) { this.directory = directory; }

        N.Ref Keep(P obj)
        {
            var handle = new N.Ref(obj);
            handles.Add(handle);
            return handle;
        }

        static bool MainScreen(P menu)
        {
            return N.Alive(menu) && !N.Bool(N.Field(menu,"inGame")) && !N.Bool(N.Field(menu,"inMapEditor"))
                && N.Bool(N.Call(N.Call(menu,"get_gameObject"),"get_activeInHierarchy"));
        }

        internal static Menu TryAttach(string directory)
        {
            P menu = N.Static("UnityEngine.Object","FindObjectOfType",N.TypeOf("UI.MainMenuScripts.MainMenu"));
            if (!MainScreen(menu)) return null;
            P template = N.Field(menu,"optionsButton");
            if (!N.Alive(template)) return null;
            P transform = N.Call(template,"get_transform");
            P parent = N.Call(transform,"get_parent");
            P text = N.ChildComponent(template,"TMPro.TMP_Text");
            if (!N.Alive(parent) || !N.Alive(text)) return null;
            P face = N.Call(text,"get_font");
            if (!N.Alive(face)) return null;
            var result = new Menu(directory);
            try
            {
                result.owner = result.Keep(menu);
                result.font = result.Keep(face);
                float size = Math.Max(18,Math.Min(54,N.Float(N.Call(text,"get_fontSize"))));
                P rect = result.Node("DnoCoop multiplayer",parent,0,0,0,0,1);
                N.SetInt(rect,"SetSiblingIndex",N.Int(N.Call(transform,"GetSiblingIndex")));
                N.Pair(rect,"set_sizeDelta",size*7,size*1.55f);
                P layout = Add(rect,"UnityEngine.UI.LayoutElement");
                N.SetFloat(layout,"set_minHeight",size*1.4f);
                N.SetFloat(layout,"set_preferredHeight",size*1.55f);
                N.SetFloat(layout,"set_preferredWidth",size*7);
                result.open = result.Button(rect,"多人游戏",true,size);
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        static P GameObject(P rect) { return N.Call(rect,"get_gameObject"); }
        static P Add(P rect,string type)
        {
            return N.Need(N.Call(GameObject(rect),"AddComponent",N.TypeOf(type)),type);
        }
        static void Show(P rect) { N.SetInt(GameObject(rect),"SetActive",1); }

        // Build under inactive roots so Awake/OnEnable cannot see partially
        // wired inputs. Only our own two roots are destroyed on detach.
        P Node(string name,P parent,float left,float bottom,float right,float top,int root=0)
        {
            P go = N.NewObject(name);
            if (root == 1) entry = Keep(go);
            if (root == 2) page = Keep(go);
            N.SetInt(go,"SetActive",0);
            P rect = N.Need(N.Call(go,"AddComponent",N.TypeOf("UnityEngine.RectTransform")),"RectTransform");
            N.Parent(rect,parent);
            N.Pair(rect,"set_anchorMin",left,bottom);
            N.Pair(rect,"set_anchorMax",right,top);
            N.Pair(rect,"set_offsetMin",0,0);
            N.Pair(rect,"set_offsetMax",0,0);
            return rect;
        }

        static P Background(P rect,float r,float g,float b,float alpha=1)
        {
            P image = Add(rect,"UnityEngine.UI.Image");
            N.Color(image,r,g,b,alpha);
            return image;
        }

        P Label(P parent,string text,float size,float left=0,float bottom=0,float right=1,float top=1,
            bool accent=false,bool input=false)
        {
            P rect = Node("Label",parent,left,bottom,right,top);
            P label = Add(rect,"TMPro.TextMeshProUGUI");
            N.Call(label,"set_font",font.Value);
            N.SetInt(label,"set_richText",0);
            N.SetInt(label,"set_raycastTarget",0);
            N.SetInt(label,"set_alignment",input ? 513 : 514);
            size *= pageScale;
            N.SetFloat(label,"set_fontSize",size);
            N.SetFloat(label,"set_fontSizeMin",12 * pageScale);
            N.SetFloat(label,"set_fontSizeMax",size);
            N.SetInt(label,"set_enableAutoSizing",input ? 0 : 1);
            if (accent) N.Color(label,.72f,.70f,.68f,1);
            else N.Color(label,.95f,.92f,.87f,1);
            N.Call(label,"set_text",N.StringValue(text));
            Show(rect);
            return label;
        }

        N.Ref Button(P rect,string text,bool primary,float size=26,bool updateLabel=false,bool ruleCaption=false,List<N.Ref> captions=null)
        {
            P bg = primary ? Background(rect,.77f,.52f,.35f) : Background(rect,.20f,.18f,.18f);
            P toggle = Add(rect,"UnityEngine.UI.Toggle");
            N.Call(toggle,"set_targetGraphic",bg);
            N.SetInt(toggle,"SetIsOnWithoutNotify",0);
            P caption = Label(rect,text,size,.04f,.04f,.96f,.96f);
            if (primary) N.Color(caption,.09f,.07f,.06f,1);
            if (captions!=null) captions.Add(Keep(caption));
            if (updateLabel) confirmLabel = Keep(caption);
            else if (ruleCaption) growthLabel = Keep(caption);
            Show(rect);
            return Keep(toggle);
        }

        N.Ref Input(P parent,string initial,int max,float x,float y,float end)
        {
            P rect = Node("Field",parent,x,y,end,y+.09f);
            P bg = Background(rect,.10f,.09f,.09f);
            P view = Node("Viewport",rect,.04f,.04f,.96f,.96f);
            Add(view,"UnityEngine.UI.RectMask2D");
            P text = Label(view,"",23,0,0,1,1,false,true);
            Show(view);
            P field = Add(rect,"TMPro.TMP_InputField");
            N.Call(field,"set_targetGraphic",bg);
            N.Call(field,"set_textViewport",view);
            N.Call(field,"set_textComponent",text);
            N.SetInt(field,"set_richText",0);
            N.SetInt(field,"set_characterLimit",max);
            N.Call(field,"set_text",N.StringValue(initial));
            Show(rect);
            return Keep(field);
        }

        string DefaultPort()
        {
            string file = Path.Combine(directory,@"BepInEx\config\DnoCoop.Host.ini");
            try
            {
                if (File.Exists(file) && new FileInfo(file).Length <= 16384)
                    foreach (string line in File.ReadAllLines(file))
                    {
                        int n;
                        if (line.StartsWith("Port=",StringComparison.OrdinalIgnoreCase) &&
                            int.TryParse(line.Substring(5),out n) && n > 0 && n <= 65535)
                            return n.ToString(CultureInfo.InvariantCulture);
                    }
            }
            catch (IOException) { Entrypoint.Log("Using default port: Host.ini unavailable"); }
            catch (UnauthorizedAccessException) { Entrypoint.Log("Using default port: Host.ini inaccessible"); }
            return "27180";
        }

        void BuildPage()
        {
            P canvas = N.Need(N.Call(N.Call(owner.Value,"get_gameObject"),"GetComponentInParent",
                N.TypeOf("UnityEngine.Canvas")),"main menu canvas");
            P shade = Node("DnoCoop lobby",N.Call(canvas,"get_transform"),0,0,1,1,2);
            P layer = Add(shade,"UnityEngine.Canvas");
            N.SetInt(layer,"set_overrideSorting",1);
            N.SetInt(layer,"set_sortingOrder",100);
            Add(shade,"UnityEngine.UI.GraphicRaycaster");
            pageScale = PageScale(N.Int(N.Static("UnityEngine.Screen","get_height")),
                N.Float(N.Call(canvas,"get_scaleFactor")));
            BuildLayout(shade);
            SetRoomControls(false);
        }

        void SetRoomControls(bool active)
        {
            connected = active;
            SetNavigation(active ? 0 : entryTab);
            N.SetInt(formPanel.Value,"SetActive",active ? 0 : 1);
            N.SetInt(roomPanel.Value,"SetActive",active ? 1 : 0);
            lastRoster = lastMessage = selectionError = null;
            displayedRevision = uint.MaxValue;
            displayedSeed = seedMap = null;
            canLaunch = canEdit = confirmed = false;
            foreach (var c in new[] { prevMap, nextMap, prevLevel, nextLevel, confirm, applySeed, growth })
                N.SetInt(c.Value,"SetIsOnWithoutNotify",0);
            foreach (var c in new[] { host, join, nickname, port, address, code })
                N.SetInt(c.Value,"set_interactable",active ? 0 : 1);
            N.SetInt(leave.Value,"set_interactable",active ? 1 : 0);
        }

        static bool Pressed(N.Ref button)
        {
            if (!N.Bool(N.Call(button.Value,"get_isOn"))) return false;
            N.SetInt(button.Value,"SetIsOnWithoutNotify",0);
            return true;
        }
        static string Value(N.Ref field) { return N.Text(N.Call(field.Value,"get_text")).Trim(); }

        void Status(string value)
        {
            if (value == lastStatus) return;
            N.Call(status.Value,"set_text",N.StringValue(value));
            lastStatus = value;
        }

        void StartRoom(bool hosting)
        {
            try
            {
                int number;
                if (!int.TryParse(Value(port),NumberStyles.None,CultureInfo.InvariantCulture,out number))
                    throw new InvalidDataException("请填写正确的端口号。");
                room = new Room(directory,Value(nickname),Entrypoint.Fingerprint());
                try { maps = MapCatalog.ReadOfficial(owner.Value,Entrypoint.Log,ReadBonuses); }
                catch (Exception ex)
                {
                    Entrypoint.Log("Catalog unavailable: " + ex);
                    maps = new MapCatalog.Map[0];
                }
                Entrypoint.Log("Official map count " + maps.Length);
                Entrypoint.Log("Perk maps=" + Array.FindAll(maps,m=>m.Bonuses.Items.Length>0).Length +
                    " icons=" + spriteHandles.Count);
                prepared=Entrypoint.PrepareMatch(hosting,owner.Value);
                NativeMatch.ConfigureRoom(prepared,room,(id,diff) => {
                    var entry=Array.Find(maps,m=>m.Id==id);
                    if(entry!=null && entry.Mode==1 && entry.Group=="战争迷雾" && !MapCatalog.DlcInstalled())
                        throw new InvalidDataException("战争迷雾尚未安装或不可用。");
                    return MapCatalog.Resolve(maps,id,diff);
                });
                NativeLobby.Configure(room,() => owner.Value,maps);
                if (hosting)
                {
                    room.Host(number);
                    if (maps.Length > 0) room.Select(maps[0].Id,maps[0].Difficulties[0].Index,0);
                }
                else room.Join(Value(address),number,Value(code));
                Entrypoint.Log(hosting ? "Lobby listening" : "Join requested");
            }
            catch (Exception e)
            {
                Disconnect();
                Entrypoint.Log("Lobby error " + e.GetType().Name);
                Status(e is InvalidDataException ? e.Message : "无法打开房间，请检查网络、端口和配置。");
            }
        }

        static void Put(N.Ref labelRef,string text)
        {
            N.Call(labelRef.Value,"set_text",N.StringValue(text));
        }

        // Consume each click against the selection that was actually painted,
        // not a newer revision which might have arrived during this poll.
        void DrawRoom()
        {
            string state = room.Status();
            if (lastRoster != state)
            {
                Put(roomTitle,room.IsHost ? "合作房间   ·   房间已创建" :
                    room.Joined ? "合作房间   ·   已加入" : "合作房间   ·   正在连接");
                DrawPlayers(state);
                Entrypoint.Log(room.IsHost ? "Room view: host" :
                    room.Joined ? "Room view: verified guest" : "Room view: connecting");
                lastRoster = state;
            }
            var current = room.Selection;
            uint revision = current == null ? 0u : current.Revision;
            bool edit = room.Joined && current != null && !room.PendingEdit && !room.Started;
            bool launch=edit && room.CanStart;
            if (revision != displayedRevision || confirmed != room.Ready || canEdit != edit || launch!=canLaunch)
            {
                bool reset = displayedRevision != revision;
                if (reset)
                {
                    selectionError = null;
                    // A teammate's perk edit advances the revision while we may be
                    // typing a seed. Only replace the draft on a new map or seed.
                    if (!room.HasRules || current == null || seedMap != current.Map || displayedSeed != room.Seed)
                        Put(seed,room.HasRules ? room.Seed.ToString(CultureInfo.InvariantCulture) : "");
                    displayedSeed=room.HasRules ? (int?)room.Seed : null;
                    seedMap=current==null ? null : (int?)current.Map;
                    if (current != null) NativeLobby.Inspect(owner.Value,room);
                }
                Put(growthLabel,!room.HasRules ? "规则不可用" : room.Growing ? "敌军生命值递增" : "敌军生命值固定");
                N.SetInt(seed.Value,"set_interactable",edit && room.HasRules ? 1 : 0);
                N.SetInt(applySeed.Value,"set_interactable",edit && room.HasRules ? 1 : 0);
                N.SetInt(growth.Value,"set_interactable",edit && room.HasRules ? 1 : 0);
                if (reset && current != null)
                    Entrypoint.Log("Room selection revision=" + revision + " map=" + current.Map +
                        " difficultyIndex=" + current.Difficulty + " perks=" + room.SelectedPerks.Length);
                displayedRevision = revision;
                confirmed = room.Ready;
                canEdit = edit;
                canLaunch=launch;
                var map = current == null ? null : Array.Find(maps,m => m.Id == current.Map);
                var level = map == null ? null : Array.Find(map.Difficulties,d => d.Index == current.Difficulty);
                Put(mapLabel,map == null ? "等待关卡信息" : map.Title);
                Put(difficultyLabel,level == null ? "尚未选择难度" : level.Name);
                DrawTabs(map,level,edit);
                Put(confirmLabel,launch ? "开始游戏" : prepared!=null && room.HasRules ?
                    (room.IsHost ? "等待全员准备" : confirmed ? "取消准备" : "准备") : room.IsHost ? (confirmed ? "全员已确认选图" : "等待队友确认选图") : confirmed ? "取消确认" : "确认选图");
                foreach (var c in new[] { prevLevel, nextLevel })
                    N.SetInt(c.Value,"set_interactable",edit && map != null && map.Difficulties.Length > 1 ? 1 : 0);
                N.SetInt(confirm.Value,"set_interactable",edit && (launch || !room.IsHost) ? 1 : 0);
            }
            string message = selectionError ?? (!room.Joined ? "正在校验房间和游戏版本" :
                maps.Length == 0 ? "没有读到可用的官方关卡，仍可在此等待队友。" :
                room.PendingEdit ? "正在同步房间请求" :
                launch ? "全员已准备，任一队友均可开始游戏。" :
                !string.IsNullOrEmpty(room.EditStatus) ? room.EditStatus :
                prepared!=null && room.HasRules ? "全员准备后，任一队友均可开始游戏。" :
                room.HasRules ? "确认设置后仍需等待原生开局适配。" : "当前可同步关卡设置，尚不能进入合作对局。");
            if (lastMessage != message) { Put(messageLabel,message); lastMessage = message; }
        }

        void EditSelection()
        {
            int stepMap = (Pressed(nextMap) ? 1 : 0) - (Pressed(prevMap) ? 1 : 0);
            int stepLevel = (Pressed(nextLevel) ? 1 : 0) - (Pressed(prevLevel) ? 1 : 0);
            bool accept = Pressed(confirm);
            bool apply = Pressed(applySeed), change = Pressed(growth);
            if (!canEdit || (stepMap == 0 && stepLevel == 0 && !accept && !apply && !change)) return;
            var selected = room.Selection;
            if (selected == null || selected.Revision != displayedRevision) return;
            try
            {
                selectionError = null;
                if (room.HasRules && (apply || change || accept))
                {
                    int value;
                    if (!int.TryParse(Value(seed),NumberStyles.None,CultureInfo.InvariantCulture,out value))
                    {
                        selectionError = "种子须为 0 到 2147483647 之间的整数。";
                        return;
                    }
                    if (apply || change)
                    {
                        room.EditRules(displayedRevision,value,change ? !room.Growing : room.Growing);
                        return;
                    }
                    if (room.Seed != value)
                    {
                        selectionError = "请先应用种子，或改回房间种子 " + room.Seed;
                        return;
                    }
                }
                int index = Array.FindIndex(maps,m => m.Id == selected.Map);
                if (index < 0) throw new InvalidDataException("本机没有匹配的地图。");
                if (stepMap == 0 && stepLevel == 0)
                {
                    if (canLaunch)
                    {
                        if(room.CanStart)room.Start(displayedRevision);
                    }
                    else if (!room.IsHost) room.SetReady(displayedRevision,!confirmed);
                    return;
                }
                if(stepMap!=0)
                {
                    if(tab!=1 || filter!=Value(search) || listRevision!=displayedRevision ||
                        filtered==null || filtered.Length==0) return;
                    int at=Array.IndexOf(filtered,index);
                    int next=at<0 ? (stepMap>0 ? 0 : filtered.Length-1) :
                        (at+filtered.Length+stepMap)%filtered.Length;
                    SelectRow(filtered[next]);
                    revealIndex=next;
                    return;
                }
                var target = maps[index];
                int count = target.Difficulties.Length;
                int d = Array.FindIndex(target.Difficulties,level => level.Index == selected.Difficulty);
                int option = d < 0 ? 0 : (d + count + stepLevel) % count;
                room.Select(target.Id,target.Difficulties[option].Index,displayedRevision);
            }
            catch (Exception ex)
            {
                selectionError = "选图未生效，请确认当前房间状态。";
                Entrypoint.Log("Lobby edit failed " + ex.GetType().Name);
            }
        }

        void Disconnect()
        {
            if (room == null) return;
            room.Dispose();
            room = null;
            var pending=prepared;
            prepared=null;
            Entrypoint.CancelMatch(pending);
            maps=null;
            ClearBonuses();
            Entrypoint.Log("Lobby closed");
        }

        internal bool Tick()
        {
            if (!MainScreen(owner.Value) || !N.Alive(entry.Value) || (page != null && !N.Alive(page.Value)))
                return false;
            if (!visible)
            {
                if (!Pressed(open)) return true;
                if (page == null) BuildPage();
                Status(entryTab == 0 ? "创建房间只需昵称和端口" : "请填写房主地址和端口");
                N.SetInt(page.Value,"SetActive",1);
                visible = true;
                Entrypoint.Log("Lobby opened");
                Entrypoint.InspectLobby();
                return true;
            }
            HandleNavigation();
            bool close = Pressed(back), disconnect = Pressed(leave);
            bool create = Pressed(host), connect = Pressed(join);
            if (close || disconnect)
            {
                Entrypoint.CancelObservation();
                Disconnect();
                Status("已离开房间");
                if (close) { N.SetInt(page.Value,"SetActive",0); visible = false; }
            }
            else if (!connected && (create || connect)) StartRoom(create);
            if (room != null)
            {
                if (connected) EditSelection();
                room.Tick();
                if (!room.Active) { Status(room.Status()); Disconnect(); }
                else if(room.Started)
                {
                    try
                    {
                        Entrypoint.EnterMatch(prepared,ref room);
                        prepared=null;
                        return false;
                    }
                    catch(Exception ex)
                    {
                        Entrypoint.Log("Room handoff refused role="+(room.IsHost?"host":"guest")+
                            " error="+ex.GetType().Name);
                        Disconnect();
                        Status("联机开局条件已变化，请重新进入房间。");
                    }
                }
            }
            if (connected != (room != null)) SetRoomControls(room != null);
            if (connected) { DrawRoom(); UpdateList(); UpdateBonuses(); }
            return true;
        }

        public void Dispose()
        {
            try
            {
                Disconnect();
                ClearBonuses();
                foreach (var item in new[] { page, entry })
                    if (item != null && N.Alive(item.Value))
                    {
                        N.SetInt(item.Value,"SetActive",0);
                        N.Static("UnityEngine.Object","Destroy",item.Value);
                    }
            }
            finally
            {
                foreach (var handle in handles) handle.Dispose();
                handles.Clear();
            }
        }
    }
}
