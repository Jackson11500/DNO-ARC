using System;
using System.Linq;
using DnoCoop.Core;
using ScriptableObjectDefinitions;
using UI;

namespace DnoCoop.GameAdapter
{
    // Labels and display positions are local presentation. The caller always
    // receives the original difficulty-array index used by native saves/network.
    public static class LobbyDifficulty
    {
        public static int[] Order(int count, int[] nativeOrder)
        {
            if (count < 0) throw new ArgumentOutOfRangeException("count");
            if (nativeOrder != null && nativeOrder.Length == count &&
                nativeOrder.All(i => i >= 0 && i < count) && nativeOrder.Distinct().Count() == count)
                return (int[])nativeOrder.Clone();
            return Enumerable.Range(0, count).ToArray();
        }
        public static int ActualIndex(int[] order, int position)
        {
            if (order == null || position < 0 || position >= order.Length)
                throw new ArgumentOutOfRangeException("position");
            return order[position];
        }
        public static int DisplayIndex(int[] order, int actual)
        { return order == null ? -1 : Array.IndexOf(order, actual); }

        // Rebound to CampaignProfileAdapter.Common by the adapter merge. Keeping
        // its one existing profile source avoids a second menu/game lookup policy.
        static CommonConfigurationDefinition Common()
        { throw new InvalidOperationException("Lobby difficulty helper has not been merged"); }
        static MissionConfiguration Resolve(int map)
        {
            return HumanMapCatalog.Enumerate(Common()).Single(m => m.missionId == map);
        }
        static string NativeName(MissionConfiguration map, int actual)
        {
            if (map.difficulties == null || actual < 0 || actual >= map.difficulties.Length)
                return "难度信息不可用";
            var difficulty = map.difficulties[actual];
            if (difficulty == null || String.IsNullOrEmpty(difficulty.difficultyName)) return "未命名难度";
            string label = LocalizationStrings.GetMissionsString(difficulty.difficultyName);
            return String.IsNullOrEmpty(label) ? "未命名难度" : label;
        }
        public static string Name(int map, int actualDifficulty)
        {
            // A save may refer to a map that is no longer installed. Its browser
            // still needs to render the normal unavailable-save explanation.
            try { return NativeName(Resolve(map), actualDifficulty); }
            catch (InvalidOperationException) { return "难度信息不可用"; }
        }
        public static string SelectionName(LobbySelection selection)
        { return Name(selection.Map, selection.Difficulty); }
        public static string SaveName(CooperativeSaveEntry save)
        { return Name(save.Map, save.Difficulty); }

        public static void DrawChoices(CooperativeNativePage page, int map, int selectedActualDifficulty, Action<int> onActualDifficulty)
        {
            var config = Resolve(map);
            var order = Order(config.difficulties.Length, config.orderOfDifficulties);
            var labels = order.Select(i => NativeName(config, i)).ToArray();
            page.ChoiceRow(labels, DisplayIndex(order, selectedActualDifficulty),
                delegate(int position) { onActualDifficulty(ActualIndex(order, position)); });
        }
        // Bridges retain the original room-authority/callback paths in p103 UI.
        public static void LegacyChoices(CooperativeNativePage page, string[] unusedLabels, int selected, Action<int> choose, CooperativeMapEntry map)
        { DrawChoices(page, map.Id, selected, choose); }
        public static int PositionIndex(int position, CooperativeMapEntry map)
        {
            var config = Resolve(map.Id);
            return ActualIndex(Order(config.difficulties.Length, config.orderOfDifficulties), position);
        }
        public static string PositionName(int position, CooperativeMapEntry map)
        {
            var config = Resolve(map.Id);
            return NativeName(config, ActualIndex(Order(config.difficulties.Length, config.orderOfDifficulties), position));
        }
    }
}
