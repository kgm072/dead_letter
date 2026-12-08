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
        private bool glassDone, conveyorDone, hiddenRoomDone;
        private static int conveyorTries, glassTries, hiddenTries;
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
                if (fixes != null) { fixes.glassDone = false; fixes.conveyorDone = false; fixes.hiddenRoomDone = false; hiddenTries = 0; fixes.nextCheck = 0f; }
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
            if (!hiddenRoomDone)
                hiddenRoomDone = FixHiddenRoom();
        }

        // ---------------- 비밀의 방: 퓨즈박스 삭제, 흰 편지를 책상 위로 ----------------

        /// <summary>비밀의 방에 있던 임시 맵 소품·조명 (실제 방 모델로 바뀌면서 필요 없어짐)</summary>
        public static readonly string[] HiddenGrayboxProps =
        {
            "Interactable Fuse Box", "Hidden Engine", "Hidden Pipe Rack", "Hidden Tool Cabinet",
            "Hidden Engine Red Glow", "Hidden Engine Red Glow (Room Fill)"
        };

        private static bool FixHiddenRoom()
        {
            // 퓨즈박스(상호작용 패널 + 붙은 부품) 삭제
            int fuse = 0;
            foreach (TinyFuseBox box in FindObjectsByType<TinyFuseBox>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Destroy(box.gameObject);
                fuse++;
            }
            // 임시 맵(그레이박스)으로 만든 비밀의 방 소품·빨간 조명도 끔 (실제 방 모델은 책상·편지만 있음)
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (System.Array.IndexOf(HiddenGrayboxProps, t.name) >= 0 && t.gameObject.activeSelf)
                {
                    t.gameObject.SetActive(false);
                    fuse++;
                }

            Transform letter = null;
            Renderer desk = null, memo = null;
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (t.name == "Ending White Letter") letter = t;
                if (!t.TryGetComponent(out Renderer r)) continue;
                string n = t.name;
                bool hidden = n.Contains("히든") || n.Contains("비밀");
                if (hidden && n.Contains("책상") && (desk == null || r.bounds.size.sqrMagnitude > desk.bounds.size.sqrMagnitude)) desk = r;
                if (hidden && n.Contains("메모")) memo = r;
            }
            if (letter == null || desk == null || !desk.gameObject.activeInHierarchy)
            {
                if (++hiddenTries == 60)
                    Debug.Log($"[RuntimeFixes] 비밀의 방: 퓨즈박스 {fuse}개 삭제 / 흰 편지 {(letter != null ? "있음" : "없음")}, 책상 {(desk != null ? desk.name : "못 찾음")} → 편지 위치 그대로");
                return hiddenTries > 60;   // 맵이 켜질 때까지 기다림
            }

            // 임시 흰 상자(봉투 자리표시)는 숨기고, 상호작용은 책상 위 진짜 흰 편지(히든룸-메모지)에 겹쳐 둠 (v106)
            foreach (Renderer pr in letter.GetComponentsInChildren<Renderer>(true)) pr.enabled = false;
            if (memo != null)
            {
                Bounds mb0 = memo.bounds;
                letter.SetPositionAndRotation(mb0.center, Quaternion.identity);
                if (letter.TryGetComponent(out BoxCollider bc))
                {
                    bc.center = Vector3.zero;
                    bc.size = new Vector3(Mathf.Max(0.12f, mb0.size.x + 0.04f), Mathf.Max(0.04f, mb0.size.y + 0.04f), Mathf.Max(0.12f, mb0.size.z + 0.04f));
                }
                Debug.Log($"[RuntimeFixes] 비밀의 방: 퓨즈박스 {fuse}개 삭제, 임시 흰 상자 숨기고 상호작용을 흰 편지 '{memo.name}' 에 겹침 ({letter.position})");
                return true;
            }

            Bounds b = desk.bounds;
            bool alongX = b.size.x >= b.size.z;
            Vector3 axis = alongX ? Vector3.right : Vector3.forward;
            float half = (alongX ? b.extents.x : b.extents.z) * 0.8f;
            Vector3 spot = new(b.center.x, 0f, b.center.z);
            // 메모지와 겹치지 않는 자리 (가운데 → 양옆 순서)
            foreach (float k in new[] { 0f, 0.35f, -0.35f, 0.6f, -0.6f, 0.85f, -0.85f })
            {
                Vector3 c = new Vector3(b.center.x, 0f, b.center.z) + axis * (half * k);
                if (memo != null)
                {
                    Bounds mb = memo.bounds; mb.Expand(new Vector3(0.36f, 10f, 0.36f));
                    if (mb.Contains(new Vector3(c.x, mb.center.y, c.z))) continue;
                }
                spot = c;
                break;
            }
            float top = b.max.y;
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(spot.x, b.max.y + 0.3f, spot.z), Vector3.down, b.size.y + 0.5f,
                                                   Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (x, y) => x.distance.CompareTo(y.distance));
            foreach (RaycastHit h in hits)
                if (!h.collider.transform.IsChildOf(letter) && h.point.y > b.min.y + 0.3f && h.point.y <= b.max.y + 0.01f)
                {
                    top = h.point.y;
                    break;
                }
            letter.position = new Vector3(spot.x, top + 0.0125f, spot.z);
            letter.rotation = Quaternion.LookRotation(alongX ? Vector3.forward : Vector3.right, Vector3.up);   // 긴 쪽이 책상 따라
            Debug.Log($"[RuntimeFixes] 비밀의 방: 퓨즈박스 {fuse}개 삭제, 흰 편지를 책상 '{desk.name}' 위로 옮김 ({letter.position})");
            return true;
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
