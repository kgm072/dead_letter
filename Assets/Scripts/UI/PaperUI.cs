using System.Collections.Generic;
using UnityEngine;

namespace DeadLetter.UI
{
    /// <summary>
    /// UI 시안(종이·도장·봉투 느낌)을 그리는 공용 도구. 모든 좌표는 1920×1080 기준이며 화면 크기에 맞춰 늘어난다.
    ///  - 글꼴: Resources/DeadLetter/UIFonts (Noto Serif KR, Anonymous Pro — 둘 다 OFL 무료 배포 글꼴), 픽셀 로고는 Galmuri
    ///  - 텍스처: Resources/DeadLetter/UITex (종이·봉투·나무·우표·아이콘)
    /// </summary>
    public static class PaperUI
    {
        // ── 색 ──
        public static readonly Color Ink = new(0.13f, 0.11f, 0.09f, 1f);
        public static readonly Color InkSoft = new(0.28f, 0.25f, 0.21f, 1f);
        public static readonly Color PenBlue = new(0.17f, 0.25f, 0.62f, 1f);          // 파란 펜 글씨
        public static readonly Color StampRed = new(0.72f, 0.13f, 0.12f, 1f);
        public static readonly Color StampGray = new(0.3f, 0.28f, 0.26f, 1f);
        public static readonly Color Cream = new(0.92f, 0.88f, 0.79f, 1f);
        public static readonly Color Muted = new(0.62f, 0.58f, 0.52f, 1f);
        public static readonly Color OkGreen = new(0.2f, 0.5f, 0.25f, 1f);

        public static float S { get; private set; } = 1f;
        private static Vector2 origin;

        /// <summary>게임 중 UI 크기 (1 = 시안 원래 크기). PC 화면에서 덜 커 보이게 살짝 줄임</summary>
        public const float GameScale = 0.84f;

        /// <summary>매 OnGUI 처음에 부름: 16:9 기준 크기·여백 계산 (scale: 메인 메뉴는 영상에 맞춰야 해서 1)</summary>
        public static void Begin(float scale = GameScale)
        {
            S = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f) * scale;
            origin = new Vector2((Screen.width - 1920f * S) * 0.5f, (Screen.height - 1080f * S) * 0.5f);
        }

        /// <summary>가운데 16:9 영역 기준 좌표</summary>
        public static Rect R(float x, float y, float w, float h) => new(origin.x + x * S, origin.y + y * S, w * S, h * S);
        /// <summary>화면 왼쪽 위 기준</summary>
        public static Rect TL(float x, float y, float w, float h) => new(x * S, y * S, w * S, h * S);
        /// <summary>화면 오른쪽 위 기준 (x = 오른쪽 끝에서 떨어진 거리)</summary>
        public static Rect TR(float x, float y, float w, float h) => new(Screen.width - (x + w) * S, y * S, w * S, h * S);
        /// <summary>화면 왼쪽 아래 기준 (y = 아래 끝에서 떨어진 거리)</summary>
        public static Rect BL(float x, float y, float w, float h) => new(x * S, Screen.height - (y + h) * S, w * S, h * S);
        /// <summary>화면 아래 가운데 기준</summary>
        public static Rect BC(float y, float w, float h) => new((Screen.width - w * S) * 0.5f, Screen.height - (y + h) * S, w * S, h * S);

        // ── 글꼴 ──
        private static Font serif, serifR, mono, monoB, pixel;
        public static Font Serif => serif ??= Load("DeadLetter/UIFonts/NotoSerifKR-Bold");
        public static Font SerifR => serifR ??= Load("DeadLetter/UIFonts/NotoSerifKR-Regular");
        public static Font MonoFont => mono ??= Load("DeadLetter/UIFonts/AnonymousPro-Regular");
        public static Font MonoBold => monoB ??= Load("DeadLetter/UIFonts/AnonymousPro-Bold");
        public static Font Pixel => pixel ??= Load("UI/Fonts/GalmuriMono11/GalmuriMono11");

        private static Font Load(string path)
        {
            Font f = Resources.Load<Font>(path);
            return f != null ? f : GUI.skin.font;
        }

        // ── 텍스처 ──
        private static readonly Dictionary<string, Texture2D> textures = new();
        public static Texture2D Tex(string name)
        {
            if (textures.TryGetValue(name, out Texture2D t) && t != null) return t;
            t = Resources.Load<Texture2D>("DeadLetter/UITex/" + name);
            if (t == null) t = Texture2D.whiteTexture;
            else t.wrapMode = name == "grunge" || name == "airmail" ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;   // 아이콘 가장자리 번짐 방지
            textures[name] = t;
            return t;
        }

        private static readonly GUIStyle style = new();

        // ── 화면 깨짐(무한 복도) 연출용: 모든 그리기에 곱해지는 색, 글자 뒤섞임 정도(0~1) ──
        public static Color Tint = Color.white;
        public static float Scramble;
        private const string GlitchChars = "#%&@$?!01■□※ㅁㄱ뷁꿻쀏";

        private static string ScrambleText(string text)
        {
            if (Scramble <= 0.001f || string.IsNullOrEmpty(text)) return text;
            int seed = text.GetHashCode() ^ (int)(Time.unscaledTime * 9f);
            var rng = new System.Random(seed);
            var sb = new System.Text.StringBuilder(text.Length);
            bool tag = false;
            foreach (char ch in text)
            {
                if (ch == '<') tag = true;
                if (!tag && ch != ' ' && ch != '\n' && rng.NextDouble() < Scramble)
                    sb.Append(GlitchChars[rng.Next(GlitchChars.Length)]);
                else
                    sb.Append(ch);
                if (ch == '>') tag = false;
            }
            return sb.ToString();
        }

        // ── 전체 톤: 어두운 게임 화면에 맞게 UI 밝기·채도를 낮춤 ──
        /// <summary>모든 종이·글자에 곱해지는 밝기 (살짝 차가운 회색 → 누런 종이 채도도 같이 내려감)</summary>
        public static Color Tone = new(0.70f, 0.69f, 0.71f, 1f);
        /// <summary>도장·펜 같은 색의 채도를 빼는 정도 (0 = 그대로, 1 = 흑백)</summary>
        public static float Desaturate = 0.35f;

        private static Color T(Color c)
        {
            float g = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
            float r = Mathf.Lerp(c.r, g, Desaturate), gg = Mathf.Lerp(c.g, g, Desaturate), b = Mathf.Lerp(c.b, g, Desaturate);
            return new(r * Tone.r * Tint.r, gg * Tone.g * Tint.g, b * Tone.b * Tint.b, c.a * Tint.a);
        }

        // ── 그리기 ──
        public static void Fill(Rect r, Color c)
        {
            Color p = GUI.color; GUI.color = T(c);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = p;
        }

        public static void Image(Rect r, string tex, Color c, float angle = 0f, ScaleMode mode = ScaleMode.StretchToFill)
        {
            Matrix4x4 m = GUI.matrix;
            if (angle != 0f) GUIUtility.RotateAroundPivot(angle, r.center);
            Color p = GUI.color; GUI.color = T(c);
            GUI.DrawTexture(r, Tex(tex), mode, true);
            GUI.color = p;
            GUI.matrix = m;
        }

        public static void Image(Rect r, string tex, float angle = 0f) => Image(r, tex, Color.white, angle);

        /// <summary>코드로 만든 텍스처 그리기 (깨짐 연출 색도 같이 적용)</summary>
        public static void DrawTex(Rect r, Texture t, Color c)
        {
            Color p = GUI.color; GUI.color = T(c);
            GUI.DrawTexture(r, t, ScaleMode.StretchToFill, true);
            GUI.color = p;
        }

        /// <summary>종이 한 장 (그림자 포함)</summary>
        public static void Sheet(Rect r, string tex = "paper", float angle = 0f, float shadow = 14f)
        {
            Matrix4x4 m = GUI.matrix;
            if (angle != 0f) GUIUtility.RotateAroundPivot(angle, r.center);
            Rect sh = new(r.x + shadow * 0.5f * S, r.y + shadow * S, r.width, r.height);
            Fill(new Rect(sh.x - 4f * S, sh.y - 4f * S, sh.width + 8f * S, sh.height + 8f * S), new Color(0f, 0f, 0f, 0.25f));
            Fill(sh, new Color(0f, 0f, 0f, 0.35f));
            Color pc = GUI.color; GUI.color = T(Color.white);
            GUI.DrawTexture(r, Tex(tex), ScaleMode.StretchToFill, true);
            GUI.color = pc;
            GUI.matrix = m;
        }

        public static void Text(Rect r, string text, Font font, float size, Color color,
                                TextAnchor anchor = TextAnchor.MiddleLeft, float angle = 0f, bool wrap = false, FontStyle fs = FontStyle.Normal)
        {
            style.font = font;
            style.fontSize = Mathf.Max(6, Mathf.RoundToInt(size * S));
            style.alignment = anchor;
            style.wordWrap = wrap;
            style.richText = true;
            style.fontStyle = fs;
            style.clipping = TextClipping.Overflow;
            style.normal.textColor = T(color);
            text = ScrambleText(text);
            style.padding = new RectOffset(0, 0, 0, 0);
            Matrix4x4 m = GUI.matrix;
            if (angle != 0f) GUIUtility.RotateAroundPivot(angle, r.center);
            GUI.Label(r, text, style);
            GUI.matrix = m;
        }

        /// <summary>글자 사이 띄운 영문 (FORM No.7 같은 타자기 글씨)</summary>
        public static string Spaced(string s, int spaces = 1)
        {
            // (v134) 글자 사이를 띄워 쓰던 장식(D E A D  L E T T E R)은 없앰 — 그대로 씀
            return s;
#pragma warning disable CS0162
            var sb = new System.Text.StringBuilder(s.Length * 2);
            string gap = new(' ', spaces);
            for (int i = 0; i < s.Length; i++) { sb.Append(s[i]); if (i < s.Length - 1 && s[i] != ' ') sb.Append(gap); }
            return sb.ToString();
#pragma warning restore CS0162
        }

        public static Vector2 Measure(string text, Font font, float size)
        {
            style.font = font; style.fontSize = Mathf.Max(6, Mathf.RoundToInt(size * S)); style.wordWrap = false; style.richText = true;
            return style.CalcSize(new GUIContent(text));
        }

        /// <summary>폭 안에서 줄바꿈했을 때의 높이 (화면 픽셀)</summary>
        public static float MeasureHeight(string text, Font font, float size, float width, FontStyle fs = FontStyle.Normal)
        {
            style.font = font; style.fontSize = Mathf.Max(6, Mathf.RoundToInt(size * S)); style.wordWrap = true; style.richText = true; style.fontStyle = fs;
            style.padding = new RectOffset(0, 0, 0, 0);
            float h = style.CalcHeight(new GUIContent(text), width);
            style.fontStyle = FontStyle.Normal;
            return h;
        }

        /// <summary>사각 테두리</summary>
        public static void Frame(Rect r, Color c, float t = 2f)
        {
            t *= S;
            Fill(new Rect(r.x, r.y, r.width, t), c);
            Fill(new Rect(r.x, r.yMax - t, r.width, t), c);
            Fill(new Rect(r.x, r.y, t, r.height), c);
            Fill(new Rect(r.xMax - t, r.y, t, r.height), c);
        }

        public static void HLine(float x, float y, float w, Color c, float t = 2f, bool screen = false)
        {
            Rect r = screen ? new Rect(x, y, w, t * S) : R(x, y, w, t);
            Fill(r, c);
        }

        /// <summary>네모 도장 (테두리 + 글씨 + 닳은 잉크)</summary>
        public static void StampBox(Rect r, string text, Color c, float size, float angle = 0f, string sub = null, Font font = null, float border = 4f)
        {
            Matrix4x4 m = GUI.matrix;
            if (angle != 0f) GUIUtility.RotateAroundPivot(angle, r.center);
            Frame(r, c, border);
            if (border >= 4f) Frame(new Rect(r.x + 6f * S, r.y + 6f * S, r.width - 12f * S, r.height - 12f * S), new Color(c.r, c.g, c.b, c.a * 0.6f), 1.5f);
            if (string.IsNullOrEmpty(sub))
                Text(r, text, font ?? Serif, size, c, TextAnchor.MiddleCenter);
            else
            {
                Text(new Rect(r.x, r.y, r.width * 0.78f, r.height), text, font ?? Serif, size, c, TextAnchor.MiddleCenter);
                Text(new Rect(r.x + r.width * 0.7f, r.y + r.height * 0.18f, r.width * 0.28f, r.height * 0.3f), sub, MonoFont, size * 0.38f, c, TextAnchor.MiddleLeft);
            }
            Worn(r);
            GUI.matrix = m;
        }

        /// <summary>둥근 도장 (링 + 글씨)</summary>
        public static void StampRound(Rect r, string text, string sub, Color c, float size, float angle = 0f, bool doubleRing = true)
        {
            Matrix4x4 m = GUI.matrix;
            if (angle != 0f) GUIUtility.RotateAroundPivot(angle, r.center);
            Image(r, doubleRing ? "ring2" : "ring", c);
            Text(new Rect(r.x, r.y - r.height * 0.06f, r.width, r.height * 0.75f), text, Serif, size, c, TextAnchor.MiddleCenter);
            if (!string.IsNullOrEmpty(sub))
                Text(new Rect(r.x, r.y + r.height * 0.52f, r.width, r.height * 0.22f), sub, MonoFont, size * 0.36f, c, TextAnchor.MiddleCenter);
            Worn(r);
            GUI.matrix = m;
        }

        /// <summary>도장이 닳은 느낌 (종이색 점을 살짝 덮음)</summary>
        public static void Worn(Rect r)
        {
            Color p = GUI.color; GUI.color = T(new Color(0.8f, 0.76f, 0.66f, 0.35f));
            GUI.DrawTextureWithTexCoords(r, Tex("grunge"), new Rect(r.x * 0.003f, r.y * 0.003f, r.width / 256f, r.height / 256f));
            GUI.color = p;
        }

        /// <summary>키 안내 (작은 테두리 상자 + 설명)</summary>
        public static void KeyHint(Rect key, string keyText, string label, Color c)
        {
            Frame(key, c, 1.5f);
            bool ascii = true;
            foreach (char ch in keyText) if (ch > 127) { ascii = false; break; }
            Text(key, keyText, ascii ? MonoBold : Serif, 15f, c, TextAnchor.MiddleCenter);
            Text(new Rect(key.xMax + 12f * S, key.y, 200f * S, key.height), label, SerifR, 17f, c);
        }

        // ── 입력 ──
        public static bool Hover(Rect r) => r.Contains(Event.current.mousePosition);

        /// <summary>왼쪽 클릭. sound=true 면 UI 클릭 소리 (우표처럼 따로 소리를 내는 곳은 false)</summary>
        public static bool Click(Rect r, bool sound = true)
        {
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                e.Use();
                if (sound) UiSfx.Play(UiSfx.Click);
                return true;
            }
            return false;
        }

        /// <summary>눈금 있는 손그림 슬라이더 (파란 채움 + 검은 오각 손잡이). value 0~1</summary>
        public static float Slider(Rect track, float value, int ticks = 16)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            Event e = Event.current;
            Rect hit = new(track.x - 10f * S, track.y - 18f * S, track.width + 20f * S, track.height + 36f * S);
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && hit.Contains(e.mousePosition)) { GUIUtility.hotControl = id; value = Value(track, e.mousePosition.x); e.Use(); GUI.changed = true; }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id) { value = Value(track, e.mousePosition.x); e.Use(); GUI.changed = true; }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
            }

            float y = track.y + track.height * 0.5f;
            Fill(new Rect(track.x, y, track.width, 2.5f * S), Ink);
            for (int i = 0; i <= ticks; i++)
            {
                float x = track.x + track.width * i / ticks;
                Fill(new Rect(x, y - 9f * S, 1.6f * S, 9f * S), Ink);
            }
            // 파란 펜으로 칠한 부분 (살짝 삐뚤게)
            float fw = track.width * value;
            for (int k = 0; k < 3; k++)
                Fill(new Rect(track.x, y - (3f - k * 2f) * S, fw, 2.2f * S), new Color(PenBlue.r, PenBlue.g, PenBlue.b, 0.75f));
            Rect h = new(track.x + fw - 9f * S, y - 18f * S, 18f * S, 28f * S);
            Image(h, "handle", Ink);
            return value;
        }

        private static float Value(Rect track, float mouseX) => Mathf.Clamp01((mouseX - track.x) / Mathf.Max(1f, track.width));

        /// <summary>체크 상자 (선택 시 파란 펜 체크)</summary>
        public static bool CheckBox(Rect box, bool on, string label)
        {
            Image(box, "box", Ink);
            if (on) Image(new Rect(box.x - 2f * S, box.y - 10f * S, box.width + 8f * S, box.height + 8f * S), "check", PenBlue);
            Text(new Rect(box.xMax + 10f * S, box.y - 4f * S, 120f * S, box.height + 8f * S), label, SerifR, 22f, Ink);
            return Click(new Rect(box.x, box.y, box.width + 90f * S, box.height));
        }

        /// <summary>화면 전체 어둡게 + 가장자리 비네트</summary>
        public static void Dim(float alpha)
        {
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0f, 0f, alpha));
            Image(new Rect(0, 0, Screen.width, Screen.height), "vignette", new Color(1f, 1f, 1f, Mathf.Clamp01(alpha + 0.2f)));
        }
    }
}
