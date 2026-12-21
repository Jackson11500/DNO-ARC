using Components.Commands.ConstructionCommands;
using Systems.GameStateSystems;
using Systems.InputSystems;
using Systems.InputSystems.PlayerActionGroups;
using Systems.InputSystems.Raw;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace DnoCoop.GameAdapter
{
    public static class ConstructionRotation
    {
        public static bool CanRoute(bool session, bool preview, bool overMap, bool typing, bool blocked)
        {
            return session && preview && overMap && !typing && !blocked;
        }

        // Prefix on the already patched native input handler. Use its own Tap
        // event and current bindings, so held keys and remaps behave normally.
        public static void BeforeInput()
        {
            if (!NetworkWorld.SessionActive || !LocalConstructionPreview.Visible) return;
            var input = PlayerInputSystem.PlayerInputState;
            var actions = UIInputHandler.PlayerActionContainer.PlayerActions;
            if (!actions.IsCreated || !actions.ContainsKey(PlayerActionType.GridAction)) return;
            var ui = GameState.UIState;
            if (!CanRoute(NetworkWorld.SessionActive, LocalConstructionPreview.Visible,
                input.isInsidePlayableWorld && !input.isOverGui && !input.isOverMinimap,
                Typing(), GameState.IsDirectControl || GameState.CommonState.inWinOrLoseProcess ||
                ui.mainMenuOpened || ui.researchWindowOpened || ui.missionPanelOpened ||
                ui.marketWindowOpened || ui.sandboxWavePanelOpened || input.isCtrlPress)) return;

            var keys = PlayerInputManager.Instance;
            if (keys == null || keys.DefaultConfig == null || keys.RawBindings == null) return;
            NativeParallelMultiHashMapIterator<PlayerActionId> it;
            int slot;
            bool found = actions.TryGetFirstValue(PlayerActionType.GridAction, out slot, out it);
            while (found)
            {
                if (slot >= 0 && slot < keys.DefaultConfig.gridHotkeys.Count)
                {
                    var key = keys.GetGridHotkey(slot);
                    HotkeyBinding active;
                    if (key != null && keys.RawBindings.TryGetValue(key.HotkeyId, out active) &&
                        active.binding == RawKeyBinding.GetKeyboard(KeyCode.R))
                    {
                        // Leave all other grid taps alone. A native rotation
                        // binding (including wheel rotation) takes precedence.
                        actions.Remove(it);
                        LocalConstructionPreview.PublishLocalMode();
                        if (!actions.ContainsKey(PlayerActionType.ConstructionRotate) &&
                            !actions.ContainsKey(PlayerActionType.ConstructionAxisRotate))
                            UIInputHandler.PlayerActionContainer.Add(PlayerActionType.ConstructionRotate, 0);
                        return;
                    }
                }
                found = actions.TryGetNextValue(out slot, ref it);
            }
        }

        static bool Typing()
        {
            var events = UnityEngine.EventSystems.EventSystem.current;
            var focus = events == null ? null : events.currentSelectedGameObject;
            return GUIUtility.keyboardControl != 0 || (focus != null &&
                (focus.GetComponent<UnityEngine.UI.InputField>() != null || focus.GetComponent<TMPro.TMP_InputField>() != null));
        }

        // Query order is not input order. Move an existing rotate before the
        // first placement in this snapshot only, without reissuing either event.
        public static void OrderPreview(EntityManager manager, NativeArray<Entity> commands)
        {
            if (!LocalConstructionPreview.Visible || commands.Length < 2) return;
            int build = -1, rotate = -1;
            for (int i = 0; i < commands.Length; i++)
            {
                var e = commands[i];
                if (manager.HasComponent<ConstructionCancelCommand>(e) ||
                    manager.HasComponent<ConstructionCancelTotalCommand>(e) ||
                    manager.HasComponent<ConstructionSelectCommand>(e) ||
                    manager.HasComponent<FreeConstructionSelectCommand>(e)) return;
                if (manager.HasComponent<ConstructionRotateCommand>(e))
                {
                    if (rotate >= 0) return;
                    rotate = i;
                }
                if (build < 0 && (manager.HasComponent<ConstructionBuildCommand>(e) ||
                    manager.HasComponent<ConstructionDrawCommand>(e))) build = i;
            }
            if (build < 0 || rotate <= build) return;
            Entity rotation = commands[rotate];
            for (int i = rotate; i > build; i--) commands[i] = commands[i - 1];
            commands[build] = rotation;
        }
    }
}
