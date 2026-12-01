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
    /// v57: 작업실 물건을 지금 자리 기준으로 벽에 맞춘다 (한 번만 실행).
    ///  - 작업대(편지 처리 책상): 앞뒤가 뒤집혀 있던 것을 180° 돌리고, 등을 가장 가까운 벽에 딱 붙임
    ///  - 포장대: 가장 가까운 벽에 딱 붙임
    ///  - 컨베이어(조각 전부 한 덩어리): 가장 가까운 두 벽(구석)에 딱 붙여 양쪽 끝이 벽에 맞게
    ///  - 우편함: 등을 벽에 붙이고, 문 반대쪽 벽 끝(구석)까지 붙임
    ///  - 창구 유리벽은 틀 없이 다시 세움
    /// 벽 = 이름에 Wall 이 들어간 충돌 상자 (플레이어가 실제로 부딪히는 벽).
    /// </summary>
    public static class WorkshopFitSetup
    {
        public const string Marker = "Workshop Fit (v57)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        public static string Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            var log = new StringBuilder();
            string glass = CounterGlassAndCleanupSetup.RebuildGlass(scene, log);
            if (scene.GetRootGameObjects().Any(g => g.name == Marker))
            {
                EditorSceneManager.SaveScene(scene);
                return "작업실 맞추기는 이미 적용됨, " + glass;
            }
            Physics.SyncTransforms();

            var results = new List<string>();
            List<MeshRenderer> desks = FindMeshes(scene, "작업실-책상", "PackingDesk_NoComputer");
            MeshRenderer bench = desks.FirstOrDefault(r => r.GetComponent<MeshFilter>().sharedMesh.name.Contains("작업실-책상"));
            MeshRenderer packing = desks.FirstOrDefault(r => r.GetComponent<MeshFilter>().sharedMesh.name.Contains("PackingDesk"));

            if (bench != null)
            {
                List<Transform> g = DeskGroup(scene, bench, typeof(LetterWorkstation), typeof(DayOneIdentityMonitor));
                Bounds b = bench.bounds;
                RotateGroup(g, new Vector3(b.center.x, 0f, b.center.z), 180f);
                Physics.SyncTransforms();
                results.Add("작업대 180° 회전, " + FlushNearest(g, bench, log, "작업대", 2, null, 1.2f));
            }
            if (packing != null)
            {
                List<Transform> g = DeskGroup(scene, packing, typeof(Day2PackingStation), typeof(Day2BoxStampTool));
                results.Add(FlushNearest(g, packing, log, "포장대", 2, null, 1.2f));
            }

            // 컨베이어 (작업실 안의 조각 전부)
            Bounds room = RoomAround(scene, bench != null ? bench.bounds.center : Vector3.zero);
            var conv = All(scene).Where(t => t.TryGetComponent(out Renderer r) && r.enabled && t.gameObject.activeInHierarchy &&
                                             (IsConveyor(t.name) || (t.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null && IsConveyor(mf.sharedMesh.name))))
                .Where(t => Inside(room, t.GetComponent<Renderer>().bounds.center) && Mathf.Max(t.GetComponent<Renderer>().bounds.size.x, t.GetComponent<Renderer>().bounds.size.z) < 8f)
                .ToList();
            if (conv.Count > 0)
            {
                var g = new List<Transform>(conv);
                foreach (Day2ConveyorTerminal term in Object.FindObjectsByType<Day2ConveyorTerminal>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (Inside(room, term.transform.position)) g.Add(term.transform);
                Bounds cb = Union(conv.Select(t => t.GetComponent<Renderer>().bounds));
                // 컨베이어 위 상자들
                foreach (Transform t in All(scene))
                {
                    if (g.Contains(t) || t.GetComponent<Renderer>() == null || !t.GetComponent<Renderer>().enabled) continue;
                    Bounds tb = t.GetComponent<Renderer>().bounds;
                    if (tb.size.x > 1.2f || tb.size.z > 1.2f) continue;
                    if (Inside(cb, tb.center) && tb.min.y > cb.min.y + 0.3f) g.Add(t);
                }
                g = Outermost(g);
                results.Add(FlushNearest(g, null, log, "컨베이어", 2, cb));
            }

            // 우편함
            MailDropBox box = Object.FindAnyObjectByType<MailDropBox>(FindObjectsInactive.Include);
            if (box != null) results.Add(FlushMailbox(box.transform, log));

            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            string summary = string.Join(", ", results) + ", " + glass;
            Debug.Log("[WorkshopFit] " + summary + "\n" + log);
            return summary;
        }

        // ---------------- 도우미 ----------------

        private static IEnumerable<Transform> All(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true));

        private static bool IsConveyor(string n) =>
            n.Contains("콘베이어") || n.Contains("컨베이어") || n.Contains("Conveyor") || n.Contains("Belt") || n.Contains("Roller");

        private static List<MeshRenderer> FindMeshes(Scene scene, params string[] keys) =>
            All(scene).Select(t => t.GetComponent<MeshFilter>())
                .Where(mf => mf != null && mf.sharedMesh != null && keys.Any(k => mf.sharedMesh.name.Contains(k)))
                .Select(mf => mf.GetComponent<MeshRenderer>())
                .Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy).ToList();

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

        /// <summary>책상 + 책상 위 물건 + 관련 상호작용 오브젝트</summary>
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
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            foreach (Transform t in g)
            {
                Undo.RecordObject(t, "Workshop Fit");
                Vector3 p = t.position - pivot; p.y = 0f;
                Vector3 np = pivot + q * p; np.y = t.position.y;
                t.SetPositionAndRotation(np, q * t.rotation);
            }
        }

        private static void MoveGroup(List<Transform> g, Vector3 delta)
        {
            if (delta.sqrMagnitude < 1e-10f) return;
            foreach (Transform t in g) { Undo.RecordObject(t, "Workshop Fit"); t.position += delta; }
            Physics.SyncTransforms();
        }

        private static readonly Vector3[] Dirs = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };

        /// <summary>상자 b 의 한 면에서 dir 방향으로 가장 가까운 '벽'까지 거리 (여러 점에서 재서 가장 짧은 값)</summary>
        private static float GapToWall(Bounds b, Vector3 dir, ICollection<Transform> ignore, bool ignoreDoors = true)
        {
            Vector3 side = new Vector3(Mathf.Abs(dir.z), 0f, Mathf.Abs(dir.x));
            float half = Vector3.Dot(b.extents, new Vector3(Mathf.Abs(dir.x), 0f, Mathf.Abs(dir.z)));
            float span = Vector3.Dot(b.extents, side) * 0.85f;
            float best = float.MaxValue;
            foreach (float s in new[] { -1f, -0.5f, 0f, 0.5f, 1f })
                foreach (float h in new[] { 0.3f, 0.6f })
                {
                    Vector3 o = b.center + side * (s * span);
                    o.y = Mathf.Lerp(b.min.y, b.max.y, h);
                    o -= dir * 0.05f;   // 면 바로 안쪽에서 시작
                    foreach (RaycastHit hit in Physics.RaycastAll(o, dir, half + 4f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                    {
                        Transform ht = hit.collider.transform;
                        if (ignore.Any(t => ht == t || ht.IsChildOf(t))) continue;
                        if (hit.distance < half - 0.02f) continue;   // 자기 몸 안쪽(다른 물건과 겹친 부분)은 무시
                        bool door = ht.GetComponentInParent<HingedDoor>() != null || ht.name.Contains("Door");
                        if (door && ignoreDoors) break;
                        bool wall = ht.name.Contains("Wall") || (ht.parent != null && ht.parent.name.Contains("Wall"));
                        if (!wall)
                        {
                            if (hit.collider.isTrigger || hit.collider.bounds.size.y < 0.15f) continue;   // 납작한 것은 무시
                            break;   // 사이에 다른 물건이 있으면 이쪽으로는 붙이지 않음
                        }
                        float gap = hit.distance - (half + 0.05f);
                        if (gap < best) best = gap;
                        break;
                    }
                }
            return best;
        }

        /// <summary>가장 가까운 벽(walls 개 = 1: 한 면, 2: 구석)에 붙임</summary>
        private static string FlushNearest(List<Transform> g, Renderer main, StringBuilder log, string label, int walls, Bounds? overrideBounds = null, float maxGap = 3f)
        {
            Bounds b = overrideBounds ?? main.bounds;
            var gaps = Dirs.Select(d => (d, gap: GapToWall(b, d, g))).Where(x => x.gap < maxGap).OrderBy(x => x.gap).ToList();
            if (gaps.Count == 0) { log.AppendLine($"  {label}: 근처 벽을 못 찾음"); return $"{label} 벽 못 찾음"; }
            Vector3 total = Vector3.zero;
            var used = new List<Vector3>();
            foreach (var (d, gap) in gaps)
            {
                if (used.Count >= walls) break;
                if (used.Any(u => Mathf.Abs(Vector3.Dot(u, d)) > 0.5f)) continue;   // 같은 축은 한 번만
                total += d * (gap - 0.005f);
                used.Add(d);
            }
            MoveGroup(g, total);
            log.AppendLine($"  {label}: 벽 쪽으로 {total.magnitude:F2}m 이동 ({string.Join(", ", used)})");
            return $"{label} 벽에 붙임";
        }

        private static string FlushMailbox(Transform mb, StringBuilder log)
        {
            var g = new List<Transform> { mb };
            Bounds b = Union(mb.GetComponentsInChildren<Renderer>().Where(r => r.enabled).Select(r => r.bounds));
            // 1) 등: 문이 아닌 가장 가까운 벽
            var gaps = Dirs.Select(d => (d, gap: GapToWall(b, d, g))).Where(x => x.gap < 3f).OrderBy(x => x.gap).ToList();
            if (gaps.Count == 0) return "우편함 근처 벽 못 찾음";
            var back = gaps[0];
            MoveGroup(g, back.d * (back.gap - 0.005f));
            b.center += back.d * (back.gap - 0.005f);
            // 2) 벽 끝(구석): 등과 수직인 두 방향 중 문이 아닌 벽이 있는 쪽으로
            var side = Dirs.Where(d => Mathf.Abs(Vector3.Dot(d, back.d)) < 0.5f)
                .Select(d => (d, gap: GapToWall(b, d, g, true))).Where(x => x.gap < 2.5f).OrderBy(x => x.gap).FirstOrDefault();
            string extra = "";
            if (side.d != Vector3.zero)
            {
                MoveGroup(g, side.d * (side.gap - 0.005f));
                extra = $", 옆으로 {side.gap:F2}m (구석)";
            }
            log.AppendLine($"  우편함: 등 쪽 벽으로 {back.gap:F2}m{extra}");
            return "우편함 벽 끝에 붙임";
        }
    }
}
