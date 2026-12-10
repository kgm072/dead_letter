using System.Collections.Generic;
using DeadLetter.Characters;
using DeadLetter.Interaction;
using DeadLetter.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadLetter.Mail
{
    public sealed class TestCustomerNPC : MonoBehaviour, IInteractable, IConditionalInteractable,
        IInteractionPromptProvider, IInteractionRaycastPassthrough, IInteractableThroughObstacles,
        ILongReachInteractable
    {
        private enum CustomerState
        {
            Inactive,
            Approaching,
            WaitingForLetter,
            WaitingForDispatch,
            Departing
        }

        private enum DialoguePhase
        {
            None,
            Opening,
            Completion,
            CompletionPreview
        }

        [SerializeField] private LetterTaskState taskState;
        [SerializeField] private HingedDoor entranceDoor;
        [SerializeField] private Transform[] waypoints;
        [Tooltip("The transform the customer should face after reaching the counter.")]
        [SerializeField] private Transform waitingLookTarget;
        [Tooltip("Yaw correction between the prefab/model forward axis and Unity's +Z forward axis.")]
        [SerializeField] private float modelForwardYawOffset = 180f;
        [SerializeField] private GameObject letterProp;
        [SerializeField, Min(0.1f)] private float moveSpeed = 1.45f;
        [SerializeField, Min(1f)] private float turnSpeed = 360f;
        [Tooltip("손님 ID별 캐릭터 모델. 비어 있으면 같은 오브젝트에서 찾는다.")]
        [SerializeField] private CustomerVisualSet visualSet;

        private CustomerState state = CustomerState.Inactive;
        private DayCycleManager dayCycle;
        private int waypointIndex;
        private bool openedEntrance;
        private string customerId;
        private string customerDisplayName;
        private string letterId;
        private LetterStamp requiredStamps;
        private string dialogue;
        private GUIStyle dialogueStyle;
        private GUIStyle speakerStyle;
        private GUIStyle choiceStyle;
        private CustomerDialogueScenario dialogueScenario;
        private readonly Queue<string> pendingDialogueLines = new();
        private CustomerDialogueChoice pendingChoice;
        private int choiceCursor;           // (v113) W/S 로 고르는 선택지
        private int choiceOpenedFrame = -10;
        private IReadOnlyList<string> pendingCommonLines;
        private DialoguePhase dialoguePhase;
        private bool waitingForChoice;
        private bool dialogueInputSuspended;
        private bool dialogueEventGateActive;
        private bool dialogueEntryPendingAfterGate;
        private string pendingSectionEventId = string.Empty;
        private bool pendingSectionEventAtStart;
        private FirstPersonController playerController;
        private bool openingPending;   // 도착했지만 아직 플레이어가 말을 걸지 않음
        private DialogueAudio dialogueAudio;

        public bool DialogueActive => dialoguePhase != DialoguePhase.None;
        public bool WaitingForDialogueChoice => waitingForChoice;
        public bool DialogueEventGateActive => dialogueEventGateActive;
        public string DialoguePhaseLabel => dialoguePhase.ToString();
        public event System.Action<string> DialogueEventReached;

        public string GetInteractionPrompt(GameObject interactor)
        {
            if (openingPending)
                return "대화하기";
            if (state != CustomerState.WaitingForDispatch)
                return "편지 받기";

            return dayCycle?.CurrentPackageRequest?.Definition.RequestType == MailRequestType.Receive
                ? "포장 물품 전달"
                : "발송 결과 알리기";
        }

        // 창구 자리에서 손님 쪽을 바라보면 바로 말을 걸 수 있게
        public bool AllowsLongReach => state == CustomerState.WaitingForLetter || state == CustomerState.WaitingForDispatch;
        public Vector3 AimPoint => transform.position + Vector3.up * 1.25f;
        public float AimRadius => 0.4f;

        /// <summary>
        /// 시스템 안내 메시지의 화면 y 위치: 대사창이 차지하는 아래쪽 영역(선택지 포함 최대 크기) 바로 위.
        /// 대사창이 떠 있든 아니든 항상 같은 자리라서 대사에 가려지지 않는다.
        /// </summary>
        public static float MessageY(float messageHeight)
        {
            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1920f, Screen.height / 1080f), 0.75f, 1.15f);
            return Screen.height - (196f + 42f) * scale - messageHeight - 14f * scale;
        }

        /// <summary>지금 화면에 대사창이 떠 있는 손님이 있는지 (알림창 위치 조정용)</summary>
        public static bool AnyDialogueShowing { get; private set; }
        private void LateUpdate()
        {
            if (DialogueActive) AnyDialogueShowing = true;
        }
        private void OnDisable()
        {
            AnyDialogueShowing = false;
        }

        public bool AllowsInteractionRaycastPassthrough(MonoBehaviour target)
        {
            return target is Day2WorldItem item && item.IsPresentedByCustomer;
        }

        private void Awake()
        {
            dialogueAudio = gameObject.AddComponent<DialogueAudio>();
            HideUntilNextCustomer();
        }

        private void Update()
        {
            if (DialogueActive)
            {
                HandleDialogueInput();
                return;
            }

            if (state != CustomerState.Approaching && state != CustomerState.Departing)
                return;

            MoveAlongRoute();
        }

        public void BeginCustomer(string id, string displayName, string newLetterId, LetterStamp stamps, DayCycleManager manager)
        {
            customerId = id;
            customerDisplayName = displayName;
            letterId = newLetterId;
            requiredStamps = stamps;
            dayCycle = manager;
            state = CustomerState.Approaching;
            waypointIndex = 0;
            openedEntrance = false;
            dialogue = string.Empty;
            openingPending = false;
            dialogueScenario = CustomerDialogueCatalog.TryGet(taskState != null ? taskState.CurrentDay : 1, id, out CustomerDialogueScenario scenario)
                ? scenario
                : null;
            ResetDialogueRuntime();
            if (waypoints != null && waypoints.Length > 0)
            {
                transform.position = waypoints[0].position + new Vector3(0f, 0f, -1.5f);
                FaceDirection(waypoints[0].position - transform.position, true);
            }
            if (letterProp != null)
                letterProp.SetActive(true);
            gameObject.SetActive(true);

            if (visualSet == null)
                visualSet = GetComponent<CustomerVisualSet>();
            if (visualSet != null)
            {
                visualSet.SetTalkingQuery(() => DialogueActive);
                // 편지는 오른손, 작은 물품은 왼손, 큰 물품(교복·안전모·장갑)은 두 손
                visualSet.SetHoldingQuery(() =>
                {
                    CarriedItems(out bool small, out bool big);
                    // (v144) 3일차 인형탈: 상자를 든 뒤부터 돌아갈 때까지 큰 물품처럼 두 손으로 듦
                    if (TryGetComponent(out Day3MascotBalloonSequence mascotBox) && mascotBox.HoldingBox) big = true;
                    bool letter = letterProp != null && letterProp.activeInHierarchy;
                    return (letter, small, big);
                });
                visualSet.Show(taskState != null ? taskState.CurrentDay : 1, id);
            }

            // 일차·손님별 편지 모델
            if (letterProp != null && letterProp.TryGetComponent(out DayLetterVisual letterVisual))
                letterVisual.Apply(taskState != null ? taskState.CurrentDay : 1, id);
        }

        public void HideUntilNextCustomer()
        {
            EndDialogueLock();
            openingPending = false;
            state = CustomerState.Inactive;
            dialogue = string.Empty;
            ResetDialogueRuntime();
            if (letterProp != null)
                letterProp.SetActive(false);
            gameObject.SetActive(false);
        }

        public bool CanInteract(GameObject interactor)
        {
            if (taskState == null)
                return false;

            if (DialogueActive)
                return false;
            if (openingPending)
                return true;

            return state == CustomerState.WaitingForLetter && !taskState.HasLetter &&
                   (dayCycle == null || dayCycle.CanAcceptCurrentLetter(customerId)) ||
                   state == CustomerState.WaitingForDispatch &&
                   (dayCycle != null
                       ? dayCycle.CanFinishCurrentCustomer(customerId, letterId)
                       : taskState.LetterMailed);
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor))
                return;

            // 대화는 플레이어가 말을 걸어서 시작
            if (openingPending)
            {
                openingPending = false;
                BeginDialogue(DialoguePhase.Opening, dialogueScenario?.Opening);
                return;
            }

            if (state == CustomerState.WaitingForLetter)
            {
                if (dayCycle != null && !dayCycle.CanAcceptCurrentLetter(customerId))
                    return;
                if (!taskState.TryReceiveLetter(letterId, customerId, customerDisplayName, requiredStamps))
                    return;

                state = CustomerState.WaitingForDispatch;
                dayCycle?.NotifyRequestAccepted(letterId);
                dialogue = string.Empty;
                if (letterProp != null)
                {
                    // 편지를 앞으로 내밀어 건넨 뒤 사라지게
                    if (visualSet != null && isActiveAndEnabled)
                    {
                        visualSet.PlayOffer();
                        StartCoroutine(HideLetterAfter(0.45f));
                    }
                    else
                        letterProp.SetActive(false);
                }
                return;
            }

            if (dayCycle != null && !dayCycle.TryFinishCurrentCustomer(customerId, letterId))
                return;
            if (visualSet != null)
                visualSet.PlayReceive(); // 물건을 받아 가는 동작

            BeginDialogue(DialoguePhase.Completion, dialogueScenario?.Completion);
        }

        private System.Collections.IEnumerator HideLetterAfter(float seconds)
        {
            yield return new WaitForSeconds(seconds);
            if (letterProp != null && state != CustomerState.WaitingForLetter)
                letterProp.SetActive(false);
        }

        private Day2WorldItem[] counterItems;

        private void CarriedItems(out bool small, out bool big)
        {
            small = big = false;
            counterItems ??= FindObjectsByType<Day2WorldItem>(FindObjectsInactive.Include);
            foreach (Day2WorldItem item in counterItems)
            {
                if (item == null || item.Source != Day2ItemSource.Counter || !item.IsPresentedByCustomer) continue;
                if (Day2WorldItem.IsBigItem(item.ItemType)) big = true; else small = true;
            }
        }

        private void MoveAlongRoute()
        {
            if (waypoints == null || waypoints.Length == 0)
                return;

            int clampedIndex = Mathf.Clamp(waypointIndex, 0, waypoints.Length - 1);
            Transform target = waypoints[clampedIndex];
            Vector3 targetPosition = target.position;
            targetPosition.y = transform.position.y;

            if (!openedEntrance && entranceDoor != null && Vector3.Distance(transform.position, entranceDoor.transform.position) < 2.4f)
            {
                entranceDoor.OpenFrom(gameObject);
                openedEntrance = true;
            }

            Vector3 direction = targetPosition - transform.position;
            if (direction.sqrMagnitude > 0.001f)
                FaceDirection(direction, false);

            transform.position = Vector3.MoveTowards(transform.position, targetPosition, moveSpeed * Time.deltaTime);
            bool pushed = PushOutOfWalls();
            if (pushed) pushedUntil = Time.time + 0.6f;
            float remain = Vector3.Distance(transform.position, targetPosition);
            // 벽에 밀려서 정확히 못 닿는 지점이면 가까이(35cm) 왔을 때 도착으로 침
            if (remain > 0.04f && !(Time.time < pushedUntil && remain < 0.35f))
                return;

            if (state == CustomerState.Approaching)
            {
                waypointIndex++;
                if (waypointIndex < waypoints.Length)
                    return;

                state = CustomerState.WaitingForLetter;
                FaceWaitingTarget();
                if (entranceDoor != null)
                    entranceDoor.CloseDoor();
                // 도착만 하고 기다림: 플레이어가 다가와 말을 걸면(우클릭) 대화 시작
                openingPending = true;
                return;
            }

            waypointIndex--;
            if (waypointIndex >= 0)
                return;

            if (entranceDoor != null)
                entranceDoor.CloseDoor();
            DayCycleManager manager = dayCycle;
            HideUntilNextCustomer();
            manager?.NotifyCustomerDeparted();
        }

        // ── 벽 관통 방지: 몸통 크기 캡슐로 벽·고정 물체와 겹치면 옆으로 밀어냄 ──
        private CapsuleCollider bodyProbe;
        private float pushedUntil;
        private readonly Collider[] overlapBuffer = new Collider[24];

        private bool PushOutOfWalls()
        {
            if (bodyProbe == null)
            {
                var g = new GameObject("Wall Probe (body)");
                g.transform.SetParent(transform, false);
                bodyProbe = g.AddComponent<CapsuleCollider>();
                bodyProbe.isTrigger = true;           // 다른 것과 부딪히지는 않고 겹침 계산에만 씀
                bodyProbe.radius = 0.22f;
                bodyProbe.height = 1.25f;
                bodyProbe.direction = 1;
                bodyProbe.center = new Vector3(0f, 0.98f, 0f);   // 발바닥(0) ~ 1.6m, 바닥·문턱은 안 닿게
            }
            Vector3 c = transform.TransformPoint(bodyProbe.center);
            float half = bodyProbe.height * 0.5f - bodyProbe.radius;
            int n = Physics.OverlapCapsuleNonAlloc(c + Vector3.up * half, c - Vector3.up * half, bodyProbe.radius,
                                                   overlapBuffer, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            Vector3 total = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                Collider other = overlapBuffer[i];
                if (other == null || other == bodyProbe || other.transform.IsChildOf(transform)) continue;
                if (other is CharacterController) continue;
                if (other.GetComponentInParent<DeadLetter.Interaction.HingedDoor>() != null) continue;   // 지나가는 문은 무시
                if (other.GetComponentInParent<Day2WorldItem>() != null) continue;
                if (other.attachedRigidbody != null && !other.attachedRigidbody.isKinematic) continue;
                if (Physics.ComputePenetration(bodyProbe, bodyProbe.transform.position, bodyProbe.transform.rotation,
                                               other, other.transform.position, other.transform.rotation, out Vector3 dir, out float dist))
                {
                    dir.y = 0f;
                    if (dir.sqrMagnitude > 0.0001f) total += dir.normalized * dist;
                }
            }
            if (total.sqrMagnitude < 0.000004f) return false;
            if (total.magnitude > 0.35f) total = total.normalized * 0.35f;
            transform.position += total;
            return true;
        }

        private void FaceWaitingTarget()
        {
            if (waitingLookTarget == null)
                return;

            Vector3 direction = waitingLookTarget.position - transform.position;
            direction.y = 0f;
            FaceDirection(direction, true);
        }

        private void FaceDirection(Vector3 worldDirection, bool immediate)
        {
            worldDirection.y = 0f;
            if (worldDirection.sqrMagnitude <= 0.0001f)
                return;

            Quaternion pathRotation = Quaternion.LookRotation(worldDirection.normalized, Vector3.up);
            Quaternion correctedRotation = pathRotation * Quaternion.Euler(0f, modelForwardYawOffset, 0f);
            transform.rotation = immediate
                ? correctedRotation
                : Quaternion.RotateTowards(transform.rotation, correctedRotation, turnSpeed * Time.deltaTime);
        }

        private void OnGUI()
        {
            if (!DialogueActive || (string.IsNullOrEmpty(dialogue) && !waitingForChoice))
                return;

            // UI 시안 05 — 종이 대사창 + 빨간 테두리 이름표
            DeadLetter.UI.PaperUI.Begin();
            float S = DeadLetter.UI.PaperUI.S;
            bool choice = waitingForChoice && pendingChoice != null;
            // (v128) 대화창 크기 줄임: 폭 1260→1040, 높이 210→160 (선택지 270→226)
            float h = choice ? 226f : 160f;
            Rect panel = DeadLetter.UI.PaperUI.BC(48f, 1040f, h);
            Color ink = DeadLetter.UI.PaperUI.Ink;
            Color red = DeadLetter.UI.PaperUI.StampRed;
            DeadLetter.UI.PaperUI.Sheet(panel, "paper", 0f, 10f);
            string speakerName = dialogueScenario?.SpeakerName ?? customerDisplayName;
            Vector2 nameSize = DeadLetter.UI.PaperUI.Measure(speakerName, DeadLetter.UI.PaperUI.Serif, 23f);
            Rect nameTag = new(panel.x + 30f * S, panel.y - 26f * S, nameSize.x + 34f * S, 42f * S);
            DeadLetter.UI.PaperUI.Fill(nameTag, new Color(0.9f, 0.85f, 0.75f, 1f));
            DeadLetter.UI.PaperUI.Frame(nameTag, red, 3.5f);
            DeadLetter.UI.PaperUI.Text(nameTag, speakerName, DeadLetter.UI.PaperUI.Serif, 23f, red, TextAnchor.MiddleCenter);
            float x = panel.x + 38f * S, w = panel.width - 76f * S;
            if (choice)
            {
                CustomerDialogueChoice visibleChoice = pendingChoice;
                DeadLetter.UI.PaperUI.Text(new Rect(x, panel.y + 26f * S, w, 34f * S), "어떻게 대답할까?", DeadLetter.UI.PaperUI.SerifR, 21f, DeadLetter.UI.PaperUI.InkSoft);
                int optionCount = visibleChoice.Options.Count;
                for (int k = 0; k < optionCount; k++)
                {
                    Rect row = new(x, panel.y + (70f + k * 64f) * S, w, 54f * S);
                    bool focused = k == choiceCursor;
                    if (focused) DeadLetter.UI.PaperUI.Fill(row, new Color(red.r, red.g, red.b, 0.12f));
                    DeadLetter.UI.PaperUI.Frame(row, focused ? red : new Color(ink.r, ink.g, ink.b, 0.55f), focused ? 2.5f : 1.5f);
                    DeadLetter.UI.PaperUI.Text(new Rect(row.x + 12f * S, row.y, 48f * S, row.height), focused ? ">" : $"{k + 1}", DeadLetter.UI.PaperUI.MonoBold, 23f, red);
                    DeadLetter.UI.PaperUI.Text(new Rect(row.x + 56f * S, row.y, row.width - 70f * S, row.height), visibleChoice.Options[k], DeadLetter.UI.PaperUI.Serif, 22f, ink, TextAnchor.MiddleLeft, 0f, true);
                }
                string hintText = DeadLetter.UI.PaperUI.Spaced(optionCount > 1 ? "W / S  ·  SPACE" : "SPACE");
                DeadLetter.UI.PaperUI.Text(new Rect(panel.xMax - 400f * S, panel.yMax - 30f * S, 370f * S, 22f * S), hintText, DeadLetter.UI.PaperUI.MonoFont, 14f, DeadLetter.UI.PaperUI.InkSoft, TextAnchor.MiddleRight);
            }
            else
            {
                DeadLetter.UI.PaperUI.Text(new Rect(x, panel.y + 30f * S, w, h * S - 66f * S), dialogue, DeadLetter.UI.PaperUI.Serif, 26f, ink, TextAnchor.UpperLeft, 0f, true);
                float blink = Mathf.Repeat(Time.unscaledTime, 1f) < 0.6f ? 1f : 0.35f;
                string more = DeadLetter.UI.PaperUI.Spaced("CLICK / SPACE");
                Color moreColor = new(0.28f, 0.25f, 0.21f, blink);
                float mw = DeadLetter.UI.PaperUI.Measure(more, DeadLetter.UI.PaperUI.MonoFont, 14f).x;
                DeadLetter.UI.PaperUI.Text(new Rect(panel.xMax - 330f * S, panel.yMax - 34f * S, 300f * S, 22f * S), more, DeadLetter.UI.PaperUI.MonoFont, 14f, moreColor, TextAnchor.MiddleRight);
                DeadLetter.UI.PaperUI.Text(new Rect(panel.xMax - 30f * S - mw - 26f * S, panel.yMax - 34f * S, 22f * S, 22f * S), "▼", DeadLetter.UI.PaperUI.Serif, 14f, moreColor, TextAnchor.MiddleCenter);
            }
        }

        private void EnsureDialogueStyles()
        {
            if (dialogueStyle != null)
                return;

            Font koreanFont = KoreanGuiFont.Get();
            speakerStyle = new GUIStyle(GUI.skin.label)
            {
                font = koreanFont,
                fontSize = 17,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1f, 0.46f, 0.15f, 1f) }
            };
            dialogueStyle = new GUIStyle(GUI.skin.label)
            {
                font = koreanFont,
                fontSize = 19,
                wordWrap = true,
                normal = { textColor = new Color(0.96f, 0.92f, 0.84f, 1f) }
            };
            choiceStyle = new GUIStyle(GUI.skin.button)
            {
                font = koreanFont,
                fontSize = 15,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = true,
                normal = { textColor = new Color(0.96f, 0.92f, 0.84f, 1f) },
                hover = { textColor = new Color(1f, 0.58f, 0.24f, 1f) }
            };
        }

        private void BeginDialogue(DialoguePhase phase, CustomerDialogueSection section)
        {
            bool dialogueWasAlreadyActive = DialogueActive;
            if (!dialogueWasAlreadyActive && dialogueAudio != null)
                dialogueAudio.PlayStart();
            dialoguePhase = phase;
            pendingDialogueLines.Clear();
            waitingForChoice = false;
            pendingChoice = section?.Choice;
            pendingCommonLines = section?.AfterChoice;
            pendingSectionEventId = section?.EventId ?? string.Empty;
            pendingSectionEventAtStart = section != null && section.EventAtStart;

            if (pendingSectionEventAtStart && !string.IsNullOrWhiteSpace(pendingSectionEventId))
                RaiseDialogueEvent(pendingSectionEventId);

            // QA: 처리 후 다시 말을 걸면 멍하니 있다가 대답 → 첫 대사를 "..." 로
            if (section != null && (phase == DialoguePhase.Completion || phase == DialoguePhase.CompletionPreview))
            {
                string first = null;
                foreach (string line in section.BeforeChoice) { first = line; break; }
                if (first == null || first.Trim() != "...")
                    EnqueueLine("...");
            }

            if (section != null)
            {
                foreach (string line in section.BeforeChoice)
                    EnqueueLine(line);
            }

            if (pendingChoice == null && pendingCommonLines != null)
            {
                foreach (string line in pendingCommonLines)
                    EnqueueLine(line);
                pendingCommonLines = null;
            }

            BeginDialogueLock(dialogueWasAlreadyActive);
            if (dialogueEventGateActive)
            {
                dialogue = string.Empty;
                dialogueEntryPendingAfterGate = true;
                return;
            }
            ShowNextDialogueEntry();
        }

        private void HandleDialogueInput()
        {
            if (dialogueInputSuspended || dialogueEventGateActive)
                return;

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
                return;

            if (waitingForChoice)
            {
                // (v113) QA: W/S(또는 ↑/↓)로 고르고 스페이스(엔터)로 결정. 숫자 1/2 도 그대로 됨
                int count = pendingChoice != null ? pendingChoice.Options.Count : 0;
                if (keyboard.wKey.wasPressedThisFrame || keyboard.upArrowKey.wasPressedThisFrame)
                {
                    if (choiceCursor > 0) { choiceCursor--; DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Click, 0.4f); }
                }
                else if (keyboard.sKey.wasPressedThisFrame || keyboard.downArrowKey.wasPressedThisFrame)
                {
                    if (choiceCursor < count - 1) { choiceCursor++; DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Click, 0.4f); }
                }
                else if ((keyboard.spaceKey.wasPressedThisFrame || keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame) &&
                         Time.frameCount > choiceOpenedFrame)
                    SelectChoice(Mathf.Clamp(choiceCursor, 0, Mathf.Max(0, count - 1)));
                else if (keyboard.digit1Key.wasPressedThisFrame || keyboard.numpad1Key.wasPressedThisFrame)
                    SelectChoice(0);
                else if (count > 1 && (keyboard.digit2Key.wasPressedThisFrame || keyboard.numpad2Key.wasPressedThisFrame))
                    SelectChoice(1);
                return;
            }

            Mouse mouse = Mouse.current;
            if (keyboard.spaceKey.wasPressedThisFrame || keyboard.enterKey.wasPressedThisFrame ||
                keyboard.numpadEnterKey.wasPressedThisFrame || mouse != null && mouse.leftButton.wasPressedThisFrame)
                ShowNextDialogueEntry();
        }

        private void ShowNextDialogueEntry()
        {
            if (pendingDialogueLines.Count > 0)
            {
                string next = pendingDialogueLines.Dequeue();
                // (v113) 대사 사이 연출 표시 (예: 이 대사 다음에 풍선이 올라감) — 화면에는 안 나옴
                if (next.StartsWith(CustomerDialogueCatalog.EventLinePrefix, System.StringComparison.Ordinal))
                {
                    RaiseDialogueEvent(next.Substring(CustomerDialogueCatalog.EventLinePrefix.Length));
                    if (dialogueEventGateActive)
                    {
                        dialogue = string.Empty;
                        dialogueEntryPendingAfterGate = true;
                        return;
                    }
                    ShowNextDialogueEntry();
                    return;
                }
                dialogue = next;
                return;
            }

            if (pendingChoice != null)
            {
                dialogue = string.Empty;
                waitingForChoice = true;
                choiceCursor = 0;
                choiceOpenedFrame = Time.frameCount;
                return;
            }

            FinishDialogue();
        }

        private void SelectChoice(int optionIndex)
        {
            if (!waitingForChoice || pendingChoice == null || optionIndex < 0 || optionIndex >= pendingChoice.Options.Count)
                return;

            IReadOnlyList<string> responses = pendingChoice.Responses[optionIndex];
            foreach (string line in responses)
                EnqueueLine(line);
            if (pendingCommonLines != null)
            {
                foreach (string line in pendingCommonLines)
                    EnqueueLine(line);
            }

            pendingChoice = null;
            pendingCommonLines = null;
            waitingForChoice = false;
            ShowNextDialogueEntry();
        }

        private void FinishDialogue()
        {
            DialoguePhase finishedPhase = dialoguePhase;
            if (!pendingSectionEventAtStart && !string.IsNullOrWhiteSpace(pendingSectionEventId))
                RaiseDialogueEvent(pendingSectionEventId);
            dialoguePhase = DialoguePhase.None;
            AnyDialogueShowing = false;
            dialogue = string.Empty;
            waitingForChoice = false;
            pendingChoice = null;
            pendingCommonLines = null;
            pendingSectionEventId = string.Empty;
            pendingSectionEventAtStart = false;
            EndDialogueLock();

            if (finishedPhase == DialoguePhase.Opening)
            {
                dayCycle?.NotifyPackageIdentityCheckRequested(customerId);   // 2·3일차 신원 확인 시작
                // 대화가 끝나면 바로 편지를 받음 (신원 확인이 먼저 필요한 날은 확인 후 손님을 눌러 받음)
                GameObject player = playerController != null ? playerController.gameObject : null;
                if (state == CustomerState.WaitingForLetter && CanInteract(player))
                    Interact(player);
            }

            if (finishedPhase == DialoguePhase.Completion)
                BeginDeparture();
        }

        private void BeginDeparture()
        {
            state = CustomerState.Departing;
            waypointIndex = waypoints == null ? -1 : waypoints.Length - 1;
            openedEntrance = false;
        }

        // 대화 중: 화면은 둘러볼 수 있고(커서 없음) 걷기와 다른 상호작용만 막는다
        private void BeginDialogueLock(bool preservePreviousInputState)
        {
            playerController ??= FindAnyObjectByType<FirstPersonController>();
            if (playerController != null)
            {
                playerController.SetMovementLocked(true);
                // 대화 중: 화면이 아무 데나 고정되지 않게 → 민원인 얼굴 쪽으로 부드럽게 돌리고, 그 주변만 둘러볼 수 있게
                playerController.SetLookFocus(transform.position + Vector3.up * 1.45f);
            }
            FirstPersonInteractor.InteractionBlocked = true;
        }

        private void EndDialogueLock()
        {
            if (dialogueInputSuspended || dialogueEventGateActive)
                return;
            if (playerController != null)
            {
                playerController.SetMovementLocked(false);
                playerController.ClearLookFocus();
            }
            FirstPersonInteractor.InteractionBlocked = false;
        }

        private void ResetDialogueRuntime()
        {
            pendingDialogueLines.Clear();
            pendingChoice = null;
            pendingCommonLines = null;
            dialoguePhase = DialoguePhase.None;
            AnyDialogueShowing = false;
            waitingForChoice = false;
            dialogueInputSuspended = false;
            dialogueEventGateActive = false;
            dialogueEntryPendingAfterGate = false;
            pendingSectionEventId = string.Empty;
            pendingSectionEventAtStart = false;
        }

        private void EnqueueLine(string line)
        {
            if (!string.IsNullOrWhiteSpace(line))
                pendingDialogueLines.Enqueue(line);
        }

        private void RaiseDialogueEvent(string eventId)
        {
            DialogueEventReached?.Invoke(eventId);

            if (eventId == CustomerDialogueCatalog.DayOneIdentityCheckEvent)
                dayCycle?.NotifyDayOneIdentityCheckRequested(customerId);

            // The customer object is disabled between visitors. Depending on the
            // activation order, an event listener on that same object may not have
            // subscribed yet. Route the DAY 3 reveal directly as a safe fallback;
            // the sequence guards against duplicate starts.
            if (TryGetComponent(out Day3MascotBalloonSequence mascotSequence))
                mascotSequence.TryStartForDialogueEvent(eventId);
        }

        public void SetDialogueInputSuspended(bool suspended)
        {
            dialogueInputSuspended = suspended;
            if (!suspended && DialogueActive)
                BeginDialogueLock(true);
            else if (!suspended)
                EndDialogueLock();
        }

        public void SetDialogueEventGate(bool active)
        {
            dialogueEventGateActive = active;
            if (active)
                return;

            if (DialogueActive)
                BeginDialogueLock(true);
            else
                EndDialogueLock();

            if (!dialogueEntryPendingAfterGate || !DialogueActive)
                return;

            dialogueEntryPendingAfterGate = false;
            ShowNextDialogueEntry();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public bool DebugSnapToWaitingPosition()
        {
            if (waypoints == null || waypoints.Length == 0)
                return false;

            transform.position = waypoints[^1].position;
            waypointIndex = waypoints.Length;
            FaceWaitingTarget();
            return true;
        }

        public bool DebugReplayOpeningDialogue()
        {
            if (dialogueScenario == null)
                return false;
            openingPending = false;
            BeginDialogue(DialoguePhase.Opening, dialogueScenario.Opening);
            return true;
        }

        public bool DebugPreviewCompletionDialogue()
        {
            if (dialogueScenario == null)
                return false;
            BeginDialogue(DialoguePhase.CompletionPreview, dialogueScenario.Completion);
            return true;
        }

        public bool DebugAdvanceDialogue()
        {
            if (!DialogueActive || waitingForChoice || dialogueInputSuspended || dialogueEventGateActive)
                return false;
            ShowNextDialogueEntry();
            return true;
        }

        public bool DebugSelectDialogueChoice(int optionIndex)
        {
            if (!DialogueActive || !waitingForChoice)
                return false;
            SelectChoice(optionIndex);
            return true;
        }
#endif

        private static string GetStampList(LetterStamp stamps)
        {
            string result = string.Empty;
            AppendStamp(ref result, stamps, LetterStamp.Fire, "불");
            AppendStamp(ref result, stamps, LetterStamp.Water, "물");
            AppendStamp(ref result, stamps, LetterStamp.Electricity, "전기");
            AppendStamp(ref result, stamps, LetterStamp.Shock, "충격");
            AppendStamp(ref result, stamps, LetterStamp.Medicine, "약");
            AppendStamp(ref result, stamps, LetterStamp.Alcohol, "술");
            return result;
        }

        private static void AppendStamp(ref string value, LetterStamp stamps, LetterStamp target, string label)
        {
            if ((stamps & target) == 0)
                return;
            value = string.IsNullOrEmpty(value) ? label : value + " + " + label;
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
