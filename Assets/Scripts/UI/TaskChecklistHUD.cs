using System.Collections.Generic;
using DeadLetter.Mail;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadLetter.UI
{
    /// <summary>
    /// UI 시안 05 — 게임 중 HUD.
    ///  - 왼쪽 위: DAY / 시각(빨강) / 지금 있는 곳
    ///  - 오른쪽 위: 압정으로 꽂은 메모지 (TODAY 완료/전체, 지금 업무, 체크리스트: 완료 초록+취소선 / 남은 일 빨강)
    ///  - 왼쪽 아래: TAB 수칙 / ESC 정지 키 안내, TAB 을 누르면 근무 수칙 카드
    /// </summary>
    public sealed class TaskChecklistHUD : MonoBehaviour
    {
        private static readonly Color DoneColor = new(0.2f, 0.47f, 0.22f, 1f);
        private static readonly Color TodoColor = new(0.72f, 0.14f, 0.12f, 1f);

        private LetterTaskState taskState;
        private DayCycleManager dayCycle;
        private LetterTutorialHUD tutorial;
        private bool noteExpanded = true;   // 메모지 아랫부분(지금 할 일·단계) 펼침 — TAB (v113: QA 처음부터 펼쳐진 상태)
        private readonly List<(string text, bool done, bool next)> lines = new();

        public void Init(GameObject taskPanel, LetterTaskState state, DayCycleManager manager)
        {
            taskState = state;
            dayCycle = manager;
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.tabKey.wasPressedThisFrame && !Day2ClassificationSlip.AnyOpen &&
                !InGamePauseMenu.IsOpen && Cursor.lockState == CursorLockMode.Locked)
            {
                noteExpanded = !noteExpanded;
                UiSfx.Play(UiSfx.Flip);   // 메모지 넘기는 소리
            }
            if (taskState != null) ShiftClock.Track(taskState.CurrentDay);
            // 끝없는 복도에 '완전히' 들어간 뒤에만 깨짐 + 어두워짐 (전조 단계에서는 그대로)
            bool endless = DeadLetter.Atmosphere.HorrorEvents.EndlessFullyActive;
            glitchLevel = endless ? Mathf.MoveTowards(glitchLevel, 1f, Time.unscaledDeltaTime * 3f)
                                  : Mathf.MoveTowards(glitchLevel, 0f, Time.unscaledDeltaTime * 1.5f);
            darkLevel = Mathf.MoveTowards(darkLevel, endless ? 1f : 0f, Time.unscaledDeltaTime * (endless ? 1.2f : 0.8f));
            PaperNotice.GlitchLevel = glitchLevel;
            PaperNotice.Brightness = Brightness;
        }

        private void OnGUI()
        {
            if (taskState == null)
                taskState = FindAnyObjectByType<LetterTaskState>();
            if (dayCycle == null)
                dayCycle = FindAnyObjectByType<DayCycleManager>();
            if (tutorial == null)
                tutorial = FindAnyObjectByType<LetterTutorialHUD>();
            if (taskState == null)
                return;
            if (Cursor.lockState != CursorLockMode.Locked || InGamePauseMenu.IsOpen || taskState.WorkstationViewOpen || DayOneIdentityPanel.IsAnyOpen)
                return;

            PaperUI.Begin();
            float S = PaperUI.S;
            GUI.depth = 10;
            BuildLines();

            float g = Glitch;
            float b = Brightness;
            // (v113) QA: 무한 복도 안에서는 업무 창을 아예 안 보이게 (공간·분위기에 집중)
            //        들어갈 때·나올 때 잠깐 깨지는 연출만 보이고, 완전히 들어가 있는 동안은 그리지 않음
            if (g >= 0.97f)
                return;
            if (g <= 0.01f)
            {
                PaperUI.Tint = new Color(b, b, b, 1f);
                DrawBody(S, false);
                PaperUI.Tint = Color.white;
                return;
            }

            // ── 무한 복도: UI가 깨지는 연출 ──
            Matrix4x4 baseM = GUI.matrix;
            int tick = (int)(Time.unscaledTime * 14f);
            var rng = new System.Random(tick * 7919);
            float R01() => (float)rng.NextDouble();
            bool burst = R01() < 0.25f + g * 0.45f;              // 크게 튀는 프레임
            float jx = (R01() - 0.5f) * (burst ? 60f : 8f) * g * S;
            float jy = (R01() - 0.5f) * (burst ? 18f : 3f) * g * S;
            float split = (burst ? 9f : 3f) * g * S;

            // 색 갈라짐 (빨강·청록 잔상)
            PaperUI.Scramble = g * (burst ? 0.45f : 0.12f);
            GUI.matrix = Matrix4x4.Translate(new Vector3(jx + split, jy, 0f)) * baseM;
            PaperUI.Tint = new Color(b, 0.15f * b, 0.15f * b, 0.45f * g);
            DrawBody(S, true);
            GUI.matrix = Matrix4x4.Translate(new Vector3(jx - split, jy, 0f)) * baseM;
            PaperUI.Tint = new Color(0.1f * b, 0.95f * b, b, 0.4f * g);
            DrawBody(S, true);

            // 본체 (가끔 깜빡이며 사라짐)
            GUI.matrix = Matrix4x4.Translate(new Vector3(jx, jy, 0f)) * baseM;
            PaperUI.Tint = new Color(b, b, b, R01() < 0.08f * g ? 0.15f : 1f);
            DrawBody(S, true);
            GUI.matrix = baseM;
            PaperUI.Tint = Color.white;
            PaperUI.Scramble = 0f;

            // 가로로 찢어지는 줄 (어두운 띠 + 밝은 잡음 선)
            int tears = Mathf.RoundToInt((burst ? 7f : 2f) * g);
            for (int k = 0; k < tears; k++)
            {
                bool right = R01() < 0.6f;
                float ty = R01() * (right ? NoteBottomRef + 40f : 160f) * S;
                float th = (2f + R01() * (burst ? 22f : 6f)) * S;
                float tw = (200f + R01() * 380f) * S;
                float tx = right ? Screen.width - tw - R01() * 60f * S : R01() * 80f * S;
                PaperUI.Fill(new Rect(tx + (R01() - 0.5f) * 40f * S, ty, tw, th), new Color(0f, 0f, 0f, 0.85f));
                if (R01() < 0.5f)
                    PaperUI.Fill(new Rect(tx, ty + th, tw * R01(), 1.5f * S), new Color(0.9f, 0.9f, 0.85f, 0.5f * g));
            }
        }

        /// <summary>무한 복도 동안 0→1 로 올라가는 UI 깨짐 세기</summary>
        private float glitchLevel;
        private float Glitch => glitchLevel;
        /// <summary>끝없는 복도에서 UI도 같이 어두워짐 (1 = 평소, 0.3 = 가장 어두움)</summary>
        private float darkLevel;
        private float Brightness => Mathf.Lerp(1f, 0.3f, darkLevel);

        private void DrawBody(float S, bool glitched)
        {
            // ── 왼쪽 위: DAY · 시각 · 장소 ──
            Rect dayRect = PaperUI.TL(40, 36, 170, 64);
            PaperUI.Fill(PaperUI.TL(36, 34, 3, 64), new Color(0.6f, 0.35f, 0.2f, 0.9f));
            PaperUI.Text(PaperUI.TL(44, 36, 170, 60), $"DAY {taskState.CurrentDay}", PaperUI.MonoBold, 40f, new Color(0.93f, 0.9f, 0.84f, 1f));
            float dw = PaperUI.Measure($"DAY {taskState.CurrentDay}", PaperUI.MonoBold, 40f).x;
            PaperUI.Text(new Rect(dayRect.x + 4f * S + dw + 22f * S, dayRect.y, 220f * S, 60f * S), (glitched && Time.unscaledTime % 1f < 0.35f ? (Random.value < 0.5f ? "??:??" : "04:44") : ShiftClock.Text), PaperUI.MonoFont, 40f, new Color(0.86f, 0.26f, 0.22f, 1f));
            PaperUI.Text(PaperUI.TL(44, 92, 300, 34), (glitched && Time.unscaledTime % 0.7f < 0.3f ? "복도 복도 복도 복도" : PlaceName.Current), PaperUI.SerifR, 20f, new Color(0.86f, 0.83f, 0.78f, 1f));

            // ── 오른쪽 위: 메모지 ──
            DrawStickyNote(S);

            // ── 왼쪽 아래: 키 안내 ──
            if (!Day2ClassificationSlip.AnyOpen)   // 분류 전표가 떠 있으면 전표 쪽 키 안내만 보이게
            {
                Color hint = new(0.85f, 0.82f, 0.76f, 0.9f);
                PaperUI.KeyHint(PaperUI.BL(48, 92, 50, 36), "TAB", noteExpanded ? "업무 접기" : "업무 펼치기", hint);
                PaperUI.KeyHint(PaperUI.BL(48, 44, 50, 36), "ESC", "정지", hint);
            }
        }

        private int waitingCount;
        /// <summary>메모지 아래 끝 (1080 기준) — NOTICE 알림이 메모지와 겹치지 않게</summary>
        public static float NoteBottomRef { get; private set; } = 400f;
        private string nextAction = "";

        /// <summary>
        /// 메모지: 지금 무슨 업무인지 / 지금 당장 할 일(크게) / 이 민원의 단계 체크리스트 / 남은 민원 수
        /// </summary>
        private void DrawStickyNote(float S)
        {
            int stepDone = 0, firstTodo = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].done) stepDone++;
                else if (firstTodo < 0) firstTodo = i;
            }

            const int maxRows = 6;
            int from = 0;
            if (lines.Count > maxRows)
                from = Mathf.Clamp((firstTodo < 0 ? lines.Count : firstTodo) - 2, 0, lines.Count - maxRows);
            int rows = Mathf.Min(maxRows, lines.Count);

            const float W = 380f, textW = 316f;
            string title = tutorial != null ? tutorial.GetCurrentWorkLabel() : "편지 처리";
            float titleH = PaperUI.Measure(title, PaperUI.Serif, 25f).x > textW * S ? 70f : 38f;
            string now = "▶ " + nextAction;
            // 한 줄에 들어가면 그대로, 조금 넘치면 글씨를 줄이고, 그래도 길면 줄바꿈한 높이만큼 칸을 키움
            float nowW = (W - 68f) * S;
            float nowSize = 21f;
            float oneLine = PaperUI.Measure("<b>" + now + "</b>", PaperUI.Serif, nowSize).x;
            if (oneLine > nowW) nowSize = Mathf.Max(17f, nowSize * nowW / oneLine);
            float nowH = PaperUI.MeasureHeight(now, PaperUI.Serif, nowSize, nowW, FontStyle.Bold) / S + 4f;
            float h = noteExpanded
                ? 66f + titleH + 12f + 26f + nowH + 14f + (rows > 0 ? 30f + rows * 32f : 0f) + (waitingCount > 0 ? 34f : 0f) + 18f + 26f
                : 66f + titleH + 8f + 30f;   // 접힘: 업무 이름까지만
            Rect note = PaperUI.TR(46, 36, W, h);
            NoteBottomRef = 36f + h;
            Matrix4x4 m = GUI.matrix;
            GUIUtility.RotateAroundPivot(1.2f, note.center);
            PaperUI.Sheet(note, "paper_yellow", 0f, 10f);
            float x = note.x, y = note.y;
            Rect L(float lx, float ly, float w, float hh) => new(x + lx * S, y + ly * S, w * S, hh * S);

            PaperUI.Text(L(30, 28, 160, 24), PaperUI.Spaced("TODAY"), PaperUI.MonoFont, 15f, PaperUI.InkSoft);
            PaperUI.Text(L(150, 26, 200, 28), $"처리 {taskState.CompletedRequests} / {taskState.RequiredRequestsPerDay}건", PaperUI.SerifR, 16f, PaperUI.InkSoft, TextAnchor.MiddleRight);
            float cy = 60f;
            PaperUI.Text(L(28, cy, textW, titleH), title, PaperUI.Serif, 25f, PaperUI.Ink, TextAnchor.UpperLeft, 0f, true);
            cy += titleH + 12f;

            if (!noteExpanded)
            {
                PaperUI.Fill(L(30, cy - 6, W - 60f, 1.2f), new Color(0.3f, 0.27f, 0.2f, 0.35f));
                PaperUI.Text(L(30, cy - 2, W - 60f, 24), "▼ TAB  펼치기", PaperUI.SerifR, 14f, PaperUI.InkSoft, TextAnchor.MiddleRight);
                GUI.matrix = m;
                PaperUI.Image(new Rect(note.x + note.width * 0.5f - 18f * S, note.y - 14f * S, 34f * S, 34f * S), "pin", Color.white);
                return;
            }

            // 지금 할 일 (빨간 테두리 칸)
            Rect nowBox = L(22, cy, W - 44f, 26f + nowH + 8f);
            PaperUI.Fill(nowBox, new Color(0.72f, 0.14f, 0.12f, 0.08f));
            PaperUI.Frame(nowBox, TodoColor, 2f);
            PaperUI.Text(L(34, cy + 4, 200, 22), "지금 할 일", PaperUI.SerifR, 14f, TodoColor);
            PaperUI.Text(L(34, cy + 26, W - 68f, nowH), now, PaperUI.Serif, nowSize, TodoColor, TextAnchor.UpperLeft, 0f, true, FontStyle.Bold);
            cy += 26f + nowH + 8f + 14f;

            if (rows > 0)
            {
                PaperUI.Text(L(30, cy, 300, 26), $"이 민원 진행  {stepDone} / {lines.Count}", PaperUI.SerifR, 15f, PaperUI.InkSoft);
                cy += 30f;
                for (int i = from; i < from + rows; i++)
                {
                    (string text, bool isDone, bool next) = lines[i];
                    Color c = isDone ? DoneColor : next ? TodoColor : new Color(0.45f, 0.4f, 0.34f, 1f);
                    Rect box = L(32, cy + 8, 15, 15);
                    if (isDone) PaperUI.Fill(box, c); else PaperUI.Frame(box, c, 1.8f);
                    Rect tr = L(58, cy, W - 80f, 30);
                    // 끝낸 단계는 '날인 완료'처럼 결과로 바꿔서 표시 (취소선 대신)
                    string t = isDone ? "✓ " + DoneLabel(text.Trim()) : text.Trim();
                    Font f = next || isDone ? PaperUI.Serif : PaperUI.SerifR;
                    float size = 17f * Mathf.Clamp(tr.width / Mathf.Max(1f, PaperUI.Measure(t, f, 17f).x * (next ? 1.08f : 1f)), 0.62f, 1f);
                    PaperUI.Text(tr, next ? "<b>" + t + "</b>" : t, f, size, c);
                    cy += 32f;
                }
            }
            if (waitingCount > 0)
            {
                PaperUI.Fill(L(30, cy + 6, W - 60f, 1.2f), new Color(0.3f, 0.27f, 0.2f, 0.4f));
                PaperUI.Text(L(30, cy + 8, W - 60f, 26), $"대기 중인 민원  {waitingCount}건", PaperUI.SerifR, 15f, PaperUI.InkSoft);
                cy += 34f;
            }
            PaperUI.Text(L(30, cy + 4, W - 60f, 22), "▲ TAB  접기", PaperUI.SerifR, 14f, PaperUI.InkSoft, TextAnchor.MiddleRight);
            GUI.matrix = m;
            PaperUI.Image(new Rect(note.x + note.width * 0.5f - 18f * S, note.y - 14f * S, 34f * S, 34f * S), "pin", Color.white);
        }

        /// <summary>끝낸 단계를 결과 문구로 ([편지]/[박스] 업무 구분)</summary>
        private static string DoneLabel(string step) => step switch
        {
            "모니터로 신원 확인" => "신원 확인 완료",
            "민원인에게 편지 받기" => "[편지] 접수 완료",
            "민원인에게 편지·민원 받기" => "[편지] 편지·민원 접수 완료",
            "작업실 작업대 열기" => "[편지] 작업대 확인 완료",
            "필수 우표만 붙이기" => "[편지] 우표 부착 완료",
            "편지 우표 붙이기" => "[편지] 우표 부착 완료",
            "편지 도장 찍기" => "[편지] 날인 완료",
            "우편함에 편지 넣기" => "[편지] 우편함 발송 완료",
            "창구에서 요청 물품 받기" => "[박스] 물품 수령 완료",
            "창고에서 요청 물품 찾기" => "[박스] 물품 확보 완료",
            "창고에서 빈 박스 확보" => "[박스] 빈 박스 확보 완료",
            "작업실 포장대에서 포장" => "[박스] 포장 완료",
            "박스 도장 찍고 택배 들기 (분류 전표 확인)" => "[박스] 박스 날인 완료 · 택배 듦",
            "컨베이어 벨트로 박스 발송" => "[박스] 컨베이어 발송 완료",
            "민원인에게 박스 직접 전달 (컨베이어 X)" => "[박스] 민원인 전달 완료",
            "민원인에게 발송 완료 알리기" => "발송 완료 안내 끝",
            "민원인에게 발송 결과 알리기" => "발송 결과 안내 끝",
            _ => step + " 완료"
        };

        private void BuildLines()
        {
            lines.Clear();
            waitingCount = 0;
            if (dayCycle != null)
                foreach ((string label, bool done, bool current, bool appeared) in dayCycle.GetTodayRequestList())
                    if (!done && !current) waitingCount++;

            // 지금 처리 중인 민원의 세부 단계만 (어떤 업무를 하고 있는지 바로 보이게)
            List<(string, bool)> steps = BuildCurrentSteps();
            bool nextMarked = false;
            nextAction = "";
            foreach ((string label, bool done) in steps)
            {
                bool next = !done && !nextMarked;
                if (next) { nextMarked = true; nextAction = label; }
                lines.Add((label, done, next));
            }
            if (string.IsNullOrEmpty(nextAction))
            {
                if (taskState.RequiredDayComplete)
                    nextAction = taskState.CurrentDay >= 3 ? "마지막 민원인 배웅 후 소파에서 잠자기" : "오늘 업무 끝. 소파에서 잠자기";
                else if (tutorial != null)
                    nextAction = tutorial.GetNextActionLabel();
                else
                    nextAction = "창구에서 다음 민원인 기다리기";
            }
        }

        private List<(string, bool)> BuildCurrentSteps()
        {
            var steps = new List<(string, bool)>();
            if (dayCycle == null || taskState.RequiredDayComplete)
                return steps;

            Day2RequestRuntimeState request = dayCycle.CurrentPackageRequest;
            if (dayCycle.IsPackageDayActive)
            {
                if (request == null)
                    return steps;
                bool dispatch = request.Definition.RequestType == MailRequestType.Dispatch;
                bool accepted = request.RequestAccepted && taskState.HasLetter || request.Completed;
                steps.Add(("모니터로 신원 확인", dayCycle.CurrentDayTwoIdentityVerified || dayCycle.CurrentDayThreeIdentityVerified || request.RequestAccepted));
                steps.Add(("민원인에게 편지·민원 받기", accepted || request.RequestAccepted));
                steps.Add((dispatch ? "창구에서 요청 물품 받기" : "창고에서 요청 물품 찾기", request.ItemsSecured));
                steps.Add(("창고에서 빈 박스 확보", request.EmptyBoxSecured));
                steps.Add(("작업실 포장대에서 포장", request.Packed));
                steps.Add(("박스 도장 찍고 택배 들기 (분류 전표 확인)", request.Packed && request.HasOnlyRequiredBoxPictograms));
                bool lettersDone = request.LetterProcessingComplete || taskState.LetterMailed;
                steps.Add(("편지 우표 붙이기", lettersDone || taskState.HasOnlyRequiredStamps));
                steps.Add(("편지 도장 찍기", lettersDone || taskState.PostmarkApplied));
                steps.Add(("우편함에 편지 넣기", taskState.LetterMailed));
                if (dispatch)
                {
                    steps.Add(("컨베이어 벨트로 박스 발송", request.ConveyorDispatched));
                    steps.Add(("민원인에게 발송 완료 알리기", request.CompletionNoticeGiven || request.Completed));
                }
                else
                {
                    steps.Add(("민원인에게 박스 직접 전달 (컨베이어 X)", request.DeliveredToCustomer || request.Completed));
                }
                return steps;
            }

            // 1일차 편지 업무
            if (string.IsNullOrEmpty(dayCycle.CurrentCustomerId))
                return steps;
            if (dayCycle.CanUseDayOneIdentityMonitor)
                steps.Add(("모니터로 신원 확인", dayCycle.CurrentDayOneIdentityVerified || taskState.HasLetter));
            steps.Add(("민원인에게 편지 받기", taskState.HasLetter));
            steps.Add(("작업실 작업대 열기", taskState.WorkstationOpened || taskState.LetterMailed));
            steps.Add(("필수 우표만 붙이기", taskState.HasOnlyRequiredStamps || taskState.LetterMailed));
            steps.Add(("편지 도장 찍기", taskState.PostmarkApplied || taskState.LetterMailed));
            steps.Add(("우편함에 편지 넣기", taskState.LetterMailed));
            steps.Add(("민원인에게 발송 결과 알리기", false));
            return steps;
        }
    }
}
