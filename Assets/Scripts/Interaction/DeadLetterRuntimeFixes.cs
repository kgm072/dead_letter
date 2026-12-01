using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.Interaction
{
    /// <summary>
    /// 씬 설정(편집기 자동 적용)과 상관없이 게임 중에 직접 처리하는 수정들.
    /// 메인 메뉴 동안 맵이 꺼져 있어도, 맵이 켜지는 순간 처리한다.
    ///  - 창구 유리 차단막 생성 (CounterGlassRuntime)
    ///  - 컨베이어 벨트 위(또는 그 위에 떠 있는) 장식 상자 제거
    /// 콘솔에 [RuntimeFixes] / [CounterGlass] 로 남긴다.
    /// </summary>
    public sealed class DeadLetterRuntimeFixes : MonoBehaviour
    {
        private bool glassDone, conveyorDone;
        private static int conveyorTries, glassTries;
        private float nextCheck;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            if (FindAnyObjectByType<DeadLetterRuntimeFixes>() != null) return;
            var go = new GameObject("DeadLetter Runtime Fixes");
            DontDestroyOnLoad(go);
            go.AddComponent<DeadLetterRuntimeFixes>();
            SceneManager.sceneLoaded += (s, m) =>
            {
                var fixes = FindAnyObjectByType<DeadLetterRuntimeFixes>();
                if (fixes != null) { fixes.glassDone = false; fixes.conveyorDone = false; fixes.nextCheck = 0f; }
            };
        }

        private void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.5f;

            if (!glassDone || !CounterGlassRuntime.Exists())
            {
                glassDone = CounterGlassRuntime.Build();
                if (!glassDone && ++glassTries == 40)
                    Debug.LogWarning($"[CounterGlass] 20초 동안 창구 책상을 찾지 못했습니다. 지금 씬: '{SceneManager.GetActiveScene().name}' ({SceneManager.GetActiveScene().path})");
            }
            if (!conveyorDone)
                conveyorDone = RemoveConveyorBoxes();
        }

        // ---------------- 컨베이어 위 상자 ----------------

        private static bool IsConveyorMesh(MeshFilter mf) =>
            mf != null && SceneNameUtil.HasAny(mf, "콘베이어", "컨베이어") && !SceneNameUtil.IsGraybox(mf.transform);

        /// <summary>게임에 쓰는 물체(상호작용·업무 스크립트)인지 — 자기와 위로 3단계까지만 봄</summary>
        private static bool HasGameplay(Transform t)
        {
            int depth = 0;
            for (Transform p = t; p != null && depth < 4; p = p.parent, depth++)
            {
                foreach (MonoBehaviour mb in p.GetComponents<MonoBehaviour>())
                {
                    if (mb == null) continue;
                    if (mb is IInteractable) return true;
                    string ns = mb.GetType().Namespace ?? string.Empty;
                    if (ns.StartsWith("DeadLetter.Mail") || ns.StartsWith("DeadLetter.Endings") || ns.StartsWith("DeadLetter.Characters")) return true;
                }
                if (p.GetComponent<Light>() != null) return true;
            }
            foreach (Transform c in t.GetComponentsInChildren<Transform>(true))
                if (c.GetComponent<Light>() != null || c.GetComponent<IInteractable>() != null) return true;
            return false;
        }

        private static bool RemoveConveyorBoxes()
        {
            if (SceneNameUtil.FindConveyors().Count == 0) return ++conveyorTries > 120;   // 아직 맵이 안 켜짐
            List<Renderer> boxes = SceneNameUtil.FindBoxesOverConveyor(out Bounds cb, out string cname);
            var names = new List<string>();
            foreach (Renderer r in boxes)
            {
                if (r == null) continue;
                names.Add(r.name);
                r.gameObject.SetActive(false);
            }
            Debug.Log($"[RuntimeFixes] 컨베이어 위 장식 상자 {names.Count}개 삭제" + (names.Count > 0 ? ": " + string.Join(", ", names) : "") +
                      $" (컨베이어 '{cname}' 범위 {cb.min} ~ {cb.max})");
            return true;
        }

        /// <summary>컨베이어가 차지한 바닥 영역 위(벨트 위나 그 위 공중)에 있는 상자 크기의 물체인지</summary>
        private static bool OverConveyor(Bounds b, Bounds cb)
        {
            float big = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            if (big > 1.4f || big < 0.12f) return false;
            if (b.center.x < cb.min.x + 0.03f || b.center.x > cb.max.x - 0.03f ||
                b.center.z < cb.min.z + 0.03f || b.center.z > cb.max.z - 0.03f) return false;
            return b.min.y >= cb.min.y + 0.15f && b.max.y <= cb.max.y + 1.6f;
        }

        private static Bounds RootBounds(Transform root)
        {
            Renderer[] rs = root.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(root.position, Vector3.one * 0.5f);
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>빈 박스: 다른 빈 박스들 옆 빈자리로</summary>
        private static string RelocateEmptyBox(DeadLetter.Mail.Day2EmptyBox box, Bounds cb)
        {
            Bounds own = RootBounds(box.transform);
            foreach (var other in FindObjectsByType<DeadLetter.Mail.Day2EmptyBox>(FindObjectsSortMode.None))
            {
                if (other == box) continue;
                Bounds ob = RootBounds(other.transform);
                if (OverConveyor(ob, cb)) continue;
                Vector3 right = other.transform.right; right.y = 0f; right.Normalize();
                Vector3 fwd = other.transform.forward; fwd.y = 0f; fwd.Normalize();
                float step = Mathf.Max(own.size.x, own.size.z) * 1.1f;
                foreach (Vector3 dir in new[] { right, -right, fwd, -fwd })
                    for (int k = 1; k <= 4; k++)
                    {
                        Vector3 bottom = new Vector3(ob.center.x, ob.min.y, ob.center.z) + dir * step * k;
                        if (!Free(box.transform, bottom, own)) continue;
                        Vector3 delta = bottom - new Vector3(own.center.x, own.min.y, own.center.z);
                        box.transform.position += delta;
                        box.transform.rotation = other.transform.rotation;
                        return $"{box.name}(빈 박스): 컨베이어 위 → '{other.name}' 옆으로 옮김";
                    }
            }
            return $"{box.name}(빈 박스): 옮길 자리를 못 찾아 그대로";
        }

        /// <summary>포장 박스: 포장대 위 가운데로</summary>
        private static string RelocatePackedBox(DeadLetter.Mail.Day2PackedBox box)
        {
            var station = FindAnyObjectByType<DeadLetter.Mail.Day2PackingStation>(FindObjectsInactive.Include);
            if (station == null) return $"{box.name}(포장 박스): 포장대를 못 찾아 그대로";
            Bounds own = RootBounds(box.transform);
            Vector3 top = station.transform.position;
            if (Physics.Raycast(top + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                top = hit.point;
            Vector3 delta = top + Vector3.up * 0.01f - new Vector3(own.center.x, own.min.y, own.center.z);
            box.transform.position += delta;
            return $"{box.name}(포장 박스): 컨베이어 위 → 포장대 위로 옮김";
        }

        private static bool Free(Transform self, Vector3 bottomCenter, Bounds size)
        {
            Vector3 c = bottomCenter + Vector3.up * (size.extents.y + 0.02f);
            foreach (Collider col in Physics.OverlapBox(c, size.extents * 0.9f, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (!col.transform.IsChildOf(self) && !(col is CharacterController)) return false;
            // 바닥이 있어야 함
            return Physics.Raycast(c, Vector3.down, size.extents.y + 0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }
    }
}
