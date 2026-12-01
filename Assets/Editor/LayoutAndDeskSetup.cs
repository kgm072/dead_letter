using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DeadLetter.Mail;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// v55 (QA 반영)
    ///  1) 맵의 모든 책상(작업대·창구 책상·히든룸 책상·탕비실 탁자·포장대)을 1.3배로 키운다.
    ///     책상 위 물건(도장·편지·모니터 상호작용 상자 등)은 책상 윗면에 그대로 얹힌 채 같이 옮겨지고,
    ///     책상을 대신하던 보이지 않는 충돌 상자도 같이 커진다. 벽을 뚫으면 방 안쪽으로 밀어 넣는다.
    ///  2) 작업실: 원래 배치에서 컨베이어 벨트(조각 전부, 이어진 모양 유지)와 작업대 자리만 서로 바꾼다.
    ///  3) 복도 천장 등을 실제 천장에 붙인다 (떠 있던 문제).
    ///  4) 창구 책상이 커졌으니 유리벽을 다시 세운다.
    /// 한 번만 실행된다 (표시 오브젝트로 확인).
    /// </summary>
    public static class LayoutAndDeskSetup
    {
        public const string Marker = "Layout & Desks (v56)";
        private const string OldMarker = "Layout & Desks (v55)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const float DeskScale = 1.3f;

        private static readonly string[] DeskMeshKeys = { "작업실-책상", "창구-책상", "히든룸-책상", "탕비실-탁자", "PackingDesk_NoComputer" };
        private static readonly Regex Structural = new(
            @"Wall|Floor|Ceiling|Door|Post|Lintel|Hinge|Leaf|Pivot|Approach|Hall|Corridor|Boundary|Light|Glass|Void|문$",
            RegexOptions.IgnoreCase);

        public static string Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == Marker)) return "이미 적용되어 있습니다.";

            var log = new StringBuilder();
            string desks = "책상·작업실 배치 건너뜀", swap = "";
            if (scene.GetRootGameObjects().Any(g => g.name == OldMarker))
            {
                // v55 의 잘못된 배치가 이미 씬에 들어가 있음 → 그 위에 또 적용하면 더 꼬이므로 건너뜀
                desks = "v55 배치가 이미 들어가 있어 그대로 둠 (v57 에서 벽에 맞춤)";
            }
            else
            {
                desks = ScaleDesks(scene, log);
                swap = SwapWorkbenchAndConveyor(scene, log);
            }
            string glass = CounterGlassAndCleanupSetup.RebuildGlass(scene, log);
            string lamps = SnapCorridorFixtures(scene, log);

            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[LayoutAndDesk] {desks} / {swap} / {glass} / {lamps}\n{log}");
            return $"{desks}, {swap}, {lamps}";
        }

        // ---------------- 공통 ----------------

        private static IEnumerable<Transform> All(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true));

        private static List<MeshRenderer> FindDesks(Scene scene) =>
            All(scene).Select(t => t.GetComponent<MeshFilter>())
                .Where(mf => mf != null && mf.sharedMesh != null && DeskMeshKeys.Any(k => mf.sharedMesh.name.Contains(k)))
                .Select(mf => mf.GetComponent<MeshRenderer>())
                .Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy)
                .ToList();

        private static bool TryBounds(Transform t, out Bounds b)
        {
            b = default;
            bool any = false;
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            foreach (Collider c in t.GetComponentsInChildren<Collider>(false))
            {
                if (!c.enabled) continue;
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            if (!any && t.TryGetComponent(out Light _)) { b = new Bounds(t.position, Vector3.one * 0.05f); any = true; }
            return any;
        }

        private static bool IsRoomScale(Bounds b) => Mathf.Max(b.size.x, b.size.z) > 4.5f;

        private static bool Excluded(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
            {
                if (p.GetComponent<TestCustomerNPC>() != null) return true;
                if (p.GetComponent<DeadLetter.Player.FirstPersonController>() != null) return true;
                if (p.name.Contains("Counter Glass Wall") || p.name.Contains("Horror Events")) return true;
            }
            return Structural.IsMatch(t.name);
        }

        private static Bounds RoomAround(Scene scene, Vector3 point)
        {
            foreach (Transform t in All(scene))
            {
                if (t.parent == null || !t.parent.name.Contains("Final Map Visuals") || !t.TryGetComponent(out Renderer r)) continue;
                Bounds b = r.bounds;
                if (t.name == "복도") continue;
                if (point.x > b.min.x && point.x < b.max.x && point.z > b.min.z && point.z < b.max.z) return b;
            }
            return new Bounds(point, new Vector3(1000f, 1000f, 1000f));
        }

        /// <summary>책상 위·안에 얹힌(또는 책상을 대신하는 충돌 상자) 물체들</summary>
        private static void Attached(Scene scene, Transform desk, Bounds d, List<MeshRenderer> allDesks,
            List<Transform> onTop, List<Transform> deskLike)
        {
            Bounds foot = d; foot.Expand(new Vector3(0.12f, 0f, 0.12f));
            var set = new HashSet<Transform>();
            foreach (Transform t in All(scene))
            {
                if (t == desk || desk.IsChildOf(t) || t.IsChildOf(desk)) continue;
                if (allDesks.Any(o => o.transform == t || o.transform.IsChildOf(t))) continue;
                if (t.GetComponent<Renderer>() == null && t.GetComponent<Collider>() == null && t.GetComponent<Light>() == null) continue;
                if (Excluded(t)) continue;
                if (!TryBounds(t, out Bounds b) || IsRoomScale(b)) continue;
                Vector3 c = b.center;
                if (c.x < foot.min.x || c.x > foot.max.x || c.z < foot.min.z || c.z > foot.max.z) continue;
                if (b.min.y < d.min.y - 0.3f || c.y > d.max.y + 1.5f) continue;
                set.Add(t);
            }
            // 가장 바깥(부모) 것만
            foreach (Transform t in set)
            {
                bool parentIn = false;
                for (Transform p = t.parent; p != null; p = p.parent) if (set.Contains(p)) { parentIn = true; break; }
                if (parentIn) continue;
                // 보이지 않으면서 책상과 크게 겹치는 충돌 상자 = 책상 대신 충돌하는 상자 → 같이 키움
                bool visible = t.GetComponentsInChildren<Renderer>(false).Any(r => r.enabled);
                TryBounds(t, out Bounds b);
                float overlap = OverlapVolume(b, d) / Mathf.Max(1e-4f, b.size.x * b.size.y * b.size.z);
                if (!visible && t.GetComponentInChildren<Collider>() != null && overlap > 0.5f && b.max.y <= d.max.y + 0.15f)
                    deskLike.Add(t);
                else
                    onTop.Add(t);
            }
        }

        private static float OverlapVolume(Bounds a, Bounds b)
        {
            float x = Mathf.Max(0f, Mathf.Min(a.max.x, b.max.x) - Mathf.Max(a.min.x, b.min.x));
            float y = Mathf.Max(0f, Mathf.Min(a.max.y, b.max.y) - Mathf.Max(a.min.y, b.min.y));
            float z = Mathf.Max(0f, Mathf.Min(a.max.z, b.max.z) - Mathf.Max(a.min.z, b.min.z));
            return x * y * z;
        }

        private static void ScaleAbout(Transform t, Vector3 pivot, float s)
        {
            Undo.RecordObject(t, "Layout");
            t.position = pivot + (t.position - pivot) * s;
            t.localScale *= s;
        }

        private static void Move(Transform t, Vector3 delta)
        {
            if (delta.sqrMagnitude < 1e-10f) return;
            Undo.RecordObject(t, "Layout");
            t.position += delta;
        }

        // ---------------- 1) 책상 키우기 ----------------

        private static string ScaleDesks(Scene scene, StringBuilder log)
        {
            List<MeshRenderer> desks = FindDesks(scene);
            int n = 0;
            foreach (MeshRenderer desk in desks)
            {
                Bounds d = desk.bounds;
                var onTop = new List<Transform>();
                var deskLike = new List<Transform>();
                Attached(scene, desk.transform, d, desks, onTop, deskLike);
                Vector3 pivot = new(d.center.x, d.min.y, d.center.z);
                Vector3 Map(Vector3 p) => pivot + (p - pivot) * DeskScale;

                // 얹힌 물건: 바닥(받침점)이 책상과 같이 커진 자리로
                var support = onTop.ToDictionary(t => t, t => { TryBounds(t, out Bounds b); return new Vector3(b.center.x, b.min.y, b.center.z); });
                ScaleAbout(desk.transform, pivot, DeskScale);
                foreach (Transform t in deskLike) ScaleAbout(t, pivot, DeskScale);
                foreach (Transform t in onTop) Move(t, Map(support[t]) - support[t]);

                // 벽을 뚫으면 방 안쪽으로
                Bounds nd = desk.bounds;
                Bounds room = RoomAround(scene, nd.center);
                const float wall = 0.25f;
                Vector3 push = Vector3.zero;
                if (nd.min.x < room.min.x + wall) push.x = room.min.x + wall - nd.min.x;
                else if (nd.max.x > room.max.x - wall) push.x = room.max.x - wall - nd.max.x;
                if (nd.min.z < room.min.z + wall) push.z = room.min.z + wall - nd.min.z;
                else if (nd.max.z > room.max.z - wall) push.z = room.max.z - wall - nd.max.z;
                if (push.sqrMagnitude > 0f)
                {
                    Move(desk.transform, push);
                    foreach (Transform t in deskLike.Concat(onTop)) Move(t, push);
                }
                n++;
                log.AppendLine($"  책상 {desk.GetComponent<MeshFilter>().sharedMesh.name} ×{DeskScale}: 위 물건 {onTop.Count}개, 충돌 상자 {deskLike.Count}개" +
                               (push.sqrMagnitude > 0 ? $", 벽에서 {push.magnitude:F2}m 안쪽으로" : ""));
            }
            return $"책상 {n}개 {DeskScale}배";
        }

        // ---------------- 2) 컨베이어 ↔ 작업대 ----------------

        private static readonly Regex ConveyorName = new(@"콘베이어|컨베이어|Conveyor|Belt|Roller", RegexOptions.IgnoreCase);

        private static string SwapWorkbenchAndConveyor(Scene scene, StringBuilder log)
        {
            List<MeshRenderer> desks = FindDesks(scene);
            MeshRenderer bench = desks.FirstOrDefault(r => r.GetComponent<MeshFilter>().sharedMesh.name.Contains("작업실-책상"));
            if (bench == null) return "작업대 모델을 찾지 못해 자리 바꾸기 건너뜀";
            Bounds room = RoomAround(scene, bench.bounds.center);

            // 컨베이어: 작업실 안의 컨베이어 조각 전부 (조각끼리 이어진 모양을 그대로 유지하려고 한 덩어리로 옮김)
            var convParts = All(scene)
                .Where(t => t.TryGetComponent(out Renderer r) && r.enabled && t.gameObject.activeInHierarchy)
                .Where(t => ConveyorName.IsMatch(t.name) ||
                            (t.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null && ConveyorName.IsMatch(mf.sharedMesh.name)))
                .Where(t => { Bounds b = t.GetComponent<Renderer>().bounds; return room.Contains(new Vector3(b.center.x, room.center.y, b.center.z)) && !IsRoomScale(b); })
                .ToList();
            foreach (Day2ConveyorTerminal term in Object.FindObjectsByType<Day2ConveyorTerminal>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (room.Contains(new Vector3(term.transform.position.x, room.center.y, term.transform.position.z))) convParts.Add(term.transform);
            if (convParts.Count == 0) return "컨베이어를 찾지 못해 자리 바꾸기 건너뜀";

            List<Transform> WithOnTop(IEnumerable<Transform> mains)
            {
                var group = new List<Transform>();
                foreach (Transform m in mains)
                {
                    group.Add(m);
                    if (!m.TryGetComponent(out Renderer mr)) continue;
                    var onTop = new List<Transform>(); var deskLike = new List<Transform>();
                    Attached(scene, m, mr.bounds, desks, onTop, deskLike);
                    group.AddRange(onTop); group.AddRange(deskLike);
                }
                group = group.Distinct().ToList();
                return group.Where(t => !group.Any(o => o != t && t.IsChildOf(o))).ToList();
            }

            var benchMains = new List<Transform> { bench.transform };
            Bounds bbNear = bench.bounds; bbNear.Expand(new Vector3(1.0f, 2f, 1.0f));
            foreach (var type in new[] { typeof(LetterWorkstation), typeof(DayOneIdentityMonitor) })
                foreach (Object o in Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (bbNear.Contains(((Component)o).transform.position)) benchMains.Add(((Component)o).transform);
            var benchGroup = WithOnTop(benchMains);
            var convGroup = WithOnTop(convParts);
            convGroup.RemoveAll(t => benchGroup.Any(b => t == b || t.IsChildOf(b) || b.IsChildOf(t)));

            Bounds GroupBounds(List<Transform> g)
            {
                Bounds acc = default; bool any = false;
                foreach (Transform t in g)
                    if (TryBounds(t, out Bounds b)) { if (!any) { acc = b; any = true; } else acc.Encapsulate(b); }
                return acc;
            }
            Bounds bb = GroupBounds(benchGroup), cb = GroupBounds(convGroup);
            Vector3 delta = new(cb.center.x - bb.center.x, 0f, cb.center.z - bb.center.z);
            foreach (Transform t in benchGroup) Move(t, delta);
            foreach (Transform t in convGroup) Move(t, -delta);
            KeepGroupInside(benchGroup, GroupBounds(benchGroup), room);
            KeepGroupInside(convGroup, GroupBounds(convGroup), room);
            log.AppendLine($"  작업대 묶음 {benchGroup.Count}개 ↔ 컨베이어 묶음 {convGroup.Count}개(조각 {convParts.Count}개, 이어진 모양 유지), 이동 {delta.magnitude:F2}m");
            return "작업실 컨베이어·작업대 자리만 바꿈";
        }

        private static void KeepGroupInside(List<Transform> group, Bounds b, Bounds room)
        {
            const float wall = 0.25f;
            Vector3 push = Vector3.zero;
            if (b.min.x < room.min.x + wall) push.x = room.min.x + wall - b.min.x;
            else if (b.max.x > room.max.x - wall) push.x = room.max.x - wall - b.max.x;
            if (b.min.z < room.min.z + wall) push.z = room.min.z + wall - b.min.z;
            else if (b.max.z > room.max.z - wall) push.z = room.max.z - wall - b.max.z;
            if (push.sqrMagnitude > 0f) foreach (Transform t in group) Move(t, push);
        }

        // ---------------- 복도 천장 등: 실제 천장에 붙이기 ----------------

        private static string SnapCorridorFixtures(Scene scene, StringBuilder log)
        {
            Transform corridor = All(scene).FirstOrDefault(t => t.name == "복도 (사용자 맵)" && t.GetComponent<MeshFilter>() != null);
            if (corridor == null) return "복도 모델이 없어 천장 등 맞추기 건너뜀";
            var mc = corridor.gameObject.AddComponent<MeshCollider>();
            mc.sharedMesh = corridor.GetComponent<MeshFilter>().sharedMesh;
            Physics.SyncTransforms();
            int n = 0;
            float hubCeil = -999f;
            try
            {
                float CeilingAt(Vector3 p)
                {
                    var hits = Physics.RaycastAll(new Vector3(p.x, p.y, p.z), Vector3.up, 8f, ~0, QueryTriggerInteraction.Ignore);
                    float best = float.MaxValue;
                    foreach (RaycastHit h in hits) if (h.collider == mc && h.point.y < best) best = h.point.y;
                    return best < float.MaxValue ? best : float.NaN;
                }
                Transform hubLight = All(scene).FirstOrDefault(t => t.name == "Hall Amber Light");
                if (hubLight != null) { float c = CeilingAt(new Vector3(hubLight.position.x, 1.2f, hubLight.position.z)); if (!float.IsNaN(c)) hubCeil = c; }

                foreach (Transform f in All(scene).Where(t => t.name.Contains("Ceiling Fixture")).ToList())
                {
                    if (!TryBounds(f, out Bounds fb)) continue;
                    float c = CeilingAt(new Vector3(fb.center.x, 1.2f, fb.center.z));
                    if (float.IsNaN(c) || Mathf.Abs(c - fb.max.y) < 0.005f) continue;
                    Move(f, new Vector3(0f, c - fb.max.y, 0f));
                    TryBounds(f, out fb);
                    // 짝이 되는 등(빛)도 등 바로 아래로
                    string lightName = f.name == "Hall Ceiling Fixture" ? "Hall Amber Light" : f.name.Replace("Corridor Ceiling Fixture", "Corridor Light");
                    Transform l = All(scene).FirstOrDefault(t => t.name == lightName && t.GetComponent<Light>() != null);
                    if (l != null) Move(l, new Vector3(0f, (fb.min.y - 0.12f) - l.position.y, 0f));
                    n++;
                }
            }
            finally
            {
                Object.DestroyImmediate(mc);
            }
            // 끝없는 복도의 반복 천장 높이 = 실제 복도 천장
            var ev = Object.FindAnyObjectByType<DeadLetter.Atmosphere.HorrorEvents>(FindObjectsInactive.Include);
            if (ev != null && hubCeil > -900f)
            {
                var so = new SerializedObject(ev);
                SerializedProperty sp = so.FindProperty("endlessVisualCeilingY");
                if (sp != null) { sp.floatValue = hubCeil; so.ApplyModifiedPropertiesWithoutUndo(); }
            }
            log.AppendLine($"  복도 천장 등 {n}개를 실제 천장에 붙임, 천장 높이 {hubCeil:F2}");
            return $"복도 천장 등 {n}개 천장에 붙임";
        }

        private static void KeepInside(Renderer main, List<Transform> group, Bounds room)
        {
            Bounds b = main.bounds;
            const float wall = 0.25f;
            Vector3 push = Vector3.zero;
            if (b.min.x < room.min.x + wall) push.x = room.min.x + wall - b.min.x;
            else if (b.max.x > room.max.x - wall) push.x = room.max.x - wall - b.max.x;
            if (b.min.z < room.min.z + wall) push.z = room.min.z + wall - b.min.z;
            else if (b.max.z > room.max.z - wall) push.z = room.max.z - wall - b.max.z;
            if (push.sqrMagnitude > 0f) foreach (Transform t in group) Move(t, push);
        }

    }
}
