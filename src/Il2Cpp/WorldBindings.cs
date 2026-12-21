using System;
using System.Text;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Read only. Do not manufacture an ECS world, create systems, trigger a
    // save or load, or try to operate on an EntityManager from an older ABI.
    internal static class WorldBindings
    {
        static bool recorded;
        internal static void InspectOnce(Action<string> log)
        {
            if (recorded) return;
            recorded = true;
            var report = new StringBuilder("Native world bindings (menu)");
            try
            {
                P world = N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld");
                bool available = world != P.Zero && N.Bool(N.Call(world,"get_IsCreated"));
                report.Append(" world=").Append(available);
                if (available)
                {
                    // GetExistingSystemManaged(Type) does not install a missing system.
                    P loader = N.Call(world,"GetExistingSystemManaged",N.TypeOf("Systems.GameWorldLoaderSystem"));
                    P save = N.Call(world,"GetExistingSystemManaged",N.TypeOf("Systems.SaveLoadSystem"));
                    report.Append(" loader=").Append(loader!=P.Zero).Append(" save=").Append(save!=P.Zero);
                }
            }
            catch(Exception ex) { report.Append(" world unavailable ").Append(ex.Message); }

            Describe(report,"Systems.GameWorldLoaderSystem","_currentSettings","_defaultSettings","_loadData");
            Describe(report,"Components.RawComponents.LoadData","Data");
            Describe(report,"Components.RawComponents.LoadDataManagedWrapper","LoadedData");
            Describe(report,"Components.SingletonComponents.CurrentSettingsSingleton","Data");
            Describe(report,"Components.SingletonComponents.DefaultSettingsSingleton","Data");
            Describe(report,"Unity.Entities.Entity","m_RawData");
            Describe(report,"Unity.Transforms.LocalTransform","Position","Rotation","Scale");
            Describe(report,"Utility.SaveContainer","missionIndex","difficultyIndex","mapSeed","saveVersion");
            Inspect(report,"Systems.SaveLoadSystem","BuildMapping",2);
            Inspect(report,"Systems.SaveLoadSystem","CollectSaveData",4);
            Inspect(report,"Utility.SaveSerialization.SaveFileCodec","ReadGame",1);
            Inspect(report,"Utility.SaveSerialization.SaveFileCodec","WriteGame",2);
            Inspect(report,"UI.MainMenuScripts.MainMenu","StartNewGame",1);
            log(report.ToString());
        }

        static void Describe(StringBuilder report,string type,params string[] fields)
        {
            report.AppendLine().Append(type);
            foreach (string field in fields)
            {
                report.Append(" ").Append(field).Append("=");
                try { report.Append(N.FieldType(type,field)); }
                catch (Exception ex) { report.Append("unresolved ").Append(ex.GetType().Name); }
            }
        }

        static void Inspect(StringBuilder report,string type,string member,int count)
        {
            report.AppendLine().Append(type).Append(".").Append(member).Append(" ");
            try { report.Append(N.Signature(type,member,count)); }
            catch (Exception ex) { report.Append("unresolved ").Append(ex.GetType().Name); }
        }
    }
}
