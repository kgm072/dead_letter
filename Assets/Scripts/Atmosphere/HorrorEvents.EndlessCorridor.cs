using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DeadLetter.Atmosphere
{
    /// <summary>
    /// 04 끝나지 않는 복도 (2일차부터)
    ///  1) 전조: 복도에 있을 때 무작위로 화면이 점점 극도로 어두워진다.
    ///  2) 전조 중에 움직이면(WASD) 돌입: 매우 어두움 + 복도가 계속 늘어난다
    ///     (평소 속도로 걸을 수 있지만 몇 m 너머는 완전한 어둠이고, 복도 가운데를 계속 돌게 되어 끝에 닿지 않음).
    ///  3) 탈출: 전조·돌입 모두 정해진 시간이 지나면 암전이 서서히 풀리며 자동으로 끝난다.
    ///     전조 중에 일정 시간 아무 입력이 없어도 암전이 풀리며 끝난다(돌입하지 않음).
    /// 모든 값은 F1 개발자 모드에서 바꿀 수 있다.
    /// </summary>
    public sealed partial class HorrorEvents
    {
        public enum EndlessPhase { Idle, Precursor, Active, Recover }

        [Header("04 끝나지 않는 복도")]
        [SerializeField] private bool endlessEnabled = true;
        [SerializeField, Min(2)] private int endlessFromDay = 2;
        [Tooltip("복도에 있는 동안 전조가 시작되는 간격 (초, 최소~최대 무작위)")]
        [SerializeField] private Vector2 endlessInterval = new(70f, 150f);
        [Tooltip("전조: 이 시간 안에 움직이지 않으면 암전이 풀리며 끝남 (초)")]
        [SerializeField, Min(2f)] private float endlessPrecursorTime = 12f;
        [Tooltip("전조: 이 시간 동안 아무 입력이 없으면 암전이 풀리며 끝남 (초)")]
        [SerializeField, Min(1f)] private float endlessIdleEscape = 6f;
        [Tooltip("돌입 후 이 시간이 지나면 암전이 풀리며 탈출 (초)")]
        [SerializeField, Min(3f)] private float endlessActiveTime = 25f;
        [Tooltip("암전이 풀리는 데 걸리는 시간 (초)")]
        [SerializeField, Min(0.5f)] private float endlessRecoverTime = 4f;
        [SerializeField, Range(0f, 1f)] private float endlessPrecursorDark = 0.86f;
        [SerializeField, Range(0f, 1f)] private float endlessActiveDark = 0.3f;
        [Tooltip("돌입 중 시야가 길게 늘어나는 정도 (FOV 증가, 도)")]
        [SerializeField, Range(0f, 40f)] private float endlessStretchFov = 18f;

        private EndlessPhase endlessPhase = EndlessPhase.Idle;
        /// <summary>끝없는 복도 전조·돌입 중인지 (발소리 연출용)</summary>
        public static bool EndlessHorrorActive { get; private set; }
        /// <summary>전조가 끝나고 끝없는 복도에 완전히 들어간 상태 (UI 깨짐·어두워짐은 이때부터)</summary>
        public static bool EndlessFullyActive { get; private set; }
        private float endlessPhaseStart, endlessNextTry = -1f, endlessLastInput;
        private float endlessDark, endlessRecoverFrom;
        private Vector3 endlessAxis;
        private float endlessLo, endlessHi;
        private Camera endlessCam;
        private float endlessBaseFov = -1f;
        private AudioSource drone;
        private Texture2D vignetteTex;
        private Texture2D noiseTex;
        private Color32[] noisePixels;
        private readonly System.Random endlessRng = new(23);
        private float endlessWalked;        // 돌입 후 걸은 거리
        private Vector3 endlessPrevPos;
        private bool endlessHavePrev;
        private float endlessLoopLo, endlessLoopHi;   // 이 구간을 계속 돌게 된다 (양 끝은 어둠 너머)
        private float endlessFogWeight;               // 0 평소 ~ 1 몇 m 너머 완전히 어둠
        private float endlessCorridorLightK = 1f;     // 복도 전등 밝기 (돌입 중 꺼짐)
        private Light endlessLantern;                 // 플레이어 주변만 은은하게 (어디서나 똑같이 보이게)
        private readonly System.Collections.Generic.Dictionary<Light, float> endlessOtherLights = new();
        private GameObject endlessVoid;               // 복도 양 끝을 막는 검은 벽 (교차로·옆 복도·열린 문·사람 등 가림)
        private Material endlessVoidMat;
        [Tooltip("돌입 중 이 거리(m) 너머는 완전히 어둠 → 복도 양 끝·옆 복도·문이 보이지 않음")]
        [SerializeField, Range(2.5f, 10f)] private float endlessSightDistance = 6.5f;
        /// <summary>실제로 쓰는 시야 거리: 너무 어두워 정면이 안 보이던 것 → 조금 더 멀리 보이게</summary>
        private float EndlessSight => endlessSightDistance * 1.2f;

        private bool EndlessBusy => endlessPhase != EndlessPhase.Idle;
        public EndlessPhase EndlessState => endlessPhase;

        // ---------- 개발자 모드(F1) ----------
        public bool EndlessEnabled { get => endlessEnabled; set { endlessEnabled = value; if (!value) DebugEndlessEscape(); } }
        public int EndlessFromDay { get => endlessFromDay; set => endlessFromDay = Mathf.Clamp(value, 2, 3); }
        public Vector2 EndlessInterval { get => endlessInterval; set { endlessInterval = value; endlessNextTry = Time.time + Random.Range(value.x, value.y); } }
        public float EndlessPrecursorTime { get => endlessPrecursorTime; set => endlessPrecursorTime = Mathf.Max(2f, value); }
        public float EndlessIdleEscape { get => endlessIdleEscape; set => endlessIdleEscape = Mathf.Max(1f, value); }
        public float EndlessActiveTime { get => endlessActiveTime; set => endlessActiveTime = Mathf.Max(3f, value); }

        public string EndlessStatus
        {
            get
            {
                string phase = endlessPhase switch
                {
                    EndlessPhase.Precursor => $"전조 중 ({Time.time - endlessPhaseStart:0}s)",
                    EndlessPhase.Active => $"돌입 중 ({Time.time - endlessPhaseStart:0}/{endlessActiveTime:0}s, 걸은 거리 {endlessWalked:0.0}m)",
                    EndlessPhase.Recover => "암전 풀리는 중",
                    _ => endlessNextTry > 0f ? $"대기 (다음 시도 {Mathf.Max(0f, endlessNextTry - Time.time):0}s 뒤, 복도에서만)" : "대기"
                };
                return $"끝없는 복도 {(endlessEnabled ? "켜짐" : "꺼짐")} · {endlessFromDay}일차부터 · 간격 {endlessInterval.x:0}~{endlessInterval.y:0}s · " +
                       $"전조 {endlessPrecursorTime:0}s · 무입력 탈출 {endlessIdleEscape:0}s · 돌입 {endlessActiveTime:0}s · {phase}";
            }
        }

        /// <summary>전조 시작 (복도가 아니면 가장 가까운 복도 가운데로 옮긴다)</summary>
        public bool DebugEndlessPrecursor()
        {
            if (!ready || Day < 2) return false;   // 2일차부터만
            ResetEndless();
            if (!PickArm(player.transform.position, out _) && !MoveToNearestArm()) return false;
            return StartPrecursor();
        }

        /// <summary>전조 없이 바로 돌입</summary>
        public bool DebugEndlessActive()
        {
            if (!DebugEndlessPrecursor()) return false;
            StartActive();
            return true;
        }

        public bool DebugEndlessEscape()
        {
            if (endlessPhase == EndlessPhase.Idle) return false;
            if (endlessPhase != EndlessPhase.Recover) BeginRecover();
            return true;
        }

        // ---------- 준비 ----------

        private void CreateEndless()
        {
            // 화면 가장자리가 더 어두운 원형 그라데이션
            const int n = 128;
            vignetteTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy) / 1.2f;
                float a = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((r - 0.15f) / 0.75f));
                px[y * n + x] = new Color32(0, 0, 0, (byte)(a * 255f));
            }
            vignetteTex.SetPixels32(px);
            vignetteTex.Apply(false, true);

            // 낮게 웅웅거리는 소리
            const int rate = 44100;
            int count = rate * 4;
            var data = new float[count];
            var rng = new System.Random(5);
            float brown = 0f;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)rate;
                brown = Mathf.Clamp(brown + (float)(rng.NextDouble() * 2.0 - 1.0) * 0.02f, -1f, 1f) * 0.998f;
                float hum = Mathf.Sin(2f * Mathf.PI * 41f * t) * 0.35f + Mathf.Sin(2f * Mathf.PI * 55.5f * t) * 0.2f;
                float swell = 0.75f + 0.25f * Mathf.Sin(2f * Mathf.PI * 0.25f * t);
                data[i] = (hum * swell + brown * 0.9f) * 0.6f;
            }
            AudioClip clip = AudioClip.Create("Endless Corridor Drone", count, 1, rate, false);
            clip.SetData(data, 0);
            drone = gameObject.AddComponent<AudioSource>();
            drone.clip = clip;
            drone.loop = true;
            drone.playOnAwake = false;
            drone.spatialBlend = 0f;
            drone.volume = 0f;

            endlessNextTry = Time.time + Random.Range(endlessInterval.x, endlessInterval.y);
            CreateScreenFx();
        }

        // ---------- 복도 구간 ----------

        /// <summary>지금 위치의 복도(교차로 → 방 문) 방향과, 계속 되돌릴 가운데 구간</summary>
        private bool PickArm(Vector3 p, out Vector3 axis)
        {
            Vector3 d = p - hub; d.y = 0f;
            axis = Mathf.Abs(d.x) > Mathf.Abs(d.z) ? new Vector3(Mathf.Sign(d.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(d.z));
            float lateral = Mathf.Abs(Vector3.Dot(d, new Vector3(axis.z, 0f, axis.x)));
            if (lateral > corridorHalfWidth + 0.25f) return false;
            float armLen = -1f;
            foreach (Room r in rooms)
                if (Vector3.Dot(r.inward, axis) > 0.9f) armLen = Vector3.Dot(r.doorway - hub, axis);
            if (armLen < 0f) return false;
            float lo = corridorHalfWidth + 1.6f, hi = armLen - 1.6f;
            if (hi - lo < 4f) return false;
            float s = Vector3.Dot(d, axis);
            if (s < lo + 0.3f || s > hi - 0.3f) return false;
            endlessLo = lo; endlessHi = hi;
            return true;
        }

        private bool MoveToNearestArm()
        {
            Vector3 p = player.transform.position;
            Room best = null; float bestD = float.MaxValue;
            foreach (Room r in rooms)
            {
                float dist = Vector3.Distance(new Vector3(p.x, 0f, p.z), r.doorway);
                if (dist < bestD) { bestD = dist; best = r; }
            }
            if (best == null) return false;
            float armLen = Vector3.Dot(best.doorway - hub, best.inward);
            Vector3 target = hub + best.inward * (armLen * 0.5f);
            target.y = p.y;
            bool cc = playerController != null && playerController.enabled;
            if (cc) playerController.enabled = false;
            player.transform.SetPositionAndRotation(target, Quaternion.LookRotation(best.inward));
            if (cc) playerController.enabled = true;
            Physics.SyncTransforms();
            lastRegion = Region.Corridor;
            return PickArm(target, out _);
        }

        // ---------- 매 프레임 ----------

        private void UpdateEndless(Region region, Vector3 p)
        {
            bool anyInput = ReadAnyInput(out bool moving);
            if (anyInput) endlessLastInput = Time.time;
            float t = Time.time - endlessPhaseStart;
            if ((endlessPhase == EndlessPhase.Precursor || endlessPhase == EndlessPhase.Active) && Day < 2) BeginRecover();

            switch (endlessPhase)
            {
                case EndlessPhase.Idle:
                    endlessDark = 0f;
                    if (!endlessEnabled || Day < Mathf.Max(2, endlessFromDay) || region != Region.Corridor) break;
                    if (player != null && !player.InputEnabled) break;
                    if (endlessNextTry < 0f) endlessNextTry = Time.time + Random.Range(endlessInterval.x, endlessInterval.y) * EndlessIntervalScale;
                    if (Time.time >= endlessNextTry)
                    {
                        if (PickArm(p, out _)) StartPrecursor();
                        else endlessNextTry = Time.time + 5f;   // 복도 가운데가 아니면 조금 뒤 다시
                    }
                    break;

                case EndlessPhase.Precursor:
                    // (v134) 새 진입 규칙: 암전 + 심장 박동 3초
                    //   - 처음 1초 동안의 입력은 세지 않음
                    //   - 1~3초 사이에 입력(키·마우스)이 하나라도 있으면 → 3초가 다 되면 무한 복도 돌입
                    //   - 3초 동안 아무 입력이 없으면 → 3초가 다 되면 탈출 (어둠이 풀림)
                    endlessDark = Mathf.Lerp(0f, 0.97f, Mathf.SmoothStep(0f, 1f, t / 0.5f));   // 빠르게 암전
                    if (drone != null) drone.volume = 0.12f * endlessDark;
                    if (precursorBeats < 4 && t >= precursorBeats * 0.78f)
                    {
                        PlayAt(HeartClip, BehindCamera(0.5f, 0f), 0.95f, 1f);   // 등 뒤에서 심장 박동
                        precursorBeats++;
                    }
                    // 전조 중에 복도를 벗어나면(방·교차로) 돌입하지 않고 풀림 → 엉뚱한 자리에서 돌입해 벽 속에 끼던 문제
                    if (region != Region.Corridor || !PickArm(p, out Vector3 nowAxis) || Vector3.Dot(nowAxis, endlessAxis) < 0.9f) { BeginRecover(); break; }
                    if (t >= 1f && anyInput) precursorInput = true;
                    if (t >= PrecursorSeconds)
                    {
                        if (precursorInput) StartActive();   // 입력이 있었음 → 돌입
                        else BeginRecover();                 // 가만히 있었음 → 탈출
                    }
                    break;

                case EndlessPhase.Active:
                    if (region == Region.Room) { BeginRecover(); break; }   // 혹시 방 안으로 들어가 있으면 바로 탈출
                    endlessDark = Mathf.MoveTowards(endlessDark, endlessActiveDark * 0.7f, Time.deltaTime * 0.8f);   // 화면 어둡게 덮는 정도 조금 줄임
                    if (drone != null) drone.volume = Mathf.MoveTowards(drone.volume, 0.38f, Time.deltaTime * 0.3f);
                    // 걸을수록 복도가 늘어나 보이게 (돌입 직후 조금 + 걸은 거리만큼)
                    UpdateStretch(Mathf.Clamp01(0.25f * Mathf.Clamp01(t / 4f) + endlessWalked / 30f));
                    SetEndlessWorld(Mathf.MoveTowards(endlessFogWeight, 1f, Time.deltaTime * 2.5f));
                    if (t > endlessActiveTime * EndlessActiveScale) BeginRecover();   // 3일차는 더 길게 (v112)
                    break;

                case EndlessPhase.Recover:
                    // 1) 완전히 깜깜해짐 (소리도 사라짐)
                    // 전조에서 끝날 때는 깜깜해지는 단계 없이 지금 어둠에서 바로 서서히 풀림
                    float blackIn = endlessRecoverFromActive ? (endlessFastBlack ? 0.06f : 1.1f) : 0f;
                    if (t < blackIn)
                    {
                        float a = Mathf.SmoothStep(0f, 1f, t / blackIn);
                        endlessBlack = a;
                        if (drone != null) drone.volume = endlessRecoverDrone * (1f - a);
                        break;
                    }
                    // 2) 깜깜한 동안 원래 복도로 되돌림 (검은 벽·꺼진 전등·시야 모두 원래대로)
                    if (!endlessRecoverCleaned)
                    {
                        endlessRecoverCleaned = true;
                        if (endlessRecoverFromActive) endlessDark = 0f;
                        if (endlessRecoverFromActive && drone != null) { drone.Stop(); drone.volume = 0f; }
                        DestroyEndlessScenery();
                        endlessVoid = null;
                        SetEndlessWorld(0f);
                        UpdateStretch(0f);
                    }
                    // 3) 눈을 뜨듯 천천히 밝아짐 (조금 깜빡이며)
                    float hold = endlessRecoverFromActive ? 0.35f : 0f;
                    float k = Mathf.Clamp01((t - blackIn - hold) / endlessRecoverTime);
                    float open = Mathf.SmoothStep(0f, 1f, k);
                    if (endlessRecoverFromActive)
                    {
                        float blink = k < 0.45f ? Mathf.Max(0f, Mathf.Sin(k * 38f)) * 0.18f * (1f - k / 0.45f) : 0f;
                        endlessBlack = Mathf.Clamp01(1f - open + blink);
                    }
                    else
                    {
                        endlessDark = endlessRecoverFrom * (1f - open);
                        if (drone != null) drone.volume = endlessRecoverDrone * (1f - open);
                    }
                    if (k >= 1f) ResetEndless();
                    break;
            }
        }

        private float stretchK, endlessRecoverStretch, endlessRecoverDrone;
        private float endlessBlack;          // 탈출할 때 완전히 깜깜하게 덮는 정도
        private bool endlessRecoverCleaned, endlessRecoverFromActive;

        private void UpdateStretch(float k)
        {
            stretchK = k;
            if (endlessCam == null) endlessCam = Camera.main;
            if (endlessCam == null) return;
            if (endlessBaseFov < 0f) endlessBaseFov = endlessCam.fieldOfView;
            // 시야가 넓어지며 복도 끝이 멀어져 보임 + 살짝 숨쉬듯 흔들림
            float wobble = endlessPhase == EndlessPhase.Active ? Mathf.Sin(Time.time * 0.9f) * 1.5f * k : 0f;
            endlessCam.fieldOfView = endlessBaseFov + endlessStretchFov * k + wobble;
        }

        private bool ReadAnyInput(out bool moving)
        {
            moving = false;
            Keyboard kb = Keyboard.current;
            Mouse mouse = Mouse.current;
            bool any = false;
            if (kb != null)
            {
                moving = kb.wKey.isPressed || kb.aKey.isPressed || kb.sKey.isPressed || kb.dKey.isPressed;
                any = kb.anyKey.isPressed;
            }
            if (mouse != null)
                any |= mouse.delta.ReadValue().sqrMagnitude > 4f || mouse.leftButton.isPressed || mouse.rightButton.isPressed;
            return any || moving;
        }

        private const float PrecursorSeconds = 3f;
        private bool precursorInput;
        private int precursorBeats;

        private bool StartPrecursor()
        {
            if (!PickArm(player.transform.position, out endlessAxis)) return false;
            endlessPhase = EndlessPhase.Precursor;
            endlessPhaseStart = Time.time;
            endlessLastInput = Time.time;
            endlessWalked = 0f;
            endlessHavePrev = false;
            precursorInput = false;
            precursorBeats = 0;
            if (drone != null && !drone.isPlaying) { drone.volume = 0f; drone.Play(); }
            return true;
        }

        private void StartActive()
        {
            if (endlessPhase != EndlessPhase.Precursor) return;
            endlessPhase = EndlessPhase.Active;
            endlessPhaseStart = Time.time;
            HideFaceNow();
            // 계속 돌 구간: 양 끝이 시야(어둠) 너머에 있도록 복도 가운데만
            float f = Mathf.Min(EndlessSight + 0.3f, (endlessHi - endlessLo - 3f) * 0.5f);
            f = Mathf.Max(0.5f, f);
            endlessLoopLo = endlessLo + f;
            endlessLoopHi = endlessHi - f;
            if (endlessLoopHi - endlessLoopLo < 3f) { float c = (endlessLoopLo + endlessLoopHi) * 0.5f; endlessLoopLo = c - 1.5f; endlessLoopHi = c + 1.5f; }
            // 되돌리는 거리를 1m 단위로 → 1m 마다 반복되는 복도 껍데기 무늬와 딱 맞아서 옮겨져도 똑같이 보임
            endlessLoopHi = endlessLoopLo + Mathf.Max(3f, Mathf.Floor(endlessLoopHi - endlessLoopLo));
            endlessHavePrev = false;
            CreateVoidWalls();
            CreateCorridorShell();
            // 돌입한 순간 한 번만 지지직 (화면 + 소리) → 공포 현상에 들어왔다는 신호
            glitchStart = Time.unscaledTime;
            PlayGlitchSound();
            if (buzz != null) { buzz.volume = flickerVolume * 1.4f; buzz.time = Random.Range(0f, 0.8f); buzz.Play(); glitchBuzz = true; }
        }

        private void BeginRecover()
        {
            endlessRecoverFrom = endlessDark;
            endlessRecoverStretch = stretchK;
            endlessRecoverDrone = drone != null ? drone.volume : 0f;
            endlessRecoverCleaned = false;
            endlessRecoverFromActive = endlessPhase == EndlessPhase.Active;
            endlessPhase = EndlessPhase.Recover;
            endlessPhaseStart = Time.time;
            if (buzz != null && buzz.isPlaying && !flickering) buzz.Stop();
        }

        /// <summary>방 바꾸기로 옮겨진 직후에는 한동안 끝없는 복도가 시작되지 않게</summary>
        private void DelayEndlessAfterTeleport()
        {
            endlessNextTry = Mathf.Max(endlessNextTry, Time.time + 10f);
        }

        /// <summary>(v124) 붙잡힘 실패: 암전을 바로 (서서히 어두워지지 않음)</summary>
        private bool endlessFastBlack;

        private void ResetEndless()
        {
            endlessFastBlack = false;
            endlessPhase = EndlessPhase.Idle;
            endlessDark = 0f;
            stretchK = 0f;
            if (endlessCam != null && endlessBaseFov > 0f) endlessCam.fieldOfView = endlessBaseFov;
            endlessBaseFov = -1f;
            if (drone != null) { drone.Stop(); drone.volume = 0f; }
            SetEndlessWorld(0f);
            endlessBlack = 0f;
            DestroyEndlessScenery();
            endlessVoid = null;
            endlessNextTry = Time.time + Random.Range(endlessInterval.x, endlessInterval.y) * EndlessIntervalScale;   // 3일차는 더 잦게 (v112)
        }

        /// <summary>
        /// 복도 구간 양 끝(교차로 쪽, 방 문 쪽)에 완전히 검은 벽을 세운다.
        /// 벽은 항상 시야 거리 너머에 있어서 어둠과 구분되지 않고, 그 너머의 열린 문·등·사람은 전혀 보이지 않는다.
        /// </summary>
        private void CreateVoidWalls()
        {
            DestroyEndlessScenery();
            if (endlessVoidMat == null)
            {
                Shader sh = Shader.Find("DeadLetter/FlatDark");
                if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
                endlessVoidMat = new Material(sh) { name = "Endless Void (Black)" };
                if (endlessVoidMat.HasProperty("_BaseColor")) endlessVoidMat.SetColor("_BaseColor", Color.black);
                if (endlessVoidMat.HasProperty("_Color")) endlessVoidMat.SetColor("_Color", Color.black);
                if (endlessVoidMat.HasProperty("_SelfBrightness")) endlessVoidMat.SetFloat("_SelfBrightness", 0f);
                if (endlessVoidMat.HasProperty("_Cull")) endlessVoidMat.SetFloat("_Cull", 0f);
            }
            endlessVoid = new GameObject("Endless Corridor Void");
            endlessVoid.transform.SetParent(transform, false);
            float width = corridorHalfWidth * 2f + 2f;
            float floorY = player.transform.position.y - 1f;
            // 교차로 쪽 끝(옆 복도 입구 앞)과 방 문 쪽 끝(문 앞)
            AddVoidWall(hub + endlessAxis * (endlessLo - 0.2f), width, floorY);
            AddVoidWall(hub + endlessAxis * (endlessHi + 0.2f), width, floorY);
        }

        private void AddVoidWall(Vector3 center, float width, float floorY)
        {
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "Void Wall";
            if (q.TryGetComponent(out Collider c)) Destroy(c);
            q.transform.SetParent(endlessVoid.transform, false);
            q.transform.position = new Vector3(center.x, floorY + 3f, center.z);
            q.transform.rotation = Quaternion.LookRotation(endlessAxis, Vector3.up);
            q.transform.localScale = new Vector3(width, 8f, 1f);
            var r = q.GetComponent<MeshRenderer>();
            r.sharedMaterial = endlessVoidMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        /// <summary>
        /// 돌입 중 세상: 몇 m 너머는 완전히 어둠, 복도 전등은 끄고 플레이어 주변만 은은하게 밝힌다.
        /// → 어디에 서 있든 보이는 모습이 같아서, 복도를 한 바퀴 돌려도 티가 나지 않는다.
        /// </summary>
        private void SetEndlessWorld(float k)
        {
            k = Mathf.Clamp01(k);
            endlessFogWeight = k;
            HorrorAtmosphere.FogNear = EndlessSight * 0.4f;
            HorrorAtmosphere.FogFar = EndlessSight;
            HorrorAtmosphere.FogWeight = k;

            float lightK = 1f - k;
            if (Mathf.Abs(lightK - endlessCorridorLightK) > 0.001f)
            {
                endlessCorridorLightK = lightK;
                ApplyZone(0, lightK);
                // 방 등이 복도 끝을 비추면 위치마다 밝기가 달라져 옮겨진 게 티가 남 → 다른 등도 모두 끔
                if (endlessOtherLights.Count == 0 && lightK < 1f)
                    foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                    {
                        if (!l.enabled || l == endlessLantern || corridorLights.Contains(l) || l.transform.IsChildOf(transform)) continue;
                        if (l.type != LightType.Point && l.type != LightType.Spot) continue;
                        endlessOtherLights[l] = l.intensity;
                    }
                foreach (var kv in endlessOtherLights)
                {
                    if (kv.Key == null) continue;
                    if (HorrorAtmosphere.ControlsLight(kv.Key)) HorrorAtmosphere.SetLightMultiplier(kv.Key, lightK);
                    else kv.Key.intensity = kv.Value * lightK;
                }
                if (lightK >= 0.999f) endlessOtherLights.Clear();
            }

            // (예전 손전등 빛은 없앰: 반복 복도 천장 등이 밝힌다)
            if (endlessLantern != null)
            {
                endlessLantern.enabled = k > 0.001f;
                endlessLantern.range = EndlessSight + 1f;
                endlessLantern.intensity = 2.0f * k;   // 가운데가 너무 밝지 않게 (예전 2.8)
            }
        }

        /// <summary>
        /// 걸음은 평소 속도 그대로. 구간 끝을 넘으면 반대쪽 끝의 같은 자리로 옮긴다.
        /// 양 끝은 어둠 너머라 보이지 않고, 조명도 플레이어를 따라다녀서 옮겨진 걸 알아차리기 어렵다.
        /// </summary>
        private void LoopInArm()
        {
            Transform t = player.transform;
            Vector3 pos = t.position;
            if (endlessHavePrev) endlessWalked += Mathf.Abs(Vector3.Dot(pos - endlessPrevPos, endlessAxis));
            Vector3 rel = new Vector3(pos.x - hub.x, 0f, pos.z - hub.z);
            float s = Vector3.Dot(rel, endlessAxis);
            float len = endlessLoopHi - endlessLoopLo;
            if (len > 0.5f && (s > endlessLoopHi || s < endlessLoopLo))
            {
                float ns = endlessLoopLo + Mathf.Repeat(s - endlessLoopLo, len);
                // 옆으로는 복도 폭 안쪽으로만 (복도 밖 위치에서 옮겨져 벽 속에 끼지 않게)
                Vector3 side = new Vector3(endlessAxis.z, 0f, -endlessAxis.x);
                float lat = Vector3.Dot(rel, side);
                float maxLat = Mathf.Max(0.2f, corridorHalfWidth - 0.45f);
                float clampedLat = Mathf.Clamp(lat, -maxLat, maxLat);
                bool cc = playerController != null && playerController.enabled;
                if (cc) playerController.enabled = false;
                t.position = pos + endlessAxis * (ns - s) + side * (clampedLat - lat);
                if (cc) playerController.enabled = true;
                Physics.SyncTransforms();
            }
            endlessPrevPos = t.position;
            endlessHavePrev = true;
        }

        // ---------- 화면 ----------
        // 화면 효과는 개발자 창(정렬 200)보다 아래(150)의 캔버스에 그린다 → F1 창은 어두워지지 않음

        private const int ScreenFxSortingOrder = 150;
        private RawImage fxDark, fxVignette, fxNoise;

        private void CreateScreenFx()
        {
            var go = new GameObject("Horror Screen FX", typeof(RectTransform), typeof(Canvas));
            go.transform.SetParent(transform, false);
            Canvas canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = ScreenFxSortingOrder;
            fxDark = MakeLayer(go.transform, "Dark", Texture2D.whiteTexture);
            fxVignette = MakeLayer(go.transform, "Vignette", vignetteTex);
            const int w = 160, h = 90;
            noiseTex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            noisePixels = new Color32[w * h];
            fxNoise = MakeLayer(go.transform, "Noise", noiseTex);
        }

        private static RawImage MakeLayer(Transform parent, string name, Texture tex)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(RawImage));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            RawImage img = go.GetComponent<RawImage>();
            img.texture = tex;
            img.raycastTarget = false;
            img.enabled = false;
            return img;
        }

        private void LateUpdate()
        {
            ApplyCameraShake();   // (v121) 손·붙잡힘 때 화면 떨림
            EndlessHorrorActive = endlessPhase == EndlessPhase.Precursor || endlessPhase == EndlessPhase.Active;
            EndlessFullyActive = endlessPhase == EndlessPhase.Active;
            if (endlessPhase == EndlessPhase.Active && player != null && endlessFogWeight > 0.97f) LoopInArm();
            else endlessHavePrev = false;
            if (fxDark == null) return;
            float swap = SwapGlitchStrength();
            float dark = endlessDark;

            // 화면 전체 어둡게 (+ 방 바뀔 때 지지직의 어두움)
            float a = Mathf.Clamp01(dark * 0.82f + swap * 0.55f * (1f - dark));
            a = Mathf.Max(a, endlessBlack);   // 탈출 중 완전한 암전
            a = Mathf.Max(a, StareBlack);      // 얼굴을 빤히 보다가 눈을 감았다 뜨는 연출
            dark = Mathf.Max(dark, StareDark);  // 빤히 볼수록 가장자리부터 어두워짐
            fxDark.enabled = a > 0.002f;
            fxDark.color = new Color(0f, 0f, 0f, a);

            // 가장자리는 완전히 검게
            fxVignette.enabled = dark > 0.002f;
            if (fxVignette.enabled)
            {
                fxVignette.color = new Color(1f, 1f, 1f, Mathf.Clamp01(dark * 1.15f));
                float pad = Screen.width * 0.15f * (1f - dark);
                fxVignette.rectTransform.offsetMin = new Vector2(-pad, -pad);
                fxVignette.rectTransform.offsetMax = new Vector2(pad, pad);
            }

            // 지지직: 방 바뀔 때 + 끝없는 복도에 돌입한 순간 한 번
            fxNoise.enabled = swap > 0.01f;
            if (fxNoise.enabled) FillNoise(swap, true);
        }

        private void FillNoise(float strength, bool bands)
        {
            const int w = 160, h = 90;
            for (int y = 0; y < h; y++)
            {
                bool band = bands && endlessRng.NextDouble() < 0.15;
                for (int x = 0; x < w; x++)
                {
                    byte v = (byte)endlessRng.Next(0, band ? 230 : 180);
                    byte a = (byte)Mathf.Clamp((band ? 0.92f : 0.58f) * strength * 255f * (0.45f + v / 360f), 0, 255);
                    noisePixels[y * w + x] = new Color32((byte)Mathf.Min(255, v + (band ? 50 : 0)), v, (byte)(v * 0.92f), a);
                }
            }
            noiseTex.SetPixels32(noisePixels);
            noiseTex.Apply(false);
            float jitter = (float)(endlessRng.NextDouble() - 0.5) * (bands ? 50f : 8f) * strength;
            fxNoise.rectTransform.offsetMin = new Vector2(jitter, 0f);
            fxNoise.rectTransform.offsetMax = new Vector2(jitter, 0f);
        }
    }
}
