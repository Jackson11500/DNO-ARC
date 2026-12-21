using System;
using Components;
using Systems.GameStateSystems;
using Systems.InputSystems;
using Unity.Entities;
using UnityEngine;

namespace DnoCoop.Runtime
{
    // Local presentation only. No entity writes, visibility calculation or orders.
    public static class PresencePresentation
    {
        const string ModeKey = "DnoCoop.PeerPresence.Mode";
        const string ShortcutKey = "DnoCoop.PeerPresence.Shortcut";
        const double Lifetime = 3;
        static bool loaded, warned;
        static int mode = 1, shortcut = 1, inputFrame = -1, rosterRows = 6;
        static GUIStyle overlayLabel, rowLabel;
        static World currentWorld;
        static Entity cameraRoot;

        public static void SetWorld(World world)
        {
            if (ReferenceEquals(currentWorld, world)) return;
            currentWorld = world; cameraRoot = Entity.Null;
        }
        public static void ClearWorld(World world)
        { if (ReferenceEquals(currentWorld, world)) SetWorld(null); }
        static Camera CurrentCamera()
        {
            if (currentWorld == null || !currentWorld.IsCreated) return null;
            try
            {
                var manager = currentWorld.EntityManager;
                if (!manager.Exists(cameraRoot) || !manager.HasComponent<MainCameraRoot>(cameraRoot))
                    using (var query = manager.CreateEntityQuery(ComponentType.ReadOnly<MainCameraRoot>()))
                    {
                        if (query.CalculateEntityCount() != 1) return null;
                        cameraRoot = query.GetSingletonEntity();
                    }
                var entity = manager.GetComponentData<MainCameraRoot>(cameraRoot).camera;
                if (!manager.Exists(entity)) return null;
                var camera = manager.GetComponentObject<Camera>(entity);
                return camera != null && camera.isActiveAndEnabled ? camera : null;
            }
            catch (Exception e) { Warn(e); return null; }
        }

        public static int NormalizeMode(int value) { return value >= 0 && value <= 2 ? value : 1; }
        public static int NextMode(int value) { return (NormalizeMode(value) + 1) % 3; }
        public static int NormalizeShortcut(int value) { return value >= 0 && value < 4 ? value : 1; }
        public static KeyCode Shortcut(int value)
        {
            switch (NormalizeShortcut(value))
            { case 0: return KeyCode.F6; case 2: return KeyCode.F9; case 3: return KeyCode.F10; default: return KeyCode.F7; }
        }
        public static Color PlayerColor(int slot)
        {
            // Match the existing six-slot J marker palette, without an RVA array.
            switch (slot)
            {
                case 0: return new Color(1f, .8f, .15f);
                case 1: return new Color(.2f, .85f, 1f);
                case 2: return new Color(.9f, .4f, 1f);
                case 3: return new Color(.35f, 1f, .4f);
                case 4: return new Color(1f, .4f, .2f);
                default: return new Color(1f, .65f, .85f);
            }
        }
        public static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        public static bool Fresh(double updated, double now)
        { return !double.IsNaN(now) && !double.IsInfinity(now) && now >= updated && now - updated <= Lifetime; }
        public static string SafeName(string value, int limit)
        {
            if (String.IsNullOrEmpty(value)) return "昵称待同步";
            value = value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            if (value.Length <= limit) return value;
            int count = Math.Max(0, limit - 1);
            if (count > 0 && Char.IsHighSurrogate(value[count - 1])) count--;
            return value.Substring(0, count) + "…";
        }
        static void Load()
        {
            if (loaded) return;
            loaded = true;
            try { mode = NormalizeMode(PlayerPrefs.GetInt(ModeKey, 1)); shortcut = NormalizeShortcut(PlayerPrefs.GetInt(ShortcutKey, 1)); }
            catch (Exception e) { Warn(e); }
        }
        static void Save()
        {
            try { PlayerPrefs.SetInt(ModeKey, mode); PlayerPrefs.SetInt(ShortcutKey, shortcut); PlayerPrefs.Save(); }
            catch (Exception e) { Warn(e); }
        }
        static void Warn(Exception e)
        { if (!warned) { warned = true; Debug.LogWarning("[DnoCoop presence UI] " + e); } }
        static bool Typing()
        {
            var events = UnityEngine.EventSystems.EventSystem.current;
            var focus = events == null ? null : events.currentSelectedGameObject;
            return GUIUtility.keyboardControl != 0 || (focus != null &&
                (focus.GetComponent<UnityEngine.UI.InputField>() != null || focus.GetComponent<TMPro.TMP_InputField>() != null));
        }
        // The session calls this only while world input is accepted, including manual pause.
        public static void Frame()
        {
            Load();
            if (inputFrame == Time.frameCount) return;
            inputFrame = Time.frameCount;
            if (Typing() || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) ||
                Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) return;
            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && Input.GetKeyDown(Shortcut(shortcut)))
            { mode = NextMode(mode); Save(); }
        }
        // Pure ray/ground intersection: this is the sender's WORLD footprint,
        // not a rectangle in either player's screen coordinates.
        public static bool GroundPoint(Vector3 origin, Vector3 direction, float bound, out Vector2 result)
        {
            result = Vector2.zero;
            if (!Finite(origin.x) || !Finite(origin.y) || !Finite(origin.z) || !Finite(direction.x) ||
                !Finite(direction.y) || !Finite(direction.z) || !Finite(bound) || bound <= 0 || Math.Abs(direction.y) < .00001f) return false;
            float t = -origin.y / direction.y;
            if (!Finite(t) || t < 0) return false;
            float x = origin.x + t * direction.x, z = origin.z + t * direction.z;
            if (!Finite(x) || !Finite(z) || Math.Abs(x) > bound || Math.Abs(z) > bound) return false;
            result = new Vector2(x, z); return true;
        }
        public static void Capture(out float[] coordinates, out byte flags)
        {
            coordinates = new float[10]; flags = 0;
            float halfSize = GameState.CommonState.playableMapCellSize * GameState.CommonState.cellSize * .5f;
            if (!Finite(halfSize) || halfSize <= 0 || halfSize > 100000) return;
            var state = PlayerInputSystem.PlayerInputState;
            if (!Typing() && !state.isOverGui && !state.isOverMinimap && state.isInsidePlayableWorld &&
                Finite(state.groundPosition.x) && Finite(state.groundPosition.y) &&
                Math.Abs(state.groundPosition.x) <= halfSize && Math.Abs(state.groundPosition.y) <= halfSize)
            { coordinates[0] = state.groundPosition.x; coordinates[1] = state.groundPosition.y; flags = 1; }
            var camera = CurrentCamera();
            if (camera == null) return;
            float bound = Math.Min(100000f, halfSize * 4f + 512f);
            for (int i = 0; i < 4; i++)
            {
                // BL, BR, TR, TL is a perimeter walk for perspective and orthographic cameras.
                var corner = new Vector3(i == 1 || i == 2 ? 1 : 0, i >= 2 ? 1 : 0, 0);
                var ray = camera.ViewportPointToRay(corner); Vector2 ground;
                if (!GroundPoint(ray.origin, ray.direction, bound, out ground)) return;
                coordinates[2 + i * 2] = ground.x; coordinates[3 + i * 2] = ground.y;
            }
            flags |= 2;
        }
        // Liang-Barsky clipping prevents offscreen lines from growing enormous GUI matrices.
        static bool ClipEdge(float p, float q, ref float low, ref float high)
        {
            if (Math.Abs(p) < .00001f) return q >= 0;
            float r = q / p;
            if (p < 0) { if (r > high) return false; if (r > low) low = r; }
            else { if (r < low) return false; if (r < high) high = r; }
            return true;
        }
        public static bool ClipLine(ref Vector2 a, ref Vector2 b, float width, float height)
        {
            if (!Finite(a.x) || !Finite(a.y) || !Finite(b.x) || !Finite(b.y) || !Finite(width) || !Finite(height) || width <= 0 || height <= 0) return false;
            float dx = b.x - a.x, dy = b.y - a.y, low = 0, high = 1;
            if (!ClipEdge(-dx, a.x, ref low, ref high) || !ClipEdge(dx, width - a.x, ref low, ref high) ||
                !ClipEdge(-dy, a.y, ref low, ref high) || !ClipEdge(dy, height - a.y, ref low, ref high)) return false;
            b = new Vector2(a.x + high * dx, a.y + high * dy); a = new Vector2(a.x + low * dx, a.y + low * dy); return true;
        }
        static void Line(Vector2 a, Vector2 b, Color color, float thickness)
        {
            if (!ClipLine(ref a, ref b, Screen.width, Screen.height)) return;
            var delta = b - a; float length = delta.magnitude;
            if (length < .1f) return;
            var matrix = GUI.matrix; var priorColor = GUI.color;
            try
            {
                GUI.color = color;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, a);
                GUI.DrawTexture(new Rect(a.x, a.y - thickness * .5f, length, thickness), Texture2D.whiteTexture);
            }
            finally { GUI.matrix = matrix; GUI.color = priorColor; }
        }
        static bool ScreenPoint(Camera camera, Vector3 world, out Vector2 point)
        {
            var p = camera.WorldToScreenPoint(world); point = new Vector2(p.x, Screen.height - p.y);
            return p.z > camera.nearClipPlane && Finite(p.x) && Finite(p.y);
        }
        static void WorldLine(Camera camera, Vector3 a, Vector3 b, Color color, float thickness)
        {
            var forward = camera.transform.forward; var origin = camera.transform.position;
            float da = Vector3.Dot(a - origin, forward), db = Vector3.Dot(b - origin, forward);
            float near = camera.nearClipPlane + .01f;
            if (da < near && db < near) return;
            if (da < near) a = Vector3.Lerp(a, b, (near - da) / (db - da));
            else if (db < near) b = Vector3.Lerp(b, a, (near - db) / (da - db));
            Vector2 pa, pb;
            if (ScreenPoint(camera, a, out pa) && ScreenPoint(camera, b, out pb)) Line(pa, pb, color, thickness);
        }
        static void Pointer(Camera camera, float[] value, string name, Color color, float scale)
        {
            Vector2 p;
            if (!ScreenPoint(camera, new Vector3(value[0], .15f, value[1]), out p) || p.x < 0 || p.x > Screen.width || p.y < 0 || p.y > Screen.height) return;
            // The tip is exactly the transmitted map position; the label is offset in screen pixels.
            var b = p + new Vector2(7, 21) * scale; var c = p + new Vector2(11, 12) * scale;
            var d = p + new Vector2(21, 9) * scale;
            Line(p, b, Color.black, 5 * scale); Line(b, c, Color.black, 5 * scale); Line(c, d, Color.black, 5 * scale); Line(d, p, Color.black, 5 * scale);
            Line(p, b, color, 2.5f * scale); Line(b, c, color, 2.5f * scale); Line(c, d, color, 2.5f * scale); Line(d, p, color, 2.5f * scale);
            if (overlayLabel == null) overlayLabel = new GUIStyle(GUI.skin.label) { richText = false, alignment = TextAnchor.MiddleLeft, wordWrap = false };
            overlayLabel.fontSize = (int)(14 * scale);
            string text = SafeName(name, 24); float width = Math.Min(240 * scale, overlayLabel.CalcSize(new GUIContent(text)).x + 10 * scale);
            float x = Mathf.Clamp(p.x + 18 * scale, 0, Math.Max(0, Screen.width - width));
            float y = Mathf.Clamp(p.y + 13 * scale, 0, Math.Max(0, Screen.height - 24 * scale));
            GUI.color = new Color(0, 0, 0, .8f); GUI.DrawTexture(new Rect(x, y, width, 24 * scale), Texture2D.whiteTexture);
            GUI.color = color; GUI.Label(new Rect(x + 5 * scale, y, width - 5 * scale, 24 * scale), text, overlayLabel);
        }
        public static void WorldOverlay(byte localSlot, string[] names, int[] latencies, bool[] connected,
            float[][] coordinates, byte[] flags, double[] updated, double now)
        {
            Load();
            if (mode == 0 || Event.current == null || Event.current.type != EventType.Repaint || connected == null || coordinates == null || flags == null || updated == null) return;
            var camera = CurrentCamera(); if (camera == null) return;
            var matrix = GUI.matrix; var color = GUI.color; bool enabled = GUI.enabled;
            try
            {
                GUI.matrix = Matrix4x4.identity; GUI.enabled = true;
                float scale = Mathf.Clamp(Screen.height / 1080f, .85f, 1.6f);
                for (int i = 0; i < 6; i++)
                {
                    if (i == localSlot || i >= connected.Length || !connected[i] || i >= coordinates.Length ||
                        i >= flags.Length || i >= updated.Length || !Fresh(updated[i], now)) continue;
                    var value = coordinates[i]; if (value == null || value.Length != 10) continue;
                    bool valid = true; for (int n = 0; n < value.Length; n++) if (!Finite(value[n])) valid = false;
                    if (!valid) continue;
                    var playerColor = PlayerColor(i);
                    if (mode == 2 && (flags[i] & 2) != 0)
                    {
                        var viewColor = playerColor; viewColor.a = .8f;
                        for (int n = 0; n < 4; n++)
                        {
                            int next = (n + 1) % 4;
                            WorldLine(camera, new Vector3(value[2 + n * 2], .1f, value[3 + n * 2]),
                                new Vector3(value[2 + next * 2], .1f, value[3 + next * 2]), viewColor, 2 * scale);
                        }
                    }
                    if ((flags[i] & 1) != 0) Pointer(camera, value, names != null && i < names.Length ? names[i] : null, playerColor, scale);
                }
            }
            finally { GUI.matrix = matrix; GUI.color = color; GUI.enabled = enabled; }
        }
        public static void SetRoster(string[] names, bool[] connected)
        {
            int count = 0;
            for (int i = 0; i < 6; i++)
                if ((names != null && i < names.Length && !String.IsNullOrEmpty(names[i])) ||
                    (connected != null && i < connected.Length && connected[i])) count++;
            rosterRows = count;
        }
        public static float ExtraHeight() { return 96f + rosterRows * 28f; }
        public static string LatencyLabel(int slot, bool connected, int latency)
        {
            if (!connected) return "已离线";
            if (slot == 0) return "房主";
            return latency < 0 ? "测量中" : latency.ToString() + " ms";
        }
        // Inserted inside the original session card; existing pause/save/join controls remain.
        public static void PlayerRows(byte localSlot, string[] names, int[] latencies, bool[] connected)
        {
            Load();
            SetRoster(names, connected);
            if (rowLabel == null) rowLabel = new GUIStyle(GUI.skin.label) { richText = false, wordWrap = false, clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
            Color previous = GUI.color;
            try
            {
                GUILayout.BeginHorizontal(GUILayout.Height(22));
                GUILayout.Label("玩家", rowLabel, GUILayout.ExpandWidth(true), GUILayout.Height(22));
                GUILayout.Label("延迟（到房主）", rowLabel, GUILayout.Width(108), GUILayout.Height(22));
                GUILayout.EndHorizontal();
                for (int i = 0; i < 6; i++)
                {
                    bool online = connected != null && i < connected.Length && connected[i];
                    string name = names != null && i < names.Length ? names[i] : null;
                    if (!online && String.IsNullOrEmpty(name)) continue;
                    GUILayout.BeginHorizontal(GUILayout.Height(24));
                    GUI.color = online ? PlayerColor(i) : Color.gray;
                    GUILayout.Label("■", rowLabel, GUILayout.Width(18), GUILayout.Height(22));
                    GUI.color = previous;
                    string title = SafeName(name, 36) + (i == localSlot ? "（你）" : "");
                    GUILayout.Label(new GUIContent(title, name ?? "昵称待同步"), rowLabel, GUILayout.ExpandWidth(true), GUILayout.Height(22));
                    int ping = latencies != null && i < latencies.Length ? latencies[i] : -1;
                    GUILayout.Label(LatencyLabel(i, online, ping), rowLabel, GUILayout.Width(90), GUILayout.Height(22));
                    GUILayout.EndHorizontal();
                }
                GUILayout.BeginHorizontal(GUILayout.Height(28));
                GUILayout.Label("队友显示", rowLabel, GUILayout.Width(76));
                if (GUILayout.Button(mode == 0 ? "不显示" : mode == 1 ? "仅指针" : "指针＋视野", GUILayout.Height(26)))
                { mode = NextMode(mode); Save(); }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(GUILayout.Height(28));
                GUILayout.Label("切换快捷键", rowLabel, GUILayout.Width(100));
                if (GUILayout.Button("Ctrl + " + Shortcut(shortcut) + "（更换）", GUILayout.Height(26)))
                { shortcut = (shortcut + 1) % 4; Save(); }
                GUILayout.EndHorizontal();
            }
            finally { GUI.color = previous; }
        }
    }
}
