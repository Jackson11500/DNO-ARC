using System;
using System.Collections.Generic;
using Doorstop;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class Menu
    {
        const int Cards=6;
        readonly Dictionary<MapCatalog.Map,Dictionary<int,N.Ref>> sprites=
            new Dictionary<MapCatalog.Map,Dictionary<int,N.Ref>>();
        readonly Dictionary<P,N.Ref> spriteHandles=new Dictionary<P,N.Ref>();
        readonly Dictionary<string,string> translations=new Dictionary<string,string>();
        readonly List<N.Ref> perkCaptions=new List<N.Ref>();
        readonly N.Ref[] cardButtons=new N.Ref[Cards], cardIcons=new N.Ref[Cards],
            cardNames=new N.Ref[Cards], cardText=new N.Ref[Cards], cardCost=new N.Ref[Cards];
        N.Ref basicSettings, bonusSettings, basicButton, bonusButton, quickBonuses,
            perkNext, perkPrevious, perkPageLabel, budgetLabel, emptyLabel;
        MapCatalog.Map perkMap;
        uint perkRevision;
        int perkPage;
        bool perkTab, perkDirty;
        int[] choices=new int[0];

        void ReadBonuses(MapCatalog.Map map,P mission)
        {
            var icons=new Dictionary<int,N.Ref>();
            sprites.Add(map,icons);
            try
            {
                map.Bonuses=MapCatalog.ReadPerks(mission,map.Mode,(id,sprite)=>{
                    if(sprite==P.Zero || icons.ContainsKey(id))return;
                    N.Ref handle;
                    if(!spriteHandles.TryGetValue(sprite,out handle))
                    {
                        if(spriteHandles.Count>=4096)return;
                        handle=new N.Ref(sprite);
                        spriteHandles.Add(sprite,handle);
                    }
                    icons.Add(id,handle);
                },true,translations);
            }
            catch(Exception ex)
            {
                map.Bonuses=MapCatalog.PerkSet.Empty;
                Entrypoint.Log("Perk catalog unavailable map="+map.Id+" "+ex.GetType().Name);
            }
        }

        void ClearBonuses()
        {
            foreach(var handle in spriteHandles.Values)handle.Dispose();
            spriteHandles.Clear();
            translations.Clear();
            sprites.Clear();
            perkPage=0;
            perkTab=false;
            perkMap=null;
            choices=new int[0];
            // Image references also keep native sprites alive on a hidden page.
            foreach(var handle in cardIcons)
            {
                if(handle==null || !N.Alive(handle.Value))continue;
                P icon=handle.Value;
                N.Call(icon,"set_sprite",P.Zero);
            }
        }

        void BuildBonuses(P levels,P settings)
        {
            quickBonuses=Button(Node("Map bonuses",levels,.775f,.177f,1,.258f),
                "开局加成",false,17,false,false,perkCaptions);
            basicButton=Button(Node("Basic options",settings,.56f,.882f,.737f,.986f),"关卡规则",false,19);
            bonusButton=Button(Node("Starting perks",settings,.75f,.882f,1,.986f),
                "开局加成",false,19,false,false,perkCaptions);
            P panel=Node("Bonus settings",settings,0,0,1,.855f);
            bonusSettings=Keep(GameObject(panel));
            budgetLabel=Keep(Heading(panel,"",0,.872f,.57f,1,20));
            perkPrevious=Button(Node("Earlier perks",panel,.60f,.886f,.737f,.992f),"上一页",false,17);
            perkPageLabel=Keep(Label(panel,"",17,.74f,.88f,.86f,1,true));
            perkNext=Button(Node("Later perks",panel,.865f,.886f,1,.992f),"下一页",false,17);
            emptyLabel=Keep(Label(panel,"",21,.04f,.28f,.96f,.67f,true));
            for(int i=0;i<Cards;i++)
            {
                float x=(i%2)*.507f,y=.855f-(i/2)*.286f;
                P card=Node("Perk card "+i,panel,x,y-.266f,x+.493f,y);
                P bg=Background(card,.2f,.18f,.18f);
                P toggle=Add(card,"UnityEngine.UI.Toggle");
                N.Call(toggle,"set_targetGraphic",bg);
                N.SetInt(toggle,"SetIsOnWithoutNotify",0);
                cardButtons[i]=Keep(toggle);
                P slot=Node("Icon",card,.022f,.13f,.175f,.87f);
                P icon=Add(slot,"UnityEngine.UI.Image");
                N.SetInt(icon,"set_preserveAspect",1);
                N.SetInt(icon,"set_raycastTarget",0);
                cardIcons[i]=Keep(icon);
                Show(slot);
                cardNames[i]=Keep(Heading(card,"",.20f,.59f,.74f,.94f,19));
                cardCost[i]=Keep(Label(card,"",16,.747f,.59f,.986f,.94f));
                P body=Label(card,"",16,.20f,.063f,.965f,.568f,true);
                N.SetInt(body,"set_alignment",513);
                cardText[i]=Keep(body);
            }
        }

        long PointsUsed()
        {
            if(perkMap==null)return 0;
            long used=0;
            foreach(var perk in perkMap.Bonuses.Items)
                if(Array.IndexOf(choices,perk.Id)>=0)used+=perk.Price;
            return used;
        }

        void DrawBonusSummary(MapCatalog.Map map)
        {
            if(map!=perkMap)
            {
                perkPage=0;
                perkMap=map;
            }
            choices=map==null ? new int[0] : room.SelectedPerks;
            int count=map==null ? 0 : map.Bonuses.Items.Length;
            string caption=count==0 ? "开局加成  ·  无" :
                "开局加成  "+PointsUsed()+" / "+map.Bonuses.Points;
            foreach(var label in perkCaptions)Put(label,caption);
            Highlight(basicButton,!perkTab);
            Highlight(bonusButton,perkTab);
            Active(basicSettings,!perkTab);
            Active(bonusSettings,perkTab);
            perkDirty=true;
        }

        void PaintBonuses()
        {
            var set=perkMap==null ? MapCatalog.PerkSet.Empty : perkMap.Bonuses;
            bool unavailable=perkMap!=null && perkMap.Mode==2 && !room.HasRules;
            int count=unavailable ? 0 : set.Items.Length, start=perkPage*Cards;
            long spent=PointsUsed();
            Put(budgetLabel,"已用点数  "+spent+" / "+set.Points+"     已选 "+choices.Length+" 项");
            Put(emptyLabel,perkMap==null ? "请先选择关卡" : unavailable ? "原版无尽规则暂不可用" : "本关没有可选的开局加成");
            SetVisible(emptyLabel,count==0);
            SetVisible(perkPrevious,count>Cards);
            SetVisible(perkNext,count>Cards);
            Put(perkPageLabel,count<=Cards ? "" : (perkPage+1)+" / "+((count+Cards-1)/Cards));
            N.SetInt(perkPrevious.Value,"set_interactable",start>0?1:0);
            N.SetInt(perkNext.Value,"set_interactable",start+Cards<count?1:0);
            for(int i=0;i<Cards;i++)
            {
                var button=cardButtons[i];
                SetVisible(button,start+i<count);
                if(start+i>=count)continue;
                var perk=set.Items[start+i];
                bool selected=Array.IndexOf(choices,perk.Id)>=0;
                bool affordable=spent+perk.Price<=set.Points && choices.Length<128;
                Highlight(button,selected);
                Put(cardNames[i],perk.Title);
                Put(cardText[i],perk.Description);
                Put(cardCost[i],(selected?"已选  ":affordable?"":"不足  ")+perk.Price+" 点");
                N.SetInt(button.Value,"set_interactable",canEdit && (selected || affordable)?1:0);
                Dictionary<int,N.Ref> images;
                N.Ref reference;
                P image=sprites.TryGetValue(perkMap,out images) && images.TryGetValue(perk.Id,out reference)
                    ? reference.Value:P.Zero;
                if(!N.Alive(image))image=P.Zero;
                P icon=cardIcons[i].Value;
                N.Call(icon,"set_sprite",image);
                SetVisible(cardIcons[i],image!=P.Zero);
            }
            perkRevision=displayedRevision;
            perkDirty=false;
        }

        void UpdateBonuses()
        {
            bool quick=Pressed(quickBonuses),rules=Pressed(basicButton),cards=Pressed(bonusButton);
            bool backPage=Pressed(perkPrevious),nextPage=Pressed(perkNext);
            int slot=-1;
            for(int i=0;i<Cards;i++)if(Pressed(cardButtons[i]))slot=i;
            if((quick && tab==1) || (tab==2 && (rules || cards)))
            {
                if(quick)SetNavigation(2);
                perkTab=!rules;
                selectionError=null;
                DrawBonusSummary(perkMap);
            }
            if(tab!=2 || !perkTab)return;
            if(perkDirty || perkRevision!=displayedRevision) { PaintBonuses();return; }
            if(perkMap==null || room.Selection==null || perkRevision!=room.Selection.Revision ||
                (perkMap.Mode==2 && !room.HasRules))return;
            if(backPage || nextPage)
            {
                int last=Math.Max(0,perkMap.Bonuses.Items.Length-1)/Cards;
                perkPage=Math.Max(0,Math.Min(last,perkPage+(nextPage?1:-1)));
                PaintBonuses();
                return;
            }
            int index=perkPage*Cards+slot;
            if(slot<0 || index>=perkMap.Bonuses.Items.Length || !canEdit)return;
            try
            {
                selectionError=null;
                room.TogglePerk(perkRevision,perkMap.Bonuses.Items[index].Id);
                DrawRoom();
                if(perkDirty)PaintBonuses();
            }
            catch(Exception ex)
            {
                selectionError="加成未生效，请核对关卡、点数和队友的最新选择。";
                Entrypoint.Log("Perk edit failed "+ex.GetType().Name);
            }
        }
    }
}
