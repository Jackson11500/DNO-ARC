using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // This fixture deliberately has no native setters, menu activation or profile
    // APIs. Changing the reader to mutate any game object fails compilation.
    internal static class Native
    {
        static readonly List<object> values = new List<object> { null };
        static readonly Dictionary<P,string> types = new Dictionary<P,string>();
        static readonly HashSet<P> unity = new HashSet<P>();
        internal static int dlcReads, queries;
        internal static P availability;
        internal static bool correctSignature = true;
        internal static P Box(object value)
        {
            values.Add(value);
            return new P(values.Count-1);
        }
        internal static P Typed(string name, object value)
        {
            P p = Box(value);
            types.Add(p, name);
            return p;
        }
        internal static P Obj(string name, bool asset = false)
        {
            P p = Typed(name, new Dictionary<string,P>());
            if (asset) unity.Add(p);
            return p;
        }
        static object Get(P p) { return values[p.ToInt32()]; }
        internal static void Set(P p, string name, P value) { ((Dictionary<string,P>)Get(p))[name]=value; }
        internal static P Field(P p, string name)
        {
            if (name=="DLC1MissionTree") dlcReads++;
            return ((Dictionary<string,P>)Get(p))[name];
        }
        internal static bool Bool(P p) { return (bool)Get(p); }
        internal static int Int(P p) { return (int)Get(p); }
        internal static string Text(P p) { return (string)Get(p) ?? ""; }
        internal static bool Alive(P p)
        {
            if (p == P.Zero) return false;
            if (!unity.Contains(p)) throw new Exception("Called Unity API on a plain object");
            return true;
        }
        internal static string Signature(string type, string method, int count)
        {
            if (type!="Utility.DlcAvailability" || method!="GetState" || count!=1) throw new Exception("Unexpected signature");
            return correctSignature ? "Utility.DlcState (ScriptableObjectDefinitions.DlcType)" : "Utility.DlcState (System.Int32)";
        }
        internal static P StaticField(string type, string field)
        {
            // Non-default enum values ensure no guessed constants are used.
            if (type=="Utility.DlcState" && field=="Installed") return Box(71);
            if (type=="ScriptableObjectDefinitions.DlcType" && field=="FogOfWar") return Box(24);
            throw new Exception("Unexpected static field "+field);
        }
        internal static P Static(string type, string name, params P[] args)
        {
            if (type=="Utility.DlcAvailability" && name=="get_Instance" && args.Length==0) return availability;
            if (type=="UI.LocalizationStrings" && name=="GetMissionsString" && args.Length==1)
                return Box("localized/"+Text(args[0]));
            throw new Exception("Unexpected static method "+name);
        }
        internal static unsafe P Call(P p, string name, params P[] args)
        {
            if (args.Length==1)
            {
                int index = *(int*)args[0];
                if (name=="GetState" && p==availability && index==24) { queries++; return Field(p, name); }
                if (name=="GetValueImpl" || name=="get_Item") return ((P[])Get(p))[index];
            }
            if (args.Length!=0) throw new Exception("Unexpected arguments for "+name);
            switch (name)
            {
                case "GetType": return Box(types[p]);
                case "get_FullName": return p;
                case "get_Length": case "get_Count": return Box(((P[])Get(p)).Length);
                case "get_IsInitialized": case "get_EndlessMissions": case "get_Interactable":
                case "get_isActiveAndEnabled": case "get_GlobalFieldSize": return Field(p, name);
                default: throw new Exception("Unexpected method "+name);
            }
        }
    }

    internal static class TestOfficialMaps
    {
        const string D = "ScriptableObjectDefinitions.";
        static readonly List<string> log = new List<string>();
        static int checks;
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new Exception(reason + "\n" + string.Join("\n", log));
            checks++;
            Console.WriteLine("PASS " + reason);
        }
        static P Button()
        {
            P b=N.Obj("MainMenuButton", true);
            N.Set(b,"get_Interactable",N.Box(true));
            N.Set(b,"get_isActiveAndEnabled",N.Box(true));
            return b;
        }
        static P Mission(int id, int mode, bool film=false, int faction=0)
        {
            P m=N.Obj(D+"MissionConfiguration");
            N.Set(m,"type",N.Box(mode));
            N.Set(m,"faction",N.Box(faction));
            N.Set(m,"onlyCutscene",N.Box(film));
            N.Set(m,"missionId",N.Box(id));
            N.Set(m,"missionTitle",N.Box("name"+id));
            P level=N.Obj(D+"DifficultyConfiguration",true);
            N.Set(level,"difficultyName",N.Box("hard"));
            N.Set(level,"mapGenerator",N.Obj(D+"MapGeneratorDefinition",true));
            N.Set(level,"get_GlobalFieldSize",N.Box(512));
            N.Set(m,"difficulties",N.Typed(D+"DifficultyConfiguration[]",new[]{P.Zero,level}));
            N.Set(m,"orderOfDifficulties",N.Typed("System.Int32[]",new[]{N.Box(1),N.Box(0)}));
            return m;
        }
        static P Missions(params P[] items) { return N.Typed(D+"MissionConfiguration[]",items); }
        static P Block(bool hidden, params P[] items)
        {
            P b=N.Obj(D+"SpecialMissionBlockConfiguration");
            N.Set(b,"isInternal",N.Box(hidden));
            N.Set(b,"blockTitle",N.Box("batch"));
            N.Set(b,"missions",Missions(items));
            return b;
        }
        static P Node(P mission, params int[] children)
        {
            P n=N.Obj(D+"CampaignTreeNode");
            N.Set(n,"config",mission);
            var links = new List<P>();
            foreach (int child in children)
            {
                P link=N.Obj(D+"CampaignMissionLink");
                N.Set(link,"nextMission",N.Box(child));
                links.Add(link);
            }
            N.Set(n,"nextMissionsLinks",N.Box(links.ToArray()));
            return n;
        }
        static P DlcNode(int id, int rank, bool film=false)
        {
            P n=N.Obj(D+"CustomCampaignTree+CustomCampaignTreeNode");
            N.Set(n,"config",Mission(id,1,film));
            N.Set(n,"missionOrder",N.Box(rank));
            return n;
        }
        static string Ids(MapCatalog.Map[] maps) { return string.Join(",",maps.Select(x=>x.Id)); }
        static MapCatalog.Map[] Read(P menu)
        {
            log.Clear();
            return MapCatalog.ReadOfficial(menu,log.Add);
        }
        static void Main(string[] args)
        {
            Console.WriteLine("Official selection only. No Unity calls, profile access, content loading or game start.");
            P menu=N.Obj("UI.MainMenuScripts.MainMenu",true);
            N.Set(menu,"inGame",N.Box(false));
            N.Set(menu,"inMapEditor",N.Box(false));
            foreach (var name in new[]{"campaignButton","tutorialButton","specialMissionButton","sandboxButton","endlessGameButton"})
                N.Set(menu,name,Button());
            P panel=N.Obj("UI.MainMenuScripts.EndlessMissionsPanel",true);
            N.Set(panel,"get_EndlessMissions",Missions(Mission(-2,2)));
            N.Set(menu,"_endlessPanel",panel);
            Check(Read(P.Zero).Length==0,"no null menu access");
            Check(Ids(Read(menu))=="-2","missing defaults preserve existing endless maps");
            P defaults=N.Obj("Components.SingletonComponents.DefaultSettingsSingletonManagedWrapper",true);
            P common=N.Obj(D+"CommonConfigurationDefinition",true);
            N.Set(menu,"defaultSettings",defaults);
            N.Set(defaults,"\u0441ommonConfiguration",common);
            P tree=N.Obj(D+"CampaignTree",true), dlc=N.Obj(D+"CustomCampaignTree",true);
            N.Set(common,"campaignMissionTree",tree);
            N.Set(common,"DLC1MissionTree",dlc);
            P graph=N.Box(new[] { Node(Mission(5,1)),Node(Mission(20,1),5),Node(Mission(7,1),5),
                Node(Mission(15,1,true),7),Node(Mission(0,1),15,20,19),Node(Mission(19,1,false,1)),Node(Mission(25,1)) });
            N.Set(tree,"nodes",graph);
            N.Set(dlc,"nodes",N.Box(new[]{DlcNode(51,2),DlcNode(50,1,true),DlcNode(52,0)}));
            string blocks=D+"SpecialMissionBlockConfiguration[]";
            P levels=N.Typed(blocks,new[]{P.Zero,Block(true,Mission(60,4)),Block(false,Mission(61,4),Mission(62,1),Mission(63,4,false,1))});
            N.Set(common,"specialMissionBlocks",levels);
            N.Set(common,"tutorialMission",Mission(-1,3));
            P sandbox=N.Obj(D+"ConfigOverrides.SandboxGlobalConfig",true);
            N.Set(common,"globalSandboxConfig",sandbox);
            N.Set(sandbox,"presets",Missions(Mission(80,5),Mission(81,6)));
            N.Set(sandbox,"testPresets",Missions(Mission(82,5)));
            var maps=Read(menu);
            Check(Ids(maps)=="-2,0,20,7,5,61,-1,80","stable route ties and joins through hidden cinema; omit orphan, internal, undead, wrong mode and test presets");
            Check(maps.First().Mode==2 && maps[1].Group=="本体战役","endless remains default with campaign group");
            Check(maps[5].Group=="localized/batch" && maps[5].Title=="localized/name61","native challenge block and mission titles");
            Check(maps[6].Mode==3 && maps[7].Mode==5,"tutorial and sandbox modes");
            Check(maps.All(x=>x.Difficulties.Length==1 && x.Difficulties[0].Index==1),"sparse original difficulty indices retained");
            Check(maps.All(x=>MapCatalog.Resolve(maps,x.Id,1).Options.IsEmpty),"selection-only identities do not inject endless rules");
            Check(!log.Any(x=>x.Contains("unavailable")) && N.dlcReads==0,"no implicit DLC instance creation or tree read");
            N.availability=N.Obj("Utility.DlcAvailability",true);
            N.Set(N.availability,"get_IsInitialized",N.Box(false));
            Check(Ids(Read(menu))==Ids(maps) && N.queries==0,"no DLC call before initialization");
            N.Set(N.availability,"get_IsInitialized",N.Box(true));
            N.Set(N.availability,"GetState",N.Box(1));
            Check(Ids(Read(menu))==Ids(maps) && N.queries==1 && N.dlcReads==0,"unavailable DLC ignored without catalog access");
            N.Set(N.availability,"GetState",N.Box(71));
            N.correctSignature=false;
            Check(Ids(Read(menu))==Ids(maps) && N.dlcReads==0 && log.Any(x=>x.Contains("fog-of-war unavailable")),"DLC signature mismatch fails closed");
            N.correctSignature=true;
            var installed=Read(menu);
            Check(Ids(installed)=="-2,0,20,7,5,52,51,61,-1,80" && installed[5].Group=="战争迷雾","signed DLC state and missionOrder, excluding cinema");
            Check(MapCatalog.Resolve(installed,5,1).MapContentHash==MapCatalog.Resolve(maps,5,1).MapContentHash,"different DLC ownership keeps base fingerprint");
            N.Set(N.Field(menu,"campaignButton"),"get_Interactable",N.Box(false));
            Check(Ids(Read(menu))=="-2,61,-1,80" && N.dlcReads==1,"disabled campaign button also blocks DLC lookup");
            N.Set(N.Field(menu,"campaignButton"),"get_Interactable",N.Box(true));
            N.Set(tree,"nodes",N.Box(new P[513]));
            Check(Ids(Read(menu))=="-2,52,51,61,-1,80" && log.Any(x=>x.Contains("campaign unavailable")),"oversized graph isolated");
            N.Set(tree,"nodes",N.Box(new[]{Node(Mission(0,1),1),Node(Mission(1,1),0)}));
            Check(Ids(Read(menu))=="-2,52,51,61,-1,80","cyclic routes not offered");
            N.Set(tree,"nodes",graph);
            N.Set(common,"specialMissionBlocks",N.Typed(blocks,new[]{Block(false,Mission(-2,4),Mission(-1,4),Mission(71,4),Mission(71,4))}));
            Check(Ids(Read(menu))=="-2,0,20,7,5,52,51,80","cross-category ambiguity excluded without displacing endless");
            N.Set(common,"specialMissionBlocks",levels);
            N.Set(N.Field(menu,"tutorialButton"),"get_isActiveAndEnabled",N.Box(false));
            Check(!Read(menu).Any(x=>x.Mode==3),"inactive tutorial button hidden");
            N.Set(N.Field(menu,"tutorialButton"),"get_isActiveAndEnabled",N.Box(true));
            N.Set(panel,"get_EndlessMissions",Missions(Mission(-2,2),Mission(-2,2)));
            Check(Ids(Read(menu))=="0,20,7,5,52,51,61,-1,80","bad endless list isolated from official modes");
            N.Set(menu,"inGame",N.Box(true));
            Check(Read(menu).Length==0,"no in-game enumeration");
            N.Set(menu,"inGame",N.Box(false));
            N.Set(menu,"inMapEditor",N.Box(true));
            Check(Read(menu).Length==0,"no editor enumeration");
            if (args.Length!=0) Audit(args[0]);
            Console.WriteLine("Checks passed "+checks);
        }

        static void Audit(string path)
        {
            var names = new HashSet<string>();
            foreach (var line in File.ReadLines(path))
            {
                string[] row = line.Split('\t');
                if (row.Length==7 && row[0]=="DNO.Main")
                    names.Add(row[1]+"."+row[3]+"="+row[5]+(row[6].Length==0?"":" "+row[6]));
            }
            string menu="UI.MainMenuScripts.MainMenu.";
            string common=D+"CommonConfigurationDefinition.";
            string list="System.Collections.Generic.List"+(char)96+"1<"+D;
            foreach (string expected in new[] {
                menu+"tutorialButton=MainMenuButton",menu+"specialMissionButton=MainMenuButton",
                menu+"campaignButton=MainMenuButton",menu+"sandboxButton=MainMenuButton",
                "Components.SingletonComponents.DefaultSettingsSingletonManagedWrapper.\u0441ommonConfiguration="+D+"CommonConfigurationDefinition",
                common+"tutorialMission="+D+"MissionConfiguration",common+"campaignMissionTree="+D+"CampaignTree",
                common+"DLC1MissionTree="+D+"CustomCampaignTree",common+"globalSandboxConfig="+D+"ConfigOverrides.SandboxGlobalConfig",
                common+"specialMissionBlocks="+D+"SpecialMissionBlockConfiguration[]",
                D+"SpecialMissionBlockConfiguration.isInternal=System.Boolean",
                D+"SpecialMissionBlockConfiguration.blockTitle=System.String",
                D+"SpecialMissionBlockConfiguration.missions="+D+"MissionConfiguration[]",
                D+"ConfigOverrides.SandboxGlobalConfig.presets="+D+"MissionConfiguration[]",
                D+"CampaignTree.nodes="+list+"CampaignTreeNode>",D+"CampaignTreeNode.config="+D+"MissionConfiguration",
                D+"CampaignTreeNode.nextMissionsLinks="+list+"CampaignMissionLink>",D+"CampaignMissionLink.nextMission=System.Int32",
                D+"CustomCampaignTree.nodes="+list+"CustomCampaignTree/CustomCampaignTreeNode>",
                D+"CustomCampaignTree/CustomCampaignTreeNode.config="+D+"MissionConfiguration",
                D+"CustomCampaignTree/CustomCampaignTreeNode.missionOrder=System.Int32",
                "Utility.DlcAvailability.get_Instance=Utility.DlcAvailability",
                "Utility.DlcAvailability.get_IsInitialized=System.Boolean",
                "Utility.DlcAvailability.GetState=Utility.DlcState "+D+"DlcType type",D+"DlcType.FogOfWar="+D+"DlcType",
                "Utility.DlcState.Installed=Utility.DlcState" })
                if (!names.Contains(expected)) throw new InvalidDataException("Missing "+expected);
            Check(true,"v112 native catalog declarations");
        }
    }
}
