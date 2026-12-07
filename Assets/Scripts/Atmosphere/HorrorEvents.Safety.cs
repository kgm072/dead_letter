using DeadLetter.Interaction;
using UnityEngine;

namespace DeadLetter.Atmosphere
{
    /// <summary>
    /// 끼임 방지 안전장치 (v100: 맵 아래로 떨어졌을 때 되돌리기만 남김)
    ///  - 맵 바닥 아래로 떨어지면(예전 임시 맵 틈 등) 마지막으로 안전했던 자리로 돌려놓음
    ///  - 몸이 벽·바닥 속에 박혀 0.6초 넘게 빠져나오지 못하면 마지막으로 안전했던 자리로 돌려놓음
    /// 조작이 켜져 있을 때만 작동 (컷신·잠자기·엔딩처럼 일부러 옮기는 동안은 건드리지 않음).
    /// </summary>
    public sealed partial class HorrorEvents
    {
        private Vector3 safePos;
        private Quaternion safeRot;
        private bool haveSafe;
        private float nextSafeSample;
        private float stuckSince = -1f;
        private float mapFloorY = float.NaN;
        private float lastRescue = -10f;

        /// <summary>맵 모델 바닥 높이 (방·복도 모델의 가장 낮은 곳)</summary>
        private void ReadMapFloor()
        {
            float lo = float.MaxValue;
            foreach (Room r in rooms) lo = Mathf.Min(lo, r.bounds.min.y);
            // 히든 방 등 다른 맵 모델까지 포함 (가장 낮은 바닥 기준)
            foreach (Transform v in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (v.name != "Final Map Visuals (Visual Only)") continue;
                foreach (Renderer rr in v.GetComponentsInChildren<Renderer>()) lo = Mathf.Min(lo, rr.bounds.min.y);
                break;
            }
            if (lo < float.MaxValue) mapFloorY = lo;
            if (player != null)
            {
                safePos = player.transform.position;
                safeRot = player.transform.rotation;
                haveSafe = true;
            }
        }

        private void UpdateSafety()
        {
            if (player == null || playerController == null || !playerController.enabled) return;
            if (!player.InputEnabled || DeadLetter.UI.InGamePauseMenu.IsOpen) { stuckSince = -1f; return; }
            Transform t = player.transform;
            Bounds cb = playerController.bounds;

            // 1) 맵 아래로 떨어짐
            if (!float.IsNaN(mapFloorY) && cb.min.y < mapFloorY - 1.2f)
            {
                Rescue("맵 아래로 떨어짐");
                return;
            }

            // 2) (v100) '벽 속에 박힘' 검사는 뺌 — 문 앞처럼 좁은 곳에서 끼었다고 착각해 뒤로 되돌리는 게
            //    '문 앞에서 낀 것'처럼 보이던 원인. 맵 아래로 떨어졌을 때만 되돌림.
            bool embedded = false;

            // 안전한 자리 기억 (땅을 딛고, 박혀 있지 않고, 복도·방 안, 끝없는 복도가 아닐 때)
            if (!embedded && Time.time >= nextSafeSample && playerController.isGrounded && !EndlessBusy)
            {
                Region reg = RegionOf(t.position, out _);
                if (reg != Region.Other && (float.IsNaN(mapFloorY) || cb.min.y > mapFloorY - 0.4f))
                {
                    safePos = t.position;
                    safeRot = t.rotation;
                    haveSafe = true;
                }
                nextSafeSample = Time.time + 0.3f;
            }
        }

        private bool IsEmbedded(Transform t, out string what)
        {
            what = null;
            CharacterController cc = playerController;
            float r = cc.radius * 0.55f;
            Vector3 center = t.TransformPoint(cc.center);
            float half = Mathf.Max(cc.height * 0.5f - cc.radius, 0.05f);
            // 발밑(바닥·문턱·계단)은 빼고, 몸통만 검사
            Vector3 bottom = center - Vector3.up * half + Vector3.up * (cc.stepOffset + 0.15f);
            Vector3 top = center + Vector3.up * half;
            if (top.y < bottom.y) top = bottom;
            Collider[] hits = Physics.OverlapCapsule(bottom, top, r, ~0, QueryTriggerInteraction.Ignore);
            foreach (Collider c in hits)
            {
                if (c == null || c is CharacterController) continue;
                if (c.transform.IsChildOf(t)) continue;
                if (c.attachedRigidbody != null) continue;                  // 움직이는 물건
                if (c.GetComponentInParent<HingedDoor>() != null) continue;  // 여닫히는 문은 잠깐 겹칠 수 있음
                what = c.name;
                return true;
            }
            return false;
        }

        private void Rescue(string reason)
        {
            if (Time.time - lastRescue < 1f || !haveSafe) return;
            lastRescue = Time.time;
            stuckSince = -1f;
            if (endlessPhase != EndlessPhase.Idle) ResetEndless();
            Transform t = player.transform;
            bool cc = playerController.enabled;
            if (cc) playerController.enabled = false;
            t.SetPositionAndRotation(safePos, safeRot);
            if (cc) playerController.enabled = true;
            Physics.SyncTransforms();
            lastRegion = RegionOf(safePos, out int room);
            if (lastRegion == Region.Room) lastRoom = room;
            entryDoorRoom = -1;
            DelayEndlessAfterTeleport();
            Debug.Log($"[HorrorEvents] 안전장치: {reason} → {safePos} 로 되돌림");
        }
    }
}
