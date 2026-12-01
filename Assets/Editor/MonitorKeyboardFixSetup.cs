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
    /// v69 (한 번만 실행)
    ///  - 창구 키보드: 모니터와 같은 비율로 제자리에서 줄임
    ///    (v68은 키보드가 비스듬히 기울어 높이 18cm 정도라 '납작한 덩어리'로 못 찾았음 → 모니터 앞의 가장 넓은 덩어리로 찾음)
    ///  - 신원 조회 모니터 상호작용 범위: 모니터+키보드 전체를 넉넉히 덮도록 넓힘
    /// </summary>
    public static class MonitorKeyboardFixSetup
    {
        public const string Marker = "Monitor Keyboard Fix (v69)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const float MonitorSizeVsOriginal = 0.85f;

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
            string result;
            try { result = Fix(scene, log); }
            catch (System.Exception e) { Debug.LogException(e); result = "실패: " + e.Message; }

            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[MonitorKeyboardFix] " + result + "\n" + log);
            return result;
        }

        private static string Fix(Scene scene, StringBuilder log)
        {
            List<Transform> all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
            MeshFilter mf = all.Select(t => t.GetComponent<MeshFilter>())
                .FirstOrDefault(f => f != null && f.sharedMesh != null && f.sharedMesh.name.Contains("창구-책상") &&
                                     f.TryGetComponent(out MeshRenderer mr) && mr.enabled && f.gameObject.activeInHierarchy);
            if (mf == null) return "창구 책상 모델 없음";
            Mesh cur = mf.sharedMesh;
            if (!cur.isReadable)
            {
                string p = AssetDatabase.GetAssetPath(cur);
                if (AssetImporter.GetAtPath(p) is ModelImporter mi && !mi.isReadable) { mi.isReadable = true; mi.SaveAndReimport(); }
            }
            Vector3[] v = cur.vertices; int[] tris = cur.triangles;
            if (v == null || v.Length == 0) return "창구 책상 모델을 읽을 수 없음";
            Matrix4x4 l2w = mf.transform.localToWorldMatrix, w2l = mf.transform.worldToLocalMatrix;

            // 덩어리 나누기
            int[] parent = Enumerable.Range(0, v.Length).ToArray();
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            var key = new Dictionary<Vector3Int, int>();
            float q = 2000f / Mathf.Max(1e-6f, cur.bounds.size.magnitude);
            for (int i = 0; i < v.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(v[i].x * q), Mathf.RoundToInt(v[i].y * q), Mathf.RoundToInt(v[i].z * q));
                if (key.TryGetValue(k, out int j)) parent[Find(i)] = Find(j); else key[k] = i;
            }
            for (int i = 0; i + 2 < tris.Length; i += 3) { parent[Find(tris[i])] = Find(tris[i + 1]); parent[Find(tris[i])] = Find(tris[i + 2]); }
            var wb = new Dictionary<int, Bounds>(); var cnt = new Dictionary<int, int>();
            for (int i = 0; i < v.Length; i++)
            {
                int g = Find(i); Vector3 w = l2w.MultiplyPoint3x4(v[i]);
                if (wb.TryGetValue(g, out Bounds b)) { b.Encapsulate(w); wb[g] = b; } else wb[g] = new Bounds(w, Vector3.zero);
                cnt[g] = cnt.TryGetValue(g, out int c) ? c + 1 : 1;
            }
            int body = cnt.OrderByDescending(kv => kv.Value).First().Key;
            float top = wb[body].max.y;

            // 모니터 (받침 포함 가장 높이 솟은 덩어리들)
            var tall = wb.Where(kv => kv.Key != body && kv.Value.max.y > top + 0.15f).ToList();
            if (tall.Count == 0) return "모니터를 찾지 못함";
            var tallest = tall.OrderByDescending(kv => kv.Value.max.y).First();
            Vector2 tc = new(tallest.Value.center.x, tallest.Value.center.z);
            var mon = new HashSet<int>(tall.Where(kv => (new Vector2(kv.Value.center.x, kv.Value.center.z) - tc).magnitude < 0.6f).Select(kv => kv.Key));
            Bounds monB = wb[mon.First()]; foreach (int g in mon) monB.Encapsulate(wb[g]);
            float monW = Mathf.Max(monB.size.x, monB.size.z);
            Vector2 mc = new(monB.center.x, monB.center.z);

            // 키보드: 모니터 근처, 모니터보다 낮고, 바닥 면적이 가장 넓은 덩어리 (기울어져 있어도 됨)
            var kbCand = wb.Where(kv => kv.Key != body && !mon.Contains(kv.Key))
                .Where(kv => kv.Value.size.y < monB.size.y * 0.6f && kv.Value.min.y > top - 0.08f)
                .Where(kv => (new Vector2(kv.Value.center.x, kv.Value.center.z) - mc).magnitude < Mathf.Max(1.2f, monW * 2.5f))
                .Where(kv => Mathf.Max(kv.Value.size.x, kv.Value.size.z) > monW * 0.6f)
                .OrderByDescending(kv => kv.Value.size.x * kv.Value.size.z).ToList();
            var kb = new HashSet<int>();
            Bounds kbB = default;
            string kbResult;
            if (kbCand.Count == 0)
            {
                kbResult = "키보드를 찾지 못함";
            }
            else
            {
                kbB = kbCand[0].Value; kb.Add(kbCand[0].Key);
                Bounds area = kbB; area.Expand(new Vector3(0.02f, 0f, 0.02f));
                foreach (var kv in wb)   // 키보드 위 자판 조각
                {
                    if (kv.Key == body || mon.Contains(kv.Key) || kb.Contains(kv.Key)) continue;
                    Vector3 c = kv.Value.center;
                    if (c.x > area.min.x && c.x < area.max.x && c.z > area.min.z && c.z < area.max.z && kv.Value.max.y < area.max.y + 0.05f)
                        kb.Add(kv.Key);
                }
                foreach (int g in kb) kbB.Encapsulate(wb[g]);

                // 이미 줄어 있으면(키보드가 모니터보다 1.55배 이상 넓지 않으면) 그대로
                float ratio = Mathf.Max(kbB.size.x, kbB.size.z) / Mathf.Max(1e-4f, monW);
                bool deskScaled = scene.GetRootGameObjects().Any(g => g.name.StartsWith("Layout & Desks"));
                float shrink = (deskScaled ? 1f / 1.3f : 1f) * MonitorSizeVsOriginal;
                if (ratio < 1.55f)
                {
                    kbResult = $"키보드는 이미 모니터에 맞는 크기(폭 비율 {ratio:F2})";
                }
                else
                {
                    Vector3 pivot = new(kbB.center.x, kbB.min.y, kbB.center.z);
                    for (int i = 0; i < v.Length; i++)
                    {
                        if (!kb.Contains(Find(i))) continue;
                        Vector3 w = l2w.MultiplyPoint3x4(v[i]);
                        v[i] = w2l.MultiplyPoint3x4(pivot + (w - pivot) * shrink);
                    }
                    Mesh m = Object.Instantiate(cur);
                    m.name = "창구-책상_SmallMonitor_v69";
                    m.vertices = v;
                    m.RecalculateBounds();
                    const string folder = "Assets/Art/Models/Fitted";
                    if (!AssetDatabase.IsValidFolder(folder))
                    {
                        if (!AssetDatabase.IsValidFolder("Assets/Art/Models")) AssetDatabase.CreateFolder("Assets/Art", "Models");
                        AssetDatabase.CreateFolder("Assets/Art/Models", "Fitted");
                    }
                    string path = folder + "/CounterDesk_SmallMonitor_v69.asset";
                    if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
                    AssetDatabase.CreateAsset(m, path);
                    Undo.RecordObject(mf, "Keyboard");
                    mf.sharedMesh = m;
                    if (mf.TryGetComponent(out MeshCollider mcol)) { Undo.RecordObject(mcol, "Keyboard"); mcol.sharedMesh = m; }
                    kbB = new Bounds(pivot + (kbB.center - pivot) * shrink, kbB.size * shrink);
                    kbResult = $"키보드 조각 {kb.Count}개 제자리에서 {shrink:F2}배 (폭 {ratio:F2}배 → {ratio * shrink:F2}배)";
                }
            }
            log.AppendLine("  " + kbResult);

            // 신원 조회 모니터 상호작용 범위: 모니터 + 키보드를 넉넉히 덮는 상자
            string range = WidenIdentityRange(monB, kb.Count > 0 ? kbB : (Bounds?)null, log);
            return kbResult + ", " + range;
        }

        private static string WidenIdentityRange(Bounds monB, Bounds? kbB, StringBuilder log)
        {
            DayOneIdentityMonitor best = null; float bestD = 2.5f;
            foreach (DayOneIdentityMonitor m in Object.FindObjectsByType<DayOneIdentityMonitor>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                float d = Vector2.Distance(new Vector2(m.transform.position.x, m.transform.position.z), new Vector2(monB.center.x, monB.center.z));
                if (d < bestD) { bestD = d; best = m; }
            }
            if (best == null) return "신원 조회 모니터 없음";

            Bounds area = monB;
            if (kbB.HasValue) area.Encapsulate(kbB.Value);
            // 넉넉하게: 옆·앞뒤 15cm, 위 10cm, 최소 높이 0.6m
            area.Expand(new Vector3(0.3f, 0.2f, 0.3f));
            if (area.size.y < 0.6f) area.size = new Vector3(area.size.x, 0.6f, area.size.z);

            Transform t = best.transform;
            if (!t.TryGetComponent(out BoxCollider box)) box = Undo.AddComponent<BoxCollider>(t.gameObject);
            Undo.RecordObject(box, "Identity Range");
            Vector3 lmin = Vector3.positiveInfinity, lmax = Vector3.negativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                Vector3 w = area.center + Vector3.Scale(area.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 l = t.InverseTransformPoint(w);
                lmin = Vector3.Min(lmin, l); lmax = Vector3.Max(lmax, l);
            }
            box.center = (lmin + lmax) * 0.5f;
            box.size = lmax - lmin;
            box.enabled = true;
            box.isTrigger = false;   // 상호작용 광선은 트리거를 무시하므로 일반 충돌로
            if (!t.TryGetComponent(out PassThroughForPlayer _)) Undo.AddComponent<PassThroughForPlayer>(t.gameObject);   // 몸은 통과
            log.AppendLine($"  신원 조회 상호작용 범위: {area.size.x:F2} x {area.size.y:F2} x {area.size.z:F2} m (모니터+키보드 전체)");
            return "모니터 상호작용 범위 넓힘";
        }
    }
}
