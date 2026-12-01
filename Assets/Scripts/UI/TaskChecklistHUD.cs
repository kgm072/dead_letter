using System.Collections.Generic;
using DeadLetter.Mail;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadLetter.UI
{
    /// <summary>
    /// 오른쪽 위 업무 패널 바로 아래에 붙는 업무 목록.
    /// 완료한 항목은 초록색, 아직 안 한 항목은 빨간색, 지금 할 항목은 ▶ 표시.
    /// Tab 키로 접고 펼 수 있다.
    /// </summary>
    public sealed class TaskChecklistHUD : MonoBehaviour
    {
        private static readonly Color DoneColor = new(0.45f, 0.88f, 0.48f, 1f);
        private static readonly Color TodoColor = new(1f, 0.36f, 0.3f, 1f);
        private static readonly Color HeaderColor = new(0.96f, 0.92f, 0.84f, 1f);

        private RectTransform anchorPanel;
        private LetterTaskState taskState;
        private DayCycleManager dayCycle;
        private bool collapsed;
        private GUIStyle lineStyle;
        private GUIStyle headerStyle;
        private readonly List<(string text, bool done, bool next)> lines = new();
        private readonly Vector3[] corners = new Vector3[4];

        public void Init(GameObject taskPanel, LetterTaskState state, DayCycleManager manager)
        {
            anchorPanel = taskPanel != null ? taskPanel.GetComponent<RectTransform>() : null;
            taskState = state;
            dayCycle = manager;
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.tabKey.wasPressedThisFrame)
                collapsed = !collapsed;
        }

        private void OnGUI()
        {
            if (taskState == null)
                taskState = FindAnyObjectByType<LetterTaskState>();
            if (dayCycle == null)
                dayCycle = FindAnyObjectByType<DayCycleManager>();
            if (taskState == null)
                return;
            // 업무 패널이 숨겨질 때(작업대·신원 확인 화면 등)는 같이 숨김
            if (anchorPanel != null && !anchorPanel.gameObject.activeInHierarchy)
                return;
            if (Cursor.lockState != CursorLockMode.Locked)
                return;

            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1920f, Screen.height / 1080f), 0.7f, 1.4f);
            EnsureStyles(scale);

            // 위치: 업무 패널 바로 아래, 같은 폭
            Rect anchor = GetAnchorScreenRect(scale);
            float lineH = 24f * scale;
            float pad = 10f * scale;

            BuildLines();
            int count = collapsed ? 0 : lines.Count;
            float height = pad * 2f + lineH * (count + 1);
            // 글씨가 잘리지 않게: 가장 긴 줄에 맞춰 왼쪽으로 넓힘
            float need = anchor.width;
            if (!collapsed)
                foreach ((string text, bool done, bool next) in lines)
                {
                    lineStyle.fontStyle = next ? FontStyle.Bold : FontStyle.Normal;
                    need = Mathf.Max(need, lineStyle.CalcSize(new GUIContent("■ " + text)).x + pad * 2f + 12f * scale);
                }
            need = Mathf.Min(need, Screen.width * 0.6f);
            Rect panel = new(anchor.xMax - need, anchor.yMax + 6f * scale, need, height);

            Color prev = GUI.color;
            GUI.color = new Color(0.03f, 0.025f, 0.03f, 0.82f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = new Color(0.92f, 0.28f, 0.08f, 1f);
            GUI.DrawTexture(new Rect(panel.x, panel.y, 3f * scale, panel.height), Texture2D.whiteTexture);
            GUI.color = prev;

            float x = panel.x + pad + 4f * scale;
            float w = panel.width - pad * 2f - 4f * scale;
            float y = panel.y + pad;
            GUI.Label(new Rect(x, y, w, lineH), collapsed ? "업무 목록  [Tab] 펼치기" : "업무 목록  [Tab] 접기", headerStyle);
            y += lineH;
            if (collapsed)
                return;

            foreach ((string text, bool done, bool next) in lines)
            {
                lineStyle.normal.textColor = done ? DoneColor : TodoColor;
                lineStyle.fontStyle = next ? FontStyle.Bold : FontStyle.Normal;
                string mark = done ? "■" : next ? "▶" : "□";
                GUI.Label(new Rect(x, y, w, lineH), $"{mark} {text}", lineStyle);
                y += lineH;
            }
        }

        private Rect GetAnchorScreenRect(float scale)
        {
            float defaultWidth = 420f * scale;
            Rect fallback = new(Screen.width - defaultWidth - 28f * scale, 28f * scale, defaultWidth, 130f * scale);
            if (anchorPanel == null)
                return fallback;

            Canvas canvas = anchorPanel.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            anchorPanel.GetWorldCorners(corners);
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]); // 왼쪽 아래
            Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]); // 오른쪽 위
            float xMin = Mathf.Min(a.x, b.x), xMax = Mathf.Max(a.x, b.x);
            float yTop = Screen.height - Mathf.Max(a.y, b.y);
            float yBottom = Screen.height - Mathf.Min(a.y, b.y);
            if (xMax - xMin < 40f || yBottom <= yTop)
                return fallback;
            return new Rect(xMin, yTop, xMax - xMin, yBottom - yTop);
        }

        private void BuildLines()
        {
            lines.Clear();

            // 오늘 민원 목록
            if (dayCycle != null)
            {
                int n = 0;
                foreach ((string label, bool done, bool current, bool appeared) in dayCycle.GetTodayRequestList())
                {
                    n++;
                    string text = appeared ? $"민원 {n}  {label}" : $"민원 {n}  (대기 중)";
                    if (current) text += "  — 처리 중";
                    lines.Add((text, done, current));
                }
            }

            // 지금 처리 중인 민원의 세부 단계
            List<(string, bool)> steps = BuildCurrentSteps();
            if (steps.Count == 0)
                return;
            bool nextMarked = false;
            foreach ((string label, bool done) in steps)
            {
                bool next = !done && !nextMarked;
                if (next) nextMarked = true;
                lines.Add(("    " + label, done, next));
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
                if (dayCycle.IsDayTwoActive)
                    steps.Add(("모니터로 신원 확인", dayCycle.CurrentDayTwoIdentityVerified || request.RequestAccepted));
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

        private void EnsureStyles(float scale)
        {
            int lineSize = Mathf.RoundToInt(15f * scale);
            if (lineStyle != null && lineStyle.fontSize == lineSize)
                return;

            Font font = KoreanGuiFont.Get();
            lineStyle = new GUIStyle(GUI.skin.label)
            {
                font = font,
                fontSize = lineSize,
                clipping = TextClipping.Clip,
                wordWrap = false,
                alignment = TextAnchor.MiddleLeft
            };
            headerStyle = new GUIStyle(lineStyle)
            {
                fontSize = Mathf.RoundToInt(14f * scale),
                fontStyle = FontStyle.Bold,
                normal = { textColor = HeaderColor }
            };
        }
    }
}
