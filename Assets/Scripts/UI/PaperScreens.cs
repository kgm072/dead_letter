using UnityEngine;
using static DeadLetter.UI.PaperUI;

namespace DeadLetter.UI
{
    /// <summary>여러 화면에서 같이 쓰는 종이 UI 조각 (퇴근 확인서 봉투 등)</summary>
    public static class PaperScreens
    {
        /// <summary>
        /// 시안 03 — 항공우편 봉투 확인서. 1 = 예(YES), -1 = 계속 근무(NO), 0 = 아직 선택 안 함
        /// inGame=false: 메인 메뉴의 게임 종료 / inGame=true: 일시정지의 타이틀로(quitApp=false)·게임 종료(quitApp=true)
        /// </summary>
        public static int ExitEnvelope(bool inGame, bool quitApp = false)
        {
            Dim(0.55f);
            const float angle = 0f;   // 반듯하게
            Rect env = R(498, 250, 924, 584);
            Matrix4x4 m = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, env.center);

            Sheet(env, "envelope", 0f, 18f);
            // 항공우편 줄무늬 (위·아래)
            GUI.DrawTextureWithTexCoords(new Rect(env.x, env.y, env.width, 18f * S), Tex("airmail"), new Rect(0, 0, env.width / (64f * S), 1));
            GUI.DrawTextureWithTexCoords(new Rect(env.x, env.yMax - 18f * S, env.width, 18f * S), Tex("airmail"), new Rect(0, 0, env.width / (64f * S), 1));

            float x = env.x, y = env.y;
            Rect L(float lx, float ly, float w, float h) => new(x + lx * S, y + ly * S, w * S, h * S);

            Text(L(58, 64, 500, 30), Spaced("RETURN TO SENDER"), MonoFont, 18f, Ink);
            bool toTitle = inGame && !quitApp;
            Text(L(56, 96, 600, 80), toTitle ? "근무 중단 확인서" : "퇴근 확인서", Serif, 54f, Ink);
            Text(L(60, 206, 700, 120), toTitle ? "근무를 멈추고\n타이틀 화면으로 돌아가시겠습니까?"
                                     : inGame ? "정말 게임을 종료하고\n우체국을 떠나시겠습니까?"
                                              : "정말 근무를 마치고\n우체국을 떠나시겠습니까?", Serif, 32f, Ink, TextAnchor.UpperLeft);
            Text(L(62, 326, 700, 30), inGame ? Spaced("- 저장되지 않은 오늘의 근무는 사라집니다.") : Spaced("- 배달되지 않은 편지는 반송 처리됩니다."), SerifR, 16f, InkSoft);

            // 소인 (NIGHT SHIFT 05:00)
            Rect pm = L(690, 40, 170, 170);
            Image(pm, "ring", new Color(0.18f, 0.16f, 0.14f, 0.85f), 8f);
            Text(new Rect(pm.x, pm.y + 42f * S, pm.width, 24f * S), Spaced("NIGHT SHIFT"), MonoFont, 14f, InkSoft, TextAnchor.MiddleCenter, 10f);
            Text(new Rect(pm.x, pm.y + 64f * S, pm.width, 40f * S), "05:00", MonoBold, 30f, InkSoft, TextAnchor.MiddleCenter, 4f);
            Text(new Rect(pm.x, pm.y + 102f * S, pm.width, 24f * S), Spaced("P.O. BOX 0"), MonoFont, 13f, InkSoft, TextAnchor.MiddleCenter, 10f);

            Rect yes = L(344, 440, 186, 84);
            Rect no = L(570, 426, 294, 98);
            bool hy = Hover(yes), hn = Hover(no);
            StampBox(yes, toTitle ? "타이틀" : "퇴근", hy ? StampRed : StampGray, toTitle ? 32f : 36f, -3f, "YES");
            StampBox(no, "계속 근무", new Color(StampRed.r, StampRed.g, StampRed.b, hn || !hy ? 1f : 0.65f), 40f, 0.5f, "NO");
            int result = 0;
            if (Click(yes)) result = 1;
            else if (Click(no)) result = -1;
            GUI.matrix = m;
            return result;
        }

        public static readonly string[] Rules =
        {
            "민원인이 창구에 오면 먼저 모니터로 신원을 확인한다.",
            "편지에는 필요한 우표만 붙인다. 같은 우표를 다시 붙이면 떼어진다.",
            "도장을 찍지 않은 편지는 우편함에 넣지 않는다.",
            "택배는 분류 전표를 확인하고, 필요한 박스 도장만 찍는다.",
            "발송 물품은 컨베이어 벨트로, 수령 물품은 민원인에게 직접 건넨다.",
            "근무 중 이상한 것을 보면 오래 쳐다보지 않는다.",
            "오늘 업무를 모두 마치면 소파에서 쉬고 다음 근무를 기다린다."
        };

        /// <summary>근무 수칙 카드 (TAB / 일시정지 메뉴의 '근무 수칙 확인')</summary>
        public static void RulesCard(Rect r, bool withBack)
        {
            Sheet(r, "paper", 0f, 14f);
            Matrix4x4 m = GUI.matrix;
            float k = r.width / (560f * S);
            Rect L(float lx, float ly, float w, float h) => new(r.x + lx * S * k, r.y + ly * S * k, w * S * k, h * S * k);
            Text(L(40, 32, 400, 24), Spaced("STAFF RULES"), MonoFont, 15f * k, InkSoft);
            Text(L(38, 58, 480, 56), "근무 수칙", Serif, 40f * k, Ink);
            Fill(L(40, 118, 480, 2), Ink);
            float y = 136f;
            float lineH = (r.height / (S * k) - 136f - (withBack ? 70f : 40f)) / Rules.Length;
            for (int i = 0; i < Rules.Length; i++)
            {
                Text(L(40, y, 40, lineH), $"{i + 1}.", MonoBold, 18f * k, StampRed, TextAnchor.UpperLeft);
                Text(L(76, y, 450, lineH), Rules[i], SerifR, 18f * k, Ink, TextAnchor.UpperLeft, 0f, true);
                y += lineH;
            }
            Text(L(40, r.height / (S * k) - 44f, 480, 24), Spaced(withBack ? "ESC - BACK" : "TAB - CLOSE"), MonoFont, 13f * k, InkSoft);
            GUI.matrix = m;
        }

        /// <summary>오른쪽 아래 화면 번호 (01 - MAIN MENU 같은 작은 글씨)</summary>
        public static void Corner(string label)
        {
            // (v134) 화면 구석의 '01 - MAIN MENU' 같은 시안 번호 표시는 안 그림 (작업용 표시라 게임에선 어색)
            return;
#pragma warning disable CS0162
            Text(new Rect(Screen.width - 420f * S, Screen.height - 52f * S, 380f * S, 24f * S), Spaced(label), MonoFont, 15f, new Color(0.55f, 0.52f, 0.48f, 0.8f), TextAnchor.MiddleRight);
#pragma warning restore CS0162
        }
    }
}
