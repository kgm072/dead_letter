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
    /// v70 (한 번만 실행) — 창구 정리
    ///  1) 모니터·키보드: 원본 책상 모델에서 다시 만들어 둘 다 같은 비율로 제자리에서 줄임
    ///     (지난 단계 결과와 상관없이 항상 원본 기준이라 두 번 줄어들지 않음)
    ///  2) 신원 조회 모니터 상호작용 범위: 모니터+키보드 전체를 넉넉히 덮는 상자 (보이는 모델보다 바깥으로 나오게)
    ///  3) 유리벽: 없으면 다시 만들고, 몸은 막고 상호작용은 통과, 어두운 방에서도 보이게 (빛줄기 반사)
    ///  콘솔 [CounterFinalFix] 줄에 책상 모델의 덩어리 목록까지 남겨서 문제가 있으면 바로 알 수 있게 함
    /// </summary>
    public static class CounterFinalFixSetup
    {
        public const string Marker = "Counter Final Fix (v70)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const float SizeVsOriginal = 0.85f;   // v55 이전 원래 크기 대비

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
            var results = new List<string>();
            Bounds monB = default, kbB = default;
            bool haveMon = false, haveKb = false;
            try { results.Add(RebuildDesk(scene, log, out monB, out haveMon, out kbB, out haveKb)); }
            catch (System.Exception e) { Debug.LogException(e); results.Add("모니터·키보드 실패: " + e.Message); }
            try { results.Add(WidenIdentityRange(haveMon ? monB : (Bounds?)null, haveKb ? kbB : (Bounds?)null, log)); }
            catch (System.Exception e) { Debug.LogException(e); results.Add("상호작용 범위 실패: " + e.Message); }
            try { results.Add(FixGlass(scene, log)); }
            catch (System.Exception e) { Debug.LogException(e); results.Add("유리벽 실패: " + e.Message); }

            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            string summary = string.Join(", ", results);
            Debug.Log("[CounterFinalFix] " + summary + "\n" + log);
            return summary;
        }

        private static List<Transform> All(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();

        // ---------------- 모니터·키보드 ----------------

        private static string RebuildDesk(Scene scene, StringBuilder log, out Bounds newMon, out bool haveMon, out Bounds newKb, out bool haveKb)
        {
            newMon = default; newKb = default; haveMon = false; haveKb = false;
            MeshFilter mf = All(scene).Select(t => t.GetComponent<MeshFilter>())
                .FirstOrDefault(f => f != null && f.sharedMesh != null && f.sharedMesh.name.Contains("창구-책상") &&
                                     f.TryGetComponent(out MeshRenderer mr) && mr.enabled && f.gameObject.activeInHierarchy);
            if (mf == null) return "창구 책상 모델 없음";
            Mesh orig = OriginalDeskMesh(mf);
            if (orig == null) return "창구 책상 원본 모델을 찾지 못함";
            if (!orig.isReadable)
            {
                string p = AssetDatabase.GetAssetPath(orig);
                if (AssetImporter.GetAtPath(p) is ModelImporter mi) { mi.isReadable = true; mi.SaveAndReimport(); }
                orig = OriginalDeskMesh(mf);
            }
            Vector3[] v = orig.vertices; int[] tris = orig.triangles;
            if (v == null || v.Length == 0) return "창구 책상 모델을 읽을 수 없음";
            Matrix4x4 l2w = mf.transform.localToWorldMatrix, w2l = mf.transform.worldToLocalMatrix;
            log.AppendLine($"  책상: '{mf.name}', 원본 '{AssetDatabase.GetAssetPath(orig)}' ({v.Length}점), 현재 메시 '{mf.sharedMesh.name}'");

            int[] parent = Enumerable.Range(0, v.Length).ToArray();
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            var key = new Dictionary<Vector3Int, int>();
            float q = 2000f / Mathf.Max(1e-6f, orig.bounds.size.magnitude);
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
                if (wb.TryGetValue(g, out Bounds bb)) { bb.Encapsulate(w); wb[g] = bb; } else wb[g] = new Bounds(w, Vector3.zero);
                cnt[g] = cnt.TryGetValue(g, out int cc) ? cc + 1 : 1;
            }
            int body = cnt.OrderByDescending(kv => kv.Value).First().Key;
            float top = wb[body].max.y;
            log.AppendLine($"  덩어리 {wb.Count}개 (책상 면 높이 {top:F2}m):");
            foreach (var kv in wb.OrderByDescending(x => cnt[x.Key]))
                log.AppendLine($"    {cnt[kv.Key]}점  크기 {kv.Value.size.x:F2} x {kv.Value.size.y:F2} x {kv.Value.size.z:F2}  가운데 ({kv.Value.center.x:F2}, {kv.Value.center.y:F2}, {kv.Value.center.z:F2})");

            // 모니터: 가장 높이 솟은 덩어리 (+ 바로 옆 솟은 조각, 받침)
            var tall = wb.Where(kv => kv.Key != body && kv.Value.max.y > top + 0.15f).ToList();
            if (tall.Count == 0) return "모니터를 찾지 못함";
            var tallest = tall.OrderByDescending(kv => kv.Value.max.y).First();
            float tallestW = Mathf.Max(tallest.Value.size.x, tallest.Value.size.z);
            Vector2 tc = new(tallest.Value.center.x, tallest.Value.center.z);
            var mon = new HashSet<int>(tall.Where(kv => (new Vector2(kv.Value.center.x, kv.Value.center.z) - tc).magnitude < Mathf.Max(0.15f, tallestW * 0.5f)).Select(kv => kv.Key));
            mon.Add(tallest.Key);
            Bounds monB = wb[tallest.Key]; foreach (int g in mon) monB.Encapsulate(wb[g]);
            Bounds foot = monB; foot.Expand(new Vector3(0.12f, 0f, 0.12f));
            foreach (var kv in wb)
            {
                if (kv.Key == body || mon.Contains(kv.Key)) continue;
                Vector3 c = kv.Value.center;
                if (c.x > foot.min.x && c.x < foot.max.x && c.z > foot.min.z && c.z < foot.max.z &&
                    kv.Value.min.y > top - 0.05f && kv.Value.max.y <= monB.max.y)
                    mon.Add(kv.Key);
            }
            monB = wb[tallest.Key]; foreach (int g in mon) monB.Encapsulate(wb[g]);
            float monW = Mathf.Max(monB.size.x, monB.size.z);
            Vector2 mc = new(monB.center.x, monB.center.z);

            // 키보드: 모니터 근처, 모니터보다 낮고, 모니터 폭의 0.6배 이상인 것 중 바닥 면적이 가장 넓은 덩어리
            var kbCand = wb.Where(kv => kv.Key != body && !mon.Contains(kv.Key))
                .Where(kv => kv.Value.size.y < monB.size.y * 0.6f && kv.Value.min.y > top - 0.1f)
                .Where(kv => (new Vector2(kv.Value.center.x, kv.Value.center.z) - mc).magnitude < Mathf.Max(1.2f, monW * 2.5f))
                .Where(kv => Mathf.Max(kv.Value.size.x, kv.Value.size.z) > monW * 0.6f)
                .OrderByDescending(kv => kv.Value.size.x * kv.Value.size.z).ToList();
            var kb = new HashSet<int>();
            Bounds kbB = default;
            if (kbCand.Count > 0)
            {
                kbB = kbCand[0].Value; kb.Add(kbCand[0].Key);
                Bounds area = kbB; area.Expand(new Vector3(0.02f, 0f, 0.02f));
                foreach (var kv in wb)
                {
                    if (kv.Key == body || mon.Contains(kv.Key) || kb.Contains(kv.Key)) continue;
                    Vector3 c = kv.Value.center;
                    if (c.x > area.min.x && c.x < area.max.x && c.z > area.min.z && c.z < area.max.z && kv.Value.max.y < area.max.y + 0.05f)
                        kb.Add(kv.Key);
                }
                foreach (int g in kb) kbB.Encapsulate(wb[g]);
            }

            bool deskScaled = scene.GetRootGameObjects().Any(g => g.name.StartsWith("Layout & Desks"));
            float shrink = (deskScaled ? 1f / 1.3f : 1f) * SizeVsOriginal;
            Vector3 monPivot = new(monB.center.x, monB.min.y, monB.center.z);
            Vector3 kbPivot = kb.Count > 0 ? new Vector3(kbB.center.x, kbB.min.y, kbB.center.z) : Vector3.zero;
            for (int i = 0; i < v.Length; i++)
            {
                int g = Find(i);
                Vector3 w = l2w.MultiplyPoint3x4(v[i]);
                if (mon.Contains(g)) w = monPivot + (w - monPivot) * shrink;
                else if (kb.Contains(g)) w = kbPivot + (w - kbPivot) * shrink;
                else continue;
                v[i] = w2l.MultiplyPoint3x4(w);
            }
            Mesh m = Object.Instantiate(orig);
            m.name = "창구-책상_Small_v70";
            m.vertices = v;
            m.RecalculateBounds();
            const string folder = "Assets/Art/Models/Fitted";
            if (!AssetDatabase.IsValidFolder(folder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Art/Models")) AssetDatabase.CreateFolder("Assets/Art", "Models");
                AssetDatabase.CreateFolder("Assets/Art/Models", "Fitted");
            }
            string path = folder + "/CounterDesk_Small_v70.asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            Undo.RecordObject(mf, "Counter Desk");
            mf.sharedMesh = m;
            if (mf.TryGetComponent(out MeshCollider mcol)) { Undo.RecordObject(mcol, "Counter Desk"); mcol.sharedMesh = m; }

            newMon = new Bounds(monPivot + (monB.center - monPivot) * shrink, monB.size * shrink); haveMon = true;
            if (kb.Count > 0) { newKb = new Bounds(kbPivot + (kbB.center - kbPivot) * shrink, kbB.size * shrink); haveKb = true; }
            log.AppendLine($"  모니터 덩어리 {mon.Count}개 (폭 {monW:F2}m) / 키보드 덩어리 {kb.Count}개 " +
                           (kb.Count > 0 ? $"(폭 {Mathf.Max(kbB.size.x, kbB.size.z):F2}m)" : "(못 찾음)") +
                           $" → 둘 다 제자리에서 {shrink:F2}배 (원래 크기의 {SizeVsOriginal * 100f:F0}%)");
            return kb.Count > 0 ? "모니터·키보드 같이 줄임" : "모니터만 줄임 (키보드 못 찾음 — 콘솔 덩어리 목록 확인)";
        }

        private static Mesh OriginalDeskMesh(MeshFilter mf)
        {
            MeshFilter src = PrefabUtility.GetCorrespondingObjectFromSource(mf);
            if (src != null && src.sharedMesh != null && src.sharedMesh.name == "창구-책상") return src.sharedMesh;
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab 창구"))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (go == null) continue;
                MeshFilter f = go.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(x => x.sharedMesh != null && x.sharedMesh.name == "창구-책상");
                if (f != null) return f.sharedMesh;
            }
            foreach (string p in new[] { "Assets/Art/Models/창구.fbx", "Assets/Art/Models/DeadLetter_FinalMap.fbx" })
            {
                Mesh mm = AssetDatabase.LoadAllAssetsAtPath(p).OfType<Mesh>().FirstOrDefault(x => x.name == "창구-책상");
                if (mm != null) return mm;
            }
            return null;
        }

        // ---------------- 신원 조회 상호작용 범위 ----------------

        internal static string WidenIdentityRange(Bounds? mon, Bounds? kb, StringBuilder log)
        {
            DayOneIdentityMonitor[] monitors = Object.FindObjectsByType<DayOneIdentityMonitor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (monitors.Length == 0) return "신원 조회 모니터 없음";
            DayOneIdentityMonitor best = monitors[0];
            if (mon.HasValue)
            {
                float bestD = float.MaxValue;
                foreach (DayOneIdentityMonitor m in monitors)
                {
                    float d = Vector3.Distance(m.transform.position, mon.Value.center);
                    if (d < bestD) { bestD = d; best = m; }
                }
            }
            Transform t = best.transform;

            Bounds area;
            if (mon.HasValue)
            {
                area = mon.Value;
                if (kb.HasValue) area.Encapsulate(kb.Value);
            }
            else if (!ChildColliderBounds(t, out area)) return "신원 조회 모니터 범위를 계산하지 못함";
            area.Expand(new Vector3(0.36f, 0.24f, 0.36f));   // 사방 18cm, 위아래 12cm 넉넉히
            if (area.size.y < 0.7f) area.size = new Vector3(area.size.x, 0.7f, area.size.z);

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
            box.isTrigger = false;   // 상호작용 광선은 트리거를 무시하므로 일반 충돌 (몸은 아래 표시로 통과)
            Undo.RecordObject(t.gameObject, "Identity Range");
            t.gameObject.layer = 0;
            if (!t.TryGetComponent(out PassThroughForPlayer _)) Undo.AddComponent<PassThroughForPlayer>(t.gameObject);
            log.AppendLine($"  신원 조회 상호작용 범위 '{t.name}': {area.size.x:F2} x {area.size.y:F2} x {area.size.z:F2} m (모니터+키보드보다 넉넉히)");
            return "모니터 상호작용 범위 넓힘";
        }

        private static bool ChildColliderBounds(Transform root, out Bounds b)
        {
            b = default; bool any = false;
            foreach (BoxCollider c in root.GetComponentsInChildren<BoxCollider>(true))
                for (int i = 0; i < 8; i++)
                {
                    Vector3 l = c.center + Vector3.Scale(c.size * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 w = c.transform.TransformPoint(l);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            return any;
        }

        // ---------------- 유리벽 ----------------

        private static string FixGlass(Scene scene, StringBuilder log)
        {
            List<Transform> walls = All(scene).Where(x => x != null && x.name == "Counter Glass Wall").ToList();
            bool rebuilt = false;
            bool HasPane(Transform w) => w.GetComponentsInChildren<MeshRenderer>(true).Any(r => r.enabled && r.gameObject.activeInHierarchy);
            if (walls.Count == 0 || !walls.Any(w => w.gameObject.activeInHierarchy && HasPane(w)))
            {
                log.AppendLine("  유리벽: 씬에 보이는 유리벽이 없어 다시 만듦 → " + CounterGlassAndCleanupSetup.RebuildGlass(scene, log));
                walls = All(scene).Where(x => x != null && x.name == "Counter Glass Wall").ToList();
                rebuilt = true;
            }

            foreach (Transform t in walls)
            {
                Undo.RecordObject(t.gameObject, "Glass");
                t.gameObject.SetActive(true);
                foreach (Transform c in t.GetComponentsInChildren<Transform>(true))
                {
                    Undo.RecordObject(c.gameObject, "Glass");
                    c.gameObject.layer = 0;
                    c.gameObject.SetActive(true);
                    if (c.TryGetComponent(out MeshRenderer r)) { Undo.RecordObject(r, "Glass"); r.enabled = true; }
                }
                if (!t.TryGetComponent(out GlassInteractionPassthrough _)) Undo.AddComponent<GlassInteractionPassthrough>(t.gameObject);
                if (t.TryGetComponent(out PassThroughForPlayer p)) Undo.DestroyObjectImmediate(p);
                if (!t.TryGetComponent(out BoxCollider _))
                {
                    BoxCollider bc = Undo.AddComponent<BoxCollider>(t.gameObject);
                    MeshRenderer pane = t.GetComponentInChildren<MeshRenderer>(true);
                    if (pane != null) bc.size = new Vector3(pane.transform.localScale.x, pane.transform.localScale.y, 0.12f);
                }
                foreach (Collider col in t.GetComponentsInChildren<Collider>(true))
                {
                    Undo.RecordObject(col, "Glass");
                    col.enabled = true;
                    col.isTrigger = false;
                }
                log.AppendLine($"  유리벽 위치 ({t.position.x:F2}, {t.position.y:F2}, {t.position.z:F2})");
            }

            var m = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/CounterGlass.mat");
            if (m != null)
            {
                Shader sh = Shader.Find("DeadLetter/Glass");
                if (sh != null && m.shader != sh) m.shader = sh;
                m.SetColor("_BaseColor", new Color(0.72f, 0.84f, 0.9f, 0.2f));
                m.SetFloat("_EdgeOpacity", 0.35f);
                m.SetFloat("_Shine", 1f);
                if (m.HasProperty("_Streaks")) m.SetFloat("_Streaks", 0.6f);
                m.renderQueue = 3000;
                EditorUtility.SetDirty(m);
            }
            else log.AppendLine("  유리 재질(CounterGlass.mat)을 찾지 못함");
            return (rebuilt ? "유리벽 다시 만듦" : "유리벽 확인") + $" ({walls.Count}개, 몸은 막고 보이게)";
        }
    }
}
