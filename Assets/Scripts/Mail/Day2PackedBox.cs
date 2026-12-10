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
                if (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame)
                    DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Flip);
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
                ToggleWithSound(PanelStamps[i]);
            }
        }

        private void OnGUI()
        {
            if (!panelOpen || dayCycle == null)
                return;
            // UI 시안 09 — 나무 받침 위 '박스 도장' 6종 (숫자 키로 찍기)
            DeadLetter.UI.PaperUI.Begin();
            float S = DeadLetter.UI.PaperUI.S;
            GUI.depth = -30;
            Color cream = new(0.92f, 0.88f, 0.8f, 1f);
            Color ink = DeadLetter.UI.PaperUI.Ink, red = DeadLetter.UI.PaperUI.StampRed;

            // (v129) 박스 도장 창 ↔ 분류 전표 창 위치·크기 바꿈: 도장 창이 화면 가운데에 크게
            //        (원래 왼쪽 위 작은 창을 그대로 그리되, 화면 가운데 큰 자리로 확대·이동)
            Matrix4x4 swapM = GUI.matrix;
            {
                Rect from = DeadLetter.UI.PaperUI.TL(116, 150, 548, 688);        // 원래 자리 (아래 안내 글씨까지)
                Rect to = DeadLetter.UI.PaperUI.R(536, 116, 846, 888);            // 원래 분류 전표 자리
                float k = Mathf.Min(to.width / from.width, to.height / from.height);
                Vector2 off = new(to.center.x - from.center.x * k, to.y - from.y * k);
                GUI.matrix = Matrix4x4.TRS(new Vector3(off.x, off.y, 0f), Quaternion.identity, new Vector3(k, k, 1f)) * swapM;
            }
            Rect board = DeadLetter.UI.PaperUI.TL(116, 150, 548, 640);
            // (v145) 나뭇결 제거 (작업 도구 판과 같은 무늬 없는 어두운 갈색 판)
            DeadLetter.UI.PaperUI.Fill(new Rect(board.x + 8f * S, board.y + 16f * S, board.width, board.height), new Color(0f, 0f, 0f, 0.35f));
            DeadLetter.UI.PaperUI.Fill(board, new Color(0.17f, 0.13f, 0.1f, 1f));
            DeadLetter.UI.PaperUI.Frame(board, new Color(0.32f, 0.26f, 0.2f, 1f), 2f);
            Rect B(float lx, float ly, float w, float h) => new(board.x + lx * S, board.y + ly * S, w * S, h * S);
            DeadLetter.UI.PaperUI.Text(B(30, 26, 300, 50), "박스 도장", DeadLetter.UI.PaperUI.Serif, 34f, cream);
            DeadLetter.UI.PaperUI.Text(B(30, 72, 400, 20), DeadLetter.UI.PaperUI.Spaced("BOX STAMP RACK") + "  ·  숫자 키로 찍기", DeadLetter.UI.PaperUI.SerifR, 13f, new Color(cream.r, cream.g, cream.b, 0.7f));
            Rect close = B(482, 28, 36, 36);
            DeadLetter.UI.PaperUI.Frame(close, cream, 2.5f);
            DeadLetter.UI.PaperUI.Text(close, "×", DeadLetter.UI.PaperUI.Serif, 26f, cream, TextAnchor.MiddleCenter);

            Rect sheet = B(30, 102, 490, 408);
            DeadLetter.UI.PaperUI.Image(sheet, "paper_gray", Color.white);
            LetterStamp applied = dayCycle.CurrentPackageRequest?.AppliedBoxPictograms ?? LetterStamp.None;
            LetterStamp required = dayCycle.CurrentPackageRequest?.Definition.RequiredPictograms ?? LetterStamp.None;
            string[] names = { "불", "물", "전기", "충격", "약", "술" };
            string[] icons = { "icon_fire", "icon_water", "icon_elec", "icon_shock", "icon_med", "icon_alcohol" };
            Color[] colors =
            {
                new(0.72f, 0.12f, 0.1f), new(0.1f, 0.35f, 0.55f), new(0.78f, 0.5f, 0.05f),
                new(0.13f, 0.27f, 0.62f), new(0.12f, 0.4f, 0.18f), new(0.5f, 0.2f, 0.45f)
            };
            float rowH = 66f;
            for (int i = 0; i < PanelStamps.Length; i++)
            {
                // (v128) QA: 도장을 찍을 때 '필수' 표시를 빼서, 분류 전표를 직접 보고 맞추게 함
                bool need = false && (required & PanelStamps[i]) != 0;
                bool on = (applied & PanelStamps[i]) == PanelStamps[i];
                float a = need || on ? 1f : 0.4f;   // 필수 행은 또렷하게, 나머지는 흐리게
                float ry = 102f + 4f + i * rowH;
                if (need) DeadLetter.UI.PaperUI.Fill(B(30, ry - 2, 490, rowH - 2), new Color(0.78f, 0.35f, 0.3f, 0.12f));
                Rect key = B(50, ry + 18, 46, 26);
                DeadLetter.UI.PaperUI.Frame(key, new Color(ink.r, ink.g, ink.b, a), 1.8f);
                DeadLetter.UI.PaperUI.Text(key, (i + 1).ToString(), DeadLetter.UI.PaperUI.MonoBold, 15f, new Color(ink.r, ink.g, ink.b, a), TextAnchor.MiddleCenter);
                Texture2D art = LetterWorkstation.FindStampTexture(PanelStamps[i]);
                Rect ic = B(108, ry + 12, 36, 36);
                if (art != null)
                {
                    Color pc = GUI.color; GUI.color = new Color(1f, 1f, 1f, a);
                    GUI.DrawTexture(ic, art, ScaleMode.ScaleToFit, true);
                    GUI.color = pc;
                }
                else
                    DeadLetter.UI.PaperUI.Image(ic, icons[i], new Color(colors[i].r, colors[i].g, colors[i].b, a), 0f, ScaleMode.ScaleToFit);
                DeadLetter.UI.PaperUI.Text(B(156, ry + 8, 200, 46), names[i], need ? DeadLetter.UI.PaperUI.Serif : DeadLetter.UI.PaperUI.SerifR, 25f, new Color(ink.r, ink.g, ink.b, a));
                if (need)
                {
                    Rect tag = B(382, ry + 20, 38, 22);
                    DeadLetter.UI.PaperUI.Frame(tag, red, 1.8f);
                    DeadLetter.UI.PaperUI.Text(tag, "필수", DeadLetter.UI.PaperUI.Serif, 12f, red, TextAnchor.MiddleCenter);
                }
                Rect mark = B(432, ry + 8, 46, 46);
                if (on)
                    DeadLetter.UI.PaperUI.StampRound(mark, "찍음", null, need ? red : new Color(0.4f, 0.38f, 0.35f, 1f), 13f, -10f, false);
                else
                    DeadLetter.UI.PaperUI.Image(mark, "ring_dashed", need ? new Color(red.r, red.g, red.b, 0.85f) : new Color(ink.r, ink.g, ink.b, 0.3f));
                if (i < PanelStamps.Length - 1)
                    DeadLetter.UI.PaperUI.Fill(B(50, ry + rowH - 4, 450, need ? 2.5f : 1.2f), new Color(ink.r, ink.g, ink.b, need ? 0.85f : 0.35f));
            }
            DeadLetter.UI.PaperUI.Text(B(30, 528, 490, 24), "· 같은 숫자를 다시 누르면 도장이 지워집니다.", DeadLetter.UI.PaperUI.SerifR, 15f, cream);
            DeadLetter.UI.PaperUI.Text(B(30, 554, 490, 24), "· 분류 전표를 보고 맞는 도장만 찍으십시오.", DeadLetter.UI.PaperUI.SerifR, 15f, cream);

            Color hint = new(0.8f, 0.77f, 0.7f, 0.9f);
            DeadLetter.UI.PaperUI.KeyHint(DeadLetter.UI.PaperUI.TL(116, 808, 40, 30), "1-6", "도장 찍기", hint);
            DeadLetter.UI.PaperUI.KeyHint(DeadLetter.UI.PaperUI.TL(276, 808, 100, 30), "우클릭 / ESC", "닫기", hint);
            GUI.matrix = swapM;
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
                ToggleWithSound(selected);
                Day2BoxStampSelection.Clear();
                return;
            }
            // 도장을 하나씩 집어 오지 않아도 되게: 박스를 누르면 도장 고르기 창을 열고 닫음
            panelOpen = !panelOpen;
            DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Flip);
            viewer = interactor != null ? interactor.transform : null;
            Day2BoxStampSelection.Clear();
        }

        /// <summary>박스 도장 고르기(우표 뜯는 소리) → 찍히면 '쾅', 지우면 소리 없음</summary>
        private void ToggleWithSound(LetterStamp stamp)
        {
            DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Tear);
            bool before = dayCycle.CurrentPackageRequest != null && (dayCycle.CurrentPackageRequest.AppliedBoxPictograms & stamp) == stamp;
            if (dayCycle.TryToggleBoxPictogram(stamp))
            {
                if (!before) DeadLetter.UI.UiSfx.PlayDelayed(DeadLetter.UI.UiSfx.Thunk, 0.12f);
                Refresh();
            }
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
                ? "택배를 들었습니다. [발송] 편지를 우편함에 넣고 작업실 컨베이어 벨트로 보내세요."
                : "택배를 들었습니다. [수령] 편지를 처리한 뒤 창구 민원인에게 직접 전달하세요.";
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
