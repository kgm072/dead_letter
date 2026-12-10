using DeadLetter.Interaction;
using DeadLetter.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadLetter.Mail
{
    public sealed class LetterWorkstation : MonoBehaviour, IInteractable, IConditionalInteractable, IInteractionPromptProvider
    {
        private enum WorkTool
        {
            None,
            FireStamp,
            WaterStamp,
            ElectricityStamp,
            ShockStamp,
            MedicineStamp,
            AlcoholStamp,
            Postmark
        }

        [SerializeField] private LetterTaskState taskState;
        [SerializeField] private Texture2D fireStampTexture;
        [SerializeField] private Texture2D waterStampTexture;
        [SerializeField] private Texture2D electricityStampTexture;
        [SerializeField] private Texture2D impactStampTexture;
        [SerializeField] private Texture2D medicineStampTexture;
        [SerializeField] private Texture2D alcoholStampTexture;

        private WorkTool selectedTool;
        private bool workspaceOpen;
        private FirstPersonController lockedController;
        private FirstPersonInteractor lockedInteractor;
        private GUIStyle titleStyle;
        private GUIStyle labelStyle;
        private GUIStyle centerStyle;
        private GUIStyle buttonStyle;

        public string GetInteractionPrompt(GameObject interactor) => "작업대 사용";

        public bool CanInteract(GameObject interactor)
        {
            // 처리 끝난 편지(필요한 우표 + 도장)는 우편함에 넣을 때까지 다시 열 수 없음
            return !workspaceOpen && taskState != null && taskState.HasLetter && !taskState.LetterMailed && !taskState.ReadyToMail;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor))
                return;

            workspaceOpen = true;
            DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Flip);
            taskState.SetWorkstationViewOpen(true);
            selectedTool = WorkTool.None;
            lockedController = interactor.GetComponent<FirstPersonController>();
            lockedInteractor = interactor.GetComponent<FirstPersonInteractor>();
            if (lockedController != null)
                lockedController.SetInputEnabled(false);
            if (lockedInteractor != null)
                lockedInteractor.enabled = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private float autoCloseAt = -1f;

        private void Update()
        {
            if (workspaceOpen && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                CloseWorkspace();

            // 필요한 우표만 붙이고 도장까지 찍으면 잠깐 보여준 뒤 창이 자동으로 닫히고 '편지를 들었습니다'
            if (workspaceOpen && taskState != null && taskState.ReadyToMail)
            {
                if (autoCloseAt < 0f) autoCloseAt = Time.unscaledTime + 0.8f;
                else if (Time.unscaledTime >= autoCloseAt)
                {
                    autoCloseAt = -1f;
                    CloseWorkspace();
                    DeadLetter.UI.PaperNotice.Show("편지를 들었습니다. 우표 부착 · 날인 완료. 우편함에 넣으세요.", 5f);
                }
            }
            else autoCloseAt = -1f;
        }

        private void OnDisable()
        {
            if (workspaceOpen)
                CloseWorkspace();
        }

        // ── UI 시안 06: 편지 처리 작업대 ──
        private readonly struct StampKind
        {
            public readonly WorkTool Tool; public readonly LetterStamp Stamp; public readonly string Name; public readonly string Icon; public readonly Color Color;
            public StampKind(WorkTool t, LetterStamp s, string n, string i, Color c) { Tool = t; Stamp = s; Name = n; Icon = i; Color = c; }
        }

        private static readonly StampKind[] Kinds =
        {
            new(WorkTool.FireStamp, LetterStamp.Fire, "불", "icon_fire", new Color(0.72f, 0.12f, 0.1f)),
            new(WorkTool.WaterStamp, LetterStamp.Water, "물", "icon_water", new Color(0.1f, 0.35f, 0.55f)),
            new(WorkTool.ElectricityStamp, LetterStamp.Electricity, "전기", "icon_elec", new Color(0.78f, 0.5f, 0.05f)),
            new(WorkTool.ShockStamp, LetterStamp.Shock, "충격", "icon_shock", new Color(0.13f, 0.27f, 0.62f)),
            new(WorkTool.MedicineStamp, LetterStamp.Medicine, "약", "icon_med", new Color(0.12f, 0.4f, 0.18f)),
            new(WorkTool.AlcoholStamp, LetterStamp.Alcohol, "술", "icon_alcohol", new Color(0.5f, 0.2f, 0.45f)),
        };

        private void OnGUI()
        {
            if (!workspaceOpen || taskState == null)
                return;

            DeadLetter.UI.PaperUI.Begin();
            float S = DeadLetter.UI.PaperUI.S;
            Color ink = DeadLetter.UI.PaperUI.Ink, soft = DeadLetter.UI.PaperUI.InkSoft, red = DeadLetter.UI.PaperUI.StampRed, pen = DeadLetter.UI.PaperUI.PenBlue;
            Font serif = DeadLetter.UI.PaperUI.Serif, serifR = DeadLetter.UI.PaperUI.SerifR, mono = DeadLetter.UI.PaperUI.MonoFont, monoB = DeadLetter.UI.PaperUI.MonoBold;

            DeadLetter.UI.PaperUI.Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0.03f, 0.03f, 0.028f, 0.96f));
            DeadLetter.UI.PaperUI.Image(new Rect(0, 0, Screen.width, Screen.height), "vignette", Color.white);

            // 머리 카드
            Rect head = DeadLetter.UI.PaperUI.R(70, 40, 700, 206);
            DeadLetter.UI.PaperUI.Sheet(head, "paper", -0.6f, 12f);
            Matrix4x4 m0 = GUI.matrix;
            GUIUtility.RotateAroundPivot(-0.6f, head.center);
            Rect H(float lx, float ly, float w, float h) => new(head.x + lx * S, head.y + ly * S, w * S, h * S);
            DeadLetter.UI.PaperUI.Text(H(32, 30, 400, 24), DeadLetter.UI.PaperUI.Spaced($"WORKBENCH · DAY {taskState.CurrentDay:00}"), mono, 15f, soft);
            // (v117) QA: 접수 번호는 뺌 (No. 표시 포함)
            DeadLetter.UI.PaperUI.Text(H(30, 56, 640, 76), "편지 처리 작업대", serif, 50f, ink);
            DeadLetter.UI.PaperUI.Fill(H(32, 130, 636, 2), ink);
            float nx = 32f;
            DeadLetter.UI.PaperUI.Text(H(nx, 146, 90, 40), "민원인", serifR, 21f, soft);
            string customer = GetCustomerDisplayName(taskState.CustomerDisplayName);
            DeadLetter.UI.PaperUI.Text(H(nx + 76, 140, 220, 48), customer, serifR, 29f, pen);
            GUI.matrix = m0;

            // 봉투
            Rect env = DeadLetter.UI.PaperUI.R(96, 280, 1062, 640);
            DeadLetter.UI.PaperUI.Sheet(env, "envelope", -0.5f, 20f);
            Matrix4x4 m1 = GUI.matrix;
            GUIUtility.RotateAroundPivot(-0.5f, env.center);
            Rect E(float lx, float ly, float w, float h) => new(env.x + lx * S, env.y + ly * S, w * S, h * S);
            DeadLetter.UI.PaperUI.Text(E(56, 56, 500, 40), "데드레터 우편국", serif, 25f, new Color(0.62f, 0.16f, 0.13f, 1f));   // (v134) 영어 부제 삭제
            DeadLetter.UI.PaperUI.Text(E(306, 352, 100, 20), DeadLetter.UI.PaperUI.Spaced("TO"), mono, 13f, soft);
            DeadLetter.UI.PaperUI.Text(E(304, 366, 700, 76), "[받는 사람] 귀하", serifR, 56f, pen);
            DeadLetter.UI.PaperUI.Text(E(306, 436, 700, 48), "[받는 주소 · 호수]", serifR, 34f, pen);

            // (v134) 우표는 오른쪽 위에서 왼쪽으로 한 장씩 나란히 (크기 그대로), 도장 날인 칸은 우표 줄 아래로
            bool holdingStamp = GetSelectedStamp(selectedTool) != LetterStamp.None;
            int count = 0;
            foreach (StampKind k in Kinds)
                if ((taskState.AttachedStamps & k.Stamp) != 0) count++;
            const float StampSize = 130f, StampStep = 142f;
            int slots = Mathf.Clamp(count + (holdingStamp && (taskState.AttachedStamps & GetSelectedStamp(selectedTool)) == 0 ? 1 : 0), 1, 4);
            Rect Slot(int i) => E(1008f - StampSize - i * StampStep, 56f, StampSize, StampSize);
            Rect stampArea = Rect.MinMaxRect(Slot(slots - 1).xMin - 6f * S, Slot(0).yMin - 10f * S, Slot(0).xMax + 6f * S, Slot(0).yMax + 10f * S);
            // 도장 날인 위치 (빨간 점선 칸 — 기존 DEADLETTER 도장 모양에 맞춘 가로 칸)
            Rect postmarkArea = E(600, 206, 340, 112);
            if (taskState.PostmarkApplied && PostmarkTexture != null)
            {
                Matrix4x4 pm = GUI.matrix;
                GUIUtility.RotateAroundPivot(-5f, postmarkArea.center);
                GUI.DrawTexture(new Rect(postmarkArea.x + 6f * S, postmarkArea.y + 8f * S, postmarkArea.width - 12f * S, postmarkArea.height - 16f * S), PostmarkTexture, ScaleMode.ScaleToFit, true);
                GUI.matrix = pm;
            }
            else if (taskState.PostmarkApplied)
                DeadLetter.UI.PaperUI.StampRound(postmarkArea, "접수", "DEAD LETTER", red, 44f, -8f);
            else
            {
                Color rc = new(0.75f, 0.2f, 0.18f, selectedTool == WorkTool.Postmark ? 1f : 0.75f);
                DashedRect(postmarkArea, rc, S);
                DeadLetter.UI.PaperUI.Text(new Rect(postmarkArea.x, postmarkArea.y + 26f * S, postmarkArea.width, 32f * S), "도장 날인 위치", serif, 22f, rc, TextAnchor.MiddleCenter);
                DeadLetter.UI.PaperUI.Text(new Rect(postmarkArea.x, postmarkArea.y + 62f * S, postmarkArea.width, 20f * S), DeadLetter.UI.PaperUI.Spaced("SEAL HERE"), mono, 12f, rc, TextAnchor.MiddleCenter);
            }
            // 우표 붙일 자리: 아무것도 안 붙었을 때는 첫 칸, 우표를 들고 있으면 다음 빈 칸에 점선
            if (count == 0 || (holdingStamp && slots > count))
            {
                Rect next = Slot(Mathf.Min(count, 3));
                DashedRect(next, new Color(0.25f, 0.22f, 0.18f, holdingStamp ? 0.95f : 0.6f), S);
                if (count == 0)
                    DeadLetter.UI.PaperUI.Text(new Rect(next.x, next.yMax - 24f * S, next.width, 20f * S), "우표", serifR, 14f, soft, TextAnchor.MiddleCenter);
            }
            // 붙인 우표: 같은 크기로 오른쪽부터 왼쪽으로 나란히
            int n = 0;
            foreach (StampKind k in Kinds)
                if ((taskState.AttachedStamps & k.Stamp) != 0)
                {
                    Rect sr = Slot(n);
                    Rect st = new(sr.x, sr.y, sr.width, sr.height);
                    DrawStampArt(st, k, k.Name, 24f, (n % 2 == 0 ? 3f : -3f));
                    n++;
                }
            GUI.matrix = m1;

            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0)
            {
                if (stampArea.Contains(e.mousePosition) && holdingStamp)
                {
                    taskState.ToggleStamp(GetSelectedStamp(selectedTool));
                    DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Click, 0.7f);   // 우표 붙이기/떼기
                    selectedTool = WorkTool.None;   // 붙이고 나면 손에서 내려놓음 (커서에 계속 따라다니지 않게)
                    e.Use();
                }
                else if (postmarkArea.Contains(e.mousePosition) && selectedTool == WorkTool.Postmark)
                {
                    if (taskState.PostmarkApplied) { taskState.RemovePostmark(); DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Click, 0.7f); }
                    else { taskState.ApplyPostmark(); DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Thunk); }   // 쾅 날인
                    selectedTool = WorkTool.None;   // 날인하면 도장을 내려놓음
                    e.Use();
                }
            }

            DrawToolBoard(DeadLetter.UI.PaperUI.R(1220, 110, 640, 880), S);

            // 키 안내
            Color hint = new(0.75f, 0.72f, 0.66f, 1f);
            DeadLetter.UI.PaperUI.KeyHint(DeadLetter.UI.PaperUI.R(100, 1000, 68, 36), "CLICK", "우표 붙이기", hint);
            DeadLetter.UI.PaperUI.KeyHint(DeadLetter.UI.PaperUI.R(296, 1000, 50, 36), "ESC", "닫기", hint);
            if (DeadLetter.UI.PaperUI.Click(DeadLetter.UI.PaperUI.R(296, 1000, 120, 36))) { CloseWorkspace(); return; }
            DeadLetter.UI.PaperUI.Text(DeadLetter.UI.PaperUI.R(420, 1000, 400, 36), "우클릭  내려놓기", serifR, 16f, new Color(hint.r, hint.g, hint.b, 0.7f));
            DeadLetter.UI.PaperScreens.Corner("06 - LETTER WORKBENCH");

            // 고른 우표/도장이 마우스 커서를 따라다님 (오른쪽 클릭으로 내려놓기)
            if (selectedTool != WorkTool.None)
            {
                if (e.type == EventType.MouseDown && e.button == 1) { selectedTool = WorkTool.None; e.Use(); }
                else DrawHeldTool(e.mousePosition, S);
            }
        }

        private string LetterNumber()
        {
            int h = 0;
            foreach (char c in taskState.LetterId ?? "") h = (h * 31 + c) & 0x7fffffff;
            return (h % 9000 + 1000).ToString("0000");
        }

        private static void DashedRect(Rect r, Color c, float S)
        {
            float d = 8f * S, g = 6f * S, t = 2f * S;
            for (float x = r.x; x < r.xMax; x += d + g)
            {
                float w = Mathf.Min(d, r.xMax - x);
                DeadLetter.UI.PaperUI.Fill(new Rect(x, r.y, w, t), c);
                DeadLetter.UI.PaperUI.Fill(new Rect(x, r.yMax - t, w, t), c);
            }
            for (float y = r.y; y < r.yMax; y += d + g)
            {
                float h = Mathf.Min(d, r.yMax - y);
                DeadLetter.UI.PaperUI.Fill(new Rect(r.x, y, t, h), c);
                DeadLetter.UI.PaperUI.Fill(new Rect(r.xMax - t, y, t, h), c);
            }
        }

        /// <summary>기존 우표 그림 (UI/Stamps/*.png, 인스펙터에 연결된 것)</summary>
        public Texture2D GetStampTexture(LetterStamp stamp) => stamp switch
        {
            LetterStamp.Fire => fireStampTexture,
            LetterStamp.Water => waterStampTexture,
            LetterStamp.Electricity => electricityStampTexture,
            LetterStamp.Shock => impactStampTexture,
            LetterStamp.Medicine => medicineStampTexture,
            LetterStamp.Alcohol => alcoholStampTexture,
            _ => null
        };

        private static LetterWorkstation anyInstance;
        /// <summary>다른 화면(분류 전표 등)에서 기존 우표 그림을 쓰기 위함</summary>
        public static Texture2D FindStampTexture(LetterStamp stamp)
        {
            if (anyInstance == null) anyInstance = FindAnyObjectByType<LetterWorkstation>(FindObjectsInactive.Include);
            return anyInstance != null ? anyInstance.GetStampTexture(stamp) : null;
        }

        /// <summary>우표 한 장: 기존 그림이 있으면 그대로(그림자 포함), 없으면 그려서 대신함</summary>
        private void DrawStampArt(Rect r, StampKind k, string label, float size, float angle)
        {
            Texture2D tex = GetStampTexture(k.Stamp);
            if (tex == null) { DrawPerfStamp(r, k, label, size, angle); return; }
            float S = DeadLetter.UI.PaperUI.S;
            Matrix4x4 m = GUI.matrix;
            if (angle != 0f) GUIUtility.RotateAroundPivot(angle, r.center);
            Color prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.4f * prev.a);
            GUI.DrawTexture(new Rect(r.x + 5f * S, r.y + 7f * S, r.width, r.height), tex, ScaleMode.ScaleToFit, true);
            GUI.color = prev;
            GUI.DrawTexture(r, tex, ScaleMode.ScaleToFit, true);
            GUI.matrix = m;
        }

        /// <summary>톱니 테두리 우표 (기존 그림이 없을 때 대신 그림)</summary>
        private static void DrawPerfStamp(Rect r, StampKind k, string label, float size, float angle)
        {
            float S = DeadLetter.UI.PaperUI.S;
            Matrix4x4 m = GUI.matrix;
            if (angle != 0f) GUIUtility.RotateAroundPivot(angle, r.center);
            DeadLetter.UI.PaperUI.Fill(new Rect(r.x + 5f * S, r.y + 7f * S, r.width, r.height), new Color(0f, 0f, 0f, 0.35f));
            DeadLetter.UI.PaperUI.Image(r, "perf_fill", new Color(0.93f, 0.9f, 0.83f, 1f));
            float inset = r.width * 0.09f;
            Rect inner = new(r.x + inset, r.y + inset, r.width - inset * 2f, r.height - inset * 2f);
            DeadLetter.UI.PaperUI.Fill(inner, k.Color);
            DeadLetter.UI.PaperUI.Worn(inner);
            float icon = Mathf.Min(inner.width, inner.height) * 0.34f;
            DeadLetter.UI.PaperUI.Image(new Rect(inner.center.x - icon * 0.5f, inner.y + inner.height * 0.2f, icon, icon), k.Icon, new Color(0.96f, 0.94f, 0.9f, 1f), 0f, ScaleMode.ScaleToFit);
            DeadLetter.UI.PaperUI.Text(new Rect(inner.x, inner.y + inner.height * 0.6f, inner.width, inner.height * 0.28f), label, DeadLetter.UI.PaperUI.Serif, size, new Color(0.97f, 0.95f, 0.9f, 1f), TextAnchor.MiddleCenter);
            GUI.matrix = m;
        }

        private void DrawToolBoard(Rect board, float S)
        {
            Color ink = DeadLetter.UI.PaperUI.Ink, soft = DeadLetter.UI.PaperUI.InkSoft, red = DeadLetter.UI.PaperUI.StampRed;
            Color cream = new(0.92f, 0.88f, 0.8f, 1f);
            // (v129) QA-02: 나뭇결 제거 — 작업대 책상 색에 맞춘 어두운 갈색 판 (무늬 없음)
            DeadLetter.UI.PaperUI.Fill(new Rect(board.x + 8f * S, board.y + 16f * S, board.width, board.height), new Color(0f, 0f, 0f, 0.35f));
            DeadLetter.UI.PaperUI.Fill(board, new Color(0.17f, 0.13f, 0.1f, 1f));
            DeadLetter.UI.PaperUI.Frame(board, new Color(0.32f, 0.26f, 0.2f, 1f), 2f);
            Rect B(float lx, float ly, float w, float h) => new(board.x + lx * S, board.y + ly * S, w * S, h * S);
            DeadLetter.UI.PaperUI.Text(B(34, 30, 400, 60), "작업 도구", DeadLetter.UI.PaperUI.Serif, 38f, cream);
            DeadLetter.UI.PaperUI.Text(B(400, 50, 204, 30), DeadLetter.UI.PaperUI.Spaced("TOOLS"), DeadLetter.UI.PaperUI.MonoFont, 13f, new Color(cream.r, cream.g, cream.b, 0.7f), TextAnchor.MiddleRight);

            float[] tilt = { -1f, 0.5f, 1.2f, 1.6f, -0.6f, 0.8f };
            for (int i = 0; i < Kinds.Length; i++)
            {
                StampKind k = Kinds[i];
                Rect tile = B(34 + (i % 3) * 198, 100 + (i / 3) * 186, 176, 172);
                bool sel = selectedTool == k.Tool;
                bool hover = DeadLetter.UI.PaperUI.Hover(tile);
                Rect art = new(tile.x + 20f * S, tile.y, 136f * S, 136f * S);
                if (sel || hover) art = new Rect(art.x - 5f * S, art.y - 7f * S, art.width + 10f * S, art.height + 10f * S);
                DrawStampArt(art, k, k.Name + " 우표", 22f, tilt[i] + (sel ? -2f : 0f));
                DeadLetter.UI.PaperUI.Text(new Rect(tile.x, tile.y + 140f * S, tile.width, 30f * S), k.Name + " 우표", DeadLetter.UI.PaperUI.Serif, 20f,
                    sel ? new Color(1f, 0.62f, 0.45f, 1f) : cream, TextAnchor.MiddleCenter);
                if (sel)
                    DeadLetter.UI.PaperUI.StampBox(new Rect(tile.x - 12f * S, tile.y + 150f * S - 154f * S, 64f * S, 32f * S), "선택", red, 17f, -14f, null, null, 2.5f);
                if (DeadLetter.UI.PaperUI.Click(tile, false))
                {
                    selectedTool = sel ? WorkTool.None : k.Tool;
                    // 우표를 집을 때 뜯는 소리 (내려놓을 때는 UI 소리)
                    DeadLetter.UI.UiSfx.Play(sel ? DeadLetter.UI.UiSfx.Click : DeadLetter.UI.UiSfx.Tear);
                }
            }

            // 편지용 도장
            Rect rub = B(34, 486, 572, 110);
            bool rsel = selectedTool == WorkTool.Postmark;
            DeadLetter.UI.PaperUI.Fill(rub, new Color(0.1f, 0.07f, 0.05f, rsel ? 0.75f : 0.45f));
            DeadLetter.UI.PaperUI.Frame(rub, rsel ? new Color(0.85f, 0.3f, 0.2f, 1f) : new Color(cream.r, cream.g, cream.b, 0.25f), rsel ? 3f : 1.5f);
            if (PostmarkTexture != null)
            {
                Rect pmr = B(50, 510, 170, 60);
                DeadLetter.UI.PaperUI.Fill(new Rect(pmr.x - 6f * S, pmr.y - 6f * S, pmr.width + 12f * S, pmr.height + 12f * S), new Color(0.93f, 0.9f, 0.83f, 0.9f));
                GUI.DrawTexture(pmr, PostmarkTexture, ScaleMode.ScaleToFit, true);
            }
            else
                DrawRubberStamp(B(56, 500, 66, 80), S);
            DeadLetter.UI.PaperUI.Text(B(250, 506, 340, 44), "편지용 도장", DeadLetter.UI.PaperUI.Serif, 28f, cream);
            DeadLetter.UI.PaperUI.Text(B(252, 552, 340, 24), DeadLetter.UI.PaperUI.Spaced("RUBBER STAMP") + "  ·  날인 위치에 클릭", DeadLetter.UI.PaperUI.SerifR, 14f, new Color(cream.r, cream.g, cream.b, 0.75f));
            if (DeadLetter.UI.PaperUI.Click(rub)) selectedTool = rsel ? WorkTool.None : WorkTool.Postmark;

            // 작업 상태 쪽지
            Rect note = B(34, 620, 574, 236);
            DeadLetter.UI.PaperUI.Sheet(note, "paper", 0.4f, 8f);
            Rect N(float lx, float ly, float w, float h) => new(note.x + lx * S, note.y + ly * S, w * S, h * S);
            DeadLetter.UI.PaperUI.Text(N(26, 18, 300, 22), DeadLetter.UI.PaperUI.Spaced("WORK STATUS"), DeadLetter.UI.PaperUI.MonoFont, 13f, soft);
            DeadLetter.UI.PaperUI.Text(N(26, 52, 90, 40), "선택", DeadLetter.UI.PaperUI.Serif, 20f, ink);
            DeadLetter.UI.PaperUI.Text(N(26, 106, 90, 40), "필수", DeadLetter.UI.PaperUI.Serif, 20f, ink);
            DeadLetter.UI.PaperUI.Text(N(26, 156, 90, 40), "도장", DeadLetter.UI.PaperUI.Serif, 20f, ink);

            // 선택
            if (selectedTool == WorkTool.None)
                DeadLetter.UI.PaperUI.Text(N(116, 52, 300, 40), "없음", DeadLetter.UI.PaperUI.SerifR, 20f, soft);
            else
            {
                Color sc = selectedTool == WorkTool.Postmark ? red : Kinds[System.Array.FindIndex(Kinds, x => x.Tool == selectedTool)].Color;
                string label = GetToolName(selectedTool);
                float w = DeadLetter.UI.PaperUI.Measure(label, DeadLetter.UI.PaperUI.Serif, 20f).x / S + 30f;
                DeadLetter.UI.PaperUI.Frame(N(116, 54, w, 38), sc, 2.5f);
                DeadLetter.UI.PaperUI.Text(N(116, 54, w, 38), label, DeadLetter.UI.PaperUI.Serif, 20f, sc, TextAnchor.MiddleCenter);
            }

            // 필수: 붙였으면 초록+✓, 아직이면 빨강. 필요 없는 걸 붙였으면 회색 줄 그어서
            float px = 116f;
            foreach (StampKind k in Kinds)
            {
                bool need = (taskState.RequiredStamps & k.Stamp) != 0;
                bool has = (taskState.AttachedStamps & k.Stamp) != 0;
                if (!need && !has) continue;
                string label = need && has ? k.Name + " ✓" : k.Name;
                Color c = need ? (has ? DeadLetter.UI.PaperUI.OkGreen : red) : new Color(0.4f, 0.38f, 0.35f, 1f);
                float w = DeadLetter.UI.PaperUI.Measure(label, DeadLetter.UI.PaperUI.Serif, 19f).x / S + 28f;
                Rect r = N(px, 108, w, 38);
                DeadLetter.UI.PaperUI.Frame(r, c, 2.5f);
                DeadLetter.UI.PaperUI.Text(r, label, DeadLetter.UI.PaperUI.Serif, 19f, c, TextAnchor.MiddleCenter);
                if (!need) DeadLetter.UI.PaperUI.Fill(new Rect(r.x + 6f * S, r.center.y, r.width - 12f * S, 2f * S), c);
                px += w + 12f;
            }
            if (taskState.HasOnlyRequiredStamps)
                DeadLetter.UI.PaperUI.Text(N(px + 4, 108, 160, 38), "완료", DeadLetter.UI.PaperUI.Serif, 19f, DeadLetter.UI.PaperUI.OkGreen);

            DeadLetter.UI.PaperUI.Text(N(116, 154, 300, 42), taskState.PostmarkApplied ? "날인 완료" : "미날인", DeadLetter.UI.PaperUI.Serif, 22f,
                taskState.PostmarkApplied ? DeadLetter.UI.PaperUI.OkGreen : red);
            DeadLetter.UI.PaperUI.Text(N(26, 200, 520, 24), "* 같은 우표를 다시 붙이면 떼어집니다.", DeadLetter.UI.PaperUI.SerifR, 15f, soft);
        }

        private static void DrawRubberStamp(Rect r, float S)
        {
            Color wood = new(0.45f, 0.27f, 0.18f, 1f);
            DeadLetter.UI.PaperUI.Image(new Rect(r.x + r.width * 0.12f, r.y, r.width * 0.76f, r.width * 0.76f), "circle", wood);
            DeadLetter.UI.PaperUI.Fill(new Rect(r.x + r.width * 0.12f, r.y + r.width * 0.38f, r.width * 0.76f, r.height * 0.5f), wood);
            DeadLetter.UI.PaperUI.Fill(new Rect(r.x, r.yMax - r.height * 0.2f, r.width, r.height * 0.16f), new Color(0.7f, 0.08f, 0.08f, 1f));
        }

        private void DrawHeldTool(Vector2 mouse, float S)
        {
            if (selectedTool == WorkTool.Postmark)
            {
                if (PostmarkTexture != null)
                {
                    Color pc = GUI.color;
                    GUI.color = new Color(1f, 1f, 1f, 0.9f);
                    GUI.DrawTexture(new Rect(mouse.x + 8f * S, mouse.y + 8f * S, 170f * S, 48f * S), PostmarkTexture, ScaleMode.ScaleToFit, true);
                    GUI.color = pc;
                }
                else
                    DrawRubberStamp(new Rect(mouse.x + 8f * S, mouse.y + 4f * S, 54f * S, 66f * S), S);
                return;
            }
            int i = System.Array.FindIndex(Kinds, x => x.Tool == selectedTool);
            if (i < 0) return;
            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.92f);
            DrawStampArt(new Rect(mouse.x + 10f * S, mouse.y + 8f * S, 92f * S, 92f * S), Kinds[i], Kinds[i].Name, 17f, -6f);
            GUI.color = prev;
        }

        private static Texture2D postmarkTexture;
        /// <summary>도장 날인 모양 (Resources/DeadLetter/Postmark_DeadLetter.png)</summary>
        private static Texture2D PostmarkTexture => postmarkTexture != null ? postmarkTexture : (postmarkTexture = Resources.Load<Texture2D>("DeadLetter/Postmark_DeadLetter"));

        private static string GetToolName(WorkTool tool)
        {
            return tool switch
            {
                WorkTool.FireStamp => "불 우표",
                WorkTool.WaterStamp => "물 우표",
                WorkTool.ElectricityStamp => "전기 우표",
                WorkTool.ShockStamp => "충격 우표",
                WorkTool.MedicineStamp => "약 우표",
                WorkTool.AlcoholStamp => "술 우표",
                WorkTool.Postmark => "편지용 도장",
                _ => "없음"
            };
        }

        private static LetterStamp GetSelectedStamp(WorkTool tool)
        {
            return tool switch
            {
                WorkTool.FireStamp => LetterStamp.Fire,
                WorkTool.WaterStamp => LetterStamp.Water,
                WorkTool.ElectricityStamp => LetterStamp.Electricity,
                WorkTool.ShockStamp => LetterStamp.Shock,
                WorkTool.MedicineStamp => LetterStamp.Medicine,
                WorkTool.AlcoholStamp => LetterStamp.Alcohol,
                _ => LetterStamp.None
            };
        }

        private static string GetStampList(LetterStamp stamps)
        {
            string value = string.Empty;
            AppendStamp(ref value, stamps, LetterStamp.Fire, "불");
            AppendStamp(ref value, stamps, LetterStamp.Water, "물");
            AppendStamp(ref value, stamps, LetterStamp.Electricity, "전기");
            AppendStamp(ref value, stamps, LetterStamp.Shock, "충격");
            AppendStamp(ref value, stamps, LetterStamp.Medicine, "약");
            AppendStamp(ref value, stamps, LetterStamp.Alcohol, "술");
            return value;
        }

        private static void AppendStamp(ref string value, LetterStamp stamps, LetterStamp target, string label)
        {
            if ((stamps & target) == 0)
                return;
            value = string.IsNullOrEmpty(value) ? label : value + " + " + label;
        }

        private static string GetCustomerDisplayName(string customerId)
        {
            return customerId;
        }

        private static string GetLetterDisplayId(string letterId)
        {
            return letterId == "letter_mascot_001" ? "001" : letterId;
        }

        private void CloseWorkspace()
        {
            if (workspaceOpen) DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Flip);
            workspaceOpen = false;
            selectedTool = WorkTool.None;
            if (taskState != null)
                taskState.SetWorkstationViewOpen(false);
            selectedTool = WorkTool.None;
            if (lockedInteractor != null)
                lockedInteractor.enabled = true;
            if (lockedController != null)
                lockedController.SetInputEnabled(true);
            lockedInteractor = null;
            lockedController = null;
        }

        private static void DrawRect(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
