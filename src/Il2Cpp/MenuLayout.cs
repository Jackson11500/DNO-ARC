using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Doorstop;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // CooperativeNativePage used a dark backdrop and two separate surfaces.
    // Keep the same Canvas anchors. Only the list viewport scrolls.
    internal sealed partial class Menu
    {
        int entryTab, tab, listPage;
        const int PageSize = 24, VisibleRows=5, LevelCount=6;
        static readonly int[] Modes={0,1,2,5,4,3};
        readonly List<N.Ref> modeButtons=new List<N.Ref>(), modeLabels=new List<N.Ref>();
        readonly List<N.Ref> levelButtons=new List<N.Ref>(), levelLabels=new List<N.Ref>();
        readonly int[] levels=new int[LevelCount];
        N.Ref picked, moreLevels, rulesBody, rulesNotice;
        int mode, levelPage, revealIndex=-1;
        uint listRevision;
        bool dirtyList;
        readonly List<N.Ref> navigation = new List<N.Ref>(), highlights = new List<N.Ref>();
        readonly List<N.Ref> tabs = new List<N.Ref>(), playerRows = new List<N.Ref>();
        readonly List<N.Ref> listRows = new List<N.Ref>(), listLabels = new List<N.Ref>();
        readonly int[] indices = new int[PageSize];
        N.Ref formTitle, hostPanel, joinPanel, settingsTitle, settingDifficulty;
        N.Ref copyAddress, copyCode, search, listStatus, previousPage, nextPage, scrollRef, listContent;
        string filter;
        int[] filtered;
        N.Ref saveStatus, saveRows, prevSaves, nextSaves;
        int savePage;
        Task<string[]> pendingSaves;
        string[] saves = new string[0];

        static void Active(N.Ref obj,bool value)
        {
            N.SetInt(obj.Value,"SetActive",value ? 1 : 0);
        }

        P Heading(P parent,string title,float left,float bottom,float right,float top,float size)
        {
            P label=Label(parent,title,size,left,bottom,right,top);
            N.SetInt(label,"set_alignment",513);
            N.SetInt(label,"set_fontStyle",1);
            return label;
        }

        void Nav(P parent,string id,string title,int row)
        {
            float y=.765f-.084f*row;
            var toggle=Button(Node(id,parent,.06f,y,.94f,y+.067f),title,false,21);
            navigation.Add(toggle);
            highlights.Add(Keep(N.Call(toggle.Value,"get_targetGraphic")));
        }

        P Tab(P parent,string title)
        {
            P rect=Node(title,parent,.035f,.195f,.965f,.965f);
            tabs.Add(Keep(GameObject(rect)));
            return rect;
        }

        void BuildLayout(P shade)
        {
            Background(shade,.018f,.016f,.02f,.76f);
            Heading(shade,"多人游戏",.09f,.85f,.91f,.94f,38);
            P nav=Node("Navigation",shade,.09f,.12f,.265f,.84f);
            Background(nav,.11f,.10f,.105f,.98f);
            Heading(nav,"多人合作",.06f,.855f,.94f,.976f,27);
            Nav(nav,"Create tab","创建房间",0);
            Nav(nav,"Join tab","加入游戏",1);
            Nav(nav,"Overview","房间概览",0);
            Nav(nav,"Maps","选择关卡",1);
            Nav(nav,"Settings","关卡设置",2);
            Nav(nav,"Saves","合作存档",3);
            leave=Button(Node("Leave",nav,.06f,.429f,.94f,.496f),"离开大厅",false,21);
            back=Button(Node("Back",nav,.06f,.05f,.94f,.117f),"返回主菜单",false,21);
            Show(nav);
            P panel=Node("Content surface",shade,.28f,.12f,.91f,.84f);
            Background(panel,.11f,.10f,.105f,.98f);
            P body=Node("Connection form",panel,.035f,.04f,.965f,.96f);
            formPanel=Keep(GameObject(body));
            formTitle=Keep(Heading(body,"创建房间",0,.90f,.94f,1,28));
            Label(body,"局域网 / EasyTier    ·    当前可建房和选图，暂不能开局",21,0,.796f,1,.89f,true);
            Label(body,"昵称",21,0,.71f,.48f,.79f);
            Label(body,"端口",21,.52f,.71f,1,.79f);
            nickname=Input(body,"玩家",24,0,.61f,.48f);
            port=Input(body,DefaultPort(),5,.52f,.61f,1);
            P create=Node("Host form",body,0,0,1,1);
            hostPanel=Keep(GameObject(create));
            Label(create,"人数上限和加入码沿用房主配置",21,0,.42f,1,.56f,true);
            host=Button(Node("Host",create,.22f,.235f,.78f,.34f),"创建房间",true,23);
            P connect=Node("Guest form",body,0,0,1,1);
            joinPanel=Keep(GameObject(connect));
            Label(connect,"房主 IPv4 地址",21,0,.50f,.48f,.58f);
            Label(connect,"加入码（免码时留空）",21,.52f,.50f,1,.58f);
            address=Input(connect,"",15,0,.39f,.48f);
            code=Input(connect,"",6,.52f,.39f,1);
            join=Button(Node("Join",connect,.22f,.235f,.78f,.34f),"加入房间",true,23);
            status=Keep(Label(body,"",21,.02f,.04f,.98f,.203f,true));
            P detail=Node("Cooperative room",panel,0,0,1,1);
            roomPanel=Keep(GameObject(detail));
            P overview=Tab(detail,"Room overview");
            roomTitle=Keep(Heading(overview,"合作房间",0,.86f,.67f,1,27));
            rosterLabel=Keep(Label(overview,"",20,0,.65f,.66f,.85f,true));
            copyAddress=Button(Node("Copy address",overview,0,.514f,.365f,.625f),"复制手动加入地址",false,19);
            copyCode=Button(Node("Copy code",overview,.38f,.514f,.66f,.625f),"复制加入码",false,19);
            P card=Node("Current selection",overview,0,.025f,.66f,.47f);
            Background(card,.16f,.145f,.145f);
            Heading(card,"当前关卡",.055f,.695f,.95f,.95f,20);
            mapLabel=Keep(Heading(card,"",.055f,.35f,.95f,.695f,26));
            difficultyLabel=Keep(Label(card,"",21,.055f,.07f,.95f,.345f,true));
            Show(card);
            P players=Node("Player panel",overview,.69f,.025f,1,.995f);
            Background(players,.16f,.145f,.145f);
            Heading(players,"玩家",.06f,.82f,.97f,.985f,24);
            for(int i=0;i<6;++i)
            {
                float y=.695f-i*.129f;
                playerRows.Add(Keep(Label(players,"",18,.06f,y,.94f,y+.121f)));
            }
            Show(players);
            P levels=Tab(detail,"Choose map");
            Heading(levels,"选择关卡",0,.88f,.2f,1,25);
            Label(levels,"搜索",17,.205f,.894f,.29f,.984f,true);
            prevMap=Button(Node("Previous map",levels,.685f,.894f,.835f,.984f),"上一张",false,19);
            nextMap=Button(Node("Next map",levels,.85f,.894f,1,.984f),"下一张",false,19);
            P settings=Tab(detail,"Map settings");
            settingsTitle=Keep(Heading(settings,"关卡设置",0,.86f,.545f,1,25));
            P basic=Node("Basic settings",settings,0,0,1,1);
            basicSettings=Keep(GameObject(basic));
            prevLevel=Button(Node("Previous difficulty",basic,0,.67f,.245f,.795f),"上一难度",false,21);
            settingDifficulty=Keep(Label(basic,"",24,.255f,.66f,.745f,.805f));
            nextLevel=Button(Node("Next difficulty",basic,.755f,.67f,1,.795f),"下一难度",false,21);
            P rules=Node("Endless rules",basic,0,0,1,1);
            rulesBody=Keep(GameObject(rules));
            Label(rules,"地图种子",21,0,.45f,.225f,.59f);
            seed=Input(rules,"0",10,.24f,.478f,.66f);
            applySeed=Button(Node("Apply seed",rules,.68f,.46f,1,.586f),"应用种子",false,21);
            growth=Button(Node("Health rule",rules,0,.245f,1,.385f),"生命值固定",false,21,false,true);
            Label(rules,"0 为随机种子。改动后需要队友重新确认。",19,0,.045f,1,.195f,true);
            Show(rules);
            rulesNotice=Keep(Label(basic,"",20,.03f,.19f,.97f,.57f,true));
            Show(basic);
            BuildList(levels);
            BuildBonuses(levels,settings);
            P archive=Tab(detail,"Checkpoint list");
            Heading(archive,"本机合作存档",0,.85f,1,1,27);
            saveRows=Keep(Label(archive,"",21,.025f,.207f,.975f,.845f));
            prevSaves=Button(Node("Earlier saves",archive,0,.035f,.19f,.16f),"上一页",false,19);
            nextSaves=Button(Node("Later saves",archive,.81f,.035f,1,.16f),"下一页",false,19);
            saveStatus=Keep(Label(archive,"",19,.2f,.035f,.8f,.16f,true));
            messageLabel=Keep(Label(detail,"",18,.033f,.045f,.63f,.162f,true));
            confirm=Button(Node("Confirm selection",detail,.66f,.052f,.965f,.155f),"确认选图",true,21,true);
            Show(panel);
        }

        void BuildList(P levels)
        {
            search=Input(levels,"",48,.30f,.894f,.67f);
            for(int i=0;i<Modes.Length;i++)
            {
                float x=(float)i/Modes.Length;
                modeButtons.Add(Button(Node("Map mode "+Modes[i],levels,x,.786f,x+.158f,.864f),
                    "",false,18,false,false,modeLabels));
            }
            P view=Node("Scrollable content",levels,0,.276f,1,.766f);
            Background(view,.105f,.095f,.10f);
            Add(view,"UnityEngine.UI.RectMask2D");
            P scroll=Add(view,"UnityEngine.UI.ScrollRect");
            N.SetInt(scroll,"set_horizontal",0);
            N.SetInt(scroll,"set_vertical",1);
            N.SetFloat(scroll,"set_scrollSensitivity",48 * pageScale);
            N.Call(scroll,"set_viewport",view);
            P content=Node("Content",view,0,0,1,1);
            N.Pair(content,"set_pivot",.5f,1);
            N.Call(scroll,"set_content",content);
            scrollRef=Keep(scroll); listContent=Keep(content);
            for(int i=0;i<PageSize;i++)
            {
                P row=Node("Map row "+i,content,0,0,1,1);
                listRows.Add(Button(row,"",false,20,false,false,listLabels));
            }
            Show(content); Show(view);
            previousPage=Button(Node("Previous page",levels,0,.177f,.121f,.258f),"上一页",false,17);
            nextPage=Button(Node("Next page",levels,.129f,.177f,.25f,.258f),"下一页",false,17);
            listStatus=Keep(Label(levels,"",17,.258f,.177f,.433f,.258f,true));
            picked=Keep(Heading(levels,"",.44f,.168f,.762f,.259f,18));
            for(int i=0;i<LevelCount;i++)
            {
                float x=i*.146f;
                levelButtons.Add(Button(Node("Map difficulty "+i,levels,x,.015f,x+.137f,.139f),
                    "",false,18,false,false,levelLabels));
            }
            moreLevels=Button(Node("More difficulties",levels,.878f,.015f,1,.139f),"更多",false,17);
        }

        void SetNavigation(int index)
        {
            if(connected)tab=index;else entryTab=index;
            int selected=connected ? tab+2 : entryTab;
            for(int i=0;i<navigation.Count;i++)
            {
                SetVisible(navigation[i],connected==(i>=2));
                P graphic=highlights[i].Value;
                if(i==selected)N.Color(graphic,.34f,.25f,.21f,1);
                else N.Color(graphic,.2f,.18f,.18f,1);
            }
            Active(hostPanel,entryTab==0);
            Active(joinPanel,entryTab==1);
            Put(formTitle,entryTab==0 ? "创建房间" : "加入游戏");
            SetVisible(leave,connected);
            for(int i=0;i<tabs.Count;i++)Active(tabs[i],connected && i==tab);
            if(connected && tab==1)dirtyList=true;
            if(connected && tab==3)
            {
                saves=new string[0];
                savePage=0;
                ShowSaves();
                Put(saveRows,"正在读取本机存档列表…");
                if(pendingSaves==null)
                {
                    string sourceDirectory=directory;
                    pendingSaves=Task.Run(() => SaveList.Read(sourceDirectory));
                }
            }
            if(!connected)
            {
                Put(search,"");
                listPage=mode=levelPage=0;
                perkTab=false;
                filter=null; filtered=null; revealIndex=-1;
                foreach(var c in new[]{prevMap,nextMap})N.SetInt(c.Value,"set_interactable",0);
                saves=new string[0];
            }
        }

        static void SetVisible(N.Ref toggle,bool visible)
        {
            N.SetInt(N.Call(toggle.Value,"get_gameObject"),"SetActive",visible?1:0);
        }

        void DrawPlayers(string state)
        {
            int line=state.IndexOf('\n');
            Put(rosterLabel,line<0?state:state.Substring(0,line));
            for(int i=0;i<playerRows.Count;i++)Put(playerRows[i],room.PlayerLabel(i));
            SetVisible(copyAddress,room.Joined && !string.IsNullOrEmpty(room.CopyAddress));
            SetVisible(copyCode,room.Joined && !string.IsNullOrEmpty(room.CopyCode));
        }

        void DrawTabs(MapCatalog.Map map,MapCatalog.Difficulty level,bool edit)
        {
            Put(settingsTitle,map==null?"关卡设置":map.Title);
            Put(settingDifficulty,level==null?"尚未选择难度":level.Name);
            DrawBonusSummary(map);
            Active(rulesBody,room.HasRules);
            SetVisible(rulesNotice,!room.HasRules);
            Put(rulesNotice,map==null ? "请先选择关卡" : map.Mode==2 ? "原版无尽规则暂不可用" :
                MapCatalog.ModeName(map.Mode)+"   ·   该模式没有无尽种子和生命值选项。");
            if(map!=null && level!=null && listRevision!=displayedRevision)
                levelPage=Array.IndexOf(map.Difficulties,level)/LevelCount;
            dirtyList=true;
        }

        void HandleNavigation()
        {
            for(int i=0;i<navigation.Count;i++)
                if(Pressed(navigation[i]) && connected==(i>=2))
                {
                    selectionError=null;
                    SetNavigation(connected?i-2:i);
                    if(!connected)Status(entryTab==0?"创建房间只需昵称和端口":"请填写房主地址和端口");
                }
            bool copyIp=Pressed(copyAddress),copyToken=Pressed(copyCode);
            if(!connected)return;
            if(room.Joined && (copyIp || copyToken))
            {
                string value=copyIp ? room.CopyAddress : room.CopyCode;
                if(!String.IsNullOrEmpty(value))
                {
                    try
                    {
                        N.Static("UnityEngine.GUIUtility","set_systemCopyBuffer",N.StringValue(value));
                        selectionError=copyIp ? "已复制房主地址。" : "已复制加入码。";
                    }
                    catch { selectionError="复制失败，请手动填写。"; }
                }
            }
            if(tab==3 && pendingSaves!=null && pendingSaves.IsCompleted)
            {
                try { saves=pendingSaves.GetAwaiter().GetResult(); }
                catch (Exception ex) { Entrypoint.Log("Save index unavailable: "+ex.GetType().Name); }
                pendingSaves=null;
                ShowSaves();
            }
            bool earlier=Pressed(prevSaves),later=Pressed(nextSaves);
            if(tab==3 && (earlier||later))
            {
                savePage=Math.Max(0,Math.Min(Math.Max(0,saves.Length-1)/6,savePage+(later?1:-1)));
                ShowSaves();
            }
        }

        void ShowSaves()
        {
            int start=savePage*6,count=Math.Min(6,saves.Length-start);
            Put(saveRows,count==0?"没有找到本机合作存档":string.Join("\n\n",saves,start,count));
            Put(saveStatus,(savePage+1)+" / "+(Math.Max(0,saves.Length-1)/6+1)+"   ·   仅列出记录，尚不能载入");
            N.SetInt(prevSaves.Value,"set_interactable",start==0?0:1);
            N.SetInt(nextSaves.Value,"set_interactable",start+count<saves.Length?1:0);
        }

        static void Highlight(N.Ref toggle,bool chosen)
        {
            P graphic=N.Call(toggle.Value,"get_targetGraphic");
            if(chosen)N.Color(graphic,.37f,.265f,.195f,1);
            else N.Color(graphic,.20f,.18f,.18f,1);
        }

        void FilterMaps(string input)
        {
            var found=new List<int>();
            int[] totals=new int[Modes.Length];
            for(int i=0;i<maps.Length;i++)
            {
                var m=maps[i];
                string key=m.Title+" "+MapCatalog.ModeName(m.Mode)+" "+m.Group+" "+
                    m.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if(key.IndexOf(input,StringComparison.OrdinalIgnoreCase)<0)continue;
                totals[0]++;
                totals[Array.IndexOf(Modes,m.Mode)]++;
                if(mode==0 || mode==m.Mode)found.Add(i);
            }
            for(int i=0;i<Modes.Length;i++)
            {
                Put(modeLabels[i],(i==0?"全部":MapCatalog.ModeName(Modes[i]))+"  "+totals[i]);
                Highlight(modeButtons[i],mode==Modes[i]);
            }
            filtered=found.ToArray();
            filter=input;
            listPage=0;
        }

        void DrawDifficulties()
        {
            var current=room.Selection;
            var map=current==null ? null : Array.Find(maps,m=>m.Id==current.Map);
            int count=map==null ? 0 : map.Difficulties.Length;
            levelPage=Math.Min(levelPage,Math.Max(0,count-1)/LevelCount);
            Put(picked,map==null ? "等待关卡信息" : "当前关卡   "+map.Title);
            for(int i=0;i<LevelCount;i++)
            {
                var button=levelButtons[i];
                int n=levelPage*LevelCount+i;
                levels[i]=-1;
                SetVisible(button,n<count);
                if(n>=count)continue;
                var level=map.Difficulties[n];
                bool chosen=current.Difficulty==level.Index;
                levels[i]=level.Index;
                Highlight(button,chosen);
                Put(levelLabels[i],level.Name);
                N.SetInt(button.Value,"set_interactable",canEdit?1:0);
            }
            SetVisible(moreLevels,count>LevelCount);
        }

        void RedrawList(bool reset)
        {
            int start=listPage*PageSize;
            int count=Math.Min(PageSize,filtered.Length-start);
            int visible=Math.Max(VisibleRows,count);
            if(reset)
            {
                N.Pair(listContent.Value,"set_anchorMin",0,1-visible/(float)VisibleRows);
                N.Pair(listContent.Value,"set_offsetMin",0,0);
                N.Pair(listContent.Value,"set_offsetMax",0,0);
            }
            for(int i=0;i<PageSize;i++)
            {
                indices[i]=i<count ? filtered[start+i] : -1;
                SetVisible(listRows[i],i<count);
                if(i>=count)continue;
                var item=maps[indices[i]];
                if(reset)
                {
                    P rect=N.Call(listRows[i].Value,"get_transform");
                    N.Pair(rect,"set_anchorMin",0,1-(i+.94f)/visible);
                    N.Pair(rect,"set_anchorMax",1,1-(i+.02f)/visible);
                    N.Pair(rect,"set_offsetMin",0,0);
                    N.Pair(rect,"set_offsetMax",0,0);
                }
                bool chosen=room.Selection!=null && room.Selection.Map==item.Id;
                Highlight(listRows[i],chosen);
                string group=String.IsNullOrEmpty(item.Group) ? MapCatalog.ModeName(item.Mode) : item.Group;
                Put(listLabels[i],(chosen?"已选   ·   ":"")+item.Title+"   ·   "+group);
                N.SetInt(listRows[i].Value,"set_interactable",canEdit?1:0);
            }
            if(reset)
            {
                float offset=revealIndex<0 || visible==VisibleRows ? 0 :
                    Math.Max(0,Math.Min(1,(revealIndex-start-2)/(float)(visible-VisibleRows)));
                N.SetFloat(scrollRef.Value,"set_verticalNormalizedPosition",1-offset);
            }
            revealIndex=-1;
            Put(listStatus,count==0?"无匹配的关卡":(listPage+1)+" / "+((filtered.Length+PageSize-1)/PageSize)+"   ·   "+filtered.Length+" 张");
            N.SetInt(previousPage.Value,"set_interactable",listPage>0?1:0);
            N.SetInt(nextPage.Value,"set_interactable",start+count<filtered.Length?1:0);
            foreach(var c in new[]{prevMap,nextMap})
                N.SetInt(c.Value,"set_interactable",canEdit && (filtered.Length>1 ||
                    (filtered.Length==1 && maps[filtered[0]].Id!=room.Selection.Map))?1:0);
            DrawDifficulties();
            listRevision=displayedRevision;
            dirtyList=false;
        }

        void SelectRow(int index)
        {
            var target=maps[index];
            if(target.Id==room.Selection.Map)return;
            var current=Array.Find(target.Difficulties,d=>d.Index==room.Selection.Difficulty);
            room.Select(target.Id,(current??target.Difficulties[0]).Index,displayedRevision);
        }

        void UpdateList()
        {
            bool previous=Pressed(previousPage),next=Pressed(nextPage),more=Pressed(moreLevels);
            int clicked=-1,difficulty=-1,category=-1;
            for(int i=0;i<PageSize;i++)if(Pressed(listRows[i]))clicked=indices[i];
            for(int i=0;i<LevelCount;i++)if(Pressed(levelButtons[i]))difficulty=levels[i];
            for(int i=0;i<Modes.Length;i++)if(Pressed(modeButtons[i]))category=Modes[i];
            if(tab!=1)return;
            string input=Value(search);
            if(filter!=input || (category>=0 && mode!=category))
            {
                if(category>=0)mode=category;
                FilterMaps(input);
                RedrawList(true);
                return;
            }
            if(previous || next || revealIndex>=0)
            {
                listPage=revealIndex>=0 ? revealIndex/PageSize :
                    Math.Max(0,Math.Min(Math.Max(0,filtered.Length-1)/PageSize,listPage+(next?1:-1)));
                RedrawList(true);
                return;
            }
            // A pending guest request or a newly received revision invalidates
            // any click from the previous paint, even if that row is still here.
            if(dirtyList || listRevision!=displayedRevision) { RedrawList(false);return; }
            if(room.Selection==null || room.Selection.Revision!=listRevision)return;
            if(more)
            {
                var map=Array.Find(maps,m=>m.Id==room.Selection.Map);
                if(map!=null)levelPage=(levelPage+1)%((map.Difficulties.Length+LevelCount-1)/LevelCount);
                DrawDifficulties();
                return;
            }
            if(!canEdit || (clicked<0 && difficulty<0))return;
            try
            {
                selectionError=null;
                if(clicked>=0 && clicked<maps.Length)SelectRow(clicked);
                else if(difficulty>=0 && difficulty!=room.Selection.Difficulty)
                    room.Select(room.Selection.Map,difficulty,listRevision);
                DrawRoom();
                if(dirtyList)RedrawList(false);
            }
            catch(Exception ex)
            {
                selectionError="关卡选择未生效，请重新选择。";
                Entrypoint.Log("Map list edit failed "+ex.GetType().Name);
            }
        }
    }
}
