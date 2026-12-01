using System.Collections.Generic;
using System.Linq;
using System.Text;
using DeadLetter.Interaction;
using DeadLetter.Mail;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// v58 작업실·창고 정리 (한 번만 실행)
    ///  - 컨베이어(ㄱ자): 방 구석과 맞물려 ㅁ자가 되도록 — ㄱ자의 안쪽(빈 쪽)을 방 구석으로 향하게 돌리고, 양쪽 끝을 두 벽에 딱 붙임
    ///  - 작업대(편지 처리 책상): 컨베이어와 겹치지 않는 가장 가까운 방 구석에 딱 붙임
    ///  - 우편함: 맨 처음 자리(작업실 문 기준 같은 위치·방향)로 되돌림
    ///  - 창고 박스: 위 선반 판과 겹치면 겹치지 않을 만큼 줄여서 선반 밑에 딱 맞게
    /// </summary>
    public static class WorkshopFit2Setup
    {
        public const string Marker = "Workshop Fit 2 (v58)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        // 처음 받은 씬(늘리기 1차 적용 상태)에서의 우편함·작업실 문 위치
        private static readonly Vector3 OrigMailboxPos = new(-3.96f, 1.1f, 15.38f);
        private static readonly Quaternion OrigMailboxRot = new(0f, -0.70710677f, 0f, 0.70710677f);
        private static readonly Vector3 OrigDoorPos = new(-0.51f, 0.01f, 13.98f);

        public static string Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == Marker)) return "이미 적용되어 있습니다.";
            Physics.SyncTransforms();
            var log = new StringBuilder();
            var results = new List<string>();

            MeshRenderer bench = Meshes(scene, "작업실-책상").FirstOrDefault();
            Vector3 anchor = bench != null ? bench.bounds.center : Vector3.zero;
            Bounds visualRoom = RoomAround(scene, anchor);

            // ---- 컨베이어 ----
            Rect? convRect = null;
            var convParts = All(scene).Where(t => t.TryGetComponent(out MeshRenderer r) && r.enabled && t.gameObject.activeInHierarchy &&
                                                  t.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null &&
                                                  (IsConveyor(t.name) || IsConveyor(mf.sharedMesh.name)))
                .Where(t => Inside(visualRoom, t.GetComponent<Renderer>().bounds.center)).ToList();
            if (convParts.Count > 0)
            {
                var group = new List<Transform>(convParts);
                Bounds cb = Union(convParts.Select(t => t.GetComponent<Renderer>().bounds));
                foreach (Day2ConveyorTerminal term in Object.FindObjectsByType<Day2ConveyorTerminal>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (Inside(visualRoom, term.transform.position)) group.Add(term.transform);
                foreach (Transform t in All(scene))
                {
                    if (group.Contains(t) || !t.TryGetComponent(out Renderer r) || !r.enabled) continue;
                    Bounds tb = r.bounds;
                    if (tb.size.x > 1.2f || tb.size.z > 1.2f || t.name.Contains("Wall") || t.name.Contains("Floor")) continue;
                    if (Inside(cb, tb.center) && tb.min.y > cb.min.y + 0.3f) group.Add(t);
                }
                group = Outermost(group);

                Rect room = WallRect(cb.center, group);
                // ㄱ자의 빈 쪽(안쪽) 방향
                Vector2 empty = EmptyQuadrant(convParts, out Rect fp);
                Vector2 c = new(cb.center.x, cb.center.z);
                // 가장 가까운 방 구석
                Vector2[] corners = { new(room.xMin, room.yMin), new(room.xMin, room.yMax), new(room.xMax, room.yMin), new(room.xMax, room.yMax) };
                Vector2 corner = corners.OrderBy(k => (k - c).sqrMagnitude).First();
                Vector2 want = new(Mathf.Sign(corner.x - c.x), Mathf.Sign(corner.y - c.y));
                float yaw = 0f;
                for (int k = 0; k < 4; k++)
                {
                    Vector3 v = Quaternion.Euler(0f, 90f * k, 0f) * new Vector3(empty.x, 0f, empty.y);
                    if (Mathf.Sign(v.x) == want.x && Mathf.Sign(v.z) == want.y) { yaw = 90f * k; break; }
                }
                Vector3 pivot = new(fp.center.x, 0f, fp.center.y);
                RotateGroup(group, pivot, yaw);
                Physics.SyncTransforms();
                EmptyQuadrant(convParts, out fp);
                float dx = want.x > 0 ? room.xMax - fp.xMax : room.xMin - fp.xMin;
                float dz = want.y > 0 ? room.yMax - fp.yMax : room.yMin - fp.yMin;
                MoveGroup(group, new Vector3(dx - want.x * 0.005f, 0f, dz - want.y * 0.005f));
                EmptyQuadrant(convParts, out fp);
                convRect = fp;
                log.AppendLine($"  컨베이어: 조각 {convParts.Count}개, {yaw}° 회전, 구석 ({corner.x:F2},{corner.y:F2})에 양 끝을 붙임");
                results.Add("컨베이어 ㅁ자로 구석에 맞춤");
            }

            // ---- 작업대: 컨베이어와 겹치지 않는 가장 가까운 구석 ----
            if (bench != null)
            {
                List<Transform> g = DeskGroup(scene, bench, typeof(LetterWorkstation), typeof(DayOneIdentityMonitor));
                Bounds b = bench.bounds;
                Rect room = WallRect(b.center, g);
                Vector2 c = new(b.center.x, b.center.z);
                Vector2 half = new(b.extents.x, b.extents.z);
                var corners = new[] { new Vector2(-1, -1), new Vector2(-1, 1), new Vector2(1, -1), new Vector2(1, 1) }
                    .Select(s => (s, target: new Vector2(s.x > 0 ? room.xMax - half.x : room.xMin + half.x, s.y > 0 ? room.yMax - half.y : room.yMin + half.y)))
                    .OrderBy(x => (x.target - c).sqrMagnitude);
                foreach (var (s, target) in corners)
                {
                    var r = new Rect(target - half, half * 2f);
                    if (convRect.HasValue && r.Overlaps(convRect.Value)) continue;
                    MoveGroup(g, new Vector3(target.x - c.x - s.x * 0.005f, 0f, target.y - c.y - s.y * 0.005f));
                    log.AppendLine($"  작업대: 구석 ({target.x:F2},{target.y:F2})로");
                    results.Add("작업대 구석에 붙임");
                    break;
                }
            }

            // ---- 우편함: 처음 자리 ----
            MailDropBox box = Object.FindAnyObjectByType<MailDropBox>(FindObjectsInactive.Include);
            DeadLetter.Interaction.HingedDoor door = Object.FindObjectsByType<DeadLetter.Interaction.HingedDoor>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(d => d.name == "Storage Hall Door Pivot");
            if (box != null)
            {
                Vector3 shift = door != null ? new Vector3(door.transform.position.x - OrigDoorPos.x, 0f, door.transform.position.z - OrigDoorPos.z) : Vector3.zero;
                Undo.RecordObject(box.transform, "Workshop Fit 2");
                box.transform.SetPositionAndRotation(OrigMailboxPos + shift, OrigMailboxRot);
                log.AppendLine($"  우편함: 처음 자리 ({box.transform.position.x:F2}, {box.transform.position.z:F2})");
                results.Add("우편함 처음 자리로");
            }

            // ---- 창고 박스 ↔ 선반 ----
            results.Add(FitBoxesUnderShelves(scene, log));

            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            string summary = string.Join(", ", results);
            Debug.Log("[WorkshopFit2] " + summary + "\n" + log);
            return summary;
        }

        // ---------------- 창고 박스 ----------------

        private static string FitBoxesUnderShelves(Scene scene, StringBuilder log)
        {
            var shelves = Meshes(scene, "선반", "선빈").ToList();
            if (shelves.Count == 0) return "선반 모델 없음";
            var temp = new List<MeshCollider>();
            foreach (MeshRenderer s in shelves)
            {
                var mc = s.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = s.GetComponent<MeshFilter>().sharedMesh;
                temp.Add(mc);
            }
            Physics.SyncTransforms();
            int fixedCount = 0;
            try
            {
                var boxes = All(scene).Where(t => t.TryGetComponent(out Renderer r) && r.enabled && t.gameObject.activeInHierarchy &&
                                                  (t.GetComponent<Day2EmptyBox>() != null || t.name.Contains("Box") || t.name.Contains("Parcel") || t.name.Contains("상자")))
                    .Where(t => !t.name.Contains("Mail") && t.GetComponent<MailDropBox>() == null)
                    .ToList();
                boxes = Outermost(boxes);
                foreach (Transform t in boxes)
                {
                    Bounds b = Union(t.GetComponentsInChildren<Renderer>().Where(r => r.enabled).Select(r => r.bounds));
                    if (b.size.y < 0.05f || b.size.x > 1.5f || b.size.z > 1.5f) continue;
                    // 박스 바닥 여러 점에서 위로 → 가장 낮은 선반 판 아래면
                    float plank = float.MaxValue;
                    foreach (float u in new[] { -0.4f, 0f, 0.4f })
                        foreach (float v in new[] { -0.4f, 0f, 0.4f })
                        {
                            Vector3 o = new(b.center.x + u * b.size.x, b.min.y + 0.02f, b.center.z + v * b.size.z);
                            foreach (RaycastHit h in Physics.RaycastAll(o, Vector3.up, 2.5f, ~0, QueryTriggerInteraction.Ignore))
                                if (temp.Contains(h.collider as MeshCollider) && h.point.y < plank) plank = h.point.y;
                        }
                    if (plank == float.MaxValue) continue;
                    float room = plank - 0.015f - b.min.y;
                    if (room <= 0.05f || b.size.y <= room) continue;
                    float k = room / b.size.y;
                    Vector3 pivot = new(b.center.x, b.min.y, b.center.z);
                    Undo.RecordObject(t, "Workshop Fit 2");
                    t.position = pivot + (t.position - pivot) * k;
                    t.localScale *= k;
                    fixedCount++;
                    log.AppendLine($"  박스 '{t.name}': 선반 판과 {b.size.y - room:F2}m 겹침 → {k:F2}배로 맞춤");
                }
            }
            finally
            {
                foreach (MeshCollider mc in temp) if (mc != null) Object.DestroyImmediate(mc);
            }
            return $"창고 박스 {fixedCount}개 선반에 맞춤";
        }

        // ---------------- 도우미 ----------------

        private static IEnumerable<Transform> All(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true));

        private static bool IsConveyor(string n) =>
            n.Contains("콘베이어") || n.Contains("컨베이어") || n.Contains("Conveyor") || n.Contains("Belt") || n.Contains("Roller");

        private static IEnumerable<MeshRenderer> Meshes(Scene scene, params string[] keys) =>
            All(scene).Select(t => t.GetComponent<MeshFilter>())
                .Where(mf => mf != null && mf.sharedMesh != null && keys.Any(k => mf.sharedMesh.name.Contains(k)))
                .Select(mf => mf.GetComponent<MeshRenderer>())
                .Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy);

        private static bool Inside(Bounds b, Vector3 p) => p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z;

        private static Bounds Union(IEnumerable<Bounds> bs)
        {
            Bounds acc = default; bool any = false;
            foreach (Bounds b in bs) { if (!any) { acc = b; any = true; } else acc.Encapsulate(b); }
            return acc;
        }

        private static Bounds RoomAround(Scene scene, Vector3 point)
        {
            foreach (Transform t in All(scene))
            {
                if (t.parent == null || !t.parent.name.Contains("Final Map Visuals") || t.name == "복도" || !t.TryGetComponent(out Renderer r)) continue;
                if (Inside(r.bounds, point)) return r.bounds;
            }
            return new Bounds(point, Vector3.one * 1000f);
        }

        private static List<Transform> Outermost(List<Transform> g) =>
            g.Distinct().Where(t => !g.Any(o => o != t && t.IsChildOf(o))).ToList();

        /// <summary>점에서 네 방향으로 벽(이름에 Wall/Door)까지 재서 방 안쪽 사각형 (x: xMin~xMax, y: zMin~zMax)</summary>
        private static Rect WallRect(Vector3 p, ICollection<Transform> ignore)
        {
            float Cast(Vector3 dir)
            {
                Vector3 o = new(p.x, 1.0f, p.z);
                foreach (RaycastHit h in Physics.RaycastAll(o, dir, 30f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                {
                    Transform t = h.collider.transform;
                    if (ignore.Any(i => t == i || t.IsChildOf(i))) continue;
                    if (t.name.Contains("Wall") || t.name.Contains("Door") || (t.parent != null && t.parent.name.Contains("Door")))
                        return h.distance;
                }
                return 4f;
            }
            float xMin = p.x - Cast(Vector3.left), xMax = p.x + Cast(Vector3.right);
            float zMin = p.z - Cast(Vector3.back), zMax = p.z + Cast(Vector3.forward);
            return Rect.MinMaxRect(xMin, zMin, xMax, zMax);
        }

        /// <summary>ㄱ자 모양에서 비어 있는 사분면 방향 (x, z 부호)과 바닥 발자국 사각형</summary>
        private static Vector2 EmptyQuadrant(List<Transform> parts, out Rect footprint)
        {
            var pts = new List<Vector2>();
            foreach (Transform t in parts)
            {
                if (!t.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
                Matrix4x4 m = t.localToWorldMatrix;
                Vector3[] v;
                try { v = mf.sharedMesh.vertices; } catch { continue; }
                foreach (Vector3 lv in v) { Vector3 w = m.MultiplyPoint3x4(lv); pts.Add(new Vector2(w.x, w.z)); }
            }
            if (pts.Count == 0) { footprint = new Rect(); return new Vector2(1, 1); }
            float x0 = pts.Min(q => q.x), x1 = pts.Max(q => q.x), z0 = pts.Min(q => q.y), z1 = pts.Max(q => q.y);
            footprint = Rect.MinMaxRect(x0, z0, x1, z1);
            float cx = (x0 + x1) * 0.5f, cz = (z0 + z1) * 0.5f;
            // 사분면마다 가운데 쪽 1/4 영역에 점이 얼마나 있는지 (ㄱ자의 안쪽 모서리 부근은 비어 있음)
            var counts = new Dictionary<Vector2, int> { [new(-1, -1)] = 0, [new(-1, 1)] = 0, [new(1, -1)] = 0, [new(1, 1)] = 0 };
            float hx = (x1 - x0) * 0.5f, hz = (z1 - z0) * 0.5f;
            foreach (Vector2 q in pts)
            {
                var key = new Vector2(q.x < cx ? -1 : 1, q.y < cz ? -1 : 1);
                // 바깥 테두리(팔이 지나가는 곳)는 빼고, 각 사분면의 바깥쪽 구석 부근만 본다
                float fx = Mathf.Abs(q.x - cx) / Mathf.Max(1e-4f, hx), fz = Mathf.Abs(q.y - cz) / Mathf.Max(1e-4f, hz);
                if (fx > 0.45f && fz > 0.45f) counts[key]++;
            }
            return counts.OrderBy(kv => kv.Value).First().Key;
        }

        private static List<Transform> DeskGroup(Scene scene, MeshRenderer desk, params System.Type[] related)
        {
            Bounds d = desk.bounds;
            Bounds near = d; near.Expand(new Vector3(0.3f, 0f, 0.3f));
            var g = new List<Transform> { desk.transform };
            foreach (Transform t in All(scene))
            {
                if (t == desk.transform || desk.transform.IsChildOf(t) || t.IsChildOf(desk.transform)) continue;
                if (t.GetComponent<TestCustomerNPC>() != null || t.GetComponentInParent<DeadLetter.Player.FirstPersonController>() != null) continue;
                if (t.name.Contains("Wall") || t.name.Contains("Floor") || t.name.Contains("Ceiling") || t.name.Contains("Door") || t.name.Contains("Light")) continue;
                Renderer r = t.GetComponent<Renderer>();
                Collider c = t.GetComponent<Collider>();
                if (r == null && c == null) continue;
                Bounds b = r != null ? r.bounds : c.bounds;
                if (Mathf.Max(b.size.x, b.size.z) > 4.5f) continue;
                if (Inside(near, b.center) && b.min.y > d.min.y - 0.3f && b.center.y < d.max.y + 1.2f) g.Add(t);
            }
            foreach (System.Type type in related)
                foreach (Object o in Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    Transform t = ((Component)o).transform;
                    if (Inside(near, t.position)) g.Add(t);
                }
            return Outermost(g);
        }

        private static void RotateGroup(List<Transform> g, Vector3 pivot, float yaw)
        {
            if (Mathf.Abs(yaw) < 0.01f) return;
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            foreach (Transform t in g)
            {
                Undo.RecordObject(t, "Workshop Fit 2");
                Vector3 p = t.position - pivot; p.y = 0f;
                Vector3 np = pivot + q * p; np.y = t.position.y;
                t.SetPositionAndRotation(np, q * t.rotation);
            }
        }

        private static void MoveGroup(List<Transform> g, Vector3 delta)
        {
            if (delta.sqrMagnitude < 1e-10f) return;
            foreach (Transform t in g) { Undo.RecordObject(t, "Workshop Fit 2"); t.position += delta; }
            Physics.SyncTransforms();
        }
    }
}
