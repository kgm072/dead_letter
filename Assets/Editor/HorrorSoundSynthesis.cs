using System;
using System.IO;
using UnityEngine;

namespace DeadLetter.EditorTools
{
    internal enum HorrorSoundType
    {
        DoorKnock,
        Footsteps,
        ElectricBuzz,
        LowFrequencyHum,
        ChairScrape,
        Ventilation
    }

    [Serializable]
    internal struct HorrorSoundSettings
    {
        public HorrorSoundType type;
        public float duration;
        public float volume;
        public float frequency;
        public float pitch;
        public int repeats;
        public float repeatGap;
        public float noise;
        public int seed;
    }

    /// <summary>Editor-only, deterministic mono synthesis. No game scene or existing audio assets are touched.</summary>
    internal static class HorrorSoundSynthesis
    {
        internal const int SampleRate = 44100;
        internal const float MaximumSeconds = 120f;

        internal static HorrorSoundSettings Preset(HorrorSoundType type)
        {
            var s = new HorrorSoundSettings
            {
                type = type, volume = 0.6f, pitch = 1f, repeats = 1,
                repeatGap = 0.25f, noise = 0.35f, seed = 1729
            };
            switch (type)
            {
                case HorrorSoundType.DoorKnock: s.duration = 0.42f; s.frequency = 105f; s.repeats = 3; s.repeatGap = 0.25f; s.noise = 0.3f; break;
                case HorrorSoundType.Footsteps: s.duration = 0.38f; s.frequency = 82f; s.repeats = 6; s.repeatGap = 0.18f; s.noise = 0.5f; break;
                case HorrorSoundType.ElectricBuzz: s.duration = 4f; s.frequency = 60f; s.noise = 0.42f; break;
                case HorrorSoundType.LowFrequencyHum: s.duration = 6f; s.frequency = 43f; s.noise = 0.12f; break;
                case HorrorSoundType.ChairScrape: s.duration = 1.65f; s.frequency = 95f; s.noise = 0.7f; break;
                case HorrorSoundType.Ventilation: s.duration = 6f; s.frequency = 72f; s.noise = 0.65f; break;
            }
            return s;
        }

        internal static float TotalSeconds(HorrorSoundSettings s)
        {
            return s.duration * s.repeats + s.repeatGap * (s.repeats - 1);
        }

        internal static HorrorSoundSettings Validate(HorrorSoundSettings s)
        {
            s.duration = Mathf.Clamp(s.duration, 0.1f, 15f);
            s.volume = Mathf.Clamp01(s.volume);
            s.frequency = Mathf.Clamp(s.frequency, 20f, 4000f);
            s.pitch = Mathf.Clamp(s.pitch, 0.5f, 2f);
            s.repeats = Mathf.Clamp(s.repeats, 1, 12);
            s.repeatGap = Mathf.Clamp(s.repeatGap, 0f, 2f);
            s.noise = Mathf.Clamp01(s.noise);
            if (TotalSeconds(s) > MaximumSeconds)
                throw new ArgumentOutOfRangeException(nameof(s), "Total sound length exceeds 120 seconds.");
            return s;
        }

        internal static float[] Render(HorrorSoundSettings settings)
        {
            HorrorSoundSettings s = Validate(settings);
            int count = Mathf.CeilToInt(TotalSeconds(s) * SampleRate);
            var data = new float[count];
            var random = new System.Random(s.seed);
            int eventSamples = Mathf.RoundToInt(s.duration * SampleRate);
            int stride = eventSamples + Mathf.RoundToInt(s.repeatGap * SampleRate);
            float baseFrequency = s.frequency * s.pitch;

            for (int eventIndex = 0; eventIndex < s.repeats; eventIndex++)
            {
                int start = eventIndex * stride;
                float variation = 0.94f + (float)random.NextDouble() * 0.12f;
                float low = 0f, high = 0f, grain = 0f;
                for (int i = 0; i < eventSamples && start + i < count; i++)
                {
                    float t = i / (float)SampleRate;
                    float u = t / s.duration;
                    float white = (float)(random.NextDouble() * 2.0 - 1.0);
                    // Two one-pole filters keep noise soft and remove sharp digital clicks.
                    low += (white - low) * 0.035f;
                    high += (white - high) * 0.18f;
                    grain += (white - grain) * 0.48f;
                    float f = baseFrequency * variation;
                    float wave = Mathf.Sin(2f * Mathf.PI * f * t);
                    float sample;
                    switch (s.type)
                    {
                        case HorrorSoundType.DoorKnock:
                            sample = (wave * 0.58f + Mathf.Sin(2f * Mathf.PI * f * 1.53f * t) * 0.18f +
                                      high * s.noise * 1.3f) * Mathf.Exp(-t * 17f);
                            break;
                        case HorrorSoundType.Footsteps:
                            sample = (wave * 0.38f + low * 1.25f + high * s.noise * 0.75f) *
                                     Mathf.Exp(-t * 14f);
                            break;
                        case HorrorSoundType.ElectricBuzz:
                            float flutter = 0.83f + 0.17f * Mathf.Sin(2f * Mathf.PI * 5.7f * t);
                            sample = (wave * 0.16f + Mathf.Sin(2f * Mathf.PI * f * 2f * t) * 0.07f +
                                      high * s.noise * 0.62f) * flutter;
                            break;
                        case HorrorSoundType.LowFrequencyHum:
                            sample = (wave * 0.34f + Mathf.Sin(2f * Mathf.PI * f * 2f * t) * 0.08f +
                                      low * s.noise * 0.5f) *
                                     (0.88f + 0.12f * Mathf.Sin(2f * Mathf.PI * 0.35f * t));
                            break;
                        case HorrorSoundType.ChairScrape:
                            float motion = Mathf.Sin(Mathf.PI * u);
                            sample = ((high - low) * s.noise * 0.78f + grain * s.noise * 0.12f +
                                      Mathf.Sin(2f * Mathf.PI * f * (1f + 0.12f * u) * t) * 0.12f) *
                                     motion * (0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * 6.1f * t));
                            break;
                        case HorrorSoundType.Ventilation:
                            sample = (low * (0.55f + s.noise) + high * s.noise * 0.12f + wave * 0.045f) *
                                     (0.82f + 0.18f * Mathf.Sin(2f * Mathf.PI * 0.28f * t));
                            break;
                        default: throw new ArgumentOutOfRangeException(nameof(s.type));
                    }

                    // Smooth every event edge, including adjacent repeats with no gap.
                    float edge = Mathf.Min(1f, Mathf.Min(t, s.duration - t) / 0.012f);
                    data[start + i] = sample * Mathf.Max(0f, edge);
                }
            }

            float peak = 0f;
            for (int i = 0; i < data.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            float gain = peak > 0.9f ? 0.9f / peak : 1f;
            for (int i = 0; i < data.Length; i++) data[i] = Mathf.Clamp(data[i] * gain * s.volume, -0.9f, 0.9f);
            return data;
        }

        internal static AudioClip CreateClip(HorrorSoundSettings settings, float[] samples)
        {
            AudioClip clip = AudioClip.Create(settings.type.ToString(), samples.Length, 1, SampleRate, false);
            if (!clip.SetData(samples, 0))
            {
                UnityEngine.Object.DestroyImmediate(clip);
                throw new InvalidOperationException("AudioClip.SetData failed.");
            }
            return clip;
        }

        internal static void WritePcm16Wav(Stream stream, float[] samples)
        {
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, true))
            {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + samples.Length * 2);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
                writer.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16);
                writer.Write((short)1);  // PCM
                writer.Write((short)1);  // mono
                writer.Write(SampleRate);
                writer.Write(SampleRate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                writer.Write(samples.Length * 2);
                foreach (float sample in samples)
                    writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(sample, -1f, 1f) * 32767f));
            }
        }
    }
}
