using System;
using System.Linq;
using System.Text;
using DeadLetter.Atmosphere;
using DeadLetter.Interaction;
using DeadLetter.Mail;
using DeadLetter.Player;
using DeadLetter.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DeadLetter.DebugTools
{
    public sealed class DeveloperTestMode : MonoBehaviour
    {
        [SerializeField] private DeadLetterUITheme theme;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private DayCycleManager dayCycle;
        private LetterTaskState taskState;
        private FirstPersonController playerController;
        private FirstPersonInteractor interactor;
        private TestCustomerNPC customer;
        private GameObject canvasRoot;
        private GameObject panel;
        private TextMeshProUGUI statusText;
        private TextMeshProUGUI feedbackText;
        private bool panelOpen;
        private bool previousPlayerInput;
        private bool previousInteractorEnabled;
        private CursorLockMode previousCursorLockMode;
        private bool previousCursorVisible;
        private float nextRefreshTime;

        public static bool IsAvailableInCurrentBuild => true;

        private void Awake()
        {
            ResolveReferences();
            BuildInterface();
            panelOpen = false;
            panel.SetActive(false);
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.f1Key.wasPressedThisFrame)
            {
                if (panelOpen)
                    SetPanelOpen(false);
                else if (CanOpen())
                    SetPanelOpen(true);
            }

            if (panelOpen && Time.unscaledTime >= nextRefreshTime)
            {
                RefreshStatus();
                nextRefreshTime = Time.unscaledTime + 0.2f;
            }
        }

        private void OnDisable()
        {
            if (panelOpen)
                SetPanelOpen(false);
        }

        private bool CanOpen()
        {
            ResolveReferences();
            var ending = FindAnyObjectByType<DeadLetter.Endings.EndingFlowController>();
            if (ending != null && ending.IsBusy) return false;
            return dayCycle != null && taskState != null &&
                   !taskState.WorkstationViewOpen &&
                   (playerController == null || playerController.InputEnabled ||
                    (customer != null && customer.DialogueActive));
        }

        private void SetPanelOpen(bool open)
        {
            panelOpen = open;
            if (panel != null)
                panel.SetActive(open);

            ResolveReferences();
            if (open)
            {
                previousPlayerInput = playerController != null && playerController.InputEnabled;
                previousInteractorEnabled = interactor != null && interactor.enabled;
                previousCursorLockMode = Cursor.lockState;
                previousCursorVisible = Cursor.visible;
                if (playerController != null)
                    playerController.SetInputEnabled(false);
                if (interactor != null)
                    interactor.enabled = false;
                customer?.SetDialogueInputSuspended(true);
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                RefreshStatus();
            }
            else
            {
                if (interactor != null)
                    interactor.enabled = previousInteractorEnabled;
                if (playerController != null)
                    playerController.SetInputEnabled(previousPlayerInput);
                Cursor.lockState = previousCursorLockMode;
                Cursor.visible = previousCursorVisible;
                customer?.SetDialogueInputSuspended(false);
            }
        }

        private void ResolveReferences()
        {
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
            taskState ??= FindAnyObjectByType<LetterTaskState>();
            playerController ??= FindAnyObjectByType<FirstPersonController>();
            interactor ??= FindAnyObjectByType<FirstPersonInteractor>();
            customer ??= FindAnyObjectByType<TestCustomerNPC>(FindObjectsInactive.Include);
        }

        private void BuildInterface()
        {
            EnsureEventSystem();
            canvasRoot = new GameObject("Developer Test Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasRoot.transform.SetParent(transform, false);
            Canvas canvas = canvasRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200;
            CanvasScaler scaler = canvasRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            panel = CreateImage(canvasRoot.transform, "Developer Panel", new Color(0.025f, 0.055f, 0.05f, 0.97f)).gameObject;
            RectTransform panelRect = panel.GetComponent<RectTransform>();
            // 화면 왼쪽에 위아래 꽉 차게, 내용은 마우스 휠/오른쪽 막대로 스크롤
            panelRect.anchorMin = new Vector2(0f, 0f);
            panelRect.anchorMax = new Vector2(0f, 1f);
            panelRect.pivot = new Vector2(0f, 1f);
            panelRect.anchoredPosition = new Vector2(18f, -18f);
            panelRect.sizeDelta = new Vector2(620f, -36f);
            Transform content = CreateScrollArea(panel);

            AddLabel(content, "DEVELOPER TEST MODE  [F1]", 24, GetAccent(), 38f, TextAlignmentOptions.Left);
            statusText = AddLabel(content, "", 14, GetPrimary(), 0f, TextAlignmentOptions.TopLeft);   // 내용만큼 자동 높이
            feedbackText = AddLabel(content, "대기 중", 14, GetMuted(), 28f, TextAlignmentOptions.Left);

            AddLabel(content, "DAY 제어", 17, GetAccent(), 26f, TextAlignmentOptions.Left);
            Transform dayRow = CreateRow(content, "DAY Buttons");
            AddButton(dayRow, "DAY 1", () => Run("DAY 1 초기화", () => dayCycle.DebugStartDay(1)));
            AddButton(dayRow, "DAY 2", () => Run("DAY 2 초기화", () => dayCycle.DebugStartDay(2)));
            AddButton(dayRow, "DAY 3", () => Run("DAY 3 초기화", () => dayCycle.DebugStartDay(3)));
            AddButton(dayRow, "현재 DAY 초기화", () => Run("현재 DAY 전체 초기화", dayCycle.DebugResetCurrentDay));
            Transform orderRow = CreateRow(content, "Order Buttons");
            AddButton(orderRow, "무작위 등장 순서 재생성", () => Run("등장 순서 재생성", dayCycle.DebugRegenerateCurrentDay));

            AddLabel(content, "DAY 1 / DAY 2 / DAY 3 민원 선택", 17, GetAccent(), 26f, TextAlignmentOptions.Left);
            Transform customerRow1 = CreateRow(content, "Customer Row 1");
            AddCustomerButton(customerRow1, "인형탈", "mascot", Day2RequestCatalog.MascotRequestId, Day3RequestCatalog.MascotRequestId);
            AddCustomerButton(customerRow1, CustomerNames.DrunkDriver, "drunk_driver", Day2RequestCatalog.DrunkDriverRequestId, Day3RequestCatalog.DrunkDriverRequestId);
            AddCustomerButton(customerRow1, "모범생", "model_student", Day2RequestCatalog.ModelStudentRequestId, Day3RequestCatalog.ModelStudentRequestId);
            Transform customerRow2 = CreateRow(content, "Customer Row 2");
            AddCustomerButton(customerRow2, CustomerNames.BadConstruction, "bad_construction", Day2RequestCatalog.BadConstructionRequestId, Day3RequestCatalog.BadConstructionRequestId);
            AddCustomerButton(customerRow2, CustomerNames.Drowned, "troublemaker", Day2RequestCatalog.TroublemakerRequestId, Day3RequestCatalog.TroublemakerRequestId);
            AddButton(customerRow2, "현재 민원 초기화", () => Run("현재 민원 초기화", dayCycle.DebugRestartCurrentRequest));

            AddLabel(content, "대사 미리보기", 17, GetAccent(), 26f, TextAlignmentOptions.Left);
            Transform dialogueRow1 = CreateRow(content, "Dialogue Row 1");
            AddButton(dialogueRow1, "첫 대사", () => Run("첫 대사 다시 시작", () => customer != null && customer.DebugReplayOpeningDialogue()));
            AddButton(dialogueRow1, "다음 대사", () => Run("다음 대사", () => customer != null && customer.DebugAdvanceDialogue()));
            AddButton(dialogueRow1, "완료 후 대사", () => Run("완료 후 대사 미리보기", () => customer != null && customer.DebugPreviewCompletionDialogue()));
            Transform dialogueRow2 = CreateRow(content, "Dialogue Row 2");
            AddButton(dialogueRow2, "선택지 1", () => Run("대사 선택지 1", () => customer != null && customer.DebugSelectDialogueChoice(0)));
            AddButton(dialogueRow2, "선택지 2", () => Run("대사 선택지 2", () => customer != null && customer.DebugSelectDialogueChoice(1)));

            AddLabel(content, "현재 민원 상태 진행", 17, GetAccent(), 26f, TextAlignmentOptions.Left);
            Transform progressRow1 = CreateRow(content, "Progress Row 1");
            AddButton(progressRow1, "1 접수", () => Run("민원 접수", dayCycle.DebugAcceptCurrentRequest));
            AddButton(progressRow1, "2 물품", () => Run("요청 물품 확보", dayCycle.DebugSecureAllCurrentItems));
            AddButton(progressRow1, "3 빈 박스", () => Run("빈 박스 확보", dayCycle.DebugSecureCurrentBox));
            Transform progressRow2 = CreateRow(content, "Progress Row 2");
            AddButton(progressRow2, "4 포장", () => Run("포장 완료", dayCycle.DebugPackCurrentRequest));
            AddButton(progressRow2, "5 편지 처리", () => Run("편지 우표·도장·발송", dayCycle.DebugProcessCurrentLetter));
            AddButton(progressRow2, "6 박스 도장", () => Run("박스 픽토그램", dayCycle.DebugApplyCurrentBoxPictograms));
            Transform progressRow3 = CreateRow(content, "Progress Row 3");
            AddButton(progressRow3, "7 컨베이어", () => Run("컨베이어 발송", dayCycle.DebugDispatchCurrentRequest));
            AddButton(progressRow3, "8 전달", () => Run("현재 민원인에게 전달", () =>
                dayCycle.DebugDeliverCurrentRequest(dayCycle.CurrentCustomerId)));
            AddButton(progressRow3, "9 완료 안내", () => Run("민원인 완료 안내", dayCycle.DebugRecordCurrentCompletionNotice));

            AddLabel(content, "이상현상 (공포 요소)  — 누른 뒤 F1 로 창을 닫고 보기", 17, GetAccent(), 26f, TextAlignmentOptions.Left);
            Transform horrorRow1 = CreateRow(content, "Horror Row 1");
            AddButton(horrorRow1, "복도 얼굴 보기", () => RunHorror("복도 너머 얼굴 (이 복도 문 앞으로 이동)", h => h.DebugShowFace()));
            AddButton(horrorRow1, "전등 깜빡임", () => RunHorror("전등 깜빡임 (복도·창고에서)", h => h.DebugFlickerNow()));
            Transform horrorRow2 = CreateRow(content, "Horror Row 2");
            AddButton(horrorRow2, "방 바꾸기 켜기/끄기", () => RunHorror("방 바꾸기 강제 전환", h => { h.DebugForceSwap = !h.DebugForceSwap; return true; }));
            AddButton(horrorRow2, "얼굴 항상/확률", () => RunHorror("얼굴 항상 나오기 전환", h => { h.DebugAlwaysFace = !h.DebugAlwaysFace; return true; }));

            // 끝없는 복도
            Transform endlessRow1 = CreateRow(content, "Endless Row 1");
            AddButton(endlessRow1, "끝없는복도 전조", () => RunHorror("끝없는 복도 전조 (2일차부터, 움직이면 돌입)", h => h.DebugEndlessPrecursor()));
            AddButton(endlessRow1, "바로 돌입", () => RunHorror("끝없는 복도 바로 돌입 (2일차부터)", h => h.DebugEndlessActive()));
            AddButton(endlessRow1, "강제 탈출", () => RunHorror("끝없는 복도 탈출 (암전 풀림)", h => h.DebugEndlessEscape()));
            AddButton(endlessRow1, "켜기/끄기", () => RunHorror("끝없는 복도 켜기/끄기", h => { h.EndlessEnabled = !h.EndlessEnabled; return true; }));
            Transform endlessRow2 = CreateRow(content, "Endless Row 2");
            AddButton(endlessRow2, "시작 일차", () => RunHorror("시작 일차 변경 (2↔3)", h => { h.EndlessFromDay = h.EndlessFromDay % 3 + 1; return true; }));
            AddButton(endlessRow2, "발생 간격", () => RunHorror("발생 간격 변경", h =>
            {
                Vector2 v = h.EndlessInterval;
                h.EndlessInterval = v.x <= 15f ? new Vector2(40f, 80f) : v.x <= 40f ? new Vector2(70f, 150f) : v.x <= 70f ? new Vector2(150f, 300f) : new Vector2(10f, 20f);
                return true;
            }));
            AddButton(endlessRow2, "전조 시간", () => RunHorror("전조 최대 시간 변경", h => { h.EndlessPrecursorTime = Cycle(h.EndlessPrecursorTime, 6f, 12f, 20f); return true; }));
            AddButton(endlessRow2, "무입력 탈출", () => RunHorror("무입력 탈출 시간 변경", h => { h.EndlessIdleEscape = Cycle(h.EndlessIdleEscape, 3f, 6f, 10f); return true; }));
            AddButton(endlessRow2, "돌입 시간", () => RunHorror("돌입 지속 시간 변경", h => { h.EndlessActiveTime = Cycle(h.EndlessActiveTime, 12f, 25f, 45f); return true; }));

            // 이상현상 (v112)
            Transform anomalyRow = CreateRow(content, "Anomaly Row");
            AddButton(anomalyRow, "진단 내용 복사", () => Run("진단 내용 복사 (메신저에 붙여넣기)", () =>
            {
                string rep = DeadLetter.Interaction.DeadLetterRuntimeFixes.Report.ToString() + DeadLetter.UI.IdentityPortrait.Report.ToString()
                             + DeadLetter.Interaction.DeadLetterRuntimeFixes.AimReport();
                GUIUtility.systemCopyBuffer = string.IsNullOrEmpty(rep) ? "(진단 내용 없음)" : rep;
                return true;
            }));
            AddButton(anomalyRow, "작업 이상현상 지금", () => RunHorror("작업 중 이상현상 하나 (지금 일차 세기)", h => h.DebugWorkAnomaly()));
            AddButton(anomalyRow, "작업 이상현상 켜기/끄기", () => RunHorror("작업 중 이상현상 켜기/끄기", h => { h.WorkAnomaliesEnabled = !h.WorkAnomaliesEnabled; return true; }));
            AddButton(anomalyRow, "붙잡힘(무한복도 안)", () => RunHorror("무한 복도 안에서 바로 붙잡힘 — 먼저 '바로 돌입'", h => h.DebugGrabNow()));
            AddButton(anomalyRow, "복도 안 이상현상 켜기/끄기", () => RunHorror("끝없는 복도 안 이상현상 켜기/끄기", h => { h.EndlessAnomaliesEnabled = !h.EndlessAnomaliesEnabled; return true; }));

            // 엔딩 / 히든방
            AddLabel(content, "엔딩 · 히든방", 17, GetAccent(), 26f, TextAlignmentOptions.Left);
            Transform endingRow = CreateRow(content, "Ending Row");
            AddButton(endingRow, "히든방으로 이동", () => RunEnding("히든방 문 열고 안으로 이동 (F1 로 창 닫기)", e => e.DebugEnterHiddenRoom()));
            AddButton(endingRow, "히든방 문 열기", () => RunEnding("히든방 문 잠금 풀기 (흰 편지 열기 가능)", e => e.DebugUnlockHiddenRoom()));
            AddButton(endingRow, "노말엔딩 본 기록", () => RunEnding("노말 엔딩 본 기록 켜기/끄기", e => e.DebugToggleNormalSeen()));

            AddLabel(content, "※ 버튼은 실제 상태 전이 조건을 통과할 때만 성공합니다.", 13, GetMuted(), 24f, TextAlignmentOptions.Left);
        }

        private void AddCustomerButton(Transform parent, string label, string dayOneCustomerId,
            string dayTwoRequestId, string dayThreeRequestId)
        {
            AddButton(parent, label, () => Run($"{label} 민원 선택", () =>
            {
                int day = taskState != null ? taskState.CurrentDay : 2;
                return day switch
                {
                    1 => dayCycle.DebugSelectDayOneCustomer(dayOneCustomerId),
                    3 => dayCycle.DebugSelectDayThreeRequest(dayThreeRequestId),
                    _ => dayCycle.DebugSelectDayTwoRequest(dayTwoRequestId)
                };
            }));
        }

        private static float Cycle(float current, params float[] values)
        {
            for (int i = 0; i < values.Length; i++)
                if (current < values[i] - 0.01f) return values[i];
            return values[0];
        }

        private void RunHorror(string label, Func<HorrorEvents, bool> operation)
        {
            HorrorEvents horror = HorrorEvents.Instance;
            bool success = horror != null && horror.Ready && operation(horror);
            feedbackText.text = success ? $"성공: {label}" : $"실패: {label}" + (horror == null ? " — Horror Events 없음" : "");
            feedbackText.color = success ? new Color(0.45f, 0.9f, 0.62f, 1f) : new Color(1f, 0.42f, 0.3f, 1f);
            RefreshStatus();
        }

        private void RunEnding(string label, Func<DeadLetter.Endings.EndingFlowController, bool> operation)
        {
            var ending = FindAnyObjectByType<DeadLetter.Endings.EndingFlowController>();
            bool success = ending != null && operation(ending);
            feedbackText.text = success ? $"성공: {label}" : $"실패: {label}" + (ending == null ? " — Ending Flow 없음" : "");
            feedbackText.color = success ? new Color(0.45f, 0.9f, 0.62f, 1f) : new Color(1f, 0.42f, 0.3f, 1f);
            RefreshStatus();
        }

        private void Run(string label, Func<bool> operation)
        {
            ResolveReferences();
            bool success = dayCycle != null && operation();
            feedbackText.text = success ? $"성공: {label}" : $"실패: {label} — 선행 조건 확인";
            feedbackText.color = success ? new Color(0.45f, 0.9f, 0.62f, 1f) : new Color(1f, 0.42f, 0.3f, 1f);
            RefreshStatus();
        }

        private void RefreshStatus()
        {
            ResolveReferences();
            if (statusText == null)
                return;
            if (dayCycle == null || taskState == null)
            {
                statusText.text = "필수 게임 관리자를 찾을 수 없습니다.";
                return;
            }

            StringBuilder value = new();
            value.AppendLine($"현재 DAY: {taskState.CurrentDay:00}    완료: {taskState.CompletedRequests}/{taskState.RequiredRequestsPerDay}");
            value.AppendLine($"현재 민원인: {EmptyAsDash(dayCycle.CurrentCustomerDisplayName)}  ({EmptyAsDash(dayCycle.CurrentCustomerId)})");
            value.AppendLine($"등장 순서: {EmptyAsDash(dayCycle.GetCurrentOrderSummary())}");
            if (customer != null)
                value.AppendLine($"대사: {(customer.DialogueActive ? customer.DialoguePhaseLabel : "대기")} / 선택지: {Flag(customer.WaitingForDialogueChoice)}");

            if (taskState.CurrentDay == 1)
            {
                value.AppendLine($"신원 ID: {EmptyAsDash(dayCycle.CurrentCustomerId)} / 조회: {Flag(dayCycle.CurrentDayOneIdentityLookedUp)} / 일치: {Flag(dayCycle.CurrentDayOneIdentityMatches)}");
                value.AppendLine($"접수 승인: {Flag(dayCycle.CurrentDayOneIdentityVerified)} / 편지 업무: {Flag(dayCycle.CanAcceptDayOneLetter(dayCycle.CurrentCustomerId))} / 민원 완료: {taskState.CompletedRequests}/{taskState.RequiredRequestsPerDay}");
            }

            if ((taskState.CurrentDay != 2 && taskState.CurrentDay != 3) || dayCycle.CurrentPackageRequest == null)
            {
                value.AppendLine("택배 민원 상태 없음");
                if (HorrorEvents.Instance != null) { value.AppendLine(HorrorEvents.Instance.DebugStatus); value.AppendLine(HorrorEvents.Instance.AnomalyStatus); }
                statusText.text = value.ToString();
                return;
            }

            Day2RequestRuntimeState state = dayCycle.CurrentPackageRequest;
            Day2RequestDefinition definition = state.Definition;
            if (taskState.CurrentDay == 2)
                value.AppendLine($"DAY 2 신원: ID {EmptyAsDash(dayCycle.CurrentCustomerId)} / 조회 {Flag(dayCycle.CurrentIdentityLookedUp)} / 일치 {Flag(dayCycle.CurrentIdentityMatches)} / 승인 {Flag(dayCycle.CurrentDayTwoIdentityVerified)}");
            bool dayThree = taskState.CurrentDay == 3;
            var order = dayThree ? dayCycle.DayThreeOrder : dayCycle.DayTwoOrder;
            string modelRequestId = dayThree ? Day3RequestCatalog.ModelStudentRequestId : Day2RequestCatalog.ModelStudentRequestId;
            string troubleRequestId = dayThree ? Day3RequestCatalog.TroublemakerRequestId : Day2RequestCatalog.TroublemakerRequestId;
            int modelIndex = IndexOfRequest(order, modelRequestId);
            int troubleIndex = IndexOfRequest(order, troubleRequestId);
            bool precedenceValid = dayThree
                ? troubleIndex >= 0 && troubleIndex < modelIndex
                : modelIndex >= 0 && modelIndex < troubleIndex;
            value.AppendLine($"선후 조건: {(precedenceValid ? "정상" : "오류")}  모범생 {modelIndex + 1} / 불량이 {troubleIndex + 1}");
            value.AppendLine($"민원: {definition.RequestId}  유형: {(definition.RequestType == MailRequestType.Dispatch ? "발송" : "수령")}");
            value.AppendLine($"물품: {(definition.ItemRequirementsConfirmed ? string.Join(", ", definition.RequestedItems.Select(GetItemLabel)) : "기획 미확정")}");
            value.AppendLine($"확보 물품: {(state.SecuredItemInstanceIds.Count == 0 ? "-" : string.Join(", ", state.SecuredItemInstanceIds.Select(pair => $"{GetItemLabel(pair.Key)}={pair.Value}")))}");
            value.AppendLine($"박스 ID: {EmptyAsDash(state.BoxId)}");
            value.AppendLine($"일일 상태: {state.DailyStatus}  진행: {state.ProgressStage}  다음 대기: {Flag(dayCycle.WaitingForNextCustomer)}");
            value.AppendLine($"{Flag(state.RequestAccepted)} 접수   {Flag(state.ItemsSecured)} 물품   {Flag(state.EmptyBoxSecured)} 빈 박스   {Flag(state.Packed)} 포장");
            value.AppendLine($"{Flag(state.HasOnlyRequiredLetterStamps)} 편지 우표   {Flag(state.LetterPostmarkApplied)} 편지 도장   {Flag(state.HasOnlyRequiredBoxPictograms)} 박스 도장");
            value.AppendLine($"{Flag(state.ConveyorDispatched)} 발송   {Flag(state.DeliveredToCustomer)} 전달   {Flag(state.CompletionNoticeGiven)} 안내   {Flag(state.Completed)} 최종 완료");
            value.AppendLine($"편지 우표: {state.AttachedLetterStamps} / 박스 도장: {state.AppliedBoxPictograms}");
            value.AppendLine($"연계 민원: {EmptyAsDash(definition.RelatedRequestId)} / 전달 ID: {EmptyAsDash(definition.TransferLinkId)}");
            if (!string.IsNullOrWhiteSpace(definition.TransferLinkId))
            {
                var requests = dayThree ? dayCycle.DayThreeRequests : dayCycle.DayTwoRequests;
                Day2RequestRuntimeState related = requests.FirstOrDefault(
                    request => request.Definition.RequestId == definition.RelatedRequestId);
                value.AppendLine($"연계 민원 완료: {Flag(related != null && related.Completed)}");
            }
            if (HorrorEvents.Instance != null) { value.AppendLine(HorrorEvents.Instance.DebugStatus); value.AppendLine(HorrorEvents.Instance.AnomalyStatus); }
            statusText.text = value.ToString();
        }

        private void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null)
                return;
            GameObject eventSystem = new("Developer EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            eventSystem.transform.SetParent(transform, false);
        }

        private static Transform CreateScrollArea(GameObject panel)
        {
            ScrollRect scroll = panel.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 45f;
            scroll.inertia = false;

            // 보이는 영역 (밖은 잘림)
            GameObject viewport = new("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image));
            viewport.transform.SetParent(panel.transform, false);
            RectTransform vp = (RectTransform)viewport.transform;
            vp.anchorMin = Vector2.zero; vp.anchorMax = Vector2.one;
            vp.offsetMin = new Vector2(0f, 0f); vp.offsetMax = new Vector2(-16f, 0f);
            Image vpImage = viewport.GetComponent<Image>();
            vpImage.color = new Color(0f, 0f, 0f, 0.001f);   // 빈 곳에서도 휠이 먹도록

            // 실제 내용
            GameObject content = new("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            content.transform.SetParent(viewport.transform, false);
            RectTransform ct = (RectTransform)content.transform;
            ct.anchorMin = new Vector2(0f, 1f); ct.anchorMax = new Vector2(1f, 1f);
            ct.pivot = new Vector2(0.5f, 1f);
            ct.anchoredPosition = Vector2.zero;
            ct.sizeDelta = Vector2.zero;
            VerticalLayoutGroup layout = content.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(18, 10, 16, 20);
            layout.spacing = 7f;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // 오른쪽 스크롤 막대
            GameObject bar = new("Scrollbar", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            bar.transform.SetParent(panel.transform, false);
            RectTransform br = (RectTransform)bar.transform;
            br.anchorMin = new Vector2(1f, 0f); br.anchorMax = new Vector2(1f, 1f);
            br.pivot = new Vector2(1f, 0.5f);
            br.sizeDelta = new Vector2(12f, -16f);
            br.anchoredPosition = new Vector2(-3f, 0f);
            bar.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.06f);
            GameObject area = new("Sliding Area", typeof(RectTransform));
            area.transform.SetParent(bar.transform, false);
            RectTransform ar = (RectTransform)area.transform;
            ar.anchorMin = Vector2.zero; ar.anchorMax = Vector2.one;
            ar.offsetMin = Vector2.zero; ar.offsetMax = Vector2.zero;
            GameObject handle = new("Handle", typeof(RectTransform), typeof(Image));
            handle.transform.SetParent(area.transform, false);
            RectTransform hr = (RectTransform)handle.transform;
            hr.offsetMin = Vector2.zero; hr.offsetMax = Vector2.zero;
            Image handleImage = handle.GetComponent<Image>();
            handleImage.color = new Color(0.55f, 0.85f, 0.7f, 0.55f);
            Scrollbar scrollbar = bar.GetComponent<Scrollbar>();
            scrollbar.handleRect = hr;
            scrollbar.targetGraphic = handleImage;
            scrollbar.direction = Scrollbar.Direction.BottomToTop;

            scroll.viewport = vp;
            scroll.content = ct;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            return content.transform;
        }

        private Transform CreateRow(Transform parent, string name)
        {
            GameObject row = new(name, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(parent, false);
            HorizontalLayoutGroup layout = row.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childControlHeight = true;
            row.GetComponent<LayoutElement>().preferredHeight = 36f;
            return row.transform;
        }

        private void AddButton(Transform parent, string label, Action action)
        {
            Image image = CreateImage(parent, label, new Color(0.08f, 0.16f, 0.145f, 1f));
            Button button = image.gameObject.AddComponent<Button>();
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(0.16f, 0.34f, 0.28f, 1f);
            colors.pressedColor = GetAccent();
            button.colors = colors;
            button.onClick.AddListener(() => action());
            TextMeshProUGUI text = AddLabel(image.transform, "Label", label, 13, GetPrimary(), 0f, TextAlignmentOptions.Center);
            Stretch(text.rectTransform, 4f);
        }

        private TextMeshProUGUI AddLabel(Transform parent, string value, int size, Color color, float height, TextAlignmentOptions alignment)
        {
            return AddLabel(parent, value, value, size, color, height, alignment);
        }

        private TextMeshProUGUI AddLabel(Transform parent, string name, string value, int size, Color color, float height, TextAlignmentOptions alignment)
        {
            GameObject gameObject = new(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI), typeof(LayoutElement));
            gameObject.transform.SetParent(parent, false);
            TextMeshProUGUI text = gameObject.GetComponent<TextMeshProUGUI>();
            text.font = theme != null ? theme.PrimaryFont : null;
            text.text = value;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.raycastTarget = false;
            if (height > 0f)
                gameObject.GetComponent<LayoutElement>().preferredHeight = height;
            return text;
        }

        private static Image CreateImage(Transform parent, string name, Color color)
        {
            GameObject gameObject = new(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            gameObject.transform.SetParent(parent, false);
            Image image = gameObject.GetComponent<Image>();
            image.color = color;
            return image;
        }

        private static void Stretch(RectTransform rect, float inset)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
        }

        private Color GetPrimary() => theme != null ? theme.PrimaryText : Color.white;
        private Color GetMuted() => theme != null ? theme.MutedText : Color.gray;
        private Color GetAccent() => theme != null ? theme.Monitor : new Color(0.2f, 0.7f, 0.5f, 1f);
        private static string Flag(bool value) => value ? "[✓]" : "[ ]";
        private static string EmptyAsDash(string value) => string.IsNullOrWhiteSpace(value) ? "-" : value;

        private static int IndexOfRequest(System.Collections.Generic.IReadOnlyList<Day2RequestRuntimeState> requests, string requestId)
        {
            for (int index = 0; index < requests.Count; index++)
            {
                if (requests[index].Definition.RequestId == requestId)
                    return index;
            }
            return -1;
        }

        private static string GetItemLabel(Day2ItemType item)
        {
            return item switch
            {
                Day2ItemType.Cigarettes => "담배",
                Day2ItemType.Lighter => "라이터",
                Day2ItemType.HangoverRemedy => "숙취해소제",
                Day2ItemType.BulliedUniform => "괴롭힘 흔적 교복",
                Day2ItemType.SafetyHelmet => "안전모",
                Day2ItemType.InsulatedGloves => "절연장갑",
                Day2ItemType.DriverLicense => "운전면허증",
                Day2ItemType.Soap => "비누",
                Day2ItemType.Bandage => "반창고",
                Day2ItemType.Soju => "소주",
                Day2ItemType.DriedSnack => "마른안주",
                Day2ItemType.UnknownCargo => "미상의 화물",
                _ => item.ToString()
            };
        }
#else
        public static bool IsAvailableInCurrentBuild => false;

        private void Awake()
        {
            gameObject.SetActive(false);
        }
#endif
    }
}
