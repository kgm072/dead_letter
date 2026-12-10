using DeadLetter.Interaction;
using UnityEngine;

namespace DeadLetter.Mail
{
    public sealed class Day2ClassificationSlip : MonoBehaviour, IInteractable, IConditionalInteractable, IInteractionPromptProvider
    {
        [SerializeField] private DayCycleManager dayCycle;
        [SerializeField, Min(1f)] private float displaySeconds = 8f;

        private bool open;
        private float hideAt;

        public bool IsOpen => open;
        /// <summary>전표가 열려 있는지 (ESC 메뉴가 같이 열리지 않게)</summary>
        public static bool AnyOpen { get; private set; }
        public string CurrentText => BuildSlipText();
        public string GetInteractionPrompt(GameObject interactor) => IsOpen ? "우편물 분류 전표 닫기" : "우편물 분류 전표 확인";

        private void Awake()
        {
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
        }

        private void OnEnable()
        {
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
            if (dayCycle != null)
                dayCycle.PackageStateChanged += Refresh;
        }

        private void OnDisable()
        {
            if (dayCycle != null)
                dayCycle.PackageStateChanged -= Refresh;
            SetOpen(false);
            AnyOpen = false;
        }

        private void Update()
        {
            if (!IsOpen)
                return;
            // 닫기: 시간 지남 / ESC / X 키 / 멀리 걸어감
            UnityEngine.InputSystem.Keyboard kb = UnityEngine.InputSystem.Keyboard.current;
            bool closeKey = kb != null && (kb.escapeKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame);
            Camera cam = Camera.main;
            bool walkedAway = cam != null && Vector3.Distance(cam.transform.position, transform.position) > 6f;
            if (Time.unscaledTime >= hideAt || closeKey || walkedAway)
                SetOpen(false);
        }

        private void LateUpdate()
        {
            AnyOpen = IsOpen;
        }

        public bool CanInteract(GameObject interactor)
        {
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
            Day2RequestRuntimeState state = dayCycle != null ? dayCycle.CurrentPackageRequest : null;
            // 택배를 들고 간 뒤(도장 완료)에는 발송·전달할 때까지 전표·포장대 상호작용 막음
            bool carried = state != null && state.Packed && state.HasOnlyRequiredBoxPictograms;
            return dayCycle != null && dayCycle.IsPackageDayActive && state != null && state.RequestAccepted && !carried;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor))
                return;
            SetOpen(!IsOpen);
        }

        private void SetOpen(bool value)
        {
            if (value != open) DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Flip);   // 전표 종이 소리
            open = value;
            if (open)
                hideAt = Time.unscaledTime + Mathf.Max(displaySeconds, 14f);
        }

        private void Refresh()
        {
            // OnGUI 가 매 프레임 지금 상태로 그림
        }

        private string BuildSlipText()
        {
            Day2RequestRuntimeState state = dayCycle != null ? dayCycle.CurrentPackageRequest : null;
            if (state == null)
                return "현재 처리 중인 택배 민원이 없습니다.";

            Day2RequestDefinition definition = state.Definition;
            LetterStamp required = definition.RequiredPictograms;
            LetterStamp applied = state.AppliedBoxPictograms;
            LetterStamp missing = required & ~applied;
            LetterStamp incorrect = applied & ~required;
            string status = state.HasOnlyRequiredBoxPictograms
                ? "완료"
                : $"미완료  |  남은 도장: {Day2Labels.GetStampList(missing)}";
            if (incorrect != LetterStamp.None)
                status += $"\n잘못 찍은 도장: {Day2Labels.GetStampList(incorrect)} (같은 도장을 다시 찍어 제거)";

            return
                $"DAY {definition.Day} 우편물 분류 전표\n\n" +
                $"민원인  {definition.CustomerDisplayName}\n" +
                $"구분    {(definition.RequestType == MailRequestType.Dispatch ? "발송" : "수령")}\n" +
                $"물품    {(definition.ItemRequirementsConfirmed ? Day2Labels.GetItemList(definition.RequestedItems) : "기획 미확정")}\n" +
                $"필수 박스 도장  {Day2Labels.GetStampList(required)}\n" +
                $"현재 박스 도장  {Day2Labels.GetStampList(applied)}\n" +
                $"상태    {status}\n\n" +
                (definition.RequestType == MailRequestType.Dispatch
                    ? "<color=#7CE08A>처리 방법  발송 박스 → 작업실 컨베이어 벨트로 발송</color>\n"
                    : "<color=#FF7A5C>처리 방법  수령 박스 → 컨베이어 X, 창구 민원인에게 직접 전달</color>\n") +
                "박스 도장은 우편물 분류·인계 확인용입니다.\n편지 우표와는 별도로 기록됩니다.";
        }

        // ── UI 시안 07: 우편물 분류 전표 ──
        private static (string name, string icon, Color color) Pictogram(LetterStamp s) => s switch
        {
            LetterStamp.Fire => ("불", "icon_fire", new Color(0.72f, 0.12f, 0.1f)),
            LetterStamp.Water => ("물", "icon_water", new Color(0.1f, 0.35f, 0.55f)),
            LetterStamp.Electricity => ("전기", "icon_elec", new Color(0.78f, 0.5f, 0.05f)),
            LetterStamp.Shock => ("충격", "icon_shock", new Color(0.13f, 0.27f, 0.62f)),
            LetterStamp.Medicine => ("약", "icon_med", new Color(0.12f, 0.4f, 0.18f)),
            LetterStamp.Alcohol => ("술", "icon_alcohol", new Color(0.5f, 0.2f, 0.45f)),
            _ => ("", "white", Color.gray)
        };

        private static readonly LetterStamp[] AllStamps =
            { LetterStamp.Fire, LetterStamp.Water, LetterStamp.Electricity, LetterStamp.Shock, LetterStamp.Medicine, LetterStamp.Alcohol };

        private void OnGUI()
        {
            if (!open || DeadLetter.UI.InGamePauseMenu.IsOpen)
                return;
            Day2RequestRuntimeState state = dayCycle != null ? dayCycle.CurrentPackageRequest : null;
            if (state == null)
                return;
            Day2RequestDefinition def = state.Definition;

            DeadLetter.UI.PaperUI.Begin();
            float S = DeadLetter.UI.PaperUI.S;
            GUI.depth = -50;
            Color ink = DeadLetter.UI.PaperUI.Ink, soft = DeadLetter.UI.PaperUI.InkSoft, pen = DeadLetter.UI.PaperUI.PenBlue, red = DeadLetter.UI.PaperUI.StampRed;
            Font serif = DeadLetter.UI.PaperUI.Serif, serifR = DeadLetter.UI.PaperUI.SerifR, mono = DeadLetter.UI.PaperUI.MonoFont;

            // (v129) 분류 전표 창 ↔ 박스 도장 창 위치·크기 바꿈: 전표가 왼쪽 위에 작게 (도장 창이 있던 자리)
            Matrix4x4 slipBase = GUI.matrix, slipSwap;
            {
                Rect from = DeadLetter.UI.PaperUI.R(536, 116, 846, 888);
                Rect to = DeadLetter.UI.PaperUI.TL(116, 150, 548, 688);
                float k = Mathf.Min(to.width / from.width, to.height / from.height);
                Vector2 off = new(to.x - from.x * k, to.y - from.y * k);
                slipSwap = Matrix4x4.TRS(new Vector3(off.x, off.y, 0f), Quaternion.identity, new Vector3(k, k, 1f)) * slipBase;
                GUI.matrix = slipSwap;
            }
            Rect sheet = DeadLetter.UI.PaperUI.R(536, 116, 846, 888);
            DeadLetter.UI.PaperUI.Sheet(sheet, "paper_gray", -0.6f, 18f);
            Matrix4x4 m = GUI.matrix;
            GUIUtility.RotateAroundPivot(-0.6f, sheet.center);
            Rect L(float lx, float ly, float w, float h) => new(sheet.x + lx * S, sheet.y + ly * S, w * S, h * S);

            // 노란 윗단
            DeadLetter.UI.PaperUI.Image(L(0, 0, 846, 66), "paper_yellow", Color.white);
            for (float dx = 0; dx < 846; dx += 9)
                DeadLetter.UI.PaperUI.Fill(L(dx, 66, 4, 2), new Color(0.3f, 0.27f, 0.2f, 0.6f));
            DeadLetter.UI.PaperUI.Text(L(36, 22, 400, 30), DeadLetter.UI.PaperUI.Spaced("SORTING SLIP · COPY 2 /") + " 보관용", mono, 15f, soft);
            int day = def.Day;
            // (v117) QA: 접수 번호(No.)는 뺌
            Rect close = L(758, 8, 46, 46);
            DeadLetter.UI.PaperUI.Frame(close, ink, 3f);
            DeadLetter.UI.PaperUI.Text(close, "×", serif, 34f, ink, TextAnchor.MiddleCenter);

            DeadLetter.UI.PaperUI.Text(L(48, 100, 560, 80), "우편물 분류 전표", serif, 50f, ink);
            DeadLetter.UI.PaperUI.Text(L(600, 126, 200, 34), DeadLetter.UI.PaperUI.Spaced($"DAY {day}"), DeadLetter.UI.PaperUI.MonoBold, 20f, ink, TextAnchor.MiddleRight);

            // 표
            float tx = 52, tw = 744, labelW = 230;
            float[] rowH = { 72, 72, 72, 72, 72, 112 };
            string[] labels = { "민원인", "구분", "물품", "필수 박스 도장", "현재 박스 도장", "상태" };
            float ty = 176;
            DeadLetter.UI.PaperUI.Fill(L(tx, ty - 5, tw, 2), ink);
            float y = ty;
            for (int r = 0; r < rowH.Length; r++)
            {
                DeadLetter.UI.PaperUI.Frame(L(tx, y, tw, rowH[r] + 2), ink, 2.2f);
                DeadLetter.UI.PaperUI.Fill(L(tx + labelW, y, 2.2f, rowH[r]), ink);
                DeadLetter.UI.PaperUI.Text(L(tx + 18, y, labelW - 20, rowH[r]), labels[r], serif, 20f, ink);
                y += rowH[r];
            }
            float vx = tx + labelW + 24;
            float rowY(int r) { float a = ty; for (int k = 0; k < r; k++) a += rowH[k]; return a; }

            DeadLetter.UI.PaperUI.Text(L(vx, rowY(0), 480, 72), def.CustomerDisplayName, serifR, 34f, pen);

            bool dispatch = def.RequestType == MailRequestType.Dispatch;
            CheckMark(L(vx, rowY(1) + 24, 26, 26), dispatch, S);
            DeadLetter.UI.PaperUI.Text(L(vx + 36, rowY(1), 100, 72), "발송", serifR, 24f, dispatch ? ink : soft);
            CheckMark(L(vx + 120, rowY(1) + 24, 26, 26), !dispatch, S);
            DeadLetter.UI.PaperUI.Text(L(vx + 156, rowY(1), 100, 72), "수신", serifR, 24f, !dispatch ? ink : soft);

            string items = def.ItemRequirementsConfirmed ? Day2Labels.GetItemList(def.RequestedItems) : "기획 미확정";
            float isz = 34f * Mathf.Clamp(470f * S / Mathf.Max(1f, DeadLetter.UI.PaperUI.Measure(items, serifR, 34f).x), 0.55f, 1f);
            DeadLetter.UI.PaperUI.Text(L(vx, rowY(2), 480, 72), items, serifR, isz, pen);

            LetterStamp required = def.RequiredPictograms;
            LetterStamp applied = state.AppliedBoxPictograms;
            float px = vx;
            foreach (LetterStamp st in AllStamps)
                if ((required & st) != 0)
                    px += PictoLabel(L(px, rowY(3) + 14, 0, 44), st, false, S) + 14f;

            px = vx;
            int shown = 0;
            foreach (LetterStamp st in AllStamps)
                if ((applied & st) != 0)
                {
                    px += PictoLabel(L(px, rowY(4) + 14, 0, 44), st, (required & st) == 0, S) + 14f;
                    shown++;
                }
            if (shown == 0)
            {
                for (int k = 0; k < Mathf.Max(1, CountBits(required)); k++)
                    DeadLetter.UI.PaperUI.Image(L(px + k * 66, rowY(4) + 10, 52, 52), "ring_dashed", new Color(0.3f, 0.28f, 0.25f, 0.8f));
                DeadLetter.UI.PaperUI.Text(L(px + Mathf.Max(1, CountBits(required)) * 66 + 4, rowY(4), 120, 72), "없음", serifR, 22f, soft);
            }

            LetterStamp missing = required & ~applied;
            LetterStamp wrong = applied & ~required;
            bool done = state.HasOnlyRequiredBoxPictograms;
            if (done)
                DeadLetter.UI.PaperUI.Text(L(vx, rowY(5) + 10, 300, 50), "모든 도장 확인", serifR, 22f, ink);
            else
            {
                if (missing != LetterStamp.None)
                    DeadLetter.UI.PaperUI.Text(L(vx, rowY(5) + 12, 320, 44), $"남은 도장  <color=#B8231F>{Day2Labels.GetStampList(missing).Replace(" + ", " · ")}</color>", serifR, 22f, ink);
                if (wrong != LetterStamp.None)
                    DeadLetter.UI.PaperUI.Text(L(vx, rowY(5) + 54, 320, 44), $"잘못 찍음  <color=#6E6A62>{Day2Labels.GetStampList(wrong).Replace(" + ", " · ")}</color>  (다시 찍어 제거)", serifR, 17f, ink);
            }
            DeadLetter.UI.PaperUI.StampBox(L(570, rowY(5) + 18, 170, 74), done ? "완료" : "미완료",
                done ? new Color(0.2f, 0.45f, 0.24f, 0.9f) : new Color(red.r, red.g, red.b, 0.85f), 36f, -8f);

            // 처리 방법 + 주석
            float fy = ty + 482 + 30;
            DeadLetter.UI.PaperUI.Text(L(60, fy, 740, 34),
                dispatch ? "처리 방법 → 발송 박스는 작업실 컨베이어 벨트로 발송" : "처리 방법 → 수령 박스는 컨베이어 X, 창구 민원인에게 직접 전달",
                serif, 19f, dispatch ? new Color(0.18f, 0.42f, 0.22f) : red);
            DeadLetter.UI.PaperUI.Text(L(60, fy + 50, 740, 70), "※ 박스 도장은 우편물 분류·인계 확인용입니다.\n    편지 우표와는 별도로 기록됩니다.", serifR, 18f, soft, TextAnchor.UpperLeft);
            GUI.matrix = slipBase;   // 아래 안내 글씨는 원래 자리(왼쪽 아래)

            Color hint = new(0.85f, 0.82f, 0.76f, 0.9f);
            DeadLetter.UI.PaperUI.KeyHint(DeadLetter.UI.PaperUI.BL(48, 44, 40, 36), "E", "전표 내려놓기", hint);
            DeadLetter.UI.PaperUI.KeyHint(DeadLetter.UI.PaperUI.BL(260, 44, 40, 36), "X", "닫기", hint);
            DeadLetter.UI.PaperScreens.Corner("07 - SORTING SLIP");
            GUI.matrix = slipSwap;   // 닫기 버튼은 작아진 전표 위 자리
            if (DeadLetter.UI.PaperUI.Click(close)) SetOpen(false);
            GUI.matrix = slipBase;
        }

        private int SlipNumber()
        {
            int n = 0;
            if (dayCycle != null)
                foreach ((string label, bool done, bool current, bool appeared) in dayCycle.GetTodayRequestList())
                {
                    n++;
                    if (current) return n;
                }
            return Mathf.Max(1, n);
        }

        private static int CountBits(LetterStamp s)
        {
            int c = 0;
            foreach (LetterStamp st in AllStamps) if ((s & st) != 0) c++;
            return c;
        }

        private static void CheckMark(Rect box, bool on, float S)
        {
            DeadLetter.UI.PaperUI.Image(box, "box", DeadLetter.UI.PaperUI.Ink);
            if (on) DeadLetter.UI.PaperUI.Image(new Rect(box.x - 2f * S, box.y - 10f * S, box.width + 8f * S, box.height + 8f * S), "check", DeadLetter.UI.PaperUI.PenBlue);
        }

        /// <summary>색 테두리 + 아이콘 + 이름 칸. 그린 폭(기준 단위)을 돌려줌</summary>
        private static float PictoLabel(Rect at, LetterStamp st, bool wrong, float S)
        {
            (string name, string icon, Color color) = Pictogram(st);
            if (wrong) color = new Color(0.42f, 0.4f, 0.37f, 1f);
            float w = DeadLetter.UI.PaperUI.Measure(name, DeadLetter.UI.PaperUI.Serif, 21f).x / S + 64f;
            Rect r = new(at.x, at.y, w * S, at.height);
            DeadLetter.UI.PaperUI.Frame(r, color, 2.8f);
            // 기존 우표 그림(작업대에 연결된 것)을 작게, 없으면 아이콘
            Texture2D art = LetterWorkstation.FindStampTexture(st);
            if (art != null)
            {
                Color pc = GUI.color;
                if (wrong) GUI.color = new Color(1f, 1f, 1f, 0.45f);
                GUI.DrawTexture(new Rect(r.x + 6f * S, r.y + 5f * S, 34f * S, 34f * S), art, ScaleMode.ScaleToFit, true);
                GUI.color = pc;
            }
            else
                DeadLetter.UI.PaperUI.Image(new Rect(r.x + 12f * S, r.y + 11f * S, 22f * S, 22f * S), icon, color, 0f, ScaleMode.ScaleToFit);
            DeadLetter.UI.PaperUI.Text(new Rect(r.x + 40f * S, r.y, w * S - 48f * S, r.height), name, DeadLetter.UI.PaperUI.Serif, 21f, color, TextAnchor.MiddleCenter);
            if (wrong) DeadLetter.UI.PaperUI.Fill(new Rect(r.x + 6f * S, r.center.y, r.width - 12f * S, 2f * S), color);
            return w;
        }
    }
}
