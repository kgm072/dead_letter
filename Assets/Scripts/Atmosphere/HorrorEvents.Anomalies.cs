using System.Collections;
using System.Collections.Generic;
using DeadLetter.Interaction;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadLetter.Atmosphere
{
    /// <summary>
    /// 05 이상현상 (v112) — 일차가 갈수록 세진다.
    ///
    /// [작업 중 이상현상] 작업대 화면을 보고 있거나 작업실·창고·창구 안에 있을 때만(대화 중 제외) 시간이 흐르고, 때가 되면 하나가 일어난다.
    ///   1일차: 뒤에서 발소리 한 번 · 방 불이 잠깐 약해짐                         (작업 35~60초마다)
    ///   2일차: + 뒤에서 노크 · 불이 지직거림 · 화면에 한 프레임 글씨 · 방 문이 저절로 닫히거나 열림 (작업 22~40초마다)
    ///   3일차: + 바로 뒤에서 숨소리 · 정전(심장 소리) · 글씨 여러 번 · 문틈에서 얼굴이 엿봄      (작업 12~25초마다)
    ///
    /// [끝없는 복도 안 이상현상] 끝없는 복도에 완전히 들어간 동안만.
    ///   2일차: 내 발소리를 조금 늦게 따라 하는 발소리(멀리서) · 벽 속 노크 · 어둠 끝에 서 있는 얼굴(다가가도 거리가 그대로)
    ///   3일차: 발소리가 점점 가까워지고 내가 멈춰도 몇 걸음 더 옴 · 노크가 잦아짐 · 한 바퀴 돌 때마다 얼굴이 가까워짐
    ///          · 중간에 복도 등이 꺼짐 → 얼굴이 코앞까지 오면 비명 같은 지지직과 함께 끝남. 끝없는 복도도 더 길고 잦아짐.
    /// 모든 소리는 코드로 만들어서 따로 넣을 파일이 없다.
    /// </summary>
    public sealed partial class HorrorEvents
    {
        [Header("05 이상현상 (일차가 갈수록 세짐)")]
        [SerializeField] private bool workAnomaliesEnabled = true;
        [SerializeField] private bool endlessAnomaliesEnabled = true;
        // (v114) QA: 작업 시간에 비해 너무 드묾 → 간격을 크게 줄임 (예전 값이 씬에 저장돼 있어도 새 값이 쓰이게 이름을 바꿈)
        [Tooltip("작업 중 이상현상 간격 (초, 작업하는 동안만 셈) — 1일차")]
        [SerializeField] private Vector2 workGapDay1 = new(35f, 60f);
        [SerializeField] private Vector2 workGapDay2 = new(22f, 40f);
        [SerializeField] private Vector2 workGapDay3 = new(12f, 25f);

        public bool WorkAnomaliesEnabled { get => workAnomaliesEnabled; set => workAnomaliesEnabled = value; }
        public bool EndlessAnomaliesEnabled { get => endlessAnomaliesEnabled; set => endlessAnomaliesEnabled = value; }

        /// <summary>이상현상 세기 단계 (1~3)</summary>
        private int AnomalyLevel => Mathf.Clamp(Day, 1, 3);
        /// <summary>3일차는 끝없는 복도가 더 길고 (돌입 시간 x1.5) 더 잦음 (간격 x0.6)</summary>
        // (v120) 무한 복도가 너무 길다 → 기본 25초 기준 2일차 약 18초, 3일차 약 26초 (예전 25초 / 37초)
        private float EndlessActiveScale => AnomalyLevel >= 3 ? 1.05f : 0.72f;
        private float EndlessIntervalScale => (AnomalyLevel >= 3 ? 0.6f : 1f) * StageFreqScale;

        // =====================================================================
        //  (v128) 근무 시각 30분마다 압박이 커짐
        //   - 30분(실제 3분)마다 단계가 오름 (23:00 = 0단계, 23:30 = 1단계 … 최대 11단계)
        //   - 단계가 오를 때: 심장 소리 세 번 + 화면 가장자리가 확 충혈됐다가 조금 가라앉음 + 살짝 떨림
        //   - 화면 가장자리 충혈(핏줄)이 단계·일차에 따라 점점 짙어진 채로 남음 (깜빡이지 않음, 천천히 숨 쉬듯)
        //   - 작업 중·무한 복도 이상현상 간격도 단계마다 6%씩 짧아짐 (최대 절반까지)
        // =====================================================================

        private int clockStage = -1;
        private float stageSpike;
        private static Texture2D bloodshotTex;

        private static int ClockStage => Mathf.Clamp(DeadLetter.UI.ShiftClock.Minutes / 30, 0, 11);
        // (v129) 30분마다 이상현상 간격이 줄어드는 것은 삭제 (화면 충혈·심장 소리만 남김)
        private static float StageFreqScale => 1f;

        private float BloodshotAmount
        {
            get
            {
                float dayK = AnomalyLevel >= 3 ? 1f : AnomalyLevel == 2 ? 0.7f : 0.45f;
                float baseA = Mathf.Clamp01(ClockStage / 8f) * dayK * 0.6f;
                float breathe = 1f + 0.08f * Mathf.Sin(Time.time * 1.4f);     // 천천히 숨 쉬듯 (깜빡임 아님)
                return Mathf.Clamp01(baseA * breathe + stageSpike * 0.4f);
            }
        }

        private void UpdateClockPressure()
        {
            int st = ClockStage;
            if (clockStage < 0 || st < clockStage) { clockStage = st; return; }   // 처음 / 날이 바뀜
            if (st > clockStage)
            {
                clockStage = st;
                StartCoroutine(StageSpike(st));
            }
        }

        private IEnumerator StageSpike(int st)
        {
            Debug.Log($"[HorrorEvents] 근무 시각 {DeadLetter.UI.ShiftClock.Text} → 압박 {st}단계 (이상현상 간격 x{StageFreqScale:0.00})");
            float t0 = Time.time;
            int beats = 0;
            while (Time.time - t0 < 3.4f)
            {
                float t = Time.time - t0;
                if (beats < 3 && t >= beats * 0.62f)
                {
                    PlayAt(HeartClip, CameraPos(), 0.55f + beats * 0.15f, 1f, spatial: false);
                    beats++;
                }
                stageSpike = t < 0.4f ? t / 0.4f : t < 1.6f ? 1f : Mathf.Clamp01(1f - (t - 1.6f) / 1.8f);
                yield return null;
            }
            stageSpike = 0f;
        }

        private void DrawBloodshot()
        {
            if (!ready || player == null || Day < 1) return;
            if (!player.InputEnabled && !(taskState != null && taskState.WorkstationViewOpen) && !player.MovementLocked) return;
            float a = BloodshotAmount;
            if (a <= 0.005f) return;
            if (bloodshotTex == null) bloodshotTex = Resources.Load<Texture2D>("DeadLetter/Horror/Bloodshot");
            if (bloodshotTex == null) return;
            Color old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, a);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), bloodshotTex, ScaleMode.StretchToFill, true);
            GUI.color = old;
        }

        private float workTimer, workNext = -1f;
        private int workDay = -1;
        private bool workBusy;
        private string lastWorkEvent = "-";

        public string AnomalyStatus =>
            $"이상현상 {AnomalyLevel}단계 · 작업 중 {(workAnomaliesEnabled ? "켜짐" : "꺼짐")} (다음까지 {Mathf.Max(0f, workNext - workTimer):0}s, 최근: {lastWorkEvent}) · " +
            $"끝없는 복도 안 {(endlessAnomaliesEnabled ? "켜짐" : "꺼짐")}";

        // =====================================================================
        //  매 프레임 (HorrorEvents.Update 에서 부름)
        // =====================================================================

        private void UpdateAnomalies(Region region, int room, Vector3 p)
        {
            UpdateWorkAnomalies(region, room, p);
            UpdateEndlessAnomalies(p);
            UpdateGazePenalty(region, room, p);
            UpdateClockPressure();
        }

        // =====================================================================
        //  (v117) QA: 바닥(또는 천장)만 보고 다니면 하나도 안 무서움
        //  → 바닥·천장을 일정 시간 보고 있으면, 손이 시야를 덮으며 고개를 정면으로 돌려 놓음
        //    (1일차 5초 / 2일차 4초 / 3일차 3초. 3일차는 손이 걷힐 때 얼굴이 잠깐 앞에 있을 때가 있음)
        // =====================================================================

        private float gazeTime, gazeLastCover = -1000f;
        private bool gazeCovering;
        private float handsCover;          // 0 = 없음, 1 = 시야를 거의 덮음
        private static Texture2D darkHandTex;

        private void UpdateGazePenalty(Region region, int room, Vector3 p)
        {
            Camera cam = Camera.main;
            if (cam == null || player == null || gazeCovering) return;
            // (v128) 방 안에서는 손이 안 나옴 — 복도(무한 복도 포함)에서만
            bool can = region == Region.Corridor && player.InputEnabled && !player.MovementLocked && !grabActive &&
                       !(taskState != null && taskState.WorkstationViewOpen) && !DeadLetter.UI.InGamePauseMenu.IsOpen && Time.timeScale > 0.01f;
            if (!can) { gazeTime = Mathf.Max(0f, gazeTime - Time.deltaTime * 2f); return; }
            float fy = cam.transform.forward.y;
            if (Mathf.Abs(fy) > 0.72f) gazeTime += Time.deltaTime;
            else gazeTime = Mathf.Max(0f, gazeTime - Time.deltaTime * 1.5f);
            int lv = AnomalyLevel;
            const float need = 5f;   // (v132) 1·2·3일차 모두 5초
            if (gazeTime >= need && Time.time - gazeLastCover > 4f)
            {
                gazeTime = 0f;
                StartCoroutine(GazeHands(lv));
            }
        }

        private IEnumerator GazeHands(int lv)
        {
            gazeCovering = true;
            Camera cam = Camera.main;
            Vector3 f = cam != null ? cam.transform.forward : player.transform.forward; f.y = 0f;
            if (f.sqrMagnitude < 0.001f) f = player.transform.forward;
            f.Normalize();
            Vector3 eye = cam != null ? cam.transform.position : player.transform.position + Vector3.up * 1.6f;
            PlayAt(BreathClip, eye - f * 0.4f, lv >= 3 ? 0.8f : 0.55f, 0.95f);
            Debug.Log($"[HorrorEvents] 바닥·천장만 봄 → 손이 시야를 덮고 정면으로 ({lv}단계)");
            // 손이 덮임 (0.3초)
            for (float t = 0f; t < 0.3f; t += Time.deltaTime) { handsCover = Mathf.SmoothStep(0f, 1f, t / 0.3f); yield return null; }
            handsCover = 1f;
            // 덮인 동안 고개를 정면으로 (손에 잡혀 돌려지는 느낌)
            if (player != null && !player.MovementLocked) player.SetLookFocus(eye + f * 6f);
            yield return new WaitForSeconds(lv >= 3 ? 1.1f : 0.9f);
            if (player != null && !grabActive) player.ClearLookFocus();
            bool face = false;   // (v118) 손이 걷힐 때 얼굴 나오는 것 삭제
            if (face)
            {
                float w = SetPeekMaterial();
                Vector3 pos = eye + f * 1.0f - Vector3.up * 0.05f;
                peekQuad.SetPositionAndRotation(pos, Quaternion.LookRotation(f));
                peekQuad.localScale = new Vector3(w * 0.85f, faceHeight * 0.85f, 1f);
                peekQuad.gameObject.SetActive(true);
            }
            // 손이 걷힘 (0.35초)
            for (float t = 0f; t < 0.35f; t += Time.deltaTime) { handsCover = 1f - Mathf.SmoothStep(0f, 1f, t / 0.35f); yield return null; }
            handsCover = 0f;
            if (face)
            {
                glitchStart = Time.unscaledTime; PlayGlitchSound();
                yield return new WaitForSeconds(0.25f);
                peekQuad.gameObject.SetActive(false);
            }
            gazeLastCover = Time.time;
            gazeCovering = false;
        }

        // =====================================================================
        //  (v117) 무한 복도: 붙잡힘 → 스페이스 연타로 뿌리치기
        //   화면이 굳고(움직임·시선 고정) 손이 양쪽 아래에서 붙잡음. 시간 안에 SPACE 를 연타해 게이지를 채우면 탈출.
        //   2일차: 한 번, 7초 안에 / 3일차: 두 번까지, 6초 안에 + 게이지가 더 빨리 줄어듦
        //   실패하면 비명과 함께 암전 → 끝없는 복도에서 튕겨 나옴
        // =====================================================================

        private bool grabActive;
        private float grabStart, grabProgress, grabNextAt, grabPressFlash, grabEmptySince = -1f;
        private int grabCount;

        /// <summary>개발자 모드: 무한 복도 안에 있으면 바로 붙잡힘</summary>
        public bool DebugGrabNow()
        {
            if (!eaRunning || grabActive) return false;
            grabCount = 0;
            grabNextAt = 0f;
            return true;
        }

        private void StartGrab(int lv)
        {
            grabActive = true;
            grabStart = Time.time;
            grabProgress = 0.25f;
            grabPressFlash = 0f;
            grabEmptySince = -1f;
            Camera cam = Camera.main;
            Vector3 f = cam != null ? cam.transform.forward : player.transform.forward; f.y = 0f;
            if (f.sqrMagnitude < 0.001f) f = player.transform.forward;
            f.Normalize();
            Vector3 eye = cam != null ? cam.transform.position : player.transform.position;
            player.SetMovementLocked(true);
            player.SetLookFocus(eye + f * 6f - Vector3.up * 0.3f);
            glitchStart = Time.unscaledTime;
            PlayGlitchSound();
            PlayAt(HeartClip, eye, 1f, 0.9f, spatial: false);
            PlayAt(BreathClip, eye - f * 0.35f, 0.9f, 0.85f);
            Debug.Log($"[HorrorEvents] 끝없는 복도: 붙잡힘 ({lv}단계) — SPACE 연타로 탈출");
        }

        private void UpdateGrab(int lv)
        {
            endlessPhaseStart += Time.deltaTime;                // 붙잡힌 동안은 끝없는 복도 시간이 흐르지 않음
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.spaceKey.wasPressedThisFrame)
            {
                grabProgress += lv >= 3 ? 0.12f : 0.16f;   // (v131) 게이지가 너무 길다 → 한 번에 더 많이 참 (2일차 약 6번, 3일차 약 8번)
                grabPressFlash = 1f;
            }
            grabProgress = Mathf.Clamp01(grabProgress - Time.deltaTime * (lv >= 3 ? 0.18f : 0.12f));
            grabPressFlash = Mathf.MoveTowards(grabPressFlash, 0f, Time.deltaTime * 6f);
            if (grabProgress >= 0.999f) { EndGrab(true, lv); return; }
            // (v124) 게이지가 바닥나면 바로 실패 (예전: 게이지가 0 이어도 제한 시간 6~7초가 다 지나야 끝남)
            if (grabProgress <= 0.001f && Time.time - grabStart > 0.8f)
            {
                if (grabEmptySince < 0f) grabEmptySince = Time.time;
                if (Time.time - grabEmptySince > 0.3f) { EndGrab(false, lv); return; }
            }
            else grabEmptySince = -1f;
            if (Time.time - grabStart > (lv >= 3 ? 6f : 7f)) EndGrab(false, lv);
        }

        private void EndGrab(bool escaped, int lv)
        {
            grabActive = false;
            grabCount++;
            if (player != null) { player.SetMovementLocked(false); player.ClearLookFocus(); }
            glitchStart = Time.unscaledTime;
            PlayGlitchSound();
            if (escaped)
            {
                // 뿌리침 → 뒤에서 멀어지는 발소리
                Camera cam = Camera.main;
                if (cam != null)
                    for (int i = 0; i < 3; i++)
                        StartCoroutine(StepLater(0.25f + i * 0.32f, cam.transform.position - cam.transform.forward * (1.5f + i * 1.2f), 0.6f - i * 0.15f));
                grabNextAt = (Time.time - eaStart) + 12f;
                Debug.Log("[HorrorEvents] 끝없는 복도: 뿌리치고 탈출");
            }
            else
            {
                // (v123) 코드로 만든 비명은 어색 → 게임의 귀신 등장 효과음(GhostAppear) + 낮은 '쿵'
                GameSfx.Play2D("GhostAppear", 1f);
                PlayAt(ThumpClip, CameraPos(), 1f, 0.7f, spatial: false);
                Debug.Log("[HorrorEvents] 끝없는 복도: 뿌리치지 못함 → 암전");
                BeginRecover();
                endlessFastBlack = true;   // (v124) 서서히가 아니라 '툭' 바로 캄캄해지며 튕겨 나감
            }
        }

        private IEnumerator StepLater(float delay, Vector3 at, float vol)
        {
            yield return new WaitForSeconds(delay);
            PlayAt(StepClip, at, vol, 0.85f);
        }

        /// <summary>손 그림 (어두운 손 실루엣) 과 붙잡힘 화면</summary>
        private void DrawHandsAndGrab()
        {
            if (handsCover <= 0.001f && !grabActive) return;
            // (v122) 손 그림: Resources/DeadLetter/Horror/GrabHand.png (받은 그림). 없으면 코드로 그린 손
            if (darkHandTex == null) darkHandTex = Resources.Load<Texture2D>("DeadLetter/Horror/GrabHand");
            if (darkHandTex == null) darkHandTex = MakeClawHand();
            float aspect = (float)darkHandTex.width / darkHandTex.height;
            Color old = GUI.color;
            float W = Screen.width, H = Screen.height;
            if (handsCover > 0.001f)
            {
                float k = handsCover;
                GUI.color = new Color(0f, 0f, 0f, 0.55f * k);
                GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture);
                // (v126) 시야를 가리는 손도 어둡게 눌러서 그림 (손 무늬는 거의 안 보이게)
                GUI.color = new Color(0.32f, 0.3f, 0.3f, 1f);
                float hh = H * 1.1f, hw = hh * aspect;
                // (v121) 왼쪽·오른쪽 화면 끝에서 손이 뻗어 들어와 눈을 가림 (손목은 화면 밖, 손톱이 가운데까지)
                Vector2 j2 = new Vector2(Random.Range(-1f, 1f), Random.Range(-1f, 1f)) * 6f * k;
                float cxL = Mathf.Lerp(-hh * 0.6f, hh * 0.5f - W * 0.06f, k);
                float cxR = Mathf.Lerp(W + hh * 0.6f, W - hh * 0.5f + W * 0.06f, k);
                DrawHand(new Rect(cxL - hw * 0.5f + j2.x, H * 0.40f - hh * 0.5f + j2.y, hw, hh), 100f);
                DrawHand(new Rect(cxR - hw * 0.5f - j2.x, H * 0.60f - hh * 0.5f - j2.y, hw, hh), -100f, true);
                GUI.color = new Color(0f, 0f, 0f, 0.35f * k);   // 손 위로 어두운 필터 한 겹
                GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
            if (grabActive)
            {
                float t = Time.time - grabStart;
                float shake = (1f - grabProgress) * 10f;
                Vector2 j = new Vector2(Random.Range(-shake, shake), Random.Range(-shake, shake));
                // 어둡게 덮임 (게이지가 찰수록 조금 걷힘)
                GUI.color = new Color(0f, 0f, 0f, 0.45f * (1f - grabProgress * 0.6f));
                GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture);
                // 양쪽 아래에서 붙잡는 손 (게이지가 찰수록 밀려남)
                // (v125) 손은 어둡게 눌러서 그림 → 손 무늬는 거의 안 보이고 어두운 형체로만
                GUI.color = new Color(0.32f, 0.3f, 0.3f, 1f);
                float hh = H * 0.95f, hw = hh * aspect;
                float push = grabProgress * hw * 0.55f;
                float squeeze = Mathf.Sin(t * 9f) * 6f;
                DrawHand(new Rect(-hw * 0.05f - push + j.x, H - hh * 0.7f + j.y + squeeze, hw, hh), 32f);
                DrawHand(new Rect(W - hw * 0.95f + push + j.x, H - hh * 0.7f + j.y - squeeze, hw, hh), -32f, true);   // 오른손 (좌우 뒤집음)
                // 손 위로 한 겹 더 어두운 필터 (가장자리일수록 짙게)
                GUI.color = new Color(0f, 0f, 0f, 0.35f);
                GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture);
                GUI.color = Color.white;
                // 안내 + 게이지
                DeadLetter.UI.PaperUI.Begin();
                float S = DeadLetter.UI.PaperUI.S;
                Rect box = DeadLetter.UI.PaperUI.BC(150f, 640f, 130f);
                float pulse = 1f + grabPressFlash * 0.08f;
                Rect keyR = new Rect(box.center.x - 110f * S * pulse, box.y, 220f * S * pulse, 64f * S * pulse);
                GUI.color = new Color(0.08f, 0.06f, 0.05f, 0.85f);
                GUI.DrawTexture(keyR, Texture2D.whiteTexture);
                GUI.color = old;
                DeadLetter.UI.PaperUI.Frame(keyR, new Color(0.85f, 0.25f, 0.18f, 1f), 3f);
                DeadLetter.UI.PaperUI.Text(keyR, "SPACE", DeadLetter.UI.PaperUI.MonoBold, 34f, new Color(0.95f, 0.9f, 0.82f, 1f), TextAnchor.MiddleCenter);
                DeadLetter.UI.PaperUI.Text(new Rect(box.x, keyR.yMax + 6f * S, box.width, 34f * S), "연타해서 뿌리치기", DeadLetter.UI.PaperUI.Serif, 26f, new Color(0.95f, 0.88f, 0.8f, 1f), TextAnchor.MiddleCenter);
                Rect bar = new Rect(box.x + 70f * S, box.yMax - 10f * S, box.width - 140f * S, 12f * S);
                GUI.color = new Color(0f, 0f, 0f, 0.7f);
                GUI.DrawTexture(bar, Texture2D.whiteTexture);
                GUI.color = new Color(0.8f, 0.2f, 0.15f, 1f);
                GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * grabProgress, bar.height), Texture2D.whiteTexture);
            }
            GUI.color = old;
        }

        /// <summary>
        /// (v119) 붙잡는 손: 길고 마른 손가락 + 마디가 꺾이고 끝에 갈고리 같은 손톱 (코드로 그림, 손가락이 위쪽)
        /// </summary>
        private static Texture2D MakeClawHand()
        {
            const int W = 256, H = 384;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[W * H];
            var cones = new List<(Vector2 a, Vector2 b, float ra, float rb)>();
            var nails = new List<(Vector2 a, Vector2 b, float ra, float rb)>();
            var knuckles = new List<(Vector2 c, float r)>();
            // 손바닥·손목
            cones.Add((new Vector2(112, 70), new Vector2(112, 140), 42, 44));
            cones.Add((new Vector2(92, 150), new Vector2(140, 150), 30, 30));
            cones.Add((new Vector2(80, 160), new Vector2(160, 152), 14, 12));
            cones.Add((new Vector2(112, 0), new Vector2(112, 70), 28, 42));
            // 손가락: 시작점, 각도, 마디 길이 3개, 굵기 4개, 꺾임
            void Finger(Vector2 b, float deg, float l1, float l2, float l3, float r0, float r1, float r2, float r3, float curlDeg)
            {
                float a = deg * Mathf.Deg2Rad, curl = curlDeg * Mathf.Deg2Rad;
                float[] lens = { l1, l2, l3 };
                float[] rad = { r0, r1, r2, r3 };
                Vector2 prev = b;
                Vector2 dir = Vector2.zero;
                for (int j = 0; j < 3; j++)
                {
                    a += curl * (j % 2 == 0 ? 1f : 2.2f);
                    dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    Vector2 next = prev + dir * lens[j];
                    cones.Add((prev, next, rad[j], rad[j + 1]));
                    if (j > 0) knuckles.Add((prev, rad[j] * 0.9f));
                    prev = next;
                }
                // 갈고리 손톱: 끝에서 길게 뻗다가 살짝 휨
                Vector2 side = new(-dir.y, dir.x);
                Vector2 mid = prev + dir * 16f;
                Vector2 tip = prev + dir * 38f + side * 6f;
                nails.Add((prev - dir * 4f, mid, rad[3] * 0.95f, rad[3] * 0.7f));
                nails.Add((mid, tip, rad[3] * 0.7f, 0.2f));
            }
            Finger(new Vector2(80, 168), 112, 56, 44, 32, 10, 8.5f, 7, 5, -4);      // 검지
            Finger(new Vector2(108, 176), 97, 60, 48, 34, 10.5f, 9, 7.5f, 5.5f, -2); // 중지
            Finger(new Vector2(135, 173), 80, 56, 45, 33, 10, 8.5f, 7, 5, 3);        // 약지
            Finger(new Vector2(158, 158), 62, 44, 36, 28, 8.5f, 7.5f, 6, 4.5f, 6);   // 새끼
            Finger(new Vector2(70, 95), 140, 40, 34, 26, 12, 9.5f, 7.5f, 5, -14);    // 엄지

            float Cone(Vector2 p, (Vector2 a, Vector2 b, float ra, float rb) c)
            {
                Vector2 ab = c.b - c.a; float l2 = ab.sqrMagnitude;
                float u = l2 < 0.001f ? 0f : Mathf.Clamp01(Vector2.Dot(p - c.a, ab) / l2);
                return (p - (c.a + ab * u)).magnitude - Mathf.Lerp(c.ra, c.rb, u);
            }
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    Vector2 p = new(x, y);
                    float ds = 999f, dn = 999f, kn = 0f;
                    foreach (var c in cones) ds = Mathf.Min(ds, Cone(p, c));
                    foreach (var c in nails) dn = Mathf.Min(dn, Cone(p, c));
                    float d = Mathf.Min(ds, dn);
                    float alpha = Mathf.Clamp01((-d + 1f) / 2f);
                    if (alpha <= 0f) { px[y * W + x] = new Color32(0, 0, 0, 0); continue; }
                    float n1 = Mathf.PerlinNoise(x / 8f, y / 8f), n2 = Mathf.PerlinNoise(x / 3f + 11f, y / 3f + 5f);
                    float r, g, b;
                    if (dn < ds)
                    {
                        // 손톱: 누렇게 바랜 뿔 색, 가장자리는 어둡게
                        float k = (0.7f + 0.3f * n2) * (0.6f + 0.4f * Mathf.Clamp01(1f - (-dn) / 3f));
                        r = 150f * k; g = 140f * k; b = 115f * k;
                    }
                    else
                    {
                        foreach (var kc in knuckles)
                        {
                            float dd = (p - kc.c).sqrMagnitude;
                            kn = Mathf.Max(kn, Mathf.Exp(-dd / (2f * kc.r * kc.r)));
                        }
                        float shade = 0.75f + 0.35f * n1 + 0.2f * (n2 - 0.5f);
                        float rim = ds < 0.5f ? Mathf.Clamp01(1f - (-ds) / 3.5f) : 0f;   // 가장자리 희미한 빛 → 모양이 또렷하게
                        r = 22f * shade + 70f * rim * 0.8f + 40f * kn * 0.6f;
                        g = 20f * shade + 64f * rim * 0.8f + 36f * kn * 0.6f;
                        b = 19f * shade + 58f * rim * 0.8f + 32f * kn * 0.6f;
                    }
                    px[y * W + x] = new Color32((byte)Mathf.Clamp(r, 0f, 255f), (byte)Mathf.Clamp(g, 0f, 255f), (byte)Mathf.Clamp(b, 0f, 255f), (byte)(alpha * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        // ---------- (v121) 화면 떨림: 손이 시야를 덮을 때·붙잡혔을 때 카메라가 덜덜 떨림 ----------
        private Transform shakeCam;
        private Vector3 shakeLastPosOff;
        private Quaternion shakeLastRotOff = Quaternion.identity, shakeLastSetRot;
        private bool shakeApplied;

        private float ShakeAmount => Mathf.Max(Mathf.Max(grabActive ? 0.35f + 0.65f * (1f - grabProgress) : 0f, handsCover * 0.6f), stageSpike * 0.22f);

        /// <summary>LateUpdate 에서 부름. 지난 프레임에 준 흔들림을 빼고 새로 줌 (원래 시점은 건드리지 않음)</summary>
        private void ApplyCameraShake()
        {
            Camera cam = Camera.main;
            float a = ShakeAmount;
            if (shakeApplied && shakeCam != null)
            {
                shakeCam.localPosition -= shakeLastPosOff;
                // 시점 회전은 플레이어 조작이 매 프레임 덮어쓸 수 있음 → 우리가 준 그대로 남아 있을 때만 되돌림
                if (shakeCam.localRotation == shakeLastSetRot) shakeCam.localRotation = shakeLastSetRot * Quaternion.Inverse(shakeLastRotOff);
            }
            shakeApplied = false;
            if (a <= 0.01f || cam == null) return;
            shakeCam = cam.transform;
            float tt = Time.time * 32f;
            float N(float x, float y) => Mathf.PerlinNoise(x, y) - 0.5f;
            shakeLastPosOff = new Vector3(N(tt, 0.3f), N(1.7f, tt), 0f) * (0.06f * a);
            shakeLastRotOff = Quaternion.Euler(N(tt, 5f) * 4f * a, N(7f, tt) * 4f * a, N(tt, 9f) * 6f * a);
            shakeCam.localPosition += shakeLastPosOff;
            shakeCam.localRotation = shakeCam.localRotation * shakeLastRotOff;
            shakeLastSetRot = shakeCam.localRotation;
            shakeApplied = true;
        }

        private static void DrawHand(Rect r, float angle, bool mirror = false)
        {
            Matrix4x4 m = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, r.center);
            if (mirror) GUI.DrawTextureWithTexCoords(r, darkHandTex, new Rect(1f, 0f, -1f, 1f));
            else GUI.DrawTexture(r, darkHandTex);
            GUI.matrix = m;
        }

        // =====================================================================
        //  작업 중 이상현상
        // =====================================================================

        private bool IsWorking(Region region, int room)
        {
            if (taskState != null && taskState.WorkstationViewOpen) return true;
            if (region != Region.Room || room < 0 || room >= rooms.Count) return false;
            string n = rooms[room].name;
            // (v114) 창구도 작업 공간 (손님과 대화하는 동안은 빼고 — 대화가 끊기지 않게)
            if (n == CounterRoom) return player != null && !player.MovementLocked;
            return n == "작업실" || n == StorageRoom;
        }

        private bool AnomalyBlocked =>
            EndlessBusy || faceShowing || pendingFaceRoom >= 0 || flickering || StareBlack > 0.01f ||
            Time.unscaledTime - glitchStart < glitchDuration + 0.5f || DeadLetter.UI.InGamePauseMenu.IsOpen || Time.timeScale < 0.01f;

        private void UpdateWorkAnomalies(Region region, int room, Vector3 p)
        {
            int day = AnomalyLevel;
            if (day != workDay) { workDay = day; workTimer = 0f; workNext = NextWorkInterval(); }
            if (!workAnomaliesEnabled || workBusy) return;
            if (!IsWorking(region, room)) return;
            workTimer += Time.deltaTime;
            if (workTimer < workNext || AnomalyBlocked) return;
            workTimer = 0f;
            workNext = NextWorkInterval();
            StartCoroutine(RunWorkAnomaly(PickWorkEvent(region, room), region == Region.Room ? room : -1));
        }

        private float NextWorkInterval()
        {
            Vector2 v = AnomalyLevel >= 3 ? workGapDay3 : AnomalyLevel == 2 ? workGapDay2 : workGapDay1;
            return Random.Range(v.x, v.y) * StageFreqScale;   // (v128) 30분마다 6%씩 잦아짐
        }

        // (v116) 문틈 얼굴(DoorPeek) 삭제. 작업 화면·작업실에서 보이는 공포 추가
        private enum WorkEvent { StepBehind, Knock, Breath, LampDip, Blackout, Subliminal, DoorMove,
                                 NameRewrite, Handprint, InkBleed, FacePaper, Scribble, RedPulse, BoxShake }

        private WorkEvent PickWorkEvent(Region region, int room)
        {
            int lv = AnomalyLevel;
            bool inRoom = region == Region.Room && room >= 0;
            bool view = taskState != null && taskState.WorkstationViewOpen;
            bool faces = faceMaterials != null && faceMaterials.Length > 0;
            var pool = new List<WorkEvent>();
            if (view)
            {
                // 편지 작업대 화면: 종이 위에서 보이는 공포 위주 (소리는 가끔)
                pool.Add(WorkEvent.NameRewrite); pool.Add(WorkEvent.NameRewrite); pool.Add(WorkEvent.StepBehind);
                if (lv >= 2) { pool.Add(WorkEvent.Handprint); pool.Add(WorkEvent.Handprint); pool.Add(WorkEvent.InkBleed); pool.Add(WorkEvent.Knock); pool.Add(WorkEvent.Subliminal); }
                if (lv >= 3)
                {
                    pool.Remove(WorkEvent.StepBehind); pool.Remove(WorkEvent.NameRewrite);
                    pool.Add(WorkEvent.Scribble); pool.Add(WorkEvent.Scribble); pool.Add(WorkEvent.InkBleed); pool.Add(WorkEvent.Breath);   // (v129) 정전(암전) 삭제
                    // (v118) 봉투에 얼굴이 비치는 연출 삭제
                    if (faces) { pool.Add(WorkEvent.Handprint); }
                }
            }
            else
            {
                // 작업실·창고·창구 안: 보이는 공포(빨간 맥박, 상자 흔들림, 불) + 소리
                pool.Add(WorkEvent.StepBehind); pool.Add(WorkEvent.LampDip);
                if (lv >= 2)
                {
                    pool.Add(WorkEvent.Knock); pool.Add(WorkEvent.Subliminal); pool.Add(WorkEvent.LampDip);   // (v128) 빨간 깜빡임 삭제
                    if (inRoom && rooms[room].door != null) pool.Add(WorkEvent.DoorMove);
                    // (v117) 상자가 흔들리는 이상현상은 뺌
                }
                if (lv >= 3)
                {
                    pool.Remove(WorkEvent.StepBehind);
                    pool.Add(WorkEvent.Breath); pool.Add(WorkEvent.LampDip);   // (v129) 방 안 암전 삭제
                }
            }
            return pool[Random.Range(0, pool.Count)];
        }

        /// <summary>개발자 모드: 지금 일차에 맞는 작업 중 이상현상 하나를 바로 일으킴</summary>
        public bool DebugWorkAnomaly()
        {
            if (!ready || player == null || workBusy) return false;
            Region region = RegionOf(player.transform.position, out int room);
            StartCoroutine(RunWorkAnomaly(PickWorkEvent(region, room), region == Region.Room ? room : -1));
            return true;
        }

        private IEnumerator RunWorkAnomaly(WorkEvent ev, int room)
        {
            workBusy = true;
            lastWorkEvent = ev.ToString();
            int lv = AnomalyLevel;
            Debug.Log($"[HorrorEvents] 작업 중 이상현상 ({lv}단계): {ev}");
            switch (ev)
            {
                case WorkEvent.StepBehind:
                    // 등 뒤 2.5m 쯤에서 발소리 한두 번
                    for (int i = 0; i < (lv >= 2 ? 2 : 1); i++)
                    {
                        PlayAt(StepClip, BehindCamera(2.6f - i * 0.5f, Random.Range(-0.6f, 0.6f)), 0.55f, Random.Range(0.9f, 1.05f));
                        yield return new WaitForSeconds(0.55f);
                    }
                    break;

                case WorkEvent.Knock:
                    {
                        int sets = lv >= 3 ? 2 : 1;
                        for (int i = 0; i < sets; i++)
                        {
                            Vector3 at = room >= 0 && rooms[room].door != null ? rooms[room].door.WorldCenter : BehindCamera(2.2f, 0f);
                            PlayAt(KnockSound, at, lv >= 3 ? 0.9f : 0.6f, Random.Range(0.92f, 1.04f));
                            yield return new WaitForSeconds(Random.Range(2.2f, 3.5f));
                        }
                        break;
                    }

                case WorkEvent.Breath:
                    PlayAt(BreathClip, BehindCamera(0.75f, 0.15f), 0.75f, Random.Range(0.85f, 0.95f));
                    yield return new WaitForSeconds(2.6f);
                    break;

                case WorkEvent.LampDip:
                    {
                        var lset = CaptureRoomLights(room);
                        if (lv == 1)
                        {
                            // 1일차: 잠깐 약해졌다가 돌아옴
                            yield return FadeRoomLights(lset, 1f, 0.45f, 0.25f);
                            yield return new WaitForSeconds(0.35f);
                            yield return FadeRoomLights(lset, 0.45f, 1f, 0.4f);
                        }
                        else
                        {
                            // 2일차 이후: 지직거리며 깜빡임
                            if (buzz != null && !buzz.isPlaying) { buzz.volume = flickerVolume; buzz.time = Random.Range(0f, 0.8f); buzz.Play(); }
                            float end = Time.time + (lv >= 3 ? 2.2f : 1.3f);
                            while (Time.time < end)
                            {
                                bool dark = Random.value < 0.6f;
                                SetRoomLights(lset, dark ? Random.Range(0.02f, 0.25f) : Random.Range(0.7f, 1f));
                                yield return new WaitForSeconds(Random.Range(0.03f, 0.12f));
                            }
                            if (buzz != null && !flickering && !glitchBuzz) buzz.Stop();
                        }
                        SetRoomLights(lset, 1f);
                        break;
                    }

                case WorkEvent.Blackout:
                    {
                        // 3일차: 정전 — 불이 툭 꺼지고 (작업대 화면도 캄캄) 심장 소리, 뒤에서 숨소리, 지직거리며 다시 켜짐
                        var lset = CaptureRoomLights(room);
                        SetRoomLights(lset, 0f);
                        workDark = 0.97f;
                        PlayAt(HeartClip, CameraPos(), 0.9f, 1f, spatial: false);
                        yield return new WaitForSeconds(1.2f);
                        PlayAt(BreathClip, BehindCamera(0.7f, -0.1f), 0.8f, 0.88f);
                        yield return new WaitForSeconds(1.6f);
                        PlayAt(HeartClip, CameraPos(), 1f, 1.08f, spatial: false);
                        yield return new WaitForSeconds(0.9f);
                        if (buzz != null && !buzz.isPlaying) { buzz.volume = flickerVolume * 1.2f; buzz.time = Random.Range(0f, 0.8f); buzz.Play(); }
                        for (int i = 0; i < 9; i++)
                        {
                            bool on = i % 2 == 1 || i == 8;
                            SetRoomLights(lset, on ? Random.Range(0.6f, 1f) : 0.05f);
                            workDark = on ? 0f : 0.9f;
                            yield return new WaitForSeconds(Random.Range(0.05f, 0.16f));
                        }
                        workDark = 0f;
                        SetRoomLights(lset, 1f);
                        if (buzz != null && !flickering && !glitchBuzz) buzz.Stop();
                        break;
                    }

                case WorkEvent.Subliminal:
                    {
                        // 화면에 아주 잠깐 글씨 (2일차 한 번, 3일차 여러 번 + 지지직)
                        int flashes = lv >= 3 ? 3 : 1;
                        for (int i = 0; i < flashes; i++)
                        {
                            subliminalText = SubliminalLines[Random.Range(0, SubliminalLines.Length)];
                            subliminalUntil = Time.unscaledTime + (lv >= 3 ? 0.12f : 0.08f);
                            if (lv >= 3) { glitchStart = Time.unscaledTime; PlayGlitchSound(); }
                            yield return new WaitForSeconds(Random.Range(0.35f, 0.8f));
                        }
                        break;
                    }

                case WorkEvent.DoorMove:
                    {
                        if (room < 0 || rooms[room].door == null) break;
                        HingedDoor door = rooms[room].door;
                        if (door.IsLocked) break;
                        Vector3 me = player.transform.position; me.y = 0f;
                        Vector3 dc = door.WorldCenter; dc.y = 0f;
                        if (Vector3.Distance(me, dc) < 1.6f) break;       // 문간에 서 있으면 안 함 (끼임 방지)
                        if (door.IsOpenOrMoving) door.CloseDoor();          // 열어 둔 문이 저절로 닫힘
                        else
                        {
                            // 닫힌 문이 바깥(복도)에서 밀린 듯 천천히 열림
                            var pusher = new GameObject("Anomaly Door Pusher");
                            pusher.transform.position = rooms[room].doorway - rooms[room].inward * 1.2f + Vector3.up;
                            door.OpenFrom(pusher);
                            Destroy(pusher);
                        }
                        yield return new WaitForSeconds(1f);
                        break;
                    }

                case WorkEvent.NameRewrite:
                case WorkEvent.Handprint:
                case WorkEvent.InkBleed:
                case WorkEvent.FacePaper:
                case WorkEvent.Scribble:
                    yield return PlayViewFx(ev, lv);
                    break;

                case WorkEvent.RedPulse:
                    {
                        // 화면이 심장 박동처럼 붉게 두 번 뛰고, 그동안 방 불이 따라 약해짐
                        var lset = CaptureRoomLights(room);
                        for (int beat = 0; beat < (lv >= 3 ? 3 : 2); beat++)
                        {
                            PlayAt(HeartClip, CameraPos(), lv >= 3 ? 1f : 0.8f, 1f, spatial: false);
                            float t0 = Time.time;
                            while (Time.time - t0 < 0.55f)
                            {
                                float k = Mathf.Sin(Mathf.Clamp01((Time.time - t0) / 0.55f) * Mathf.PI);
                                redPulse = k * (lv >= 3 ? 0.42f : 0.3f);
                                SetRoomLights(lset, 1f - 0.6f * k);
                                yield return null;
                            }
                            redPulse = 0f;
                            yield return new WaitForSeconds(0.25f);
                        }
                        SetRoomLights(lset, 1f);
                        break;
                    }

                case WorkEvent.BoxShake:
                    yield return ShakePackedBox(lv);
                    break;
            }
            workBusy = false;
        }

        // ---------- 문틈에서 엿보는 얼굴 (3일차) ----------

        private Transform peekQuad;
        private MeshRenderer peekRenderer;

        private void EnsurePeekQuad()
        {
            if (peekQuad != null) return;
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "Anomaly Face";
            if (q.TryGetComponent(out Collider c)) Destroy(c);
            q.transform.SetParent(transform, false);
            peekQuad = q.transform;
            peekRenderer = q.GetComponent<MeshRenderer>();
            peekRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            peekRenderer.receiveShadows = false;
            q.SetActive(false);
        }

        private float SetPeekMaterial()
        {
            EnsurePeekQuad();
            Material mat = faceMaterials[Random.Range(0, faceMaterials.Length)];
            peekRenderer.sharedMaterial = mat;
            Texture tex = mat != null ? mat.mainTexture : null;
            float aspect = tex != null && tex.height > 0 ? (float)tex.width / tex.height : 0.85f;
            return faceHeight * aspect;
        }

        // ---------- (v116) 포장대 위 상자가 안에서 두드리듯 흔들림 ----------

        private static MonoBehaviour FindVisiblePackedBox()
        {
            var box = FindAnyObjectByType<DeadLetter.Mail.Day2PackedBox>();
            if (box == null || !box.isActiveAndEnabled) return null;
            foreach (Renderer r in box.GetComponentsInChildren<Renderer>())
                if (r.enabled && r.gameObject.activeInHierarchy) return box;
            return null;
        }

        private IEnumerator ShakePackedBox(int lv)
        {
            MonoBehaviour box = FindVisiblePackedBox();
            if (box == null) yield break;
            Transform t = box.transform;
            Vector3 p0 = t.localPosition;
            Quaternion r0 = t.localRotation;
            int knocks = lv >= 3 ? 5 : 3;
            for (int i = 0; i < knocks; i++)
            {
                if (box == null) yield break;
                PlayAt(KnockSound, t.position + Vector3.up * 0.1f, lv >= 3 ? 0.8f : 0.6f, Random.Range(0.55f, 0.7f));   // 안에서 둔탁하게
                float s0 = Time.time, amp = (lv >= 3 ? 0.018f : 0.011f) * (1f + i * 0.15f);
                while (Time.time - s0 < 0.22f)
                {
                    float k = 1f - (Time.time - s0) / 0.22f;
                    t.localPosition = p0 + new Vector3(Random.Range(-1f, 1f), Mathf.Abs(Random.Range(0f, 1f)) * 0.6f, Random.Range(-1f, 1f)) * amp * k;
                    t.localRotation = r0 * Quaternion.Euler(Random.Range(-3f, 3f) * k, Random.Range(-2f, 2f) * k, Random.Range(-3f, 3f) * k);
                    yield return null;
                }
                t.localPosition = p0; t.localRotation = r0;
                yield return new WaitForSeconds(lv >= 3 ? Random.Range(0.18f, 0.35f) : Random.Range(0.4f, 0.7f));
            }
            if (box != null) { t.localPosition = p0; t.localRotation = r0; }
        }

        // ---------- (v116) 편지 작업대 화면 위의 보이는 공포 ----------

        private WorkEvent viewFx = WorkEvent.StepBehind;    // StepBehind = 없음
        private bool viewFxOn;
        private float viewFxStart, viewFxDur;
        private Vector2 viewFxSeedPos;
        private float viewFxSeedRot;
        private int viewFxSeed;
        private Texture faceFxTex;
        private static Texture2D handTex;
        private float redPulse;

        private IEnumerator PlayViewFx(WorkEvent ev, int lv)
        {
            viewFx = ev;
            viewFxOn = true;
            viewFxStart = Time.unscaledTime;
            viewFxSeed = Random.Range(0, 100000);
            viewFxSeedPos = new Vector2(Random.Range(0.15f, 0.75f), Random.Range(0.1f, 0.55f));
            viewFxSeedRot = Random.Range(-28f, 28f);
            switch (ev)
            {
                case WorkEvent.NameRewrite: viewFxDur = 1.3f; break;
                case WorkEvent.Handprint:
                    viewFxDur = lv >= 3 ? 4.5f : 3.2f;
                    PlayAt(ThumpClip, CameraPos(), 0.55f, 1.6f, spatial: false);    // 종이를 '탁' 짚는 소리
                    break;
                case WorkEvent.InkBleed: viewFxDur = 4f; break;
                case WorkEvent.Scribble: viewFxDur = 3.2f; break;
                case WorkEvent.FacePaper:
                    viewFxDur = 1.4f;
                    Material m = faceMaterials[Random.Range(0, faceMaterials.Length)];
                    faceFxTex = m != null ? m.mainTexture : null;
                    break;
            }
            while (Time.unscaledTime - viewFxStart < viewFxDur && taskState != null && taskState.WorkstationViewOpen)
            {
                if (ev == WorkEvent.FacePaper && Time.unscaledTime - viewFxStart > 0.5f && Time.unscaledTime - viewFxStart < 0.55f)
                { glitchStart = Time.unscaledTime; PlayGlitchSound(); }
                yield return null;
            }
            if (ev == WorkEvent.Scribble && taskState != null && taskState.WorkstationViewOpen)
            { glitchStart = Time.unscaledTime; PlayGlitchSound(); }      // 글씨가 지지직하며 사라짐
            viewFxOn = false;
        }

        /// <summary>작업대 화면 위에 그림 (봉투 영역 = 1920x1080 기준 (96,280)~(1158,920))</summary>
        private void DrawViewFx()
        {
            if (!viewFxOn || taskState == null || !taskState.WorkstationViewOpen) return;
            DeadLetter.UI.PaperUI.Begin();
            float S = DeadLetter.UI.PaperUI.S;
            Rect env = DeadLetter.UI.PaperUI.R(96, 280, 1062, 640);
            float t = Time.unscaledTime - viewFxStart;
            float k = Mathf.Clamp01(t / viewFxDur);
            var rng = new System.Random(viewFxSeed);
            float R01() => (float)rng.NextDouble();
            Color blood = new(0.36f, 0.02f, 0.02f, 1f);
            Color old = GUI.color;
            switch (viewFx)
            {
                case WorkEvent.NameRewrite:
                    {
                        // 받는 사람 칸이 깜빡이며 '당신' 으로 바뀌었다 돌아옴
                        bool on = (t > 0.15f && t < 0.35f) || (t > 0.55f && t < 1.15f);
                        if (!on) break;
                        Rect nameR = new(env.x + 296f * S, env.y + 360f * S, 720f * S, 130f * S);
                        // (v145) 덮는 배경을 단색 대신 봉투 종이 그대로(같은 자리의 봉투 텍스처, 같은 기울기)로 → 배경색이 달라 보이던 것
                        Matrix4x4 nm = GUI.matrix;
                        GUIUtility.RotateAroundPivot(-0.5f, env.center);
                        Rect uv = new((nameR.x - env.x) / env.width, 1f - (nameR.yMax - env.y) / env.height, nameR.width / env.width, nameR.height / env.height);
                        GUI.color = Color.white;
                        GUI.DrawTextureWithTexCoords(nameR, DeadLetter.UI.PaperUI.Tex("envelope"), uv, true);
                        GUI.color = old;
                        float jx = Random.Range(-2f, 2f) * S;
                        DeadLetter.UI.PaperUI.Text(new Rect(nameR.x + 8f * S + jx, nameR.y, nameR.width, 80f * S), "당신 귀하", DeadLetter.UI.PaperUI.SerifR, 56f, new Color(0.55f, 0.05f, 0.04f, 1f));
                        DeadLetter.UI.PaperUI.Text(new Rect(nameR.x + 10f * S + jx, nameR.y + 76f * S, nameR.width, 48f * S), "[이 우체국 · 당신의 자리]", DeadLetter.UI.PaperUI.SerifR, 32f, new Color(0.55f, 0.05f, 0.04f, 0.9f));
                        GUI.matrix = nm;
                        break;
                    }
                case WorkEvent.Handprint:
                    {
                        handTex ??= MakeHandprint();
                        float a = Mathf.Clamp01(t / 0.25f) * Mathf.Clamp01((viewFxDur - t) / 1.2f);
                        float w = 330f * S, h = 380f * S;
                        Vector2 c = new(env.x + env.width * viewFxSeedPos.x, env.y + env.height * viewFxSeedPos.y + h * 0.3f);
                        Matrix4x4 m0 = GUI.matrix;
                        GUIUtility.RotateAroundPivot(viewFxSeedRot, c);
                        GUI.color = new Color(1f, 1f, 1f, a * 0.92f);
                        GUI.DrawTexture(new Rect(c.x - w * 0.5f, c.y - h * 0.5f, w, h), handTex);
                        GUI.matrix = m0;
                        GUI.color = old;
                        break;
                    }
                case WorkEvent.InkBleed:
                    {
                        // 봉투 위쪽에서 붉은 물이 줄줄 흘러내림
                        float fade = Mathf.Clamp01((viewFxDur - t) / 0.9f);
                        int n = 11;
                        for (int i = 0; i < n; i++)
                        {
                            float x = env.x + env.width * (0.05f + 0.9f * R01());
                            float delay = R01() * 0.9f;
                            float len = env.height * (0.25f + 0.65f * R01());
                            float wdt = (5f + R01() * 11f) * S;
                            float g = Mathf.Clamp01((t - delay) / 2.4f);
                            g = 1f - (1f - g) * (1f - g);
                            if (g <= 0f) continue;
                            float l = len * g;
                            GUI.color = new Color(blood.r, blood.g, blood.b, 0.88f * fade);
                            GUI.DrawTexture(new Rect(x - wdt * 0.5f, env.y, wdt, l), Texture2D.whiteTexture);
                            float head = wdt * 1.7f;
                            GUI.DrawTexture(new Rect(x - head * 0.5f, env.y + l - head * 0.6f, head, head), Texture2D.whiteTexture);
                        }
                        GUI.color = new Color(blood.r, blood.g, blood.b, 0.55f * fade * Mathf.Clamp01(t / 1.5f));
                        GUI.DrawTexture(new Rect(env.x, env.y, env.width, 14f * S), Texture2D.whiteTexture);
                        GUI.color = old;
                        break;
                    }
                case WorkEvent.Scribble:
                    {
                        // 봉투 위에 '돌아보지 마' 가 손글씨처럼 한 줄씩 빠르게 써짐
                        int lines = Mathf.Min(9, Mathf.FloorToInt(t / 0.28f) + 1);
                        for (int i = 0; i < lines; i++)
                        {
                            float y = env.y + (40f + i * 64f) * S;
                            float x = env.x + (30f + R01() * 260f) * S;
                            float rot = (R01() - 0.5f) * 10f;
                            float size = 36f + R01() * 26f;
                            Matrix4x4 m0 = GUI.matrix;
                            GUIUtility.RotateAroundPivot(rot, new Vector2(x, y));
                            DeadLetter.UI.PaperUI.Text(new Rect(x, y, 900f * S, 70f * S), i % 3 == 2 ? "돌아보지 마 돌아보지 마" : "돌아보지 마",
                                DeadLetter.UI.PaperUI.SerifR, size, new Color(0.42f, 0.03f, 0.03f, 0.9f));
                            GUI.matrix = m0;
                        }
                        break;
                    }
                case WorkEvent.FacePaper:
                    {
                        if (faceFxTex == null) break;
                        // 봉투 종이 속에 얼굴이 비쳐 보였다가(옅게) → 확 짙어지고 → 사라짐
                        float a = t < 0.5f ? 0.22f * Mathf.Clamp01(t / 0.3f) : t < 0.85f ? 0.75f : 0f;
                        if (a <= 0f) break;
                        float h = env.height * 0.95f, w = h * faceFxTex.width / Mathf.Max(1f, faceFxTex.height);
                        Vector2 c = env.center + new Vector2(Random.Range(-3f, 3f), Random.Range(-2f, 2f)) * S * (t > 0.5f ? 3f : 1f);
                        GUI.color = new Color(0.75f, 0.62f, 0.6f, a);
                        GUI.DrawTexture(new Rect(c.x - w * 0.5f, c.y - h * 0.5f, w, h), faceFxTex, ScaleMode.ScaleToFit, true);
                        GUI.color = old;
                        break;
                    }
            }
        }

        /// <summary>피 묻은 손바닥 자국 (코드로 그림)</summary>
        private static Texture2D MakeHandprint() => MakeHand(new Color32(92, 6, 6, 235), true);

        /// <summary>손바닥 모양 (bloody = 피 묻은 손자국, 아니면 어두운 손 실루엣). 손가락이 위쪽</summary>
        private static Texture2D MakeHand(Color32 col, bool bloody)
        {
            const int W = 220, H = 256;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[W * H];
            var rng = new System.Random(77);
            // 손바닥 타원 + 손가락 5개 (캡슐)
            (Vector2 a, Vector2 b, float r)[] parts =
            {
                (new Vector2(110, 80), new Vector2(110, 80), 62f),        // 손바닥
                (new Vector2(95, 60), new Vector2(125, 60), 58f),
                (new Vector2(40, 95), new Vector2(18, 150), 15f),          // 엄지
                (new Vector2(70, 140), new Vector2(62, 232), 14f),         // 검지
                (new Vector2(103, 145), new Vector2(102, 246), 15f),       // 중지
                (new Vector2(135, 140), new Vector2(142, 232), 14f),       // 약지
                (new Vector2(163, 125), new Vector2(180, 196), 12f),       // 새끼
            };
            float Seg(Vector2 p, Vector2 a, Vector2 b)
            {
                Vector2 ab = b - a; float l2 = ab.sqrMagnitude;
                float u = l2 < 0.001f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
                return (p - (a + ab * u)).magnitude;
            }
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    Vector2 p = new(x, y);
                    float d = 999f;
                    foreach (var part in parts) d = Mathf.Min(d, Seg(p, part.a, part.b) - part.r);
                    float n = Mathf.PerlinNoise(x * 0.09f, y * 0.09f) * 10f + Mathf.PerlinNoise(x * 0.31f + 7f, y * 0.31f) * 4f;
                    float edge = Mathf.Clamp01((-d + n - 5f) / 5f);
                    float alpha;
                    float shade = 0.75f + 0.25f * Mathf.PerlinNoise(x * 0.2f, y * 0.2f);
                    if (bloody)
                    {
                        // 가운데는 덜 묻은 얼룩, 가장자리는 짙게 + 아래로 흘러내린 자국
                        float inner = Mathf.Clamp01((-d - 8f) / 20f);
                        alpha = edge * (1f - inner * 0.45f * Mathf.PerlinNoise(x * 0.05f + 3f, y * 0.05f));
                        if (y < 70 && Mathf.Abs(Mathf.Sin(x * 0.21f)) > 0.93f && rng.NextDouble() < 0.9 && x > 50 && x < 170) alpha = Mathf.Max(alpha, 0.7f * (y / 70f));
                    }
                    else
                    {
                        // 어두운 손: 가장자리만 부드럽게, 안쪽은 꽉 참
                        alpha = Mathf.Clamp01((-d + 3f) / 6f);
                        shade = 0.7f + 0.3f * Mathf.Clamp01((-d) / 40f) * Mathf.PerlinNoise(x * 0.08f, y * 0.08f);
                    }
                    byte a8 = (byte)(Mathf.Clamp01(alpha) * col.a);
                    px[y * W + x] = new Color32((byte)(col.r * shade), (byte)(col.g * shade), (byte)(col.b * shade), a8);
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        // ---------- 방 조명 ----------

        private sealed class LightSet
        {
            public readonly List<Light> lights = new();
            public readonly Dictionary<Light, float> baseI = new();
            public readonly List<Renderer> fixtures = new();
            public readonly Dictionary<Renderer, float> baseSelf = new();
        }

        private LightSet CaptureRoomLights(int room)
        {
            var lset = new LightSet();
            Vector3 p = player.transform.position;
            bool Near(Vector3 q) => room >= 0 ? Inside(rooms[room].bounds, q, 0.2f) : (Flat(q) - Flat(p)).sqrMagnitude < 36f;
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (!l.enabled || (l.type != LightType.Point && l.type != LightType.Spot) || l.transform.IsChildOf(transform)) continue;
                if (!Near(l.transform.position)) continue;
                lset.lights.Add(l);
                lset.baseI[l] = l.intensity;
            }
            foreach (Renderer rd in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                Material m = rd.sharedMaterial;
                if (m == null || !m.HasProperty(SelfBrightnessId) || m.GetFloat(SelfBrightnessId) <= 0.01f) continue;
                if (!Near(rd.bounds.center)) continue;
                lset.fixtures.Add(rd);
                lset.baseSelf[rd] = m.GetFloat(SelfBrightnessId);
            }
            return lset;
        }

        private void SetRoomLights(LightSet lset, float k)
        {
            block ??= new MaterialPropertyBlock();
            foreach (Light l in lset.lights)
            {
                if (l == null) continue;
                if (HorrorAtmosphere.ControlsLight(l)) HorrorAtmosphere.SetLightMultiplier(l, k);
                else l.intensity = lset.baseI[l] * k;
            }
            foreach (Renderer rd in lset.fixtures)
            {
                if (rd == null) continue;
                rd.GetPropertyBlock(block);
                block.SetFloat(SelfBrightnessId, lset.baseSelf[rd] * k);
                rd.SetPropertyBlock(block);
            }
        }

        private IEnumerator FadeRoomLights(LightSet lset, float from, float to, float time)
        {
            float t0 = Time.time;
            while (Time.time - t0 < time)
            {
                SetRoomLights(lset, Mathf.Lerp(from, to, (Time.time - t0) / time));
                yield return null;
            }
            SetRoomLights(lset, to);
        }

        // ---------- 화면 (작업대 화면 위에도 보이게 OnGUI 로 맨 위에 그림) ----------

        private float workDark;
        private string subliminalText;
        private float subliminalUntil;
        private GUIStyle subliminalStyle;

        private static readonly string[] SubliminalLines =
        {
            "뒤에 있어", "보고 있어", "받는 사람: 당신", "반송", "왜 아직 여기 있어", "돌아보지 마", "TO . YOU", "주소 불명"
        };

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            GUI.depth = -1000;
            DrawBloodshot();
            DrawViewFx();
            DrawHandsAndGrab();
            if (redPulse > 0.001f)
            {
                Color oc = GUI.color;
                GUI.color = new Color(0.45f, 0f, 0f, redPulse);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = oc;
            }
            if (workDark > 0.001f)
            {
                Color old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, workDark);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = old;
            }
            if (!string.IsNullOrEmpty(subliminalText) && Time.unscaledTime < subliminalUntil)
            {
                if (subliminalStyle == null)
                {
                    subliminalStyle = new GUIStyle { alignment = TextAnchor.MiddleCenter };
                    Font f = Resources.Load<Font>("UI/Fonts/GalmuriMono11/GalmuriMono11");
                    if (f != null) subliminalStyle.font = f;
                }
                subliminalStyle.fontSize = Mathf.RoundToInt(Screen.height * 0.075f);
                subliminalStyle.normal.textColor = new Color(0.55f, 0.04f, 0.03f, 0.92f);
                Vector2 jitter = new Vector2(Random.Range(-6f, 6f), Random.Range(-4f, 4f));
                GUI.Label(new Rect(jitter.x, jitter.y, Screen.width, Screen.height), subliminalText, subliminalStyle);
            }
        }

        // =====================================================================
        //  끝없는 복도 안 이상현상
        // =====================================================================

        private bool eaRunning;
        private float eaStart;
        private float eaLastS;                 // 지난 프레임 복도 방향 위치 (한 바퀴 옮겨짐 감지)
        private bool eaHaveS;
        private float eaStepAccum;             // 내가 걸은 거리 (발소리 따라 하기)
        private float eaLastMoveTime;
        private int eaExtraSteps;              // 내가 멈춘 뒤에도 더 오는 발소리 (3일차)
        private float eaNextExtra;
        private float eaFollowDist;            // 따라오는 발소리 거리
        private float eaNextKnock;
        private int eaDir = 1;                 // 내가 걷는 방향 (+1/-1, 복도 축 기준)
        private bool eaFigure;                 // 얼굴이 떠 있음
        private bool eaFigureDone;
        private float eaFigureDist, eaFigureLooked, eaFigureShownAt;
        private int eaFigureSide = 1;
        private bool eaLampsOut;
        private float eaLampsAt;
        private bool eaScare;
        private float eaScareAt;
        private readonly List<Light> eaLamps = new();
        private readonly Dictionary<Light, float> eaLampBase = new();
        private readonly List<Renderer> eaPanels = new();

        private void UpdateEndlessAnomalies(Vector3 p)
        {
            bool active = endlessPhase == EndlessPhase.Active && endlessFogWeight > 0.97f && endlessAnomaliesEnabled && AnomalyLevel >= 2;
            if (!active)
            {
                if (eaRunning) StopEndlessAnomalies();
                return;
            }
            int lv = AnomalyLevel;
            if (!eaRunning)
            {
                eaRunning = true;
                eaStart = Time.time;
                eaHaveS = false;
                eaStepAccum = 0f;
                eaExtraSteps = 0;
                eaFollowWalking = false;
                grabCount = 0;
                grabNextAt = endlessActiveTime * EndlessActiveScale * (lv >= 3 ? Random.Range(0.28f, 0.4f) : Random.Range(0.4f, 0.6f));
                eaFollowDist = lv >= 3 ? 5f : 6f;
                eaNextKnock = Time.time + Random.Range(4f, 8f);
                eaFigure = false; eaFigureDone = false;
                eaLampsOut = false;
                eaLampsAt = endlessActiveTime * EndlessActiveScale * Random.Range(0.45f, 0.6f);
                eaScare = false;
                CollectShellLamps();
            }
            float t = Time.time - eaStart;
            Camera cam = Camera.main;
            if (cam == null) return;

            // 복도 방향 위치 / 걷는 방향 / 한 바퀴 옮겨짐
            Vector3 rel = new Vector3(p.x - hub.x, 0f, p.z - hub.z);
            float s = Vector3.Dot(rel, endlessAxis);
            bool looped = false;
            if (eaHaveS)
            {
                float ds = s - eaLastS;
                if (Mathf.Abs(ds) > 1.5f) looped = true;            // 한 바퀴 돌아 옮겨짐
                else if (Mathf.Abs(ds) > 0.0005f)
                {
                    eaStepAccum += Mathf.Abs(ds);
                    eaLastMoveTime = Time.time;
                    if (Mathf.Abs(ds) > 0.004f) eaDir = ds > 0f ? 1 : -1;
                }
            }
            eaLastS = s; eaHaveS = true;
            Vector3 walkDir = endlessAxis * eaDir;

            // (1) 따라오는 발소리 (v115: 거리 대신 '걸음 박자'로)
            //   내가 걷는 동안 뒤에서 일정한 박자로 '또각… 또각…' (내 발소리와 반 박자 어긋나게)
            //   2일차: 내 박자와 같음, 멈추면 한 걸음 더 오고 멈춤
            //   3일차: 내 박자보다 조금 빨라서 점점 따라잡음, 멈춰도 2~3걸음 더 다가옴
            if (t > 3f)
            {
                bool walking = Time.time - eaLastMoveTime < 0.15f;
                float beat = lv >= 3 ? 0.5f : 0.58f;
                if (lv >= 3) eaFollowDist = Mathf.Max(1.6f, eaFollowDist - Time.deltaTime * 0.1f);   // 점점 가까워짐
                if (walking)
                {
                    if (!eaFollowWalking) { eaFollowWalking = true; eaNextStepAt = Time.time + beat * 0.5f; }   // 반 박자 늦게 시작
                    if (Time.time >= eaNextStepAt)
                    {
                        PlayFollowerStep(p, walkDir, lv, lv >= 3 ? 0.75f : 0.5f);
                        eaNextStepAt += beat;
                        if (eaNextStepAt < Time.time) eaNextStepAt = Time.time + beat;
                    }
                }
                else if (eaFollowWalking)
                {
                    // 내가 멈춤 → 뒤의 발소리도 몇 걸음 뒤 멈춤
                    eaFollowWalking = false;
                    eaExtraSteps = lv >= 3 ? Random.Range(2, 4) : 1;
                    eaNextExtra = Mathf.Max(eaNextStepAt, Time.time + beat * 0.6f);
                }
                if (!walking && eaExtraSteps > 0 && Time.time >= eaNextExtra)
                {
                    eaExtraSteps--;
                    if (lv >= 3) eaFollowDist = Mathf.Max(1.3f, eaFollowDist - 0.3f);
                    PlayFollowerStep(p, walkDir, lv, lv >= 3 ? 0.85f : 0.45f);
                    eaNextExtra = Time.time + beat * (lv >= 3 ? 1.15f : 1f);   // 멈춘 뒤엔 조금 느리게, 조심스럽게
                }
            }

            // (2) 벽 속 노크
            if (Time.time >= eaNextKnock)
            {
                Vector3 side = new Vector3(endlessAxis.z, 0f, -endlessAxis.x) * (Random.value < 0.5f ? -1f : 1f);
                Vector3 at = p + side * corridorHalfWidth + walkDir * Random.Range(-1.5f, 2.5f);
                at.y = cam.transform.position.y;
                PlayAt(KnockSound, at, lv >= 3 ? 0.85f : 0.55f, Random.Range(0.85f, 1.05f));
                eaNextKnock = Time.time + (lv >= 3 ? Random.Range(3f, 6f) : Random.Range(7f, 12f));
            }

            // (3) (v116) 어둠 끝의 얼굴(귀신)은 삭제 — 발소리·노크·불 꺼짐만 남김
            // (3') (v117) 붙잡힘 → SPACE 연타로 탈출
            if (grabActive) { UpdateGrab(lv); return; }
            if (grabCount < (lv >= 3 ? 2 : 1) && t > grabNextAt && !gazeCovering) { StartGrab(lv); return; }

            // (4) 복도 등이 꺼짐 (3일차: 한 번 크게 / 2일차: 가까운 등 하나만 잠깐)
            if (!eaLampsOut && t > eaLampsAt)
            {
                eaLampsOut = true;
                StartCoroutine(lv >= 3 ? ShellLampsDie() : ShellLampBlink(p));
            }
        }

        private bool eaFollowWalking;
        private float eaNextStepAt;

        private void PlayFollowerStep(Vector3 p, Vector3 walkDir, int lv, float volume)
        {
            Vector3 side = new Vector3(endlessAxis.z, 0f, -endlessAxis.x);
            Vector3 at = p - walkDir * eaFollowDist + side * Random.Range(-0.15f, 0.15f);
            at.y = p.y - 0.8f;                                   // 발 높이
            // 내 발소리와 같은 소리 파일을 낮고 묵직하게 → '다른 사람'의 발소리
            PlayAt(StepClip, at, volume * FootstepVolumeScale, Random.Range(0.84f, 0.9f));
        }

        private IEnumerator DelayedStep(float delay, Vector3 walkDir, int lv)
        {
            yield return new WaitForSeconds(delay);
            if (!eaRunning || player == null) yield break;
            Vector3 pos = player.transform.position - walkDir * eaFollowDist + Vector3.up * 0.1f;
            PlayAt(StepClip, pos, lv >= 3 ? 0.7f : 0.4f, Random.Range(0.85f, 0.97f));
        }

        private void CollectShellLamps()
        {
            eaLamps.Clear(); eaLampBase.Clear(); eaPanels.Clear();
            if (endlessVoid == null) return;
            foreach (Light l in endlessVoid.GetComponentsInChildren<Light>(true)) { eaLamps.Add(l); eaLampBase[l] = l.intensity; }
            foreach (Renderer r in endlessVoid.GetComponentsInChildren<Renderer>(true)) if (r.name == "Panel") eaPanels.Add(r);
        }

        private void SetShellLamps(float k, Vector3? onlyNear = null)
        {
            for (int i = 0; i < eaLamps.Count; i++)
            {
                Light l = eaLamps[i];
                if (l == null) continue;
                if (onlyNear.HasValue && (Flat(l.transform.position) - Flat(onlyNear.Value)).sqrMagnitude > 9f) continue;
                l.intensity = eaLampBase[l] * k;
            }
            foreach (Renderer r in eaPanels)
            {
                if (r == null) continue;
                if (onlyNear.HasValue && (Flat(r.bounds.center) - Flat(onlyNear.Value)).sqrMagnitude > 9f) continue;
                r.enabled = k > 0.4f;
            }
        }

        /// <summary>(v129) 무한 복도가 어두워지면 등 뒤 가까이에서 심장 박동이 들림 (점점 빨라짐)</summary>
        private IEnumerator HeartbeatBehind(bool untilEnd)
        {
            float interval = 1.05f;
            int beats = 0;
            while (eaRunning && (untilEnd || beats < 4))
            {
                if (!grabActive) PlayAt(HeartClip, BehindCamera(0.55f, 0f), 0.95f, 1f);
                beats++;
                interval = Mathf.Max(0.62f, interval - 0.04f);
                yield return new WaitForSeconds(interval);
            }
        }

        private IEnumerator ShellLampBlink(Vector3 near)
        {
            StartCoroutine(HeartbeatBehind(false));                 // (v129) 잠깐 어두워질 때도 심장 소리 몇 번
            for (int i = 0; i < 8 && eaRunning; i++)
            {
                SetShellLamps(i % 2 == 0 ? 0.05f : 1f, near);
                yield return new WaitForSeconds(Random.Range(0.05f, 0.18f));
            }
            if (eaRunning) SetShellLamps(1f);
        }

        private IEnumerator ShellLampsDie()
        {
            if (buzz != null && !buzz.isPlaying) { buzz.volume = flickerVolume * 1.3f; buzz.time = Random.Range(0f, 0.8f); buzz.Play(); }
            float end = Time.time + 1.4f;
            while (Time.time < end && eaRunning)
            {
                SetShellLamps(Random.value < 0.6f ? Random.Range(0f, 0.2f) : Random.Range(0.6f, 1f));
                yield return new WaitForSeconds(Random.Range(0.03f, 0.1f));
            }
            if (buzz != null && !flickering && !glitchBuzz) buzz.Stop();
            if (eaRunning)
            {
                SetShellLamps(0.12f);                               // 거의 캄캄 (주변만 희미하게)
                eaFollowDist = Mathf.Min(eaFollowDist, 2.4f);       // 어둠 속에서 발소리가 확 가까워짐
                eaFigureDist = Mathf.Min(eaFigureDist, 3.2f);
                StartCoroutine(HeartbeatBehind(true));              // (v129) 어두워지면 등 뒤에서 심장 소리
            }
        }

        private void StopEndlessAnomalies()
        {
            if (grabActive) { grabActive = false; if (player != null) { player.SetMovementLocked(false); player.ClearLookFocus(); } }
            eaRunning = false;
            eaFigure = false;
            eaScare = false;
            if (peekQuad != null && !workBusy) peekQuad.gameObject.SetActive(false);
            SetShellLamps(1f);
            eaLamps.Clear(); eaLampBase.Clear(); eaPanels.Clear();
        }

        // =====================================================================
        //  공통
        // =====================================================================

        private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        private static Vector3 CameraPos() => Camera.main != null ? Camera.main.transform.position : Vector3.zero;

        /// <summary>카메라 등 뒤 dist(m), 옆으로 lateral(m) 지점 (귀 높이)</summary>
        private static Vector3 BehindCamera(float dist, float lateral)
        {
            Camera cam = Camera.main;
            if (cam == null) return Vector3.zero;
            Vector3 f = cam.transform.forward; f.y = 0f;
            if (f.sqrMagnitude < 0.001f) f = Vector3.forward;
            f.Normalize();
            Vector3 r = Vector3.Cross(Vector3.up, f);
            return cam.transform.position - f * dist + r * lateral - Vector3.up * 0.1f;
        }

        /// <summary>화면 가운데 근처에 보이는지 (벽에 가려지면 아님)</summary>
        private static bool PointOnScreenCenter(Vector3 world, float radius)
        {
            Camera cam = Camera.main;
            if (cam == null) return false;
            Vector3 v = cam.WorldToViewportPoint(world);
            if (v.z <= 0.1f || Mathf.Abs(v.x - 0.5f) > radius || Mathf.Abs(v.y - 0.5f) > radius) return false;
            Vector3 from = cam.transform.position, dir = world - from;
            return !Physics.Raycast(from, dir.normalized, dir.magnitude - 0.3f, ~0, QueryTriggerInteraction.Ignore);
        }

        private readonly AudioSource[] anomalySources = new AudioSource[5];
        private int anomalySourceNext;

        private void PlayAt(AudioClip clip, Vector3 pos, float volume, float pitch, bool spatial = true)
        {
            if (clip == null) return;
            AudioSource src = anomalySources[anomalySourceNext];
            if (src == null)
            {
                var go = new GameObject("Anomaly Sound " + anomalySourceNext);
                go.transform.SetParent(transform, false);
                src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.rolloffMode = AudioRolloffMode.Linear;
                src.minDistance = 1f;
                src.maxDistance = 16f;
                src.dopplerLevel = 0f;
                anomalySources[anomalySourceNext] = src;
            }
            anomalySourceNext = (anomalySourceNext + 1) % anomalySources.Length;
            src.spatialBlend = spatial ? 1f : 0f;
            src.transform.position = pos;
            src.pitch = pitch;
            src.clip = clip;
            src.volume = volume;
            src.Play();
        }

        // ---------- 코드로 만드는 소리 ----------

        private static AudioClip stepClip, knockClip, breathClip, thumpClip, screamClip;
        // (v115) 발소리는 플레이어 발소리 파일(Resources/DeadLetter/Footsteps)을 무작위로 씀. 없으면 코드로 만든 소리
        private static AudioClip[] footstepFiles;
        private static bool footstepFilesLoaded;
        private static AudioClip StepClip
        {
            get
            {
                if (!footstepFilesLoaded)
                {
                    footstepFilesLoaded = true;
                    footstepFiles = Resources.LoadAll<AudioClip>("DeadLetter/Footsteps");
                }
                if (footstepFiles != null && footstepFiles.Length > 0) return footstepFiles[Random.Range(0, footstepFiles.Length)];
                return stepClip ??= MakeStep();
            }
        }
        /// <summary>파일 발소리는 코드 발소리보다 커서 줄임</summary>
        private static float FootstepVolumeScale => footstepFiles != null && footstepFiles.Length > 0 ? 0.8f : 1f;
        private static AudioClip KnockClip => knockClip ??= MakeKnock();
        /// <summary>(v116) 노크: 인스펙터 '04 복도 소리' 의 노크 파일(DoorKnock_...wav)을 우선 사용</summary>
        private AudioClip KnockSound => corridorDoorKnock != null ? corridorDoorKnock : KnockClip;
        private static AudioClip BreathClip => breathClip ??= MakeBreath();
        private static AudioClip ThumpClip => thumpClip ??= MakeThump();
        /// <summary>(v130) 심장 박동: 받은 소리(Resources/DeadLetter/SFX/Heartbeat.wav, 쿵-쿵 한 번). 없으면 코드로 만든 소리</summary>
        private static AudioClip heartFile;
        private static AudioClip HeartClip
        {
            get
            {
                if (heartFile == null) heartFile = Resources.Load<AudioClip>("DeadLetter/SFX/Heartbeat");
                return heartFile != null ? heartFile : ThumpClip;
            }
        }
        private static AudioClip ScreamClip => screamClip ??= MakeScream();
        private const int Rate = 44100;

        private static AudioClip Clip(string name, float[] data)
        {
            AudioClip c = AudioClip.Create(name, data.Length, 1, Rate, false);
            c.SetData(data, 0);
            return c;
        }

        /// <summary>딱딱한 바닥을 밟는 낮은 '툭' 소리</summary>
        private static AudioClip MakeStep()
        {
            int n = (int)(Rate * 0.32f);
            var d = new float[n];
            var rng = new System.Random(11);
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (noise - lp) * 0.08f;
                float heel = Mathf.Exp(-t * 38f) * (Mathf.Sin(2f * Mathf.PI * 72f * t) * 0.9f + lp * 1.6f);
                float t2 = t - 0.07f;
                float toe = t2 > 0f ? Mathf.Exp(-t2 * 55f) * lp * 0.9f : 0f;
                d[i] = (heel + toe) * 0.8f;
            }
            return Clip("Anomaly Step", d);
        }

        /// <summary>나무 문을 주먹으로 세 번 '똑 똑 똑'</summary>
        private static AudioClip MakeKnock()
        {
            int n = (int)(Rate * 1.0f);
            var d = new float[n];
            var rng = new System.Random(7);
            float[] at = { 0f, 0.24f, 0.46f };
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float v = 0f;
                foreach (float a in at)
                {
                    float u = t - a;
                    if (u < 0f || u > 0.18f) continue;
                    float env = Mathf.Exp(-u * 45f);
                    v += env * (Mathf.Sin(2f * Mathf.PI * 165f * u) * 0.8f + Mathf.Sin(2f * Mathf.PI * 310f * u) * 0.35f +
                                (float)(rng.NextDouble() * 2.0 - 1.0) * 0.35f * Mathf.Exp(-u * 120f));
                }
                d[i] = v * 0.85f;
            }
            return Clip("Anomaly Knock", d);
        }

        /// <summary>귀 바로 뒤의 느린 숨소리 (들이쉬고 내쉼)</summary>
        private static AudioClip MakeBreath()
        {
            // (v116) 바람 소리 같던 것 → 사람 입·목에서 나는 숨: 목소리 대역(포먼트) 2개로 거른 숨 + 목이 긁히는 떨림
            //        짧게 '흐읍' 들이쉬고 → 떨리며 '하아…' 내쉼 (조금 쉰 소리)
            int n = (int)(Rate * 2.3f);
            var d = new float[n];
            var rng = new System.Random(3);
            var f1 = new Biquad(Rate, 700f, 2.2f);    // 입 모양 (아)
            var f2 = new Biquad(Rate, 1250f, 3.0f);
            var f3 = new Biquad(Rate, 2600f, 4.0f);   // 쉬익
            var fi = new Biquad(Rate, 1800f, 2.5f);   // 들숨은 더 좁고 높게 (흐읍)
            float peak = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                // 들숨 0~0.55초: 빠르게 커졌다 뚝 끊김
                float inhale = t < 0.55f ? Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.6f)), 1.5f) : 0f;
                // 날숨 0.8~2.2초: 천천히 커졌다 길게 잦아듦 + 목 떨림(35Hz 안팎)
                float u = (t - 0.8f) / 1.4f;
                float exhale = u > 0f && u < 1f ? Mathf.Sin(Mathf.PI * Mathf.Pow(u, 0.6f)) * (1f - u * 0.3f) : 0f;
                float rasp = 0.65f + 0.35f * Mathf.Sin(2f * Mathf.PI * (34f + 6f * Mathf.Sin(t * 3f)) * t);
                float voiced = Mathf.Sin(2f * Mathf.PI * 105f * t) * 0.12f * exhale;   // 아주 약한 목소리
                float outEx = (f1.Process(noise) * 0.8f + f2.Process(noise) * 0.55f + f3.Process(noise) * 0.25f) * exhale * rasp + voiced;
                float outIn = fi.Process(noise) * inhale * 0.7f;
                d[i] = outEx + outIn;
                peak = Mathf.Max(peak, Mathf.Abs(d[i]));
            }
            if (peak > 0f) for (int i = 0; i < n; i++) d[i] = d[i] / peak * 0.9f;
            return Clip("Anomaly Breath", d);
        }

        /// <summary>간단한 대역 통과 필터</summary>
        private sealed class Biquad
        {
            private readonly float b0, b1, b2, a1, a2;
            private float x1, x2, y1, y2;
            public Biquad(int rate, float freq, float q)
            {
                float w = 2f * Mathf.PI * freq / rate, alpha = Mathf.Sin(w) / (2f * q), cos = Mathf.Cos(w), a0 = 1f + alpha;
                b0 = alpha / a0; b1 = 0f; b2 = -alpha / a0; a1 = -2f * cos / a0; a2 = (1f - alpha) / a0;
            }
            public float Process(float x)
            {
                float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = x; y2 = y1; y1 = y;
                return y;
            }
        }

        /// <summary>낮은 심장 소리 '쿵-쿵'</summary>
        private static AudioClip MakeThump()
        {
            int n = (int)(Rate * 0.9f);
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float a = Mathf.Exp(-t * 14f) * Mathf.Sin(2f * Mathf.PI * 52f * t);
                float u = t - 0.28f;
                float b = u > 0f ? Mathf.Exp(-u * 16f) * Mathf.Sin(2f * Mathf.PI * 46f * u) * 0.75f : 0f;
                d[i] = (a + b) * 0.95f;
            }
            return Clip("Anomaly Heartbeat", d);
        }

        /// <summary>찢어지는 듯한 비명 같은 잡음 (끝없는 복도 3일차 마지막)</summary>
        private static AudioClip MakeScream()
        {
            int n = (int)(Rate * 0.9f);
            var d = new float[n];
            var rng = new System.Random(19);
            float ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float f = 620f + 380f * Mathf.Sin(t * 37f) + 900f * t;
                ph += 2f * Mathf.PI * f / Rate;
                float tone = Mathf.Sin(ph) + 0.5f * Mathf.Sin(ph * 2.01f) + 0.3f * Mathf.Sin(ph * 3.03f);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                float env = Mathf.Clamp01(t / 0.03f) * Mathf.Exp(-t * 2.2f);
                d[i] = Mathf.Clamp((tone * 0.45f + noise * 0.5f) * env, -1f, 1f) * 0.9f;
            }
            return Clip("Anomaly Scream", d);
        }
    }
}
