using System.Collections.Generic;
using UnityEngine;

namespace DeadLetter.Atmosphere
{
    /// <summary>
    /// 효과음 재생 (Resources/DeadLetter/SFX/*.wav).
    ///  - GhostAppear : 모퉁이 귀신이 처음 화면에 보일 때
    ///  - Door        : 문 열고 닫을 때 (문 위치에서 3D)
    ///  - WakeAlarm   : 다음 날로 넘어가 깨어날 때
    /// 설정의 '효과음' 크기를 따른다. 파일을 같은 이름으로 바꿔 넣으면 그 소리가 난다.
    /// </summary>
    public static class GameSfx
    {
        private static readonly Dictionary<string, AudioClip> clips = new();

        private static AudioClip Clip(string name)
        {
            if (!clips.TryGetValue(name, out AudioClip c) || c == null)
                clips[name] = c = Resources.Load<AudioClip>("DeadLetter/SFX/" + name);
            return c;
        }

        private static float SfxVolume => PlayerPrefs.GetFloat("dead_letter.sfx_volume", 0.75f);

        /// <summary>화면 전체에서 들리는 소리</summary>
        public static void Play2D(string name, float volume = 1f, float delay = 0f)
        {
            AudioClip c = Clip(name);
            if (c == null) return;
            var go = new GameObject("SFX " + name);
            var src = go.AddComponent<AudioSource>();
            src.clip = c;
            src.spatialBlend = 0f;
            src.volume = volume * SfxVolume;
            src.PlayDelayed(delay);
            Object.Destroy(go, c.length + delay + 0.2f);
        }

        /// <summary>그 위치에서 나는 소리 (가까울수록 크게)</summary>
        public static void PlayAt(string name, Vector3 position, float volume = 1f, float pitch = 1f)
        {
            AudioClip c = Clip(name);
            if (c == null) return;
            var go = new GameObject("SFX " + name);
            go.transform.position = position;
            var src = go.AddComponent<AudioSource>();
            src.clip = c;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 1.5f;
            src.maxDistance = 16f;
            src.pitch = pitch;
            src.volume = volume * SfxVolume;
            src.Play();
            Object.Destroy(go, c.length / Mathf.Max(0.1f, pitch) + 0.2f);
        }
    }
}
