using System.Collections.Generic;
using System.Linq;
using System.Text;
using DeadLetter.Mail;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// v60 상자 위치 정리 (한 번만 실행)
    ///  - 작업실 컨베이어: 컨베이어를 옮기면서 공중에 남거나 가장자리에 걸친 상자를 벨트 위에 반듯이 다시 올림
    ///  - 창고 바닥 박스(빈 박스 5개): 위 선반 판과 겹치지 않게 선반 밑에 딱 맞춤
    /// 모양(메시)에 잠깐 충돌을 붙여 실제 벨트 면·선반 판 높이를 잰 뒤 바로 뗀다.
    /// </summary>
    public static class BoxPlacementFixSetup
    {
        public const string Marker = "Box Placement Fix (v60)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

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
            string a = FixConveyorBoxes(scene, log);
            string b = FixStorageBoxes(scene, log);
            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[BoxPlacementFix] {a} / {b}\n{log}");
            return a + ", " + b;
        }

        private static IEnumerable<Transform> All(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true));

        private static bool IsConveyor(string n) =>
            n.Contains("콘베이어") || n.Contains("컨베이어") || n.Contains("Conveyor") || n.Contains("Belt") || n.Contains("Roller");

        private static Bounds Union(IEnumerable<Bounds> bs)
        {
            Bounds acc = default; bool any = false;
            foreach (Bounds b in bs) { if (!any) { acc = b; any = true; } else acc.Encapsulate(b); }
            return acc;
        }

        private static List<MeshCollider> AddTempColliders(IEnumerable<MeshRenderer> renderers)
        {
            var list = new List<MeshCollider>();
            foreach (MeshRenderer r in renderers)
            {
                if (!r.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
                var mc = r.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                list.Add(mc);
            }
            Physics.SyncTransforms();
            return list;
        }

        private static void RemoveTemp(List<MeshCollider> list)
        {
            foreach (MeshCollider mc in list) if (mc != null) Object.DestroyImmediate(mc);
            Physics.SyncTransforms();
        }

        /// <summary>위에서 아래로 쏴서 temp 충돌(벨트/선반)에 맞은 높이</summary>
        private static bool HitDown(Vector3 xz, float fromY, List<MeshCollider> temp, out float y)
        {
            y = float.MinValue;
            foreach (RaycastHit h in Physics.RaycastAll(new Vector3(xz.x, fromY, xz.z), Vector3.down, fromY + 1f, ~0, QueryTriggerInteraction.Ignore))
                if (h.collider is MeshCollider mc && temp.Contains(mc) && h.point.y > y) y = h.point.y;
            return y > float.MinValue;
        }

        // ---------------- 컨베이어 상자 ----------------

        private static string FixConveyorBoxes(Scene scene, StringBuilder log)
        {
            var conv = All(scene).Select(t => t.GetComponent<MeshRenderer>())
                .Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy && r.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null &&
                            (IsConveyor(r.name) || IsConveyor(mf.sharedMesh.name)))
                .Where(r => Mathf.Max(r.bounds.size.x, r.bounds.size.z) < 9f)
                .ToList();
            // 작업실 컨베이어 (ㄱ자 모델) 만
            var named = conv.Where(r => r.GetComponent<MeshFilter>().sharedMesh.name.Contains("콘베이어") || r.name.Contains("콘베이어")).ToList();
            if (named.Count > 0) conv = named;
            if (conv.Count == 0) return "컨베이어 모델 없음";
            Bounds cb = Union(conv.Select(r => r.bounds));
            var temp = AddTempColliders(conv);
            int placed = 0;
            try
            {
                // 벨트 면 높이 = 위에서 쐈을 때 가장 많이 맞는 높이 (테두리는 더 높고 면적이 작음)
                var hits = new List<Vector3>();
                const float step = 0.05f;
                for (float x = cb.min.x; x <= cb.max.x; x += step)
                    for (float z = cb.min.z; z <= cb.max.z; z += step)
                        if (HitDown(new Vector3(x, 0f, z), cb.max.y + 0.5f, temp, out float y)) hits.Add(new Vector3(x, y, z));
                if (hits.Count < 10) return "벨트 면을 찾지 못함";
                float belt = hits.GroupBy(h => Mathf.Round(h.y * 100f)).OrderByDescending(g => g.Count()).First().Key / 100f;
                var beltPts = hits.Where(h => Mathf.Abs(h.y - belt) < 0.02f).ToList();

                bool OnBelt(float x, float z) => HitDown(new Vector3(x, 0f, z), cb.max.y + 0.5f, temp, out float y) && Mathf.Abs(y - belt) < 0.02f;

                // 작업실 상자들 (컨베이어 근처, 게임용 상자·도장·우편함 제외)
                Bounds near = cb; near.Expand(new Vector3(3f, 6f, 3f));
                var deskBounds = All(scene).Select(t => t.GetComponent<MeshFilter>())
                    .Where(mf => mf != null && mf.sharedMesh != null && (mf.sharedMesh.name.Contains("책상") || mf.sharedMesh.name.Contains("PackingDesk") || mf.sharedMesh.name.Contains("탁자")))
                    .Select(mf => mf.GetComponent<Renderer>()).Where(r => r != null && r.enabled).Select(r => r.bounds).ToList();
                var boxes = All(scene).Where(t => t.TryGetComponent(out Renderer r) && r.enabled && t.gameObject.activeInHierarchy)
                    .Where(t =>
                    {
                        string n = t.name + " " + (t.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null ? mf.sharedMesh.name : "");
                        return n.Contains("상자") || n.Contains("Parcel") || n.Contains("Box") || n.Contains("Cardboard");
                    })
                    .Where(t => !t.name.Contains("Stamp") && !t.name.Contains("Mail") && t.GetComponentInParent<MailDropBox>() == null &&
                                t.GetComponent<Day2EmptyBox>() == null && t.GetComponent<Day2PackedBox>() == null && t.GetComponent<Day2WorldItem>() == null &&
                                t.GetComponentInParent<Day2PackingStation>() == null)
                    .Where(t =>
                    {
                        Bounds b = t.GetComponent<Renderer>().bounds;
                        if (b.size.x > 1.2f || b.size.z > 1.2f || !near.Contains(b.center)) return false;
                        if (b.min.y < cb.min.y + 0.25f) return false;   // 바닥에 놓인 상자는 그대로
                        // 책상 위에 놓인 것은 그대로
                        return !deskBounds.Any(d => b.center.x > d.min.x && b.center.x < d.max.x && b.center.z > d.min.z && b.center.z < d.max.z && b.min.y >= d.max.y - 0.25f);
                    })
                    .ToList();
                boxes = boxes.Where(t => !boxes.Any(o => o != t && t.IsChildOf(o))).ToList();

                var taken = new List<Rect>();
                foreach (Transform t in boxes.OrderBy(t => Vector3.Distance(t.GetComponent<Renderer>().bounds.center, cb.center)))
                {
                    Bounds b = Union(t.GetComponentsInChildren<Renderer>().Where(r => r.enabled).Select(r => r.bounds));
                    float hx = b.extents.x, hz = b.extents.z;
                    bool Fits(float x, float z)
                    {
                        foreach (float u in new[] { -0.92f, 0f, 0.92f })
                            foreach (float v in new[] { -0.92f, 0f, 0.92f })
                                if (!OnBelt(x + u * hx, z + v * hz)) return false;
                        var r = new Rect(x - hx - 0.06f, z - hz - 0.06f, (hx + 0.06f) * 2f, (hz + 0.06f) * 2f);
                        return !taken.Any(k => k.Overlaps(r));
                    }
                    bool alreadyOk = Mathf.Abs(b.min.y - belt) < 0.03f && Fits(b.center.x, b.center.z);
                    Vector2 spot = new(b.center.x, b.center.z);
                    if (!alreadyOk)
                    {
                        bool found = false;
                        foreach (Vector3 p in beltPts.OrderBy(p => (new Vector2(p.x, p.z) - spot).sqrMagnitude))
                            if (Fits(p.x, p.z)) { spot = new Vector2(p.x, p.z); found = true; break; }
                        if (!found) { log.AppendLine($"  '{t.name}': 벨트 위에 놓을 자리가 없음"); continue; }
                    }
                    Undo.RecordObject(t, "Box Fix");
                    t.position += new Vector3(spot.x - b.center.x, belt + 0.003f - b.min.y, spot.y - b.center.z);
                    taken.Add(new Rect(spot.x - hx, spot.y - hz, hx * 2f, hz * 2f));
                    if (!alreadyOk) { placed++; log.AppendLine($"  '{t.name}': 벨트 위 ({spot.x:F2}, {spot.y:F2})로"); }
                }
                log.AppendLine($"  벨트 높이 {belt:F2}m, 상자 {boxes.Count}개 중 {placed}개 다시 놓음");
            }
            finally { RemoveTemp(temp); }
            return $"컨베이어 상자 {placed}개 벨트 위로";
        }

        // ---------------- 창고 박스 ----------------

        private static string FixStorageBoxes(Scene scene, StringBuilder log)
        {
            Transform shelfRoot = All(scene).FirstOrDefault(t => t.name == "Storage Production Art");
            var shelfRenderers = new List<MeshRenderer>();
            if (shelfRoot != null) shelfRenderers.AddRange(shelfRoot.GetComponentsInChildren<MeshRenderer>(false).Where(r => r.enabled));
            shelfRenderers.AddRange(All(scene).Select(t => t.GetComponent<MeshRenderer>())
                .Where(r => r != null && r.enabled && r.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null &&
                            (mf.sharedMesh.name.Contains("선반") || mf.sharedMesh.name.Contains("칭고"))));
            shelfRenderers = shelfRenderers.Distinct().ToList();
            if (shelfRenderers.Count == 0) return "창고 선반을 찾지 못함";
            var temp = AddTempColliders(shelfRenderers);
            int n = 0;
            try
            {
                foreach (Day2EmptyBox box in Object.FindObjectsByType<Day2EmptyBox>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    Transform t = box.transform;
                    var rs = t.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToList();
                    if (rs.Count == 0) continue;
                    Bounds b = Union(rs.Select(r => r.bounds));
                    // 박스 바닥 여러 점에서 위로 쏴서 가장 낮은 선반 판 아래면
                    float plank = float.MaxValue;
                    foreach (float u in new[] { -0.45f, 0f, 0.45f })
                        foreach (float v in new[] { -0.45f, 0f, 0.45f })
                        {
                            Vector3 o = new(b.center.x + u * b.size.x, b.min.y + 0.02f, b.center.z + v * b.size.z);
                            foreach (RaycastHit h in Physics.RaycastAll(o, Vector3.up, 2.5f, ~0, QueryTriggerInteraction.Ignore))
                                if (h.collider is MeshCollider mc && temp.Contains(mc) && h.point.y < plank) plank = h.point.y;
                        }
                    if (plank == float.MaxValue) { log.AppendLine($"  '{t.name}': 위에 선반 없음"); continue; }
                    float room = plank - 0.02f - b.min.y;
                    if (room <= 0.1f || b.size.y <= room) continue;
                    float k = room / b.size.y;
                    Vector3 pivot = new(b.center.x, b.min.y, b.center.z);
                    Undo.RecordObject(t, "Box Fix");
                    t.position = pivot + (t.position - pivot) * k;
                    t.localScale *= k;
                    n++;
                    log.AppendLine($"  '{t.name}': 선반 판과 {b.size.y - room:F2}m 겹침 → {k:F2}배");
                }
            }
            finally { RemoveTemp(temp); }
            return $"창고 박스 {n}개 선반 밑에 맞춤";
        }
    }
}
