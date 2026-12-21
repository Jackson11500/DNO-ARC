using System;
using System.IO;
using DnoCoop.Core;
using Doorstop;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static class NativeLobby
    {
        internal static void Configure(Room room, Func<P> menu, MapCatalog.Map[] maps)
        {
            room.ConfigurePerks(selection => {
                var entry = Array.Find(maps,m=>m.Id==selection.Map);
                if (entry == null || entry.Mode < 1 || entry.Mode > 4 ||
                    (entry.Mode == 2) != (selection.Options.EndlessHealth != EndlessHealthRule.NotApplicable))
                    throw new InvalidDataException("该关卡或当前规则不支持开局加成。");
                var set = entry.Bonuses;
                if (set == null) throw new InvalidDataException("本机没有加成目录。");
                selection.Options.ValidatePerks(set.Prices(),set.Points);
            });
            room.ConfigureEndless((map,level) => {
                var entry=Array.Find(maps,m=>m.Id==map);
                if(entry==null || entry.Mode!=2) return new GameStartOptions();
                try
                {
                    var selection = MapCatalog.Resolve(maps,map,level);
                    selection.Options = NativeStart.DefaultOptions(menu(),map,level);
                    NativeStart.ValidateRules(menu(),selection);
                    return selection.Options;
                }
                catch (Exception ex)
                {
                    Entrypoint.Log("Native rules unavailable: " + ex.Message);
                    // Preserve the working map-only room when the new adapter
                    // cannot resolve an optional preset. This cannot launch.
                    return new GameStartOptions();
                }
            }, selection => {
                if(!Array.Exists(maps,m=>m.Id==selection.Map && m.Mode==2))
                    throw new InvalidOperationException("该关卡不支持无尽规则。");
                NativeStart.ValidateRules(menu(),selection);
            });
        }

        internal static void Inspect(P menu, Room room)
        {
            if (!room.HasRules) return;
            try
            {
                var schema=NativeStart.Preflight(menu,room.Selection);
                Entrypoint.Log("Native preflight matched revision " + room.Selection.Revision +
                    " saveVersion=" + schema.SaveVersion + " fogCells=" + schema.FogCells);
            }
            catch (Exception ex) { Entrypoint.Log("Native preflight unavailable: " + ex.Message); }
        }
    }
}
