using UnityEngine;

namespace DeadLetter.Mail
{
    /// <summary>
    /// 손님과 대화할 때의 소리: 대화 시작 효과음 + 대화하는 동안 낮게 깔리는 배경음.
    /// 소리 파일이 없어도 되도록 코드로 만든다. 인스펙터에서 원하는 소리 파일을 넣으면 그걸 쓴다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DialogueAudio : MonoBehaviour
    {
        [SerializeField] private AudioClip startClip;
        [SerializeField] private AudioClip bgmClip;
        [SerializeField, Range(0f, 1f)] private float startVolume = 0.35f;
        [SerializeField, Range(0f, 1f)] private float bgmVolume = 0.16f;
        [SerializeField, Min(0.05f)] private float bgmFade = 1.2f;

        private AudioSource sfx, bgm;
        private TestCustomerNPC npc;
        private static AudioClip generatedStart, generatedBgm;

        private void Awake()
        {
            npc = GetComponent<TestCustomerNPC>();
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            sfx.spatialBlend = 0f;
            bgm = gameObject.AddComponent<AudioSource>();
            bgm.playOnAwake = false;
            bgm.loop = true;
            bgm.spatialBlend = 0f;
            bgm.volume = 0f;
            bgm.clip = bgmClip != null ? bgmClip : (generatedBgm ??= MakeBgm());
        }

        public void PlayStart()
        {
            if (sfx == null) return;
            sfx.PlayOneShot(startClip != null ? startClip : (generatedStart ??= MakeStart()), startVolume);
        }

        private void Update()
        {
            bool talking = npc != null && npc.DialogueActive;
            float target = talking ? bgmVolume : 0f;
            bgm.volume = Mathf.MoveTowards(bgm.volume, target, Time.unscaledDeltaTime * bgmVolume / bgmFade);
            if (talking && !bgm.isPlaying) bgm.Play();
            else if (!talking && bgm.isPlaying && bgm.volume <= 0.0001f) bgm.Stop();
        }

        private void OnDisable()
        {
            if (bgm != null) { bgm.Stop(); bgm.volume = 0f; }
        }

        // 부드러운 두 음 (낮은 종소리 느낌)
        private static AudioClip MakeStart()
        {
            const int rate = 44100;
            int n = (int)(rate * 0.9f);
            var d = new float[n];
            float[] freqs = { 392f, 523.25f };
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate, v = 0f;
                for (int k = 0; k < freqs.Length; k++)
                {
                    float st = k * 0.12f;
                    if (t < st) continue;
                    float tt = t - st;
                    float env = Mathf.Min(1f, tt * 60f) * Mathf.Exp(-tt * 4.5f);
                    v += (Mathf.Sin(2f * Mathf.PI * freqs[k] * tt) + 0.25f * Mathf.Sin(2f * Mathf.PI * freqs[k] * 2f * tt)) * env;
                }
                d[i] = v * 0.4f;
            }
            AudioClip c = AudioClip.Create("Dialogue Start", n, 1, rate, false);
            c.SetData(d, 0);
            return c;
        }

        // 느리게 바뀌는 어두운 화음 (끊김 없이 반복)
        private static AudioClip MakeBgm()
        {
            const int rate = 22050;
            const float len = 16f;
            int n = (int)(rate * len);
            var d = new float[n];
            float[][] chords =
            {
                new[] { 110f, 130.81f, 164.81f },   // Am
                new[] { 87.31f, 130.81f, 174.61f }, // F
                new[] { 98f, 123.47f, 146.83f },    // G
                new[] { 82.41f, 123.47f, 164.81f }  // E
            };
            float seg = len / chords.Length;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                int ci = Mathf.Min(chords.Length - 1, (int)(t / seg));
                float local = t - ci * seg;
                // 화음 사이를 부드럽게 겹침
                float fadeIn = Mathf.Clamp01(local / 1.5f), fadeOut = Mathf.Clamp01((seg - local) / 1.5f);
                float env = Mathf.Min(fadeIn, fadeOut);
                float v = 0f;
                foreach (float f in chords[ci])
                {
                    // 반복 구간 끝과 처음이 이어지도록 주파수를 16초 주기에 맞춤
                    float ff = Mathf.Round(f * len) / len;
                    v += Mathf.Sin(2f * Mathf.PI * ff * t) * 0.5f + Mathf.Sin(2f * Mathf.PI * ff * 2f * t) * 0.12f;
                }
                float swell = 0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * t / len * 2f);
                d[i] = v * env * swell * 0.18f;
            }
            AudioClip c = AudioClip.Create("Dialogue BGM", n, 1, rate, false);
            c.SetData(d, 0);
            return c;
        }
    }
}
