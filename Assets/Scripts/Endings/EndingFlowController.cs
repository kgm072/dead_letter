using System.Collections;
using DeadLetter.Interaction;
using DeadLetter.Mail;
using DeadLetter.Player;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DeadLetter.Endings
{
    // Coordinates the two ending sequences without replacing normal day/task progression.
    [RequireComponent(typeof(EndingStateController))]
    public sealed class EndingFlowController : MonoBehaviour
    {
        [Header("Existing scene references")]
        [SerializeField] private DayCycleManager dayCycle;
        [SerializeField] private LetterTaskState tasks;
        [SerializeField] private TestCustomerNPC customer;
        [SerializeField] private FirstPersonController player;
        [SerializeField] private FirstPersonInteractor interactor;
        [SerializeField] private Camera view;
        [SerializeField] private HingedDoor hiddenDoor;
        [SerializeField] private Transform frame;
        [SerializeField] private EndingTallyMarks marks;
        [SerializeField] private Transform whiteLetter;
        [SerializeField] private Material pencilMaterial;
        [Header("Replaceable ending artwork / timing")]
        [SerializeField] private Sprite normalImage;
        [SerializeField] private Sprite trueImage;
        [SerializeField, Min(.1f)] private float fadeSeconds = 1.5f;
        [SerializeField, Min(.1f)] private float loopReturnSeconds = 2.5f;
        [SerializeField, Min(.1f)] private float strikeSeconds = .45f;
        [SerializeField, Min(.1f)] private float frameFallSeconds = 1.2f;
        [SerializeField, Min(.1f)] private float scratchSeconds = 2f;
        [SerializeField, Min(.1f)] private float cardSeconds = 5f;
        [SerializeField, Min(.01f)] private float creditsFadeSeconds = .5f;
        [SerializeField, Min(0f)] private float creditsPageSeconds = 8f;
        [SerializeField, Min(0)] private float revealPauseSeconds = .6f;
        [SerializeField, Min(0)] private float completedMarkPauseSeconds = .8f;
        [SerializeField, Min(.1f)] private float letterOpenSeconds = .7f;
        [SerializeField, Min(0)] private float whiteHoldSeconds = .7f;
        [SerializeField, Min(.1f)] private float skipHoldSeconds = 1.5f;
        [SerializeField] private string mainMenuScene = "MainMenu";
        private EndingStateController state;
        private Image cover;
        private TextMeshProUGUI title, skip;
        private Canvas overlay;
        private EndingCreditsController credits;
        private bool creditsPlaying;
#if UNITY_EDITOR
        private bool previewCredits;
#endif
        private Canvas[] oldCanvases;
        private bool[] canvasStates;
        private bool oldPlayerInput, oldInteractorEnabled, oldCursorVisible, controlsCaptured;
        private CursorLockMode oldCursor;
        private Vector3 oldCameraPosition;
        private Quaternion oldCameraRotation;
        private float held;
        private bool lowering, returning;
        private GameObject scratchTool;
        private Vector3 originalFramePosition;
        private Quaternion originalFrameRotation;
        private bool oldCustomerEnabled;
        public string SequenceStage { get; private set; } = "Idle";
        public bool IsBusy => lowering || (state != null && state.Playing) || returning;
        public bool CanLowerFrame => !IsBusy && state != null && tasks != null && tasks.CurrentDay == 1 &&
                                     !state.FrameLowered && EndingRecords.HasSeen(EndingKind.Normal);
        public bool CanOpenLetter => !IsBusy && state != null && state.MarksDiscovered && !state.LetterOpened;
        public bool NormalReady => tasks != null && dayCycle != null &&
            EndingStateController.NormalReady(tasks.CurrentDay, tasks.CompletedRequests, tasks.RequiredRequestsPerDay,
                !dayCycle.AllCustomersDeparted, customer != null && customer.DialogueActive);

        private void Awake()
        {
            state = GetComponent<EndingStateController>();
            if (frame != null) { originalFramePosition=frame.position; originalFrameRotation=frame.rotation; }
            if (marks != null) marks.GetComponent<MeshRenderer>().enabled = false;
            BuildOverlay();
        }

        private void Start()
        {
            // All scene Awake methods have run, so HingedDoor has captured its authored closed rotation.
            if (hiddenDoor != null) hiddenDoor.SetLocked(true);
            // 첫 화면이 그려지기 전에 한 번에 자리 잡기 (게임 중 옆으로 밀려나는 게 보이지 않게):
            // 창구 유리·가벽을 지금 바로 만들고, 액자를 벽에 붙이고, 가벽·옆 벽에서 떼어냄
            if (!CounterGlassRuntime.Exists()) CounterGlassRuntime.Build();
            FixFrameAgainstWall();
            if (CounterGlassRuntime.Exists())
                MoveFrameClear();
            else
                StartCoroutine(MoveFrameClearOfPartitionWhenReady());   // 아직 맵이 안 켜졌으면: 자리 잡을 때까지 액자를 숨겨 둠
        }

        /// <summary>
        /// 창구 유리 옆 가벽(게임 중 생성)이 액자를 가로지르면, 액자를 벽을 따라 가벽 반대쪽으로 옮김
        /// (텔리마크·액자 내려놓는 자리도 같이)
        /// </summary>
        private IEnumerator MoveFrameClearOfPartitionWhenReady()
        {
            Renderer hide = frame != null ? frame.GetComponent<Renderer>() : null;
            bool wasOn = hide != null && hide.enabled;
            if (hide != null) hide.enabled = false;
            for (float t = 0f; t < 15f; t += 0.25f)
            {
                if (CounterGlassRuntime.Exists() || CounterGlassRuntime.Build()) break;
                yield return new WaitForSecondsRealtime(0.25f);
            }
            yield return null;
            FixFrameAgainstWall();
            MoveFrameClear();
            if (hide != null) hide.enabled = wasOn;
        }

        private void MoveFrameClear()
        {
            if (frame == null || marks == null || !frame.TryGetComponent(out Renderer fr)) return;
            Vector3 n = marks.transform.forward; n.y = 0f;
            if (n.sqrMagnitude < 0.01f) return;
            n.Normalize();
            Vector3 along = Vector3.Cross(Vector3.up, n).normalized;   // 벽을 따라가는 방향
            float moved = 0f;
            for (int pass = 0; pass < 3; pass++)
            {
                Bounds fb = fr.bounds;
                fb.Expand(0.04f);
                bool any = false;
                foreach (Transform t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
                {
                    if (t.name != "Counter Side Partition" && t.name != "Glass Pane") continue;
                    if (!t.TryGetComponent(out Renderer pr) || !pr.bounds.Intersects(fb)) continue;
                    Bounds pb = pr.bounds;
                    // 가벽 반대쪽으로, 겹친 만큼 + 8cm
                    float side = Mathf.Sign(Vector3.Dot(fb.center - pb.center, along));
                    if (side == 0f) side = 1f;
                    float fbMin = float.MaxValue, fbMax = float.MinValue, pbMin = float.MaxValue, pbMax = float.MinValue;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 cf = new(i % 2 == 0 ? fb.min.x : fb.max.x, fb.center.y, (i / 2) % 2 == 0 ? fb.min.z : fb.max.z);
                        Vector3 cp = new(i % 2 == 0 ? pb.min.x : pb.max.x, pb.center.y, (i / 2) % 2 == 0 ? pb.min.z : pb.max.z);
                        float df = Vector3.Dot(cf, along), dp = Vector3.Dot(cp, along);
                        fbMin = Mathf.Min(fbMin, df); fbMax = Mathf.Max(fbMax, df);
                        pbMin = Mathf.Min(pbMin, dp); pbMax = Mathf.Max(pbMax, dp);
                    }
                    float shift = side > 0f ? pbMax - fbMin + 0.08f : -(fbMax - pbMin + 0.08f);
                    if (Mathf.Abs(shift) > 1.5f) continue;   // 너무 멀면 다른 문제 — 손대지 않음
                    frame.position += along * shift;
                    marks.transform.position += along * shift;
                    Transform landing = transform.Find("Frame Landing");
                    if (landing != null) landing.position += along * shift;
                    moved += shift;
                    any = true;
                    break;
                }
                if (!any) break;
            }
            // 옆 벽(방 모서리)에 파묻힌 경우도: 양옆으로 재서 벽에서 떨어뜨림
            var temp = new System.Collections.Generic.List<MeshCollider>();
            foreach (MeshFilter mf in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
                if (mf.name == "창구" && mf.sharedMesh != null && mf.GetComponent<Collider>() == null)
                {
                    try { var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; temp.Add(mc); }
                    catch (System.Exception) { }
                }
            Physics.SyncTransforms();
            {
                Bounds fb = fr.bounds;
                float half = 0f;
                for (int i = 0; i < 4; i++)
                {
                    Vector3 c = new(i % 2 == 0 ? fb.min.x : fb.max.x, 0f, i / 2 == 0 ? fb.min.z : fb.max.z);
                    half = Mathf.Max(half, Mathf.Abs(Vector3.Dot(c - new Vector3(fb.center.x, 0f, fb.center.z), along)));
                }
                foreach (float sgn in new[] { 1f, -1f })
                {
                    float nearest = float.MaxValue;
                    foreach (float hy in new[] { 0f, 0.3f, -0.3f })
                    {
                        Vector3 from = fb.center + n * (0.12f + fb.extents.magnitude * 0f) + Vector3.up * hy * fb.extents.y;
                        // 액자 앞면보다 살짝 방 쪽에서 쏨
                        from += n * Mathf.Max(0f, fb.extents.x * Mathf.Abs(n.x) + fb.extents.z * Mathf.Abs(n.z));
                        foreach (RaycastHit h in Physics.RaycastAll(from, along * sgn, half + 0.6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        {
                            if (h.collider.transform.IsChildOf(frame) || h.collider.transform.IsChildOf(marks.transform) || h.collider is CharacterController) continue;
                            nearest = Mathf.Min(nearest, h.distance);
                        }
                    }
                    float need = half + 0.04f;
                    if (nearest < need)
                    {
                        float shift = -(need - nearest) * sgn;
                        frame.position += along * shift;
                        marks.transform.position += along * shift;
                        Transform landing = transform.Find("Frame Landing");
                        if (landing != null) landing.position += along * shift;
                        moved += shift;
                    }
                }
            }
            foreach (MeshCollider mc in temp) if (mc != null) DestroyImmediate(mc);

            if (Mathf.Abs(moved) > 0.001f)
            {
                originalFramePosition = frame.position;
                Debug.Log($"[Ending] 가벽·옆 벽과 겹친 액자를 벽을 따라 {moved * 100f:F0}cm 옮김");
            }
        }

        /// <summary>
        /// 액자가 벽 속에 박혀 있던 문제: 실제 벽면(충돌체 + 보이는 방 모델)을 재서 액자 뒷면이 벽에 딱 붙게 꺼내고,
        /// 텔리마크도 그 벽면 바로 앞으로 옮긴다. (엔딩에서 액자를 내렸다 되돌릴 때도 이 위치 기준)
        /// </summary>
        private void FixFrameAgainstWall()
        {
            if (frame == null || marks == null || !frame.TryGetComponent(out Renderer fr)) return;
            Vector3 n = marks.transform.forward; n.y = 0f;
            if (n.sqrMagnitude < 0.01f) return;
            n.Normalize();
            Bounds b = fr.bounds;

            // 보이는 방 모델(창구)에도 잠깐 충돌체를 붙여서 같이 잼
            var temp = new System.Collections.Generic.List<MeshCollider>();
            foreach (MeshFilter mf in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
                if (mf.name == "창구" && mf.sharedMesh != null && mf.GetComponent<Collider>() == null)
                {
                    try { var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; temp.Add(mc); }
                    catch (System.Exception) { }
                }
            Physics.SyncTransforms();

            // 눈에 보이는 벽(창구 모델)을 우선: 충돌 벽이 더 앞에 있으면 액자가 공중에 뜸
            float wall = float.MinValue, wallAny = float.MinValue;
            foreach (Vector3 off in new[] { Vector3.zero, Vector3.up * b.extents.y * 0.6f, Vector3.down * b.extents.y * 0.6f })
            {
                Vector3 from = b.center + off + n * 1.5f;
                RaycastHit[] hits = Physics.RaycastAll(from, -n, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                System.Array.Sort(hits, (x, y) => x.distance.CompareTo(y.distance));
                bool gotAny = false;
                foreach (RaycastHit h in hits)
                {
                    if (h.collider.transform.IsChildOf(frame) || h.collider.transform.IsChildOf(marks.transform) || h.collider is CharacterController) continue;
                    float d = Vector3.Dot(h.point, n);
                    if (!gotAny) { wallAny = Mathf.Max(wallAny, d); gotAny = true; }
                    if (h.collider is MeshCollider mc && temp.Contains(mc)) { wall = Mathf.Max(wall, d); break; }
                }
            }
            if (wall == float.MinValue) wall = wallAny;
            foreach (MeshCollider mc in temp) if (mc != null) DestroyImmediate(mc);
            if (wall == float.MinValue) { Debug.Log("[Ending] 액자 뒤 벽면을 찾지 못해 위치 그대로"); return; }

            float back = float.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = new(i % 2 == 0 ? b.min.x : b.max.x, (i / 2) % 2 == 0 ? b.min.y : b.max.y, i / 4 == 0 ? b.min.z : b.max.z);
                back = Mathf.Min(back, Vector3.Dot(c, n));
            }
            float shift = wall + 0.012f - back;
            if (Mathf.Abs(shift) > 0.004f && Mathf.Abs(shift) < 0.6f)
            {
                frame.position += n * shift;
                Debug.Log($"[Ending] 액자를 벽에서 {shift * 100f:F1}cm 꺼냄 (벽에 박혀 있던 것 수정)");
            }
            originalFramePosition = frame.position;
            originalFrameRotation = frame.rotation;
            // 텔리마크: 액자 가운데 높이의 벽면 바로 앞
            Vector3 center = fr.bounds.center;
            marks.transform.position = center + n * (wall + 0.008f - Vector3.Dot(center, n));
        }

        public bool TryStartNormal()
        {
            if (!ReadyReferences() || IsBusy || !NormalReady || !state.Begin(EndingKind.Normal, NormalReady, EndingRecords.HasSeen(EndingKind.Normal))) return false;
            CaptureControls(); StartCoroutine(NormalSequence()); return true;
        }
        public bool TryStartTrue()
        {
            if (!ReadyReferences() || !CanOpenLetter || !state.Begin(EndingKind.True, false, EndingRecords.HasSeen(EndingKind.True))) return false;
            CaptureControls(); StartCoroutine(TrueSequence()); return true;
        }
        public bool TryLowerFrame()
        {
            if (!ReadyReferences() || !CanLowerFrame) return false;
            lowering = true; CaptureControls(); StartCoroutine(LowerFrame()); return true;
        }
        // ---------------- 개발자 모드 (F1) ----------------

        /// <summary>히든방 문 잠금 풀기 + 흰 편지를 열 수 있는 상태로 (노말 엔딩·액자 조건 무시)</summary>
        public bool DebugUnlockHiddenRoom()
        {
            if (state == null || hiddenDoor == null || IsBusy) return false;
            state.DebugDiscover();
            hiddenDoor.DebugUnseal();
            Debug.Log("[Ending] 개발자 모드: 히든방 문 열림 (흰 편지 열기 가능)");
            return true;
        }

        /// <summary>히든방 문을 풀고 플레이어를 히든방 안(문 바로 안쪽, 방 가운데를 보게)으로 옮김</summary>
        public bool DebugEnterHiddenRoom()
        {
            if (!DebugUnlockHiddenRoom() || player == null) return false;
            Bounds room = default;
            bool found = false;
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
                if (t.name == "비밀의방" && t.TryGetComponent(out Renderer r)) { room = r.bounds; found = true; break; }
            if (!found)
                foreach (Transform t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
                    if (t.name == "Hidden Room Floor" && t.TryGetComponent(out Renderer r)) { room = r.bounds; found = true; break; }
            if (!found) return false;

            Vector3 door = hiddenDoor.transform.position;
            Vector3 inDir = room.center - door; inDir.y = 0f;
            inDir = Mathf.Abs(inDir.x) > Mathf.Abs(inDir.z) ? new Vector3(Mathf.Sign(inDir.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(inDir.z));
            Vector3 target = door + inDir * 1.3f;
            // 바닥 높이: 위에서 아래로 쏴서 잼
            float floorY = room.min.y;
            foreach (RaycastHit h in Physics.RaycastAll(new Vector3(target.x, room.min.y + 2f, target.z), Vector3.down, 4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (!(h.collider is CharacterController) && h.normal.y > 0.7f) { floorY = Mathf.Max(floorY, h.point.y); }
            var cc = player.GetComponent<CharacterController>();
            float feet = cc != null ? player.transform.position.y - cc.bounds.min.y : 0f;
            bool wasOn = cc != null && cc.enabled;
            if (cc != null) cc.enabled = false;
            player.transform.SetPositionAndRotation(new Vector3(target.x, floorY + feet + 0.05f, target.z), Quaternion.LookRotation(inDir, Vector3.up));
            if (cc != null) cc.enabled = wasOn;
            Physics.SyncTransforms();
            Debug.Log("[Ending] 개발자 모드: 히든방 안으로 이동 " + player.transform.position);
            return true;
        }

        /// <summary>노말 엔딩을 본 기록 켜기/끄기 (1일차 액자 내리기 조건 테스트용)</summary>
        public bool DebugToggleNormalSeen()
        {
            bool seen = EndingRecords.HasSeen(EndingKind.Normal);
            if (seen) { PlayerPrefs.DeleteKey(EndingRecords.NormalKey); PlayerPrefs.Save(); }
            else EndingRecords.Record(EndingKind.Normal);
            Debug.Log("[Ending] 개발자 모드: 노말 엔딩 본 기록 " + (!seen ? "켬" : "끔"));
            return true;
        }

        private bool ReadyReferences() => frame != null && marks != null && view != null && player != null && hiddenDoor != null && whiteLetter != null;

        private void Update()
        {
#if UNITY_EDITOR
            if (previewCredits)
            {
                if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                    CloseCreditsPreview();
                return;
            }
#endif
            // The ending and its card have finished. Credits may be skipped on a first viewing.
            if (creditsPlaying)
            {
                if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                    ReturnToMenu(true);
                return;
            }
            if (state == null || !state.Playing || returning || !state.CanSkip || videoPlaying) return;
            held = Keyboard.current != null && Keyboard.current.escapeKey.isPressed ? held + Time.unscaledDeltaTime : 0;
            skip.text = $"ESC 길게 눌러 건너뛰기  {Mathf.Clamp01(held / skipHoldSeconds):P0}";
            if (held >= skipHoldSeconds) ReturnToMenu(false);
        }
        private IEnumerator LowerFrame()
        {
            SequenceStage = "Lowering frame";
            yield return DropFrame();
            if (state.Discover(EndingRecords.HasSeen(EndingKind.Normal)))
            {
                marks.Show(true);
                hiddenDoor.SetLocked(false);
            }
            RestoreControls(); lowering = false; SequenceStage = "Marks discovered";
        }
        // (v133) 노말 엔딩: 게임 안 연출 대신 컷신 영상(StreamingAssets/Cutscenes/DeadLetter_NormalEnding.mp4)
        //        → 끝나면 원래대로 'NORMAL ENDING' 카드
        private IEnumerator NormalSequence()
        {
            SequenceStage = "Sleep";
            yield return Fade(Color.black, 0, 1);
            SequenceStage = "Normal ending video";
            videoPlaying = true;
            yield return DeadLetter.UI.CutscenePlayer.Play(DeadLetter.UI.CutscenePlayer.NormalEnding, () => state != null && state.CanSkip);
            videoPlaying = false;
            yield return EndCard(EndingKind.Normal);
        }
        // (v133) 히든(트루) 엔딩: 흰 편지를 열고 하얗게 → 컷신 영상(DeadLetter_HiddenEnding.mp4) → 'TRUE ENDING' 카드
        private IEnumerator TrueSequence()
        {
            SequenceStage = "White letter opening";
            Transform flap = whiteLetter.Find("Flap");
            if (flap != null)
                yield return Animate(letterOpenSeconds, t => flap.localRotation = Quaternion.Euler(-150f*t,0,0));
            yield return Fade(Color.white,0,1);
            SequenceStage = "True ending video";
            videoPlaying = true;
            yield return DeadLetter.UI.CutscenePlayer.Play(DeadLetter.UI.CutscenePlayer.HiddenEnding, () => state != null && state.CanSkip);
            videoPlaying = false;
            yield return EndCard(EndingKind.True);
        }
        /// <summary>(v133) 컷신 영상 재생 중 — 영상이 자기 건너뛰기(ESC 길게)를 처리하므로 원래 건너뛰기는 쉼</summary>
        private bool videoPlaying;

        /// <summary>(v133 이후 노말 엔딩에서 안 씀 — 예전 게임 안 연출, 남겨 둠)</summary>
        private IEnumerator NormalSequenceInGame()
        {
            SequenceStage = "Sleep";
            yield return Fade(Color.black, 0, 1);
            frame.SetPositionAndRotation(originalFramePosition,originalFrameRotation);
            marks.GetComponent<MeshRenderer>().enabled=false;
            // A cinematic DAY 1 return, deliberately NOT DayCycleManager.PrepareDay or a task reset.
            title.text = "DAY 01";
            SequenceStage = "Ending-only DAY 01 return";
            view.transform.position = marks.transform.position + marks.transform.forward * 1.45f;
            view.transform.rotation = Quaternion.LookRotation(-marks.transform.forward, Vector3.up);
            yield return Fade(Color.black, 1, 0);
            yield return Wait(loopReturnSeconds);
            title.text = "";
            SequenceStage = "Wall strike";
            yield return WallStrike();
            marks.Show(false, 0);
            SequenceStage = "Frame fall";
            yield return DropFrame();
            PlayThump(0.55f, 0.75f);   // 바닥에 떨어지는 소리
            yield return Wait(revealPauseSeconds);
            SequenceStage = "Final diagonal";
            scratchTool = GameObject.CreatePrimitive(PrimitiveType.Cube);
            scratchTool.name = "Ending scratch tool (placeholder)";
            Destroy(scratchTool.GetComponent<Collider>());
            scratchTool.GetComponent<MeshRenderer>().sharedMaterial = pencilMaterial;
            scratchTool.transform.localScale = new Vector3(.012f, .012f, .16f);
            int columns = Mathf.CeilToInt(Mathf.Sqrt(marks.NormalCount * 1.25f));
            int rows = Mathf.CeilToInt((float)marks.NormalCount / columns);
            Vector3 start = new(-.48f + ((marks.NormalCount-1) % columns) * .96f / columns,
                -.46f + ((marks.NormalCount-1) / columns) * .92f / rows + .65f / rows * .15f, .025f);
            Vector3 end = start + new Vector3(.75f / columns, .65f / rows * .7f, 0);
            yield return Animate(scratchSeconds, t =>
            {
                marks.Show(false,t);
                scratchTool.transform.SetPositionAndRotation(marks.transform.TransformPoint(Vector3.Lerp(start,end,t)), marks.transform.rotation);
            });
            Destroy(scratchTool);
            yield return Wait(completedMarkPauseSeconds);
            yield return Fade(Color.black,0,1);
            yield return EndCard(EndingKind.Normal);
        }
        /// <summary>
        /// 액자 옆 벽을 '쾅' 치는 연출: 살짝 물러났다가 → 벽 쪽으로 확 달려듦 → 충격 소리·화면 흔들림·어두운 번쩍임
        /// → 액자가 덜컹 튀었다가 떨어짐 (떨어지는 건 DropFrame)
        /// </summary>
        private IEnumerator WallStrike()
        {
            Vector3 n = marks.transform.forward;
            Vector3 basePosition = view.transform.position;
            Quaternion baseRotation = view.transform.rotation;
            // 1) 숨 고르듯 뒤로
            yield return Animate(0.35f, t => view.transform.position = basePosition + n * (Mathf.SmoothStep(0f, 1f, t) * 0.14f));
            // 2) 벽 쪽으로 확
            Vector3 back = view.transform.position;
            yield return Animate(0.08f, t => view.transform.position = Vector3.Lerp(back, basePosition - n * 0.32f, t * t));
            // 3) 쾅
            PlayThump(1f, 1f);
            if (cover != null) cover.color = new Color(0f, 0f, 0f, 0.55f);
            Vector3 hit = view.transform.position;
            Vector3 framePos = frame.position;
            Quaternion frameRot = frame.rotation;
            Vector3 right = marks.transform.right;
            yield return Animate(0.45f, t =>
            {
                float decay = (1f - t) * (1f - t);
                // 화면 흔들림
                view.transform.position = Vector3.Lerp(hit, basePosition, Mathf.SmoothStep(0f, 1f, t))
                    + (Vector3)(Random.insideUnitCircle * 0.035f * decay);
                view.transform.rotation = baseRotation * Quaternion.Euler(Random.Range(-2.5f, 2.5f) * decay, Random.Range(-2.5f, 2.5f) * decay, Random.Range(-4f, 4f) * decay);
                if (cover != null) cover.color = new Color(0f, 0f, 0f, 0.55f * decay);
                // 액자가 벽에서 덜컹 튀어오르며 흔들림
                float hop = Mathf.Sin(Mathf.Min(1f, t * 2.2f) * Mathf.PI);
                frame.position = framePos + n * 0.05f * hop + Vector3.up * 0.025f * hop;
                frame.rotation = frameRot * Quaternion.AngleAxis(Mathf.Sin(t * 26f) * 6f * decay, n);
            });
            view.transform.SetPositionAndRotation(basePosition, baseRotation);
            if (cover != null) cover.color = new Color(0f, 0f, 0f, 0f);
            frame.SetPositionAndRotation(framePos + n * 0.04f, frameRot);   // 벽에서 살짝 떨어진 채로 떨어지기 시작
        }

        /// <summary>둔탁한 '쾅' 소리 (파일 없이 만듦)</summary>
        private void PlayThump(float volume, float pitch)
        {
            const int rate = 44100;
            int n = (int)(rate * 0.6f);
            var data = new float[n];
            var rng = new System.Random(1234 + (int)(pitch * 100));
            float lp = 0f, peak = 0.0001f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                lp += ((float)rng.NextDouble() * 2f - 1f - lp) * 0.12f;
                float v = Mathf.Sin(2f * Mathf.PI * (48f + 70f * Mathf.Exp(-t * 25f)) * pitch * t) * Mathf.Exp(-t * 7f)
                          + lp * Mathf.Exp(-t * 30f) * 1.8f;
                data[i] = v;
                peak = Mathf.Max(peak, Mathf.Abs(v));
            }
            for (int i = 0; i < n; i++) data[i] = data[i] / peak * 0.95f;
            AudioClip clip = AudioClip.Create("Ending Thump", n, 1, rate, false);
            clip.SetData(data, 0);
            var go = new GameObject("Ending Thump");
            go.transform.position = frame != null ? frame.position : view.transform.position;
            var src = go.AddComponent<AudioSource>();
            src.spatialBlend = 0.4f;
            src.volume = volume * PlayerPrefs.GetFloat("dead_letter.sfx_volume", 0.75f);
            src.ignoreListenerPause = true;
            src.PlayOneShot(clip);
            Destroy(go, 1f);
        }

        private IEnumerator DropFrame()
        {
            Bounds bounds = frame.GetComponent<Renderer>().bounds;
            Vector3 localCenter = frame.InverseTransformPoint(bounds.center);
            Vector3 from = bounds.center;
            Quaternion rotation = frame.rotation;
            // The installer supplies a bottom landing marker based on this room's actual floor.
            Transform landing = transform.Find("Frame Landing");
            Vector3 to = landing != null ? landing.position : from - Vector3.up * .8f;
            // (v113) 액자가 바닥에 반쯤 박히던 것: 눕힌 액자의 '가운데'를 바닥 높이에 두고 있었음
            //        → 끝 자세를 미리 맞춰 보고, 액자 밑면이 실제 바닥 바로 위에 오도록 올림
            Quaternion endRot = Quaternion.AngleAxis(90, marks.transform.right) * rotation;
            Vector3 savedPos = frame.position; Quaternion savedRot = frame.rotation;
            frame.rotation = endRot;
            frame.position += to - frame.TransformPoint(localCenter);
            Bounds eb = frame.GetComponent<Renderer>().bounds;
            float floorY = landing != null ? landing.position.y : eb.min.y;
            float bestHit = float.NegativeInfinity;
            foreach (RaycastHit h in Physics.RaycastAll(new Vector3(eb.center.x, eb.center.y + 1.5f, eb.center.z), Vector3.down, 4f,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (h.collider is CharacterController || h.normal.y < 0.7f) continue;
                if (h.collider.transform.IsChildOf(frame) || h.collider.transform.IsChildOf(marks.transform)) continue;
                if (h.point.y > eb.center.y + 0.3f) continue;          // 책상 위 선반 등 위쪽 물체 무시
                bestHit = Mathf.Max(bestHit, h.point.y);   // RaycastAll 은 순서가 없음 → 가장 높은 바닥
            }
            if (!float.IsNegativeInfinity(bestHit)) floorY = bestHit;
            float lift = floorY + 0.006f - eb.min.y;
            frame.SetPositionAndRotation(savedPos, savedRot);
            to += Vector3.up * lift;
            yield return Animate(frameFallSeconds, t =>
            {
                frame.rotation = Quaternion.Slerp(rotation,endRot,t);
                frame.position += Vector3.Lerp(from,to,t*t) - frame.TransformPoint(localCenter);
            });
        }
        private IEnumerator EndCard(EndingKind kind)
        {
            SequenceStage = kind + " ending card";
            cover.sprite = kind == EndingKind.Normal ? normalImage : trueImage;
            cover.color = cover.sprite != null ? Color.white : kind == EndingKind.Normal ? Color.black : new Color(.88f,.87f,.81f);
            title.color = kind == EndingKind.Normal ? new Color(.95f,.91f,.82f) : new Color(.12f,.12f,.13f);
            skip.color = title.color;
            title.text = kind == EndingKind.Normal ? "NORMAL ENDING" : "TRUE ENDING";
            yield return Wait(cardSeconds);
            title.text = "";
            skip.text = "";
            cover.sprite = null;
            cover.color = Color.black;
            SequenceStage = kind + " ending credits";
            creditsPlaying = true;
            yield return credits.Play(creditsFadeSeconds, creditsPageSeconds);
            creditsPlaying = false;
            ReturnToMenu(true);
        }
        private IEnumerator Fade(Color color, float from, float to)
        {
            cover.sprite = null;
            yield return Animate(fadeSeconds,t => { color.a = Mathf.Lerp(from,to,t); cover.color = color; });
        }
        private static IEnumerator Wait(float duration) { yield return new WaitForSecondsRealtime(Mathf.Max(.01f,duration)); }
        private static IEnumerator Animate(float duration, System.Action<float> action)
        {
            float elapsed = 0; duration = Mathf.Max(.01f,duration);
            while (elapsed < duration) { action(elapsed / duration); elapsed += Time.unscaledDeltaTime; yield return null; }
            action(1);
        }
        private void ReturnToMenu(bool finishedViewing)
        {
            if (returning || (!finishedViewing && !state.CanSkip)) return;
            returning = true;
            StopAllCoroutines();
            creditsPlaying = false;
            if (credits != null) credits.Hide();
            if (finishedViewing) EndingRecords.Record(state.Kind);
            if (scratchTool != null) Destroy(scratchTool);
            RestoreControls(); state.Finish();
            SceneManager.LoadScene(mainMenuScene);
        }
        private void CaptureControls()
        {
            controlsCaptured = true;
            oldPlayerInput = player.InputEnabled; oldInteractorEnabled = interactor != null && interactor.enabled;
            oldCursor = Cursor.lockState; oldCursorVisible = Cursor.visible;
            oldCameraPosition = view.transform.position; oldCameraRotation = view.transform.rotation;
            oldCustomerEnabled = customer != null && customer.enabled;
            if(customer != null) customer.enabled=false; // An approaching NPC must not begin dialogue during a cutscene.
            oldCanvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include);
            canvasStates = new bool[oldCanvases.Length];
            for (int i=0;i<oldCanvases.Length;i++) { canvasStates[i]=oldCanvases[i].enabled; if (oldCanvases[i]!=overlay) oldCanvases[i].enabled=false; }
            player.SetInputEnabled(false);
            if (interactor != null) interactor.enabled=false;
            Cursor.visible=false;
            overlay.enabled=true;
        }
        private void RestoreControls()
        {
            if (!controlsCaptured) return;
            controlsCaptured=false;
            if (view != null) view.transform.SetPositionAndRotation(oldCameraPosition, oldCameraRotation);
            if (player != null) player.SetInputEnabled(oldPlayerInput);
            if (interactor != null) interactor.enabled=oldInteractorEnabled;
            if (customer != null) customer.enabled=oldCustomerEnabled;
            Cursor.lockState=oldCursor; Cursor.visible=oldCursorVisible;
            for (int i=0;i<oldCanvases.Length;i++) if (oldCanvases[i]!=null) oldCanvases[i].enabled=canvasStates[i];
            if (overlay != null) overlay.enabled=false;
        }
        private void OnDisable()
        {
            StopAllCoroutines();
            creditsPlaying = false;
            if (credits != null) credits.Hide();
            RestoreControls();
        }
        private void BuildOverlay()
        {
            var go = new GameObject("Ending overlay",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler));
            go.transform.SetParent(transform,false); overlay=go.GetComponent<Canvas>();
            overlay.renderMode=RenderMode.ScreenSpaceOverlay; overlay.sortingOrder=30000;
            var scaler=go.GetComponent<CanvasScaler>(); scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=new Vector2(1920,1080); scaler.matchWidthOrHeight=.5f;
            cover=Child<Image>("Fade / ending artwork",go.transform); Stretch(cover.rectTransform); cover.color=Color.clear; cover.raycastTarget=false;
            title=Child<TextMeshProUGUI>("Ending title",go.transform); Stretch(title.rectTransform); title.alignment=TextAlignmentOptions.Center;
            title.font=Resources.Load<TMP_FontAsset>("UI/Fonts/GalmuriMono11/GalmuriMono11 TMP"); title.fontSize=44; title.color=new Color(.95f,.91f,.82f); title.raycastTarget=false;
            skip=Child<TextMeshProUGUI>("Repeat viewing skip",go.transform); Stretch(skip.rectTransform); skip.rectTransform.offsetMin=new Vector2(20,35); skip.rectTransform.offsetMax=new Vector2(-20,-20);
            // (v147) 건너뛰기 안내는 게임 속 도트 글꼴(Galmuri)
            TMP_FontAsset pixelFont = Resources.Load<TMP_FontAsset>("UI/Fonts/GalmuriMono11/GalmuriMono11 TMP");
            skip.font = pixelFont != null ? pixelFont : title.font; skip.fontSize=20; skip.alignment=TextAlignmentOptions.BottomRight; skip.raycastTarget=false;
            var creditsRoot = new GameObject("EndingCreditsCanvas", typeof(RectTransform), typeof(EndingCreditsController));
            creditsRoot.transform.SetParent(go.transform, false);
            credits = creditsRoot.GetComponent<EndingCreditsController>();
            credits.Build(title.font);
            overlay.enabled=false;
        }
#if UNITY_EDITOR
        public bool PreviewCreditsPage(int index)
        {
            if (index < 0 || index > 1 || IsBusy || returning || credits == null) return false;
            if (!previewCredits) CaptureControls();
            cover.sprite = null;
            cover.color = Color.black;
            title.text = skip.text = "";
            credits.ShowPreview(index);
            previewCredits = true;
            StartCoroutine(CaptureCreditsPreview(index));
            return true;
        }

        public void CloseCreditsPreview()
        {
            if (!previewCredits) return;
            previewCredits = false;
            credits.Hide();
            RestoreControls();
        }

        private IEnumerator CaptureCreditsPreview(int index)
        {
            yield return new WaitForEndOfFrame();
            yield return new WaitForEndOfFrame();
            string folder = System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName,
                "Docs", "EndingCreditsPreview");
            System.IO.Directory.CreateDirectory(folder);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, $"Page0{index + 1}.png"));
        }
#endif
        private static T Child<T>(string label, Transform parent) where T : Component
        { var go=new GameObject(label,typeof(RectTransform),typeof(T)); go.transform.SetParent(parent,false); return go.GetComponent<T>(); }
        private static void Stretch(RectTransform rect) { rect.anchorMin=Vector2.zero; rect.anchorMax=Vector2.one; rect.offsetMin=rect.offsetMax=Vector2.zero; }
    }
}
