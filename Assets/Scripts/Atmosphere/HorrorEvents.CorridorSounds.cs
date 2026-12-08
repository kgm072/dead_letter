using UnityEngine;

namespace DeadLetter.Atmosphere
{
    public sealed partial class HorrorEvents
    {
        [Header("04 복도 소리 (업무와 무관)")]
        [SerializeField] private bool corridorSoundsEnabled = true;
        [SerializeField] private AudioClip corridorFootsteps;
        [SerializeField] private AudioClip corridorDoorKnock;
        [SerializeField, Range(0f, 1f)] private float corridorSoundChanceDay2 = 0.18f;
        [SerializeField, Range(0f, 1f)] private float corridorSoundChanceDay3 = 0.30f;
        [SerializeField, Min(0f)] private float corridorSoundCooldown = 80f;
        [SerializeField, Range(0f, 1f)] private float corridorSoundVolume = 0.22f;

        private AudioSource corridorSoundSource;
        private float lastCorridorSoundTime = -1000f;
        private int lastCorridorSoundDay = -1;
        private int lastCorridorSoundExitFrame = -1;
        private Vector3 footstepFrom;
        private Vector3 footstepTo;
        private float footstepStart;
        private float footstepDuration;
        private bool footstepMoving;
        private bool debugCorridorSoundPreview;

        private void TryPlayCorridorSound(int exitRoom)
        {
            if (!corridorSoundsEnabled || Day < 2 || exitRoom < 0 || exitRoom >= rooms.Count) return;
            if (corridorFootsteps == null && corridorDoorKnock == null) return;
            if (player == null || !player.InputEnabled || player.MovementLocked) return;
            if (EndlessHorrorActive || faceShowing || pendingFaceRoom >= 0 || flickering) return;
            if (Time.unscaledTime - glitchStart < glitchDuration) return;
            if (lastCorridorSoundExitFrame == Time.frameCount) return;
            lastCorridorSoundExitFrame = Time.frameCount;

            if (lastCorridorSoundDay != Day)
            {
                lastCorridorSoundDay = Day;
                lastCorridorSoundTime = -1000f;
            }
            if (Time.time - lastCorridorSoundTime < corridorSoundCooldown) return;
            float chance = Day >= 3 ? corridorSoundChanceDay3 : corridorSoundChanceDay2;
            if (Random.value >= chance) return;

            bool knock = corridorDoorKnock != null && (corridorFootsteps == null || Random.value < 0.5f);
            if (!PlayCorridorSound(exitRoom, knock)) return;
            lastCorridorSoundTime = Time.time;
        }

        private bool PlayCorridorSound(int exitRoom, bool knock)
        {
            AudioClip clip = knock ? corridorDoorKnock : corridorFootsteps;
            if (clip == null) return false;
            debugCorridorSoundPreview = false;

            if (corridorSoundSource == null)
            {
                var soundObject = new GameObject("Corridor Unease Sound");
                soundObject.transform.SetParent(transform, false);
                corridorSoundSource = soundObject.AddComponent<AudioSource>();
                corridorSoundSource.playOnAwake = false;
                corridorSoundSource.loop = false;
                corridorSoundSource.spatialBlend = 1f;
                corridorSoundSource.rolloffMode = AudioRolloffMode.Linear;
                corridorSoundSource.minDistance = 1.5f;
                corridorSoundSource.maxDistance = 18f;
            }

            Room room = rooms[exitRoom];
            Vector3 position;
            if (knock)
            {
                // A different corridor door gives the sound a location without opening that door.
                int nearest = -1;
                float nearestDistance = 18f;
                for (int i = 0; i < rooms.Count; i++)
                {
                    if (i == exitRoom || rooms[i].door == null) continue;
                    float distance = Vector3.Distance(player.transform.position, rooms[i].door.transform.position);
                    if (distance < nearestDistance) { nearest = i; nearestDistance = distance; }
                }
                position = nearest >= 0 ? rooms[nearest].door.transform.position : room.doorway;
                position.y = player.transform.position.y + 1.1f;
                footstepMoving = false;
            }
            else
            {
                footstepFrom = room.doorway - room.inward * 2f;
                footstepTo = room.doorway - room.inward * 5f;
                footstepFrom.y = footstepTo.y = player.transform.position.y + 0.25f;
                position = footstepFrom;
                footstepStart = Time.time;
                footstepDuration = clip.length;
                footstepMoving = true;
            }

            corridorSoundSource.transform.position = position;
            corridorSoundSource.Stop();
            corridorSoundSource.clip = clip;
            corridorSoundSource.volume = corridorSoundVolume;
            corridorSoundSource.pitch = Random.Range(0.96f, 1.04f);
            corridorSoundSource.Play();
            return true;
        }

        private void UpdateCorridorSound()
        {
            if (corridorSoundSource == null || !corridorSoundSource.isPlaying)
            {
                debugCorridorSoundPreview = false;
                return;
            }
            if (EndlessHorrorActive || !debugCorridorSoundPreview &&
                (player == null || !player.InputEnabled || player.MovementLocked ||
                 RegionOf(player.transform.position, out _) != Region.Corridor))
            {
                StopCorridorSound();
                return;
            }
            if (footstepMoving)
            {
                float progress = Mathf.Clamp01((Time.time - footstepStart) / Mathf.Max(0.01f, footstepDuration));
                corridorSoundSource.transform.position = Vector3.Lerp(footstepFrom, footstepTo, progress);
            }
        }

        private void StopCorridorSound()
        {
            if (corridorSoundSource != null) corridorSoundSource.Stop();
            footstepMoving = false;
            debugCorridorSoundPreview = false;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        [ContextMenu("Preview Corridor Footsteps (Play Mode)")]
        private void PreviewCorridorFootsteps() => DebugPlayCorridorSound(false);

        [ContextMenu("Preview Corridor Door Knock (Play Mode)")]
        private void PreviewCorridorDoorKnock() => DebugPlayCorridorSound(true);

        public bool DebugPlayCorridorSound(bool knock)
        {
            if (!Application.isPlaying || !ready || player == null || rooms.Count == 0) return false;
            int room = Mathf.Clamp(lastRoom, 0, rooms.Count - 1);
            if (!PlayCorridorSound(room, knock)) return false;
            // The F1 panel locks player input. Keep this preview audible without changing live event rules.
            debugCorridorSoundPreview = true;
            footstepMoving = false;
            Vector3 forward = Vector3.ProjectOnPlane(player.transform.forward, Vector3.up).normalized;
            corridorSoundSource.transform.position = player.transform.position + forward * 2f + Vector3.up;
            return true;
        }
#endif
    }
}
