using System.Collections.Generic;
using DeadLetter.Player;
using UnityEngine;
using static DeadLetter.UI.PaperUI;

namespace DeadLetter.UI
{
    /// <summary>근무 시각: 하루가 23:00 에 시작해서 실제 6초마다 1분씩 흐름 (05:00 직전에서 멈춤)</summary>
    public static class ShiftClock
    {
        private static int trackedDay = -1;
        private static float dayStart;

        public static void Track(int day)
        {
            if (day == trackedDay) return;
            trackedDay = day;
            dayStart = Time.time;
        }

        public static int Minutes => Mathf.Min(359, Mathf.FloorToInt((Time.time - dayStart) / 6f));

        public static string Text
        {
            get
            {
                int total = 23 * 60 + Minutes;
                return $"{(total / 60) % 24:00}:{total % 60:00}";
            }
        }
    }

    /// <summary>플레이어가 지금 있는 방 이름 (창구 / 작업실 / 창고 / 탕비실 / 복도)</summary>
    public static class PlaceName
    {
        private static readonly List<(string name, Bounds bounds)> rooms = new();
        private static float nextScan;
        private static Transform player;
        private static string cached = "";
        private static float nextUpdate;

        private static readonly Dictionary<string, string> Display = new()
        {
            { "창구", "창구" }, { "작업실", "우편물 작업실" }, { "창고", "창고" }, { "탕비실", "탕비실" }, { "비밀의방", "비밀의 방" }
        };

        public static string Current
        {
            get
            {
                if (Time.unscaledTime < nextUpdate) return cached;
                nextUpdate = Time.unscaledTime + 0.25f;
                if (rooms.Count == 0 && Time.unscaledTime >= nextScan) Scan();
                if (player == null)
                {
                    FirstPersonController c = Object.FindAnyObjectByType<FirstPersonController>();
                    if (c != null) player = c.transform;
                }
                if (player == null) return cached = "";
                Vector3 p = player.position;
                foreach ((string name, Bounds b) in rooms)
                    if (p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z)
                        return cached = Display.TryGetValue(name, out string d) ? d : name;
                return cached = "복도";
            }
        }

        private static void Scan()
        {
            nextScan = Time.unscaledTime + 3f;
            Transform visuals = null;
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include))
                if (t.name == "Final Map Visuals (Visual Only)") { visuals = t; break; }
            if (visuals == null) return;
            foreach (string n in Display.Keys)
            {
                Transform t = visuals.Find(n);
                if (t != null && t.TryGetComponent(out Renderer r)) rooms.Add((n, r.bounds));
            }
        }
    }

    /// <summary>
    /// 시안 05 의 오른쪽 가운데 'NOTICE' 알림. 어디서든 PaperNotice.Show("…") 로 띄움.
    /// </summary>
    public sealed class PaperNotice : MonoBehaviour
    {
        private static PaperNotice instance;
        /// <summary>무한 복도 UI 깨짐 세기 (TaskChecklistHUD 가 넣어 줌)</summary>
        public static float GlitchLevel;
        /// <summary>끝없는 복도에서 알림도 같이 어두워짐 (1 = 평소)</summary>
        public static float Brightness = 1f;
        private readonly List<(string text, float until, float born)> items = new();

        public static void Show(string message, float seconds = 3.5f)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            if (instance == null)
            {
                var go = new GameObject("Paper Notice");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<PaperNotice>();
            }
            // 같은 글이 이미 떠 있으면 시간만 늘림
            for (int i = 0; i < instance.items.Count; i++)
                if (instance.items[i].text == message)
                {
                    instance.items[i] = (message, Time.unscaledTime + seconds, instance.items[i].born);
                    return;
                }
            instance.items.Add((message, Time.unscaledTime + seconds, Time.unscaledTime));
            if (instance.items.Count > 3) instance.items.RemoveAt(0);
        }

        private void OnGUI()
        {
            items.RemoveAll(i => Time.unscaledTime > i.until);
            if (items.Count == 0 || InGamePauseMenu.IsOpen) return;
            Begin();
            GUI.depth = 5;
            Matrix4x4 baseM = GUI.matrix;
            PaperUI.Tint = new Color(Brightness, Brightness, Brightness, 1f);
            if (GlitchLevel > 0.01f)
            {
                var rng = new System.Random((int)(Time.unscaledTime * 14f) * 31);
                float jx = ((float)rng.NextDouble() - 0.5f) * 40f * GlitchLevel * S;
                GUI.matrix = Matrix4x4.Translate(new Vector3(jx, 0f, 0f)) * baseM;
                PaperUI.Scramble = GlitchLevel * 0.2f;
            }
            float y = Mathf.Max(300f, TaskChecklistHUD.NoteBottomRef + 30f);   // 메모지 아래
            foreach ((string text, float until, float born) in items)
            {
                float a = Mathf.Clamp01((Time.unscaledTime - born) * 6f) * Mathf.Clamp01((until - Time.unscaledTime) * 3f);
                float slide = (1f - Mathf.Clamp01((Time.unscaledTime - born) * 6f)) * 40f;
                Vector2 size = Measure(text, SerifR, 21f);
                float w = Mathf.Clamp(size.x / S + 60f, 400f, 760f);
                bool wrap = size.x / S + 60f > 760f;
                float h = wrap ? 104f : 78f;
                Rect r = TR(48 - slide, y, w, h);
                Fill(r, new Color(0.11f, 0.075f, 0.07f, 0.88f * a));
                Fill(new Rect(r.x, r.y, 5f * S, r.height), new Color(0.75f, 0.13f, 0.12f, a));
                Text(new Rect(r.x + 28f * S, r.y + 12f * S, r.width - 40f * S, 22f * S), Spaced("NOTICE"), MonoFont, 14f, new Color(0.85f, 0.75f, 0.72f, a));
                Text(new Rect(r.x + 28f * S, r.y + 36f * S, r.width - 44f * S, r.height - 44f * S), text, SerifR, 21f, new Color(0.95f, 0.92f, 0.87f, a), TextAnchor.UpperLeft, 0f, wrap);
                y += h + 12f;
            }
            GUI.matrix = baseM;
            PaperUI.Scramble = 0f;
            PaperUI.Tint = Color.white;
        }
    }
}
