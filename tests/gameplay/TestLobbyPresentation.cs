using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.GameAdapter;
class TestLobbyPresentation
{
    static int checks;
    static void Check(bool result, string message) { if (!result) throw new Exception(message); checks++; }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s,e) => { foreach (string dir in args) { string path=Path.Combine(dir,new AssemblyName(e.Name).Name+".dll"); if(File.Exists(path))return Assembly.LoadFrom(path); } return null; };
        try { Run(); } catch(Exception e) { Console.WriteLine(e); Environment.ExitCode=1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)] static void Run()
    {
        Check(LobbyPerkPresentation.PlainText("+1 房屋(II)<br><br>*免费建筑") == "+1 房屋(II)\n\n*免费建筑", "native breaks");
        Check(LobbyPerkPresentation.PlainText("<BR />甲<br/>乙<br >丙") == "甲\n乙\n丙", "break variants");
        Check(LobbyPerkPresentation.PlainText("<font=\"Rubik\"><color=#fff><b>研究</b></color></font>") == "研究", "native TMP formatting");
        Check(LobbyPerkPresentation.PlainText("甲\r\n乙\r丙") == "甲\n乙\n丙", "newline normalization");
        Check(LobbyPerkPresentation.PlainText("2 < 3 &amp; 5 &gt; 4") == "2 < 3 & 5 > 4", "ordinary comparisons retained");
        Check(LobbyPerkPresentation.PlainText(null) == "", "null text");
        Check(LobbyPerkPresentation.ChooseTitle("perk_house_2_name", "+1 房屋(II)<br><br>*免费建筑", 3) == "+1 房屋(II)", "raw key replaced by Chinese hint");
        Check(LobbyPerkPresentation.ChooseTitle("城市喷泉", "+1 城市喷泉(I)", 8) == "城市喷泉", "localized title preferred");
        Check(LobbyPerkPresentation.ChooseTitle("perk_missing_name", "perk_missing_desc", 15) == "开局加成 15", "missing key never leaked");
        Check(LobbyPerkPresentation.ChooseTitle("!!!Key not found!!! <perk_x_name>", "", 6) == "开局加成 6", "missing marker rejected");
        Check(LobbyPerkPresentation.ChooseTitle("Research", "研究速度 +5%", 1) == "研究速度 +5%", "Chinese requested");
        Check(LobbyPerkPresentation.DescriptionBody("甲\n\n乙", "甲") == "乙", "no duplicate title");
        Check(LobbyPerkPresentation.DescriptionBody("甲", "甲") == "", "single hint only once");
        Check(LobbyPerkPresentation.DescriptionBody("甲\n乙", "其他") == "甲\n乙", "distinct description intact");
        var page=typeof(CooperativeNativePage); const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        foreach(string field in new[]{"content","font","scale","rounded"}) Check(page.GetField(field,flags)!=null,"page binding "+field);
        Check(typeof(ScriptableObjectDefinitions.PerkData).GetField("sprite").FieldType==typeof(UnityEngine.Sprite), "native sprite binding");
        int jit=0,unity=0;
        foreach(var type in Types(typeof(LobbyPerkPresentation))) foreach(var method in type.GetMethods(BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly))
            try { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; } catch(System.Security.SecurityException e) { if(!e.Message.Contains("ECall"))throw; unity++; }
        Console.WriteLine("PASS "+checks+" lobby presentation assertions; "+jit+" JIT; "+unity+" require Unity. Native layout/rendering remains untested.");
    }
    static System.Collections.Generic.IEnumerable<Type> Types(Type type) { yield return type; foreach(var nested in type.GetNestedTypes(BindingFlags.Public|BindingFlags.NonPublic))foreach(var item in Types(nested))yield return item; }
}
