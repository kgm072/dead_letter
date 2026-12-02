using UnityEngine;

namespace DeadLetter.Atmosphere
{
    /// <summary>
    /// 응시 연출 (QA 제안): 모퉁이에서 내다보는 얼굴을 계속 빤히 바라보면
    ///  - 소리가 점점 먹먹해지고(저음만 남음) 화면 가장자리가 어두워진다
    ///  - 일정 시간 넘게 보면 눈앞이 캄캄해졌다가, 무한 복도 탈출 때처럼 천천히 눈을 뜨며 얼굴이 사라져 있다
    /// </summary>
    public sealed partial class HorrorEvents
    {
        private const float StareToBlackout = 2.6f;   // 이만큼 빤히 보면 암전
        private const float StareReopenTime = 1.8f;   // 눈 뜨는 시간

        private float stareTime;
        private float stareBlinkStart = -100f;
        private AudioLowPassFilter stareFilter;

        private float StareK => Mathf.Clamp01(stareTime / StareToBlackout);
        private float StareDark => Mathf.SmoothStep(0f, 0.75f, StareK);

        private float StareBlack
        {
            get
            {
                float t = Time.unscaledTime - stareBlinkStart;
                if (t < 0f || t > StareReopenTime + 0.35f) return 0f;
                if (t < 0.35f) return 1f;                              // 완전히 감음
                float k = (t - 0.35f) / StareReopenTime;
                float open = Mathf.SmoothStep(0f, 1f, k);
                float blink = k < 0.45f ? Mathf.Max(0f, Mathf.Sin(k * 38f)) * 0.18f * (1f - k / 0.45f) : 0f;
                return Mathf.Clamp01(1f - open + blink);
            }
        }

        private void UpdateStare()
        {
            Camera cam = Camera.main;
            bool looking = false;
            if (faceShowing && !faceHiding && faceQuad != null && cam != null)
            {
                Vector3 to = faceQuad.position - cam.transform.position;
                looking = to.magnitude < 30f && Vector3.Angle(cam.transform.forward, to) < 13f;
            }

            if (looking) stareTime += Time.deltaTime;
            else stareTime = Mathf.Max(0f, stareTime - Time.deltaTime * 1.5f);

            if (looking && stareTime >= StareToBlackout)
            {
                // 눈을 감았다 뜨면 얼굴은 사라져 있다
                stareBlinkStart = Time.unscaledTime;
                stareTime = 0f;
                HideFaceNow();
            }

            // 먹먹한 소리: 빤히 볼수록 + 눈 감은 동안
            float muffle = Mathf.Max(StareK, StareBlack);
            if (cam != null && muffle > 0.001f && stareFilter == null)
            {
                AudioListener listener = cam.GetComponent<AudioListener>();
                if (listener == null) listener = FindAnyObjectByType<AudioListener>();
                if (listener != null && !listener.TryGetComponent(out stareFilter))
                    stareFilter = listener.gameObject.AddComponent<AudioLowPassFilter>();
            }
            if (stareFilter != null)
            {
                stareFilter.enabled = muffle > 0.001f;
                stareFilter.cutoffFrequency = Mathf.Lerp(22000f, 550f, Mathf.SmoothStep(0f, 1f, muffle));
                stareFilter.lowpassResonanceQ = 1f;
            }
        }
    }
}
