using DeadLetter.Interaction;
using DeadLetter.Mail;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DeadLetter.UI
{
    public sealed class BasicHUDController : MonoBehaviour
    {
        [Header("Data")]
        [SerializeField] private FirstPersonInteractor interactor;
        [SerializeField] private LetterTutorialHUD tutorial;
        [SerializeField] private LetterTaskState taskState;
        [SerializeField] private DayCycleManager dayCycle;
        [SerializeField] private DeadLetterUITheme theme;

        [Header("HUD Elements")]
        [SerializeField] private TextMeshProUGUI dayText;
        [SerializeField] private TextMeshProUGUI progressText;
        [SerializeField] private TextMeshProUGUI currentWorkText;
        [SerializeField] private TextMeshProUGUI nextActionText;
        [SerializeField] private Image crosshair;
        [SerializeField] private GameObject promptPanel;
        [SerializeField] private TextMeshProUGUI promptButtonText;
        [SerializeField] private TextMeshProUGUI promptActionText;
        [SerializeField] private GameObject taskPanel;

        private string displayedPrompt = string.Empty;
        private bool displayedInteractive;
        private DayCycleManager subscribedDayCycle;

        private void Awake()
        {
            ResolveReferences();
            // 업무 목록 (완료 초록 / 미완료 빨강)
            if (!TryGetComponent(out TaskChecklistHUD checklist))
                checklist = gameObject.AddComponent<TaskChecklistHUD>();
            checklist.Init(taskPanel, taskState, dayCycle);
            ApplyTheme();
            MergeDayIntoTaskPanel();
            RefreshTaskHUD();
            RefreshWorldHUD(true);
        }

        private void OnEnable()
        {
            ResolveReferences();
            if (taskState != null)
                taskState.Changed += RefreshTaskHUD;
            SubscribePackageState();
            RefreshTaskHUD();
        }

        private void OnDisable()
        {
            if (taskState != null)
                taskState.Changed -= RefreshTaskHUD;
            if (subscribedDayCycle != null)
                subscribedDayCycle.PackageStateChanged -= RefreshTaskHUD;
            subscribedDayCycle = null;
        }

        private void LateUpdate()
        {
            RefreshWorldHUD(false);
        }

        private void ResolveReferences()
        {
            interactor ??= FindAnyObjectByType<FirstPersonInteractor>();
            tutorial ??= FindAnyObjectByType<LetterTutorialHUD>();
            taskState ??= tutorial != null ? tutorial.TaskState : FindAnyObjectByType<LetterTaskState>();
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
        }

        private void SubscribePackageState()
        {
            if (subscribedDayCycle == dayCycle)
                return;
            if (subscribedDayCycle != null)
                subscribedDayCycle.PackageStateChanged -= RefreshTaskHUD;
            subscribedDayCycle = dayCycle;
            if (subscribedDayCycle != null)
                subscribedDayCycle.PackageStateChanged += RefreshTaskHUD;
        }

        private void RefreshWorldHUD(bool force)
        {
            bool focusedUiOpen = (taskState != null && taskState.WorkstationViewOpen) ||
                                 DayOneIdentityPanel.IsAnyOpen;
            bool worldFocused = interactor != null && interactor.isActiveAndEnabled &&
                                Cursor.lockState == CursorLockMode.Locked &&
                                !focusedUiOpen;
            bool interactive = worldFocused && interactor.HasInteractionTarget;
            string prompt = interactive ? interactor.CurrentPrompt : string.Empty;

            if (force || interactive != displayedInteractive)
            {
                displayedInteractive = interactive;
                if (crosshair != null)
                    crosshair.color = interactive && theme != null ? theme.Accent : GetPrimaryTextColor();
                if (promptPanel != null)
                    promptPanel.SetActive(interactive);
            }

            if (force || prompt != displayedPrompt)
            {
                displayedPrompt = prompt;
                if (promptActionText != null)
                    promptActionText.text = prompt;
            }

            if (taskPanel != null)
                taskPanel.SetActive(false);   // UI 시안 05: 업무는 오른쪽 위 메모지(TaskChecklistHUD)로 표시
            if (crosshair != null)
                crosshair.enabled = !focusedUiOpen;
        }

        private bool dayMerged;

        /// <summary>
        /// QA: 일차 정보(왼쪽 위)와 업무 패널(오른쪽 위)이 나뉘어 있음 → 일차를 업무 패널 첫 줄로 합치고 왼쪽 위 칸은 숨김
        /// </summary>
        private void MergeDayIntoTaskPanel()
        {
            if (dayText == null || taskPanel == null || progressText == null) return;
            if (dayText.transform.IsChildOf(taskPanel.transform)) return;
            Transform box = dayText.transform.parent;
            if (box != null && box.GetComponent<Canvas>() == null && !taskPanel.transform.IsChildOf(box) &&
                box.GetComponentsInChildren<TextMeshProUGUI>(true).Length <= 2)
                box.gameObject.SetActive(false);
            else
                dayText.gameObject.SetActive(false);
            dayMerged = true;
            // 글이 길어져도 한 줄에 들어가게
            progressText.fontSizeMax = progressText.fontSize;
            progressText.fontSizeMin = Mathf.Max(10f, progressText.fontSize * 0.6f);
            progressText.enableAutoSizing = true;
        }

        private void RefreshTaskHUD()
        {
            if (taskState == null)
            {
                if (dayText != null) dayText.text = "DAY --";
                if (progressText != null) progressText.text = "업무 -- / --";
                if (currentWorkText != null) currentWorkText.text = "현재 업무: 정보 없음";
                if (nextActionText != null) nextActionText.text = "다음 행동: 업무 상태를 확인할 수 없음";
                return;
            }

            if (dayText != null)
                dayText.text = $"DAY {taskState.CurrentDay:00}";
            if (progressText != null)
                progressText.text = (dayMerged ? $"DAY {taskState.CurrentDay:00}   ·   " : "") +
                                    $"업무 {taskState.CompletedRequests:00} / {taskState.RequiredRequestsPerDay:00}";
            if (currentWorkText != null)
                currentWorkText.text = $"현재 업무: {(tutorial != null ? tutorial.GetCurrentWorkLabel() : "편지 처리")}";
            if (nextActionText != null)
                nextActionText.text = $"다음 행동: {(tutorial != null ? tutorial.GetNextActionLabel() : "업무 상태 확인")}";
        }

        private void ApplyTheme()
        {
            if (theme == null)
                return;

            ApplyTextStyle(dayText, theme.HeadingSize, theme.PrimaryText);
            ApplyTextStyle(progressText, theme.BodySize, theme.PrimaryText);
            ApplyTextStyle(currentWorkText, theme.CaptionSize, theme.PrimaryText);
            ApplyTextStyle(nextActionText, theme.CaptionSize, theme.MutedText);
            ApplyTextStyle(promptButtonText, theme.CaptionSize, theme.Accent);
            ApplyTextStyle(promptActionText, theme.CaptionSize, theme.PrimaryText);
            if (crosshair != null)
                crosshair.color = theme.PrimaryText;
        }

        private void ApplyTextStyle(TextMeshProUGUI target, int size, Color color)
        {
            if (target == null)
                return;
            target.font = theme.PrimaryFont;
            target.fontSize = size;
            target.color = color;
        }

        private Color GetPrimaryTextColor()
        {
            return theme != null ? theme.PrimaryText : new Color(0.95f, 0.91f, 0.82f, 1f);
        }
    }
}
