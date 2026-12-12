using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Video;

namespace DeadLetter.UI
{
    /// <summary>
    /// (v133) 컷신 영상 재생기. StreamingAssets/Cutscenes 의 mp4 를 화면 맨 위에 꽉 차게(16:9 맞춤, 남는 곳은 검은 띠) 재생한다.
    ///  - 오프닝: 타이틀에서 [출근] → 영상 → 게임 시작
    ///  - 노말 엔딩 / 히든(트루) 엔딩: 영상 → 원래대로 엔딩 카드(NORMAL / TRUE ENDING) 표시
    ///  - canSkip 이 참이면 ESC 를 길게(1초) 눌러 건너뛸 수 있고, 오른쪽 아래에 안내가 보인다
    ///  - 영상 파일이 없거나 재생 오류가 나면 바로 넘어간다 (게임이 멈추지 않게)
    /// </summary>
    public sealed class CutscenePlayer : MonoBehaviour
    {
        public const string Opening = "Cutscenes/DeadLetter_Opening.mp4";
        public const string NormalEnding = "Cutscenes/DeadLetter_NormalEnding.mp4";
        public const string HiddenEnding = "Cutscenes/DeadLetter_HiddenEnding.mp4";
        private const float SkipHold = 1f;

        private VideoPlayer vp;
        private AudioSource audioSrc;
        private RenderTexture rt;
        private bool done, started;
        private Func<bool> canSkip;
        private float held;
        private GUIStyle hintStyle;

        // ---------- (v145) 오프닝 녹음기 자막 (기획서 '녹음기 및 게임 시작 시스템' 04~06) ----------
        /// <summary>오프닝 영상에서 녹음기 클로즈업이 시작되는 시간(초). 이때부터 자막이 나옴</summary>
        public const float OpeningSubtitleStart = 77f;
        public static readonly string[] OpeningSubtitles =
        {
            "아 아 되는건가 이거",
            "지금은 3일차 업무 끝나기 2분 전입니다",
            "전 이제 드디어 이 이상한 곳을 나가게 될건데",
            "나 다음에 올 사람이 또 있을지는 모르겠지만",
            "좀 이상한 민원인들이 많이 와서..",
            "민원인만 이상한 것도 아니고",
            "복도 지나다닐 때도 뭔가...",
            "그냥 내가 피곤해서 그랬던건가",
            "무튼, 화이팅입니다",
            "이걸 들을 신입은 나보다 더 잘하면 좋겠네요",
        };
        private const float CharInterval = 0.10f;   // 글자당 0.1초
        private const float SentenceHold = 2.5f;    // 다 나온 뒤 2.5초 유지
        private string[] subs;
        private float subStartVideo;
        private float subClock = -1f;               // 자막 시작 후 흐른 시간 (-1 = 아직)
        private bool subsFinished;
        private bool frozen;                        // 영상이 끝났지만 자막이 남아 마지막 화면에 멈춤
        private GUIStyle subStyle;
        private static Texture2D subBar;

        /// <summary>자막과 함께 재생 (영상이 먼저 끝나면 마지막 화면에 멈춘 채 자막을 끝까지 보여줌)</summary>
        public static IEnumerator Play(string relativePath, Func<bool> canSkip, string[] subtitles, float subtitleStart)
        {
            pendingSubs = subtitles;
            pendingSubStart = subtitleStart;
            return Play(relativePath, canSkip);
        }
        private static string[] pendingSubs;
        private static float pendingSubStart;

        private static float SubsLength(string[] s)
        {
            float t = 0f;
            foreach (string x in s) t += x.Length * CharInterval + SentenceHold;
            return t;
        }

        /// <summary>영상을 끝까지(또는 건너뛸 때까지) 재생하고 돌아온다</summary>
        public static IEnumerator Play(string relativePath, Func<bool> canSkip = null)
        {
            string path = Path.Combine(Application.streamingAssetsPath, relativePath);
#if !UNITY_ANDROID && !UNITY_WEBGL
            if (!File.Exists(path))
            {
                Debug.LogWarning("[Cutscene] 영상 파일이 없음 → 건너뜀: " + path);
                yield break;
            }
#endif
            var go = new GameObject("Cutscene Player (" + Path.GetFileNameWithoutExtension(relativePath) + ")");
            var cp = go.AddComponent<CutscenePlayer>();
            cp.canSkip = canSkip;
            cp.subs = pendingSubs; cp.subStartVideo = pendingSubStart;
            pendingSubs = null;
            cp.Begin(path);
            float t0 = Time.realtimeSinceStartup;
            while (!cp.done)
            {
                // 준비가 10초 넘게 안 되면 포기
                if (!cp.started && Time.realtimeSinceStartup - t0 > 10f) { Debug.LogWarning("[Cutscene] 영상 준비 시간 초과 → 건너뜀"); break; }
                yield return null;
            }
            if (cp != null) Destroy(cp.gameObject);
        }

        private bool pausedListener;

        private void Begin(string path)
        {
            // 게임 소리(환풍기·발소리 등)는 멈추고 영상 소리만
            if (!AudioListener.pause) { AudioListener.pause = true; pausedListener = true; }
            audioSrc = gameObject.AddComponent<AudioSource>();
            audioSrc.playOnAwake = false;
            audioSrc.spatialBlend = 0f;
            audioSrc.ignoreListenerPause = true;
            vp = gameObject.AddComponent<VideoPlayer>();
            vp.playOnAwake = false;
            vp.waitForFirstFrame = true;
            vp.skipOnDrop = true;
            vp.isLooping = false;
            vp.source = VideoSource.Url;
            vp.url = path;
            vp.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            rt = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32) { name = "Cutscene Video" };
            rt.Create();
            vp.renderMode = VideoRenderMode.RenderTexture;
            vp.targetTexture = rt;
            vp.aspectRatio = VideoAspectRatio.FitInside;
            vp.audioOutputMode = VideoAudioOutputMode.AudioSource;
            vp.EnableAudioTrack(0, true);
            vp.SetTargetAudioSource(0, audioSrc);
            vp.errorReceived += (p, msg) => { Debug.LogError("[Cutscene] 영상 오류: " + msg); done = true; };
            vp.prepareCompleted += p => { started = true; p.Play(); Debug.Log($"[Cutscene] 재생: {Path.GetFileName(path)} ({p.length:0.0}초)"); };
            vp.loopPointReached += p => { if (!WaitingForSubs) done = true; else Freeze(); };
            vp.Prepare();
        }

        private void Update()
        {
            if (done) return;
            bool skippable = canSkip != null && canSkip();
            Keyboard kb = Keyboard.current;
            held = skippable && kb != null && kb.escapeKey.isPressed ? held + Time.unscaledDeltaTime : 0f;
            if (held >= SkipHold) { Debug.Log("[Cutscene] 건너뜀"); done = true; return; }
            // 자막 시계
            if (subs != null && started && vp != null)
            {
                if (subClock < 0f && (vp.time >= subStartVideo || frozen)) subClock = 0f;
                else if (subClock >= 0f) subClock += Time.unscaledDeltaTime;
                if (subClock >= SubsLength(subs) + 0.6f) subsFinished = true;
                // 영상이 거의 끝났는데 자막이 남았으면 마지막 화면에 멈춤
                if (!frozen && WaitingForSubs && vp.length > 0.1 && vp.time >= vp.length - 0.15) Freeze();
                if (frozen && subsFinished) done = true;
            }
            // 영상 길이 + 여유가 지나도 끝 신호가 없으면 끝냄
            if (!WaitingForSubs && started && vp != null && vp.length > 0.1 && vp.time >= vp.length - 0.05) done = true;
        }

        private bool WaitingForSubs => subs != null && !subsFinished;

        private void Freeze()
        {
            if (frozen) return;
            frozen = true;
            if (vp != null) vp.Pause();
        }

        private void DrawSubtitle()
        {
            if (subs == null || subClock < 0f) return;
            // 지금 문장과 공개된 글자 수
            float t = subClock;
            string line = null; int shown = 0;
            foreach (string s in subs)
            {
                float len = s.Length * CharInterval + SentenceHold;
                if (t < len) { line = s; shown = Mathf.Clamp(Mathf.FloorToInt(t / CharInterval) + 1, 0, s.Length); break; }
                t -= len;
            }
            if (line == null) return;   // 마지막 문장 유지가 끝나면 전부 숨김

            // 배경: 가운데 검정 75%, 좌우 끝으로 갈수록 투명 (테두리 없음)
            if (subBar == null)
            {
                subBar = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                for (int x = 0; x < 256; x++)
                {
                    float e = Mathf.Min(x, 255 - x) / 255f;              // 0 (끝) ~ 0.5 (가운데)
                    float a = 0.75f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(e / 0.38f));
                    subBar.SetPixel(x, 0, new Color(0f, 0f, 0f, a));
                }
                subBar.Apply();
            }
            float H = Screen.height, W = Screen.width;
            Rect bar = new(W * 0.12f, H * 0.83f, W * 0.76f, H * 0.085f);
            GUI.color = Color.white;
            GUI.DrawTexture(bar, subBar, ScaleMode.StretchToFill, true);

            // 글자: 흰색 100%, 가운데 정렬. 아직 안 나온 글자는 투명으로 그려 자리(정렬 위치)를 고정
            subStyle ??= new GUIStyle { alignment = TextAnchor.MiddleCenter, richText = true, wordWrap = false };
            subStyle.font = PaperUI.SerifR;
            subStyle.fontSize = Mathf.RoundToInt(H * 0.034f);
            subStyle.normal.textColor = Color.white;
            string vis = line.Substring(0, shown), rest = line.Substring(shown);
            string txt = rest.Length > 0 ? vis + "<color=#FFFFFF00>" + rest + "</color>" : vis;
            GUI.Label(bar, txt, subStyle);
        }

        private void OnGUI()
        {
            GUI.depth = -3000;   // 모든 화면보다 위
            if (Event.current.type != EventType.Repaint) return;
            var full = new Rect(0, 0, Screen.width, Screen.height);
            GUI.color = Color.black;
            GUI.DrawTexture(full, Texture2D.whiteTexture);
            GUI.color = Color.white;
            if (started && rt != null) GUI.DrawTexture(full, rt, ScaleMode.ScaleToFit, false);
            DrawSubtitle();
            if (canSkip != null && canSkip())
            {
                hintStyle ??= new GUIStyle { alignment = TextAnchor.LowerRight };
                hintStyle.font = PaperUI.Pixel;   // (v147) 게임 속 도트 글꼴(Galmuri)
                hintStyle.fontSize = Mathf.RoundToInt(Screen.height * 0.019f);
                hintStyle.normal.textColor = new Color(0.9f, 0.87f, 0.8f, 0.55f + 0.45f * Mathf.Clamp01(held / SkipHold));
                string t = held > 0f ? $"ESC 길게 눌러 건너뛰기  {Mathf.Clamp01(held / SkipHold) * 100f:0}%" : "ESC 길게 눌러 건너뛰기";
                GUI.Label(new Rect(0, 0, Screen.width - Screen.height * 0.03f, Screen.height - Screen.height * 0.03f), t, hintStyle);
            }
        }

        private void OnDestroy()
        {
            if (pausedListener) AudioListener.pause = false;
            if (vp != null) vp.Stop();
            if (rt != null) { rt.Release(); Destroy(rt); }
        }
    }
}
