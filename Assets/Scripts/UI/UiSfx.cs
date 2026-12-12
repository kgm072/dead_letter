using UnityEngine;

namespace DeadLetter.UI
{
    /// <summary>
    /// UI·작업 효과음 (Resources/DeadLetter/SFX/*.wav)
    ///  - UIClick    : 메뉴·버튼 누를 때 (PaperUI.Click 이 자동으로 냄) — 지금은 종이 넘기는 소리와 같은 파일
    ///  - StampTear  : 편지 우표 고를 때 / 박스 도장 고를 때 (우표 뜯는 소리)
    ///  - StampThunk : 도장 찍을 때 (편지 날인, 박스 도장)
    /// 일시정지 중(소리 멈춤 상태)에도 들리고, 설정의 '효과음' 크기를 따른다.
    /// 같은 이름의 wav 로 바꿔 넣으면 그 소리가 난다.
    /// </summary>
    public static class UiSfx
    {
        public const string Click = "UIClick";
        public const string Tear = "StampTear";
        public const string Thunk = "StampThunk";
        /// <summary>종이 넘기는 소리 — ESC·TAB 으로 종이 창을 열고 닫을 때</summary>
        public const string Flip = "PaperFlip";
        /// <summary>(v155) 컴퓨터(신원 확인 단말기) '삑' 전자음 — wav 가 없으면 코드로 만든 소리</summary>
        public const string Key = "TermKey";
        private static float lastFlipTime = -1f;

        private static AudioSource source;
        private static readonly System.Collections.Generic.Dictionary<string, AudioClip> clips = new();
        private static float lastClickTime = -1f;

        private static AudioSource Source
        {
            get
            {
                if (source != null) return source;
                var go = new GameObject("UI Sfx") { hideFlags = HideFlags.HideInHierarchy };
                Object.DontDestroyOnLoad(go);
                source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                source.ignoreListenerPause = true;   // 일시정지 메뉴에서도 들리게
                return source;
            }
        }

        private static AudioClip Get(string name)
        {
            if (!clips.TryGetValue(name, out AudioClip c) || c == null)
            {
                c = Resources.Load<AudioClip>("DeadLetter/SFX/" + name);
                if (c == null && name == Key) c = MakeKeyClick();
                clips[name] = c;
            }
            return c;
        }

        /// <summary>(v155) 옛날 컴퓨터 '삑' 전자음 (짧은 사각파 + 부드러운 시작·끝)</summary>
        private static AudioClip MakeKeyClick()
        {
            const int sr = 44100;
            const float freq = 1046f;   // 높은 '도' 근처
            int n = (int)(sr * 0.085f);
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sr;
                float ph = t * freq;
                // 사각파에 가까운 소리(홀수 배음 몇 개) → 옛날 컴퓨터 삑 소리
                float w = Mathf.Sin(2f * Mathf.PI * ph) + Mathf.Sin(6f * Mathf.PI * ph) / 3f + Mathf.Sin(10f * Mathf.PI * ph) / 5f;
                float env = Mathf.Clamp01(t / 0.004f) * Mathf.Clamp01((n - i) / (sr * 0.012f));
                d[i] = w * env * 0.22f;
            }
            var clip = AudioClip.Create(Key, n, 1, sr, false);
            clip.SetData(d, 0);
            return clip;
        }

        private static float SfxVolume => Mathf.Clamp01(PlayerPrefs.GetFloat("dead_letter.sfx_volume", 0.75f));

        public static void Play(string name, float volume = 1f)
        {
            if (!Application.isPlaying) return;
            AudioClip c = Get(name);
            if (c == null) return;
            // 클릭·종이 소리는 같은 종이 소리라, 같은 순간에 두 번 겹치지 않게 한 번만
            if (name == Click || name == Flip)
            {
                float last = Mathf.Max(lastClickTime, lastFlipTime);
                if (Time.unscaledTime - last < 0.08f) return;
                if (name == Click) lastClickTime = Time.unscaledTime; else lastFlipTime = Time.unscaledTime;
            }
            Source.PlayOneShot(c, volume * SfxVolume);
        }

        public static void PlayDelayed(string name, float delay, float volume = 1f)
        {
            if (!Application.isPlaying) return;
            AudioClip c = Get(name);
            if (c == null) return;
            var go = new GameObject("UI Sfx " + name) { hideFlags = HideFlags.HideInHierarchy };
            var src = go.AddComponent<AudioSource>();
            src.clip = c;
            src.spatialBlend = 0f;
            src.ignoreListenerPause = true;
            src.volume = volume * SfxVolume;
            src.PlayDelayed(delay);
            go.AddComponent<UiSfxAutoDestroy>().life = c.length + delay + 0.2f;
        }
    }

    /// <summary>시간이 멈춰 있어도(일시정지) 실제 시간 기준으로 지움</summary>
    internal sealed class UiSfxAutoDestroy : MonoBehaviour
    {
        public float life = 1f;
        private float born;
        private void Awake() => born = Time.unscaledTime;
        private void Update() { if (Time.unscaledTime - born > life) Destroy(gameObject); }
    }
}
