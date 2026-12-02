using DeadLetter.Atmosphere;
using UnityEngine;

namespace DeadLetter.Player
{
    /// <summary>
    /// QA (사운드·파훼법 방지):
    ///  - 걸을 때 발소리 (소리 파일 없이 코드로 만든 둔탁한 발걸음)
    ///  - 끝없는 복도(공포현상) 중 뒷걸음질하면 바로 뒤에서 '다른 발소리'가 한 박자 늦게 따라오고
    ///    낮은 웅웅거림이 커짐 → 뒷걸음질로 우회하는 플레이가 오히려 더 무섭게
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlayerFootsteps : MonoBehaviour
    {
        private const float Stride = 0.62f;

        private CharacterController cc;
        private AudioSource self, follower, hum;
        private AudioClip[] steps;
        private Vector3 lastPos;
        private float travelled;
        private float followerDue = -1f;
        private int stepIndex;
        private float backwardK;
        private float stillTime;
        private bool wasBackward, loggedFollower;

        private void Awake()
        {
            cc = GetComponent<CharacterController>();
            // 발소리 파일을 Resources/DeadLetter/Footsteps 폴더에 넣으면 그걸 우선 사용 (여러 개면 번갈아)
            steps = Resources.LoadAll<AudioClip>("DeadLetter/Footsteps");
            bool usingFiles = steps != null && steps.Length > 0;
            if (!usingFiles)
            {
                steps = new AudioClip[6];
                for (int i = 0; i < steps.Length; i++) steps[i] = MakeStep(i);
            }

            self = gameObject.AddComponent<AudioSource>();
            self.playOnAwake = false;
            self.spatialBlend = 0f;
            self.volume = usingFiles ? 0.35f : 0.22f;

            var f = new GameObject("Follower Footsteps");
            f.transform.SetParent(transform, false);
            follower = f.AddComponent<AudioSource>();
            follower.playOnAwake = false;
            follower.spatialBlend = 0.75f;   // 뒤에서 나는 게 느껴지되 작게 묻히지 않게
            follower.rolloffMode = AudioRolloffMode.Linear;
            follower.minDistance = 0.5f;
            follower.maxDistance = 12f;
            follower.volume = 1f;

            hum = gameObject.AddComponent<AudioSource>();
            hum.clip = MakeHum();
            hum.loop = true;
            hum.playOnAwake = false;
            hum.spatialBlend = 0f;
            hum.volume = 0f;
            lastPos = transform.position;
        }

        private void Update()
        {
            Vector3 p = transform.position;
            Vector3 d = p - lastPos; d.y = 0f;
            lastPos = p;
            if (Time.deltaTime <= 0f) return;   // 일시정지 중
            float dist = d.magnitude;
            if (dist > 1.5f) { travelled = 0f; return; }   // 순간이동(무한 복도·방 바뀜)은 걸음으로 치지 않음

            // 뒷걸음질 정도 (보는 방향의 반대로 움직임)
            Vector3 fwd = transform.forward; fwd.y = 0f; fwd.Normalize();
            float speed = dist / Time.deltaTime;
            bool backward = speed > 0.5f && Vector3.Dot(d.normalized, fwd) < -0.3f;
            bool endless = HorrorEvents.EndlessHorrorActive;
            backwardK = Mathf.MoveTowards(backwardK, endless && backward ? 1f : 0f, Time.deltaTime * (backward ? 2f : 0.35f));
            if (endless && backward) wasBackward = true;

            // 거리 대신 시간 간격으로: 이동 속도가 빨라도 '또각… 또각…' 하고 한 걸음씩 또렷하게 (약 0.5초 간격)
            if (cc.isGrounded && speed > 0.3f)
            {
                travelled += Time.deltaTime;
                float interval = Mathf.Lerp(0.62f, 0.5f, Mathf.Clamp01(speed / 4.5f));
                if (travelled >= interval)
                {
                    travelled = 0f;
                    // 같은 소리가 연속으로 나지 않게 무작위로 고름
                    int next = Random.Range(0, steps.Length);
                    if (steps.Length > 1 && next == stepIndex) next = (next + 1) % steps.Length;
                    stepIndex = next;
                    self.pitch = Random.Range(0.96f, 1.04f);
                    self.PlayOneShot(steps[stepIndex], (endless ? 0.8f : 1f) * Random.Range(0.85f, 1f));
                    // 공포현상 중 뒷걸음질: 바로 뒤에서 한 박자 늦은 발소리
                    if (endless && backward)
                    {
                        followerDue = Time.time + Random.Range(0.2f, 0.3f);
                        if (!loggedFollower) { loggedFollower = true; Debug.Log("[Footsteps] 무한 복도 뒷걸음질 → 뒤에서 따라오는 발소리 재생"); }
                    }
                }
            }

            // 뒷걸음질하다 멈추면, 뒤에서 한 걸음 더 다가오는 소리
            if (speed <= 0.3f && wasBackward && endless && stillTime > 0.15f && followerDue < 0f)
            {
                wasBackward = false;
                followerDue = Time.time + Random.Range(0.35f, 0.6f);
            }
            if (!endless) wasBackward = false;
            if (speed > 0.3f) stillTime = 0f;
            else if ((stillTime += Time.deltaTime) > 0.25f)
                travelled = 0.4f;   // 잠깐 멈췄다 다시 걸으면 첫 걸음이 곧바로 남

            if (followerDue > 0f && Time.time >= followerDue)
            {
                followerDue = -1f;
                follower.transform.position = p - fwd * Mathf.Lerp(1.4f, 0.7f, backwardK) + Vector3.up * 0.1f;   // 바로 뒤 (점점 가까워짐)
                follower.pitch = Random.Range(0.8f, 0.9f);   // 내 발소리보다 묵직한 다른 사람 발소리
                follower.PlayOneShot(steps[(stepIndex + 3) % steps.Length], Mathf.Lerp(0.7f, 1f, backwardK) * PlayerPrefs.GetFloat("dead_letter.sfx_volume", 0.75f) / 0.75f);
            }

            // 웅웅거림: 공포현상 중 은은하게, 뒷걸음질하면 커짐
            float humTarget = endless ? 0.08f + 0.35f * backwardK : 0f;
            hum.volume = Mathf.MoveTowards(hum.volume, humTarget, Time.deltaTime * 0.3f);
            if (hum.volume > 0.001f && !hum.isPlaying) hum.Play();
            else if (hum.volume <= 0.001f && hum.isPlaying) hum.Stop();
        }

        /// <summary>
        /// 딱딱한 바닥 위 구두 발소리 (소리 파일 없이 만듦):
        /// 뒤꿈치 '탁'(짧고 밝은 잡음) + 낮은 울림 + 50~85ms 뒤 앞꿈치 '톡' + 아주 작은 끌림 + 좁은 방 잔향
        /// </summary>
        private static AudioClip MakeStep(int variant)
        {
            const int rate = 44100;
            int n = (int)(rate * 0.42f);
            var rng = new System.Random(4321 + variant * 131);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

            var noise = new float[n];
            for (int i = 0; i < n; i++) noise[i] = R(-1f, 1f);
            var band = new float[n];
            var scuffN = new float[n];
            float bright = 0f, dark = 0f, sc = 0f;
            for (int i = 0; i < n; i++)
            {
                bright += (noise[i] - bright) * 0.45f;
                dark += (noise[i] - dark) * 0.06f;
                sc += (noise[i] - sc) * 0.12f;
                band[i] = bright - dark;   // 너무 낮지도 높지도 않은 '탁' 소리 대역
                scuffN[i] = sc;
            }

            float heelDecay = 95f + R(-15f, 15f);
            float toeDelay = 0.06f + R(0f, 0.025f);
            float toeAmp = 0.45f + R(0f, 0.15f);
            float f0 = 85f + R(0f, 25f);
            var dry = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float heel = band[i] * Mathf.Exp(-t * heelDecay) * Mathf.Clamp01(t * 1500f);
                float tt = t - toeDelay;
                float toe = tt >= 0f ? band[i] * Mathf.Exp(-tt * 140f) * Mathf.Clamp01(tt * 1500f) * toeAmp : 0f;
                phase += 2f * Mathf.PI * f0 * (1f + 0.6f * Mathf.Exp(-t * 40f)) / rate;
                float body = Mathf.Sin(phase) * Mathf.Exp(-t * 48f) * Mathf.Clamp01(t * 800f) * 0.55f;
                float scuff = scuffN[i] * Mathf.Exp(-t * 25f) * 0.12f;
                dry[i] = heel + toe + body + scuff;
            }

            // 좁은 실내 잔향 (짧은 되먹임 4개)
            var wet = new float[n];
            float[] delays = { 0.0297f, 0.0371f, 0.0411f, 0.0437f };
            float[] gains = { 0.55f, 0.5f, 0.45f, 0.4f };
            var buf = new float[n];
            for (int k = 0; k < delays.Length; k++)
            {
                int d = (int)(delays[k] * rate);
                for (int i = 0; i < n; i++)
                {
                    buf[i] = dry[i] + (i >= d ? gains[k] * buf[i - d] : 0f);
                    wet[i] += buf[i];
                }
            }

            var data = new float[n];
            float lpw = 0f, peak = 0.0001f;
            int fade = (int)(rate * 0.05f);
            for (int i = 0; i < n; i++)
            {
                lpw += (wet[i] - lpw) * 0.25f;
                float v = dry[i] + lpw * 0.06f;
                if (i > n - fade) v *= (float)(n - i) / fade;
                data[i] = v;
                peak = Mathf.Max(peak, Mathf.Abs(v));
            }
            for (int i = 0; i < n; i++) data[i] = data[i] / peak * 0.8f;

            AudioClip clip = AudioClip.Create($"Footstep {variant}", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeHum()
        {
            const int rate = 22050;
            int n = rate * 4;
            var data = new float[n];
            var rng = new System.Random(99);
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                lp += ((float)(rng.NextDouble() * 2.0 - 1.0) - lp) * 0.02f;
                // 4초에 정확히 맞는 낮은 주파수로 끊김 없이 반복
                data[i] = 0.5f * Mathf.Sin(2f * Mathf.PI * 41.25f * t) + 0.25f * Mathf.Sin(2f * Mathf.PI * 55f * t) + lp * 3f;
            }
            AudioClip clip = AudioClip.Create("Endless Hum", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
