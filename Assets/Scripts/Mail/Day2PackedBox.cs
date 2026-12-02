using DeadLetter.Interaction;
using UnityEngine;

namespace DeadLetter.Mail
{
    public sealed class Day2PackedBox : MonoBehaviour, IInteractable, IConditionalInteractable, IInteractionPromptProvider
    {
        [SerializeField] private DayCycleManager dayCycle;
        [SerializeField] private GameObject fireMark;
        [SerializeField] private GameObject waterMark;
        [SerializeField] private GameObject electricityMark;
        [SerializeField] private GameObject shockMark;
        [SerializeField] private GameObject medicineMark;
        [SerializeField] private GameObject alcoholMark;

        private Renderer[] renderers;
        private Collider[] colliders;

        public string GetInteractionPrompt(GameObject interactor)
        {
            // 컨베이어로 보내는 박스인지 바로 알 수 있게 앞에 구분 표시
            string kind = dayCycle?.CurrentPackageRequest == null ? string.Empty
                : dayCycle.CurrentPackageRequest.Definition.RequestType == MailRequestType.Dispatch
                    ? "[발송 박스·컨베이어] "
                    : "[수령 박스·민원인 전달] ";
            LetterStamp selected = Day2BoxStampSelection.Selected;
            if (selected != LetterStamp.None)
            {
                bool applied = dayCycle?.CurrentPackageRequest != null &&
                               (dayCycle.CurrentPackageRequest.AppliedBoxPictograms & selected) == selected;
                return kind + $"{Day2Labels.GetStampLabel(selected)} 도장 {(applied ? "제거" : "날인")}";
            }
            return kind + (panelOpen ? "도장 창 닫기" : "박스 도장 찍기 (도장 고르기)");
        }

        // ── 박스 도장 고르기 창: 박스를 우클릭하면 열리고 숫자 키로 찍기/지우기 ──
        private static readonly LetterStamp[] PanelStamps =
        {
            LetterStamp.Fire, LetterStamp.Water, LetterStamp.Electricity,
            LetterStamp.Shock, LetterStamp.Medicine, LetterStamp.Alcohol
        };
        private bool panelOpen;
        /// <summary>도장 고르기 창이 열려 있는지 (ESC 메뉴가 같이 열리지 않게)</summary>
        public static bool AnyPanelOpen { get; private set; }
        private void LateUpdate() => AnyPanelOpen = panelOpen;
        private Transform viewer;
        private GUIStyle panelTitle, panelLine;

        private void Update()
        {
            // 같은 프레임의 '도장을 찍었습니다' 알림 다음에 보이도록 한 프레임 늦게 알림
            if (pendingCarryMessage != null && dayCycle != null)
            {
                dayCycle.Announce(pendingCarryMessage);
                pendingCarryMessage = null;
            }
            if (!panelOpen)
                return;
            if (!IsPackageVisible() || viewer == null ||
                Vector3.Distance(viewer.position, transform.position) > 4f ||
                UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                panelOpen = false;
                return;
            }
            UnityEngine.InputSystem.Keyboard kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null || dayCycle == null)
                return;
            UnityEngine.InputSystem.Controls.KeyControl[] keys =
                { kb.digit1Key, kb.digit2Key, kb.digit3Key, kb.digit4Key, kb.digit5Key, kb.digit6Key };
            UnityEngine.InputSystem.Controls.KeyControl[] pad =
                { kb.numpad1Key, kb.numpad2Key, kb.numpad3Key, kb.numpad4Key, kb.numpad5Key, kb.numpad6Key };
            for (int i = 0; i < PanelStamps.Length; i++)
            {
                if (!keys[i].wasPressedThisFrame && !pad[i].wasPressedThisFrame) continue;
                if (dayCycle.TryToggleBoxPictogram(PanelStamps[i]))
                    Refresh();
            }
        }

        private void OnGUI()
        {
            if (!panelOpen || dayCycle == null)
                return;
            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1920f, Screen.height / 1080f), 0.75f, 1.3f);
            panelTitle ??= new GUIStyle(GUI.skin.label) { font = KoreanGuiFont.Get(), fontStyle = FontStyle.Bold, wordWrap = true };
            panelLine ??= new GUIStyle(GUI.skin.label) { font = KoreanGuiFont.Get(), alignment = TextAnchor.MiddleLeft };
            panelTitle.fontSize = Mathf.RoundToInt(19f * scale);
            panelLine.fontSize = Mathf.RoundToInt(18f * scale);
            panelTitle.normal.textColor = new Color(0.96f, 0.92f, 0.84f, 1f);

            float w = 420f * scale, lineH = 30f * scale, pad = 16f * scale;
            const string title = "박스 도장 — 숫자 키로 찍기\n다시 누르면 지우기 · 분류 전표의 필수 도장만";
            float titleH = panelTitle.CalcHeight(new GUIContent(title), w - pad * 2f) + 6f * scale;   // 글씨가 잘리지 않게 실제 높이로
            float h = pad * 2f + titleH + lineH * PanelStamps.Length + lineH;
            // 화면 왼쪽: 위쪽은 분류 전표 자리, 그 아래에 (대사창·조준점과 겹치지 않게)
            Rect r = new(28f * scale, Mathf.Min(Screen.height * 0.43f, Screen.height - h - 250f * scale), w, h);
            Color prev = GUI.color;
            GUI.color = new Color(0.03f, 0.025f, 0.03f, 0.92f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = new Color(0.92f, 0.28f, 0.08f, 1f);
            GUI.DrawTexture(new Rect(r.x, r.y, 4f * scale, r.height), Texture2D.whiteTexture);
            GUI.color = prev;

            float x = r.x + pad, y = r.y + pad;
            GUI.Label(new Rect(x, y, w - pad * 2f, titleH), title, panelTitle);
            y += titleH;
            LetterStamp applied = dayCycle.CurrentPackageRequest?.AppliedBoxPictograms ?? LetterStamp.None;
            for (int i = 0; i < PanelStamps.Length; i++)
            {
                bool on = (applied & PanelStamps[i]) == PanelStamps[i];
                panelLine.normal.textColor = on ? new Color(0.45f, 0.88f, 0.48f, 1f) : new Color(0.85f, 0.82f, 0.76f, 1f);
                GUI.Label(new Rect(x, y, w - pad * 2f, lineH), $"[{i + 1}]  {(on ? "■" : "□")}  {Day2Labels.GetStampLabel(PanelStamps[i])}{(on ? "  (찍힘)" : "")}", panelLine);
                y += lineH;
            }
            panelLine.normal.textColor = new Color(0.7f, 0.66f, 0.6f, 1f);
            GUI.Label(new Rect(x, y, w - pad * 2f, lineH), "[우클릭 / ESC] 닫기", panelLine);
        }

        private void Awake()
        {
            renderers = GetComponentsInChildren<Renderer>(true);
            colliders = GetComponentsInChildren<Collider>(true);
            ResolveManager();
        }

        private void OnEnable()
        {
            ResolveManager();
            if (dayCycle != null)
                dayCycle.PackageStateChanged += Refresh;
            Refresh();
        }

        private void OnDisable()
        {
            if (dayCycle != null)
                dayCycle.PackageStateChanged -= Refresh;
            panelOpen = false;
            AnyPanelOpen = false;
        }

        public bool CanInteract(GameObject interactor)
        {
            return IsPackageVisible() && dayCycle != null;
        }

        public void Interact(GameObject interactor)
        {
            // 작업대에서 도장을 집어 왔으면 그 도장을 바로 찍음 (예전 방식)
            LetterStamp selected = Day2BoxStampSelection.Selected;
            if (selected != LetterStamp.None && dayCycle != null)
            {
                if (dayCycle.TryToggleBoxPictogram(selected))
                    Refresh();
                Day2BoxStampSelection.Clear();
                return;
            }
            // 도장을 하나씩 집어 오지 않아도 되게: 박스를 누르면 도장 고르기 창을 열고 닫음
            panelOpen = !panelOpen;
            viewer = interactor != null ? interactor.transform : null;
            Day2BoxStampSelection.Clear();
        }

        public void ConfigureMarks(
            GameObject fire,
            GameObject water,
            GameObject electricity,
            GameObject shock,
            GameObject medicine,
            GameObject alcohol)
        {
            fireMark = fire;
            waterMark = water;
            electricityMark = electricity;
            shockMark = shock;
            medicineMark = medicine;
            alcoholMark = alcohol;
        }

        private void ResolveManager()
        {
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
        }

        private bool IsPackageVisible()
        {
            Day2RequestRuntimeState state = dayCycle != null ? dayCycle.CurrentPackageRequest : null;
            // 필수 도장을 다 찍으면 플레이어가 택배를 들고 감 → 포장대 위에서 사라짐
            return state != null && state.Packed && !state.HasOnlyRequiredBoxPictograms && !state.ConveyorDispatched &&
                   !state.DeliveredToCustomer && !state.Completed;
        }

        private string lastCarriedRequestId = string.Empty;
        private string pendingCarryMessage;

        private void CheckCarried()
        {
            Day2RequestRuntimeState state = dayCycle != null ? dayCycle.CurrentPackageRequest : null;
            bool carried = state != null && state.Packed && state.HasOnlyRequiredBoxPictograms && !state.ConveyorDispatched &&
                           !state.DeliveredToCustomer && !state.Completed;
            if (!carried || state.Definition.RequestId == lastCarriedRequestId)
                return;
            lastCarriedRequestId = state.Definition.RequestId;
            panelOpen = false;
            pendingCarryMessage = state.Definition.RequestType == MailRequestType.Dispatch
                ? "택배를 들었습니다 — [발송] 편지를 우편함에 넣고 작업실 컨베이어 벨트로 보내세요."
                : "택배를 들었습니다 — [수령] 편지를 처리한 뒤 창구 민원인에게 직접 전달하세요.";
        }

        private void Refresh()
        {
            CheckCarried();
            bool visible = IsPackageVisible();
            renderers ??= GetComponentsInChildren<Renderer>(true);
            colliders ??= GetComponentsInChildren<Collider>(true);
            foreach (Renderer target in renderers)
                target.enabled = visible;
            foreach (Collider target in colliders)
                target.enabled = visible;

            LetterStamp marks = dayCycle?.CurrentPackageRequest?.AppliedBoxPictograms ?? LetterStamp.None;
            SetMark(fireMark, visible && Has(marks, LetterStamp.Fire));
            SetMark(waterMark, visible && Has(marks, LetterStamp.Water));
            SetMark(electricityMark, visible && Has(marks, LetterStamp.Electricity));
            SetMark(shockMark, visible && Has(marks, LetterStamp.Shock));
            SetMark(medicineMark, visible && Has(marks, LetterStamp.Medicine));
            SetMark(alcoholMark, visible && Has(marks, LetterStamp.Alcohol));
        }

        private static bool Has(LetterStamp value, LetterStamp target) => (value & target) == target;

        private static void SetMark(GameObject target, bool active)
        {
            if (target != null)
                target.SetActive(active);
        }
    }
}
