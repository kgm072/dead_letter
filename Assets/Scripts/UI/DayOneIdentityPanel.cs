using DeadLetter.Mail;
using DeadLetter.Player;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DeadLetter.UI
{
    public sealed class DayOneIdentityPanel : MonoBehaviour
    {
        [SerializeField] private DayCycleManager dayCycle;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private TextMeshProUGUI customerNameText;
        [SerializeField] private TextMeshProUGUI dayText;
        [SerializeField] private TextMeshProUGUI workText;
        [SerializeField] private TextMeshProUGUI itemText;
        [SerializeField] private TextMeshProUGUI statusText;
        [SerializeField] private Button lookupButton;
        [SerializeField] private Button confirmButton;
        [SerializeField] private Button closeButton;

        private bool restorePlayerInput;
        private bool lookupInProgress;
        private string lookupError = string.Empty;

        public static bool IsAnyOpen { get; private set; }
        public bool IsOpen => gameObject.activeSelf;

        // UI 시안 08: 화면 안의 CRT 단말기 (예전 UGUI 패널은 안 보이게 하고 기능만 그대로 사용)
        private string termName = "", termWork = "", termItem = "";
        private int termDay = 1;
        private float closeAt = -1f;
        private int openedFrame;

        private void OnEnable()
        {
            IsAnyOpen = true;
            ResolveReferences();
            HideLegacyVisuals();
            openedFrame = Time.frameCount;
            closeAt = -1f;
            Refresh();
            if (dayCycle != null) IdentityPortrait.Request(this, dayCycle.CurrentCustomerId);   // (v132) 증명사진
        }

        private void HideLegacyVisuals()
        {
            CanvasGroup group = GetComponent<CanvasGroup>();
            if (group == null) group = gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;
        }

        private void OnDisable()
        {
            IsAnyOpen = false;
            RestorePlayerInput();
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (closeAt > 0f && Time.unscaledTime >= closeAt) { closeAt = -1f; Close(); return; }
            if (keyboard == null || Time.frameCount == openedFrame) return;
            if (keyboard.escapeKey.wasPressedThisFrame)
            { UiSfx.Play(UiSfx.Key, 0.9f); Close(); }
            else if (keyboard.f1Key.wasPressedThisFrame)
            { UiSfx.Play(UiSfx.Key, 0.9f); LookUpIdentity(); }
            else if (keyboard.f2Key.wasPressedThisFrame)
            { UiSfx.Play(UiSfx.Key, 0.9f); ConfirmIdentity(); }
        }

        public void Open()
        {
            ResolveReferences();
            if (dayCycle == null || !dayCycle.CurrentIdentityRequired)
                return;

            restorePlayerInput = playerController == null || playerController.InputEnabled;
            if (playerController != null)
                playerController.SetInputEnabled(false);
            gameObject.SetActive(true);
            lookupError = string.Empty;
            lookupInProgress = false;
            Refresh();
        }

        public void Close()
        {
            RestorePlayerInput();
            gameObject.SetActive(false);
        }

        public void Refresh()
        {
            ResolveReferences();
            string displayName = dayCycle != null && !string.IsNullOrWhiteSpace(dayCycle.CurrentCustomerDisplayName)
                ? dayCycle.CurrentCustomerDisplayName
                : "조회 대상 없음";
            bool verified = dayCycle != null && dayCycle.CurrentIdentityVerified;
            bool matched = dayCycle != null && dayCycle.CurrentIdentityMatches;
            int panelDay = dayCycle != null && dayCycle.IsDayThreeActive ? 3 : dayCycle != null && dayCycle.IsDayTwoActive ? 2 : 1;
            Day2RequestDefinition package = dayCycle != null && dayCycle.IsPackageDayActive
                ? dayCycle.CurrentPackageRequest?.Definition : null;
            if (package != null)
            {
                if (package.CustomerId == "drunk_driver")
                    displayName = CustomerNames.DrunkDriver;
                else if (CustomerDialogueCatalog.TryGet(panelDay, package.CustomerId, out CustomerDialogueScenario scenario))
                    displayName = scenario.SpeakerName;
            }

            dayText ??= FindLabel("Day");
            workText ??= FindLabel("Work");
            itemText ??= FindLabel("Item");
            if (dayText != null)
                dayText.text = $"DAY {panelDay:00}";
            if (workText != null)
                workText.text = package == null ? "업무 유형: 편지 발송" :
                    $"업무 유형: 택배 {(package.RequestType == MailRequestType.Dispatch ? "발송" : "수령")}";
            if (itemText != null)
                itemText.text = package == null ? "접수 물품: 편지 1통" :
                    $"{(package.RequestType == MailRequestType.Dispatch ? "발송" : "수령")} 물품: {Day2Labels.GetItemList(package.RequestedItems)}  |  편지 처리: 필요";

            termDay = panelDay;
            termName = displayName;
            termWork = package == null ? "편지 발송" : $"택배 {(package.RequestType == MailRequestType.Dispatch ? "발송" : "수령")}";
            termItem = package == null ? "편지 1통" : $"{Day2Labels.GetItemList(package.RequestedItems)} + 편지";
            if (customerNameText != null)
                customerNameText.text = $"현재 민원인: {displayName}";
            if (statusText != null)
            {
                statusText.text = verified ? "신원 확인 완료" :
                    !string.IsNullOrEmpty(lookupError) ? $"조회 오류: {lookupError}" :
                    lookupInProgress ? "정보 조회 중" :
                    matched ? "정보 일치. 접수 승인을 누르세요." : "확인 대기. 정보를 조회하세요.";
                statusText.color = verified || matched
                    ? new Color(0.34f, 0.66f, 0.43f, 1f)
                    : new Color(0.95f, 0.91f, 0.82f, 1f);
            }
            if (lookupButton != null)
                lookupButton.interactable = dayCycle != null && dayCycle.CanUseCurrentIdentityMonitor && !verified;
            if (confirmButton != null)
                confirmButton.interactable = dayCycle != null && dayCycle.CurrentIdentityRequired && matched;
        }

        public void LookUpIdentity()
        {
            lookupError = string.Empty;
            lookupInProgress = true;
            Refresh();
            string message = "조회를 완료할 수 없습니다.";
            if (dayCycle == null || !dayCycle.LookUpCurrentIdentity(out message))
                lookupError = message;
            lookupInProgress = false;
            Refresh();
        }

        public void ConfirmIdentity()
        {
            if (dayCycle != null && dayCycle.CurrentIdentityRequired && dayCycle.CurrentIdentityMatches && dayCycle.ConfirmCurrentIdentity())
            {
                Refresh();
                closeAt = Time.unscaledTime + 0.9f;   // 승인되면 잠깐 보여주고 창 닫힘
            }
        }

        private static readonly Color Phosphor = new(0.55f, 0.95f, 0.62f, 1f);
        private static readonly Color PhosphorDim = new(0.35f, 0.62f, 0.42f, 1f);
        private static readonly Color Amber = new(0.98f, 0.72f, 0.25f, 1f);
        private static readonly Color AlertRed = new(0.98f, 0.38f, 0.32f, 1f);

        private void OnGUI()
        {
            if (!IsOpen) return;
            PaperUI.Begin();
            float S = PaperUI.S;
            GUI.depth = -40;
            PaperUI.Dim(0.55f);

            // 모니터 몸체
            Rect body = PaperUI.R(330, 46, 808, 660);
            PaperUI.Fill(new Rect(body.x + 10f * S, body.y + 16f * S, body.width, body.height), new Color(0f, 0f, 0f, 0.45f));
            PaperUI.Fill(body, new Color(0.62f, 0.6f, 0.55f, 1f));
            PaperUI.Fill(new Rect(body.x, body.y, body.width, 8f * S), new Color(0.74f, 0.72f, 0.66f, 1f));
            PaperUI.Fill(new Rect(body.x, body.yMax - 10f * S, body.width, 10f * S), new Color(0.48f, 0.46f, 0.42f, 1f));
            PaperUI.Worn(body);
            Rect bezel = PaperUI.R(372, 88, 724, 542);
            PaperUI.Fill(bezel, new Color(0.12f, 0.12f, 0.11f, 1f));
            Rect scr = PaperUI.R(380, 96, 708, 526);
            PaperUI.Fill(scr, new Color(0.035f, 0.1f, 0.07f, 1f));
            PaperUI.Image(scr, "vignette", new Color(1f, 1f, 1f, 0.9f));
            PaperUI.Text(PaperUI.R(372, 662, 300, 22), PaperUI.Spaced("DLPO - MODEL 87"), PaperUI.MonoFont, 12f, new Color(0.42f, 0.4f, 0.36f, 1f));
            PaperUI.Image(PaperUI.R(1072, 664, 14, 14), "circle", new Color(0.3f, 0.95f, 0.45f, 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 3f)));

            Rect T(float x, float y, float w, float h) => PaperUI.R(x, y, w, h);
            PaperUI.Text(T(424, 124, 300, 22), "DLPO-TERMINAL v1.0", PaperUI.MonoFont, 13f, PhosphorDim);
            PaperUI.Text(T(744, 124, 300, 22), "C:\\민원\\신원확인", PaperUI.SerifR, 13f, PhosphorDim, TextAnchor.MiddleRight);
            PaperUI.Text(T(380, 166, 708, 56), "DEAD LETTER 신원 확인", PaperUI.Serif, 34f, Phosphor, TextAnchor.MiddleCenter);
            PaperUI.Text(T(380, 218, 708, 28), PaperUI.Spaced($"- DAY {termDay:00} -"), PaperUI.MonoFont, 17f, Amber, TextAnchor.MiddleCenter);

            // (v135) 증명사진을 모니터 화면 안 왼쪽에, 민원인 정보는 그 오른쪽에
            Rect photoRect = T(420, 262, 128, 162);
            Rect box = T(566, 266, 486, 154);
            PaperUI.Frame(box, new Color(Phosphor.r, Phosphor.g, Phosphor.b, 0.6f), 1.5f);
            string[] keys = { "현재 민원인", "업무 유형", "접수 물품" };
            string[] vals = { termName, termWork, termItem };
            for (int i = 0; i < 3; i++)
            {
                PaperUI.Text(T(584, 286 + i * 40, 130, 34), keys[i], PaperUI.SerifR, 19f, PhosphorDim);
                PaperUI.Text(T(714, 286 + i * 40, 330, 34), ": " + vals[i], PaperUI.SerifR, 19f, Phosphor);
            }

            // 상태 (대기 = 주황 / 완료·일치 = 초록 / 불일치 = 빨강) + 깜빡이는 커서
            bool verified = dayCycle != null && dayCycle.CurrentIdentityVerified;
            bool matched = dayCycle != null && dayCycle.CurrentIdentityMatches;
            string status; Color sc;
            if (verified) { status = "신원 확인 완료. 접수 승인되었습니다."; sc = Phosphor; }
            else if (!string.IsNullOrEmpty(lookupError)) { status = "불일치. " + lookupError; sc = AlertRed; }
            else if (lookupInProgress) { status = "정보 조회 중…"; sc = Amber; }
            else if (matched) { status = "정보 일치. [F2] 접수 승인을 누르세요."; sc = Phosphor; }
            else { status = "확인 대기. 정보를 조회하세요."; sc = Amber; }
            Rect st = T(420, 440, 640, 34);
            PaperUI.Text(st, "▶ " + status, PaperUI.SerifR, 18f, sc, TextAnchor.MiddleLeft, 0f, true);
            float sw = Mathf.Min(PaperUI.Measure("▶ " + status, PaperUI.SerifR, 18f).x, st.width);
            if (Time.unscaledTime % 1f < 0.55f)
                PaperUI.Fill(new Rect(st.x + sw + 6f * S, st.y + 7f * S, 10f * S, 20f * S), sc);

            // 버튼 3개
            bool canLookup = dayCycle != null && dayCycle.CanUseCurrentIdentityMonitor && !verified;
            bool canConfirm = dayCycle != null && dayCycle.CurrentIdentityRequired && matched;
            if (TermButton(T(506, 550, 120, 46), "[F1] 조회", Phosphor, canLookup, true, S)) LookUpIdentity();
            if (TermButton(T(648, 550, 158, 46), "[F2] 접수 승인", Phosphor, canConfirm, false, S)) ConfirmIdentity();
            if (TermButton(T(828, 550, 132, 46), "[ESC] 닫기", AlertRed, true, false, S)) { Close(); return; }

            // 화면 줄무늬 (CRT)
            for (float y = scr.y; y < scr.yMax; y += 3f * S)
                PaperUI.Fill(new Rect(scr.x, y, scr.width, 1f * S), new Color(0f, 0f, 0f, 0.18f));
            // (v143) 증명사진은 줄무늬 위에 그려서 얼굴(눈코입)이 줄무늬에 묻히지 않게
            DrawIdPhoto(photoRect, S);

            PaperScreens.Corner("08 - IDENTITY CHECK");
        }

        /// <summary>(v135) 모니터 화면 안의 증명사진 (1·2·3일차 모두 1일차 모습). 화면 색에 맞춰 살짝 초록빛</summary>
        private void DrawIdPhoto(Rect pic, float S)
        {
            string id = dayCycle != null ? dayCycle.CurrentCustomerId : null;
            Texture photo = IdentityPortrait.Get(id);
            if (photo == null && !string.IsNullOrEmpty(id)) IdentityPortrait.Request(this, id);
            PaperUI.Fill(pic, new Color(0.02f, 0.06f, 0.04f, 1f));
            if (photo != null)
            {
                Color old = GUI.color;
                GUI.color = new Color(0.9f, 1f, 0.92f, 1f);   // (v143) 초록빛 약하게 (눈코입이 묻히지 않게)
                GUI.DrawTexture(pic, photo, ScaleMode.ScaleAndCrop, true);
                GUI.color = old;
            }
            else
                PaperUI.Text(pic, "사진 불러오는 중", PaperUI.SerifR, 14f, PhosphorDim, TextAnchor.MiddleCenter);
            PaperUI.Frame(pic, new Color(Phosphor.r, Phosphor.g, Phosphor.b, 0.6f), 1.5f);
        }

        private static string MemoText(int day) => day switch
        {
            1 => "조회 후 이름과 얼굴이\n다르면 <color=#B8231F>승인하지 말 것.</color>",
            2 => "등록된 업무·물품이 다르면\n<color=#B8231F>승인하지 말 것.</color>",
            _ => "얼굴이 안 보이는 민원인도\n<color=#B8231F>절차대로 조회할 것.</color>"
        };

        private static bool TermButton(Rect r, string label, Color c, bool enabled, bool filled, float S)
        {
            bool hover = enabled && PaperUI.Hover(r);
            Color col = enabled ? c : new Color(c.r * 0.45f, c.g * 0.45f, c.b * 0.45f, 0.8f);
            if (enabled && (filled || hover))
            {
                PaperUI.Fill(r, new Color(col.r, col.g, col.b, hover ? 1f : 0.85f));
                PaperUI.Text(r, label, PaperUI.Serif, 18f, new Color(0.03f, 0.1f, 0.06f, 1f), TextAnchor.MiddleCenter);
            }
            else
            {
                PaperUI.Frame(r, col, 2f);
                PaperUI.Text(r, label, PaperUI.Serif, 18f, col, TextAnchor.MiddleCenter);
            }
            // (v155) 컴퓨터 화면이라 종이 소리 대신 '삑' 전자음
            if (enabled && PaperUI.Click(r, false)) { UiSfx.Play(UiSfx.Key, 0.9f); return true; }
            return false;
        }

        private TextMeshProUGUI FindLabel(string labelName)
        {
            foreach (TextMeshProUGUI label in GetComponentsInChildren<TextMeshProUGUI>(true))
                if (label.name == labelName)
                    return label;
            return null;
        }

        private void ResolveReferences()
        {
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
            playerController ??= FindAnyObjectByType<FirstPersonController>();
            EnsureEventSystem();
        }

        private void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null)
                return;

            GameObject eventSystem = new("Identity Monitor EventSystem", typeof(EventSystem),
                typeof(InputSystemUIInputModule));
            eventSystem.transform.SetParent(transform, false);
        }

        private void RestorePlayerInput()
        {
            if (playerController != null && restorePlayerInput)
                playerController.SetInputEnabled(true);
            restorePlayerInput = false;
        }
    }
}
