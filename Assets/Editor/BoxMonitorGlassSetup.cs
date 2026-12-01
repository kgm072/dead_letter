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
    /// v67 (v62 기준, 한 번만 실행)
    ///  1) 상자: 창고 빈 박스·포장 박스·작업실/창고의 장식 상자가 컨베이어·책상·선반 등 다른 물체와 겹치거나
    ///     떠 있으면, 겹치지 않고 바닥(또는 원래 높이의 면) 위에 반듯이 놓이는 가장 가까운 자리로 옮긴다.
    ///     보이는 모양(삼각형)과 상자 상자(AABB)의 실제 교차를 계산한다.
    ///     포장 박스는 포장대 위(또는 바로 옆)에 보이게 놓는다 → 2일차 '포장 후 박스가 안 보임' 해결.
    ///  2) 창구 모니터: 받침·목·키보드까지 제자리(가운데 그대로)에서 크기만 줄임 + 신원 조회 판정 범위도 같이 맞춤
    ///  3) 창구 유리벽: 플레이어 몸은 확실히 막고(상호작용은 통과), 조금 더 잘 보이게
    /// </summary>
    public static class BoxMonitorGlassSetup
    {
        public const string Marker = "Boxes, Monitor & Glass (v67)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        /// <summary>v55 이전 원래 크기 대비 모니터 크기</summary>
        private const float MonitorSizeVsOriginal = 0.85f;

        private static readonly string[] DecorPrefixes =
            { "Storage Parcel", "Storage Shelf Parcel", "Storage Document Box", "Workshop Shelf Parcel", "Workshop Open Parcel" };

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
            results.Add(Safe("모니터", () => FixMonitor(scene, log), log));
            results.Add(Safe("유리벽", () => FixGlass(scene, log), log));
            results.Add(Safe("상자", () => PlaceBoxes(scene, log), log));

            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            string summary = string.Join(", ", results);
            Debug.Log("[BoxMonitorGlass] " + summary + "\n" + log);
            return summary;
        }

        private static string Safe(string label, System.Func<string> f, StringBuilder log)
        {
            try { return f(); }
            catch (System.Exception e)
            {
                log.AppendLine($"  {label} 처리 중 오류: {e}");
                Debug.LogException(e);
                return $"{label} 실패";
            }
        }

        private static List<Transform> All(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();

        internal static bool TryVertices(Mesh m, out Vector3[] v, out int[] t)
        {
            v = null; t = null;
            if (m == null) return false;
            if (!m.isReadable)
            {
                string p = AssetDatabase.GetAssetPath(m);
                if (AssetImporter.GetAtPath(p) is ModelImporter mi && !mi.isReadable) { mi.isReadable = true; mi.SaveAndReimport(); }
            }
            try { v = m.vertices; t = m.triangles; } catch { return false; }
            return v != null && v.Length > 0 && t != null && t.Length > 0;
        }

        // =====================================================================
        // 1) 모니터
        // =====================================================================

        private static string FixMonitor(Scene scene, StringBuilder log)
        {
            List<Transform> all = All(scene);
            MeshFilter mf = all.Select(t => t.GetComponent<MeshFilter>())
                .FirstOrDefault(f => f != null && f.sharedMesh != null && f.sharedMesh.name.Contains("창구-책상") &&
                                     f.TryGetComponent(out MeshRenderer r) && r.enabled && f.gameObject.activeInHierarchy);
            if (mf == null) return "창구 책상 모델 없음";
            Mesh orig = OriginalDeskMesh(mf);
            if (orig == null) return "창구 책상 원본 모델을 찾지 못함";
            if (!TryVertices(orig, out Vector3[] v, out int[] tris)) return "창구 책상 모델을 읽을 수 없음";
            Matrix4x4 l2w = mf.transform.localToWorldMatrix, w2l = mf.transform.worldToLocalMatrix;

            // 붙어 있는 덩어리로 나누기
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
                int r = Find(i); Vector3 w = l2w.MultiplyPoint3x4(v[i]);
                if (wb.TryGetValue(r, out Bounds b)) { b.Encapsulate(w); wb[r] = b; } else wb[r] = new Bounds(w, Vector3.zero);
                cnt[r] = cnt.TryGetValue(r, out int c) ? c + 1 : 1;
            }
            if (wb.Count < 2) return "책상 모델이 한 덩어리라 모니터를 따로 줄일 수 없음";
            int body = cnt.OrderByDescending(kv => kv.Value).First().Key;
            Bounds bodyB = wb[body];
            float top = bodyB.max.y;

            // 모니터: 책상 면보다 15cm 이상 솟은 가장 높은 덩어리 + 그 근처 솟은 덩어리들
            var tall = wb.Where(kv => kv.Key != body && kv.Value.max.y > top + 0.15f).ToList();
            if (tall.Count == 0) return "모니터 덩어리를 찾지 못함";
            var tallest = tall.OrderByDescending(kv => kv.Value.max.y).First();
            Vector2 tc = new(tallest.Value.center.x, tallest.Value.center.z);
            var mon = new HashSet<int>(tall.Where(kv => (new Vector2(kv.Value.center.x, kv.Value.center.z) - tc).magnitude < 0.6f).Select(kv => kv.Key));
            Bounds monB = wb[mon.First()]; foreach (int g in mon) monB.Encapsulate(wb[g]);
            // 받침·목: 모니터 바로 밑 책상 위 조각 (따로 줄면 어긋남)
            Bounds foot = monB; foot.Expand(new Vector3(0.12f, 0f, 0.12f));
            foreach (var kv in wb)
            {
                if (kv.Key == body || mon.Contains(kv.Key)) continue;
                Vector3 c = kv.Value.center;
                if (c.x > foot.min.x && c.x < foot.max.x && c.z > foot.min.z && c.z < foot.max.z &&
                    kv.Value.min.y > top - 0.05f && kv.Value.max.y <= monB.max.y)
                    mon.Add(kv.Key);
            }
            monB = wb[mon.First()]; foreach (int g in mon) monB.Encapsulate(wb[g]);

            bool deskScaled = scene.GetRootGameObjects().Any(g => g.name.StartsWith("Layout & Desks"));
            float shrink = (deskScaled ? 1f / 1.3f : 1f) * MonitorSizeVsOriginal;
            Vector3 monPivot = new(monB.center.x, monB.min.y, monB.center.z);   // 가운데 바닥 기준 → 위치는 그대로

            // 키보드: 모니터 앞의 납작하고 넓은 덩어리 (+ 그 위 자판 조각들)
            var flat = wb.Where(kv => kv.Key != body && !mon.Contains(kv.Key) && kv.Value.size.y < 0.1f && kv.Value.max.y < top + 0.12f)
                .Where(kv => { float l = Mathf.Max(kv.Value.size.x, kv.Value.size.z); return l > 0.25f && l < 0.9f * (deskScaled ? 1.3f : 1f); })
                .Where(kv => (new Vector2(kv.Value.center.x, kv.Value.center.z) - new Vector2(monB.center.x, monB.center.z)).magnitude < 1.2f)
                .OrderByDescending(kv => kv.Value.size.x * kv.Value.size.z).ToList();
            var kb = new HashSet<int>();
            Bounds kbB = default;
            if (flat.Count > 0)
            {
                kbB = flat[0].Value; kb.Add(flat[0].Key);
                Bounds kbArea = kbB;
                foreach (var kv in wb)
                {
                    if (kv.Key == body || mon.Contains(kv.Key) || kb.Contains(kv.Key)) continue;
                    Vector3 c = kv.Value.center;
                    if (c.x > kbArea.min.x && c.x < kbArea.max.x && c.z > kbArea.min.z && c.z < kbArea.max.z && kv.Value.max.y < kbArea.max.y + 0.05f)
                        kb.Add(kv.Key);
                }
                foreach (int g in kb) kbB.Encapsulate(wb[g]);
            }
            Vector3 kbPivot = kb.Count > 0 ? new Vector3(kbB.center.x, kbB.min.y, kbB.center.z) : Vector3.zero;

            for (int i = 0; i < v.Length; i++)
            {
                int r = Find(i);
                Vector3 w = l2w.MultiplyPoint3x4(v[i]);
                if (mon.Contains(r)) w = monPivot + (w - monPivot) * shrink;
                else if (kb.Contains(r)) w = kbPivot + (w - kbPivot) * shrink;
                else continue;
                v[i] = w2l.MultiplyPoint3x4(w);
            }
            Mesh m = Object.Instantiate(orig);
            m.name = "창구-책상_SmallMonitor_v67";
            m.vertices = v;
            m.RecalculateBounds();
            const string folder = "Assets/Art/Models/Fitted";
            if (!AssetDatabase.IsValidFolder(folder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Art/Models")) AssetDatabase.CreateFolder("Assets/Art", "Models");
                AssetDatabase.CreateFolder("Assets/Art/Models", "Fitted");
            }
            string path = folder + "/CounterDesk_SmallMonitor_v67.asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            Undo.RecordObject(mf, "Monitor");
            mf.sharedMesh = m;
            if (mf.TryGetComponent(out MeshCollider mc)) { Undo.RecordObject(mc, "Monitor"); mc.sharedMesh = m; }

            // 줄어든 모니터 경계
            Bounds newMon = new(monPivot + (monB.center - monPivot) * shrink, monB.size * shrink);
            log.AppendLine($"  모니터 조각 {mon.Count}개(받침 포함)·키보드 조각 {kb.Count}개를 제자리에서 {shrink:F2}배 " +
                           $"(원래 크기의 {MonitorSizeVsOriginal * 100f:F0}%), 모니터 높이 {monB.size.y:F2}m → {newMon.size.y:F2}m");

            // 신원 조회 판정(그레이박스 CRT 콜라이더)도 줄어든 모니터에 맞춤
            string idm = FitIdentityMonitor(newMon, monB, log);
            return "창구 모니터·키보드 제자리에서 줄임" + idm;
        }

        private static string FitIdentityMonitor(Bounds newMon, Bounds oldMon, StringBuilder log)
        {
            DayOneIdentityMonitor best = null; float bestD = 2.5f;
            foreach (DayOneIdentityMonitor m in Object.FindObjectsByType<DayOneIdentityMonitor>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                float d = Vector2.Distance(new Vector2(m.transform.position.x, m.transform.position.z), new Vector2(oldMon.center.x, oldMon.center.z));
                if (d < bestD) { bestD = d; best = m; }
            }
            if (best == null) { log.AppendLine("  신원 조회 모니터 판정: 근처에 없음(그대로)"); return ""; }
            if (!ColliderBounds(best.transform, out Bounds cb) || cb.size.y < 0.05f) { log.AppendLine("  신원 조회 모니터 판정: 충돌 없음(그대로)"); return ""; }

            Transform t = best.transform;
            float s = Mathf.Clamp(newMon.size.y / cb.size.y, 0.4f, 1.2f);
            Vector3 pivot = new(cb.center.x, cb.min.y, cb.center.z);
            Undo.RecordObject(t, "Identity Monitor");
            t.localScale *= s;
            t.position = pivot + (t.position - pivot) * s;
            Vector3 scaledCenter = pivot + (cb.center - pivot) * s;
            float scaledMinY = pivot.y;
            Vector3 shift = new(newMon.center.x - scaledCenter.x, newMon.min.y - scaledMinY, newMon.center.z - scaledCenter.z);
            t.position += shift;
            log.AppendLine($"  신원 조회 모니터 판정: {s:F2}배, {shift.magnitude * 100f:F0}cm 옮겨 줄어든 모니터에 맞춤");
            return " + 신원 조회 판정 맞춤";
        }

        private static bool ColliderBounds(Transform root, out Bounds b)
        {
            b = default; bool any = false;
            foreach (BoxCollider c in root.GetComponentsInChildren<BoxCollider>(true))
            {
                for (int i = 0; i < 8; i++)
                {
                    Vector3 l = c.center + Vector3.Scale(c.size * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 w = c.transform.TransformPoint(l);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            }
            return any;
        }

        private static Mesh OriginalDeskMesh(MeshFilter mf)
        {
            MeshFilter src = PrefabUtility.GetCorrespondingObjectFromSource(mf);
            if (src != null && src.sharedMesh != null && src.sharedMesh.name == "창구-책상") return src.sharedMesh;
            if (mf.sharedMesh != null && mf.sharedMesh.name == "창구-책상") return mf.sharedMesh;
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

        // =====================================================================
        // 2) 유리벽
        // =====================================================================

        private static string FixGlass(Scene scene, StringBuilder log)
        {
            int glass = 0;
            foreach (Transform t in All(scene).Where(x => x != null && x.name == "Counter Glass Wall"))
            {
                foreach (Transform c in t.GetComponentsInChildren<Transform>(true)) { Undo.RecordObject(c.gameObject, "Glass"); c.gameObject.layer = 0; }
                if (!t.TryGetComponent(out GlassInteractionPassthrough _)) Undo.AddComponent<GlassInteractionPassthrough>(t.gameObject);
                if (t.TryGetComponent(out PassThroughForPlayer p)) Undo.DestroyObjectImmediate(p);
                foreach (Collider col in t.GetComponentsInChildren<Collider>(true))
                {
                    Undo.RecordObject(col, "Glass");
                    col.enabled = true;
                    col.isTrigger = false;
                }
                glass++;
            }
            var m = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/CounterGlass.mat");
            if (m != null)
            {
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0.66f, 0.79f, 0.86f, 0.22f));
                if (m.HasProperty("_EdgeOpacity")) m.SetFloat("_EdgeOpacity", 0.32f);
                if (m.HasProperty("_Shine")) m.SetFloat("_Shine", 0.9f);
                EditorUtility.SetDirty(m);
            }
            log.AppendLine($"  유리벽 {glass}개: 몸은 막고 상호작용은 통과, 조금 더 진하게");
            return glass > 0 ? "유리벽 막힘·보이게" : "유리벽 없음";
        }

        // =====================================================================
        // 3) 상자 겹침
        // =====================================================================

        private sealed class Movable
        {
            public Transform Root;
            public string Label;
            public bool Gameplay;
            public bool PreferRaised;     // 포장 박스: 포장대 위가 좋음
            public Vector3 Origin;        // 찾기 시작점
            public float Radius;
        }

        internal struct Tri
        {
            public Vector3 A, B, C, Min, Max;
            public bool Horizontal, WallLike;
        }

        internal sealed class TriGrid
        {
            private const float Cell = 0.5f;
            public readonly List<Tri> Tris = new();
            private readonly Dictionary<long, List<int>> cells = new();
            private readonly List<int> big = new();
            private int[] stamp = new int[0];
            private int stampId;

            private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

            public void Build()
            {
                stamp = new int[Tris.Count];
                for (int i = 0; i < Tris.Count; i++)
                {
                    Tri t = Tris[i];
                    int x0 = Mathf.FloorToInt(t.Min.x / Cell), x1 = Mathf.FloorToInt(t.Max.x / Cell);
                    int z0 = Mathf.FloorToInt(t.Min.z / Cell), z1 = Mathf.FloorToInt(t.Max.z / Cell);
                    if ((long)(x1 - x0 + 1) * (z1 - z0 + 1) > 256) { big.Add(i); continue; }
                    for (int x = x0; x <= x1; x++)
                        for (int z = z0; z <= z1; z++)
                        {
                            long k = Key(x, z);
                            if (!cells.TryGetValue(k, out List<int> l)) cells[k] = l = new List<int>();
                            l.Add(i);
                        }
                }
            }

            public IEnumerable<int> Query(Vector3 min, Vector3 max)
            {
                stampId++;
                int x0 = Mathf.FloorToInt(min.x / Cell), x1 = Mathf.FloorToInt(max.x / Cell);
                int z0 = Mathf.FloorToInt(min.z / Cell), z1 = Mathf.FloorToInt(max.z / Cell);
                for (int x = x0; x <= x1; x++)
                    for (int z = z0; z <= z1; z++)
                        if (cells.TryGetValue(Key(x, z), out List<int> l))
                            foreach (int i in l)
                                if (stamp[i] != stampId) { stamp[i] = stampId; if (Overlaps(i, min, max)) yield return i; }
                foreach (int i in big)
                    if (stamp[i] != stampId) { stamp[i] = stampId; if (Overlaps(i, min, max)) yield return i; }
            }

            private bool Overlaps(int i, Vector3 min, Vector3 max)
            {
                Tri t = Tris[i];
                return t.Max.x >= min.x && t.Min.x <= max.x && t.Max.y >= min.y && t.Min.y <= max.y && t.Max.z >= min.z && t.Min.z <= max.z;
            }
        }

        private static bool IsDecorRoot(Transform t)
        {
            if (!DecorPrefixes.Any(p => t.name.StartsWith(p))) return false;
            if (t.parent != null && DecorPrefixes.Any(p => t.parent.name.StartsWith(p))) return false;   // 묶음의 맨 위만
            if (t.GetComponentsInChildren<MonoBehaviour>(true).Any(mb => mb != null && mb.GetType().Namespace != null &&
                                                                         mb.GetType().Namespace.StartsWith("DeadLetter") && !(mb is PassThroughForPlayer)))
                return false;
            return t.GetComponentsInChildren<MeshRenderer>(true).Any(r => r.enabled && r.gameObject.activeInHierarchy);
        }

        /// <summary>렌더러가 꺼져 있어도 메시로 계산한 경계 (꺼진 자식 오브젝트는 제외)</summary>
        internal static bool MeshBounds(Transform root, out Bounds b)
        {
            b = default; bool any = false;
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(false))
            {
                if (mf.sharedMesh == null || !mf.TryGetComponent(out MeshRenderer _)) continue;
                Bounds lb = mf.sharedMesh.bounds;
                Matrix4x4 m = mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 w = m.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            }
            return any && b.size.sqrMagnitude > 1e-6f;
        }

        private static string PlaceBoxes(Scene scene, StringBuilder log)
        {
            List<Transform> all = All(scene);
            var movables = new List<Movable>();

            Day2PackingStation station = Object.FindObjectsByType<Day2PackingStation>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            foreach (Day2PackedBox pb in Object.FindObjectsByType<Day2PackedBox>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                movables.Add(new Movable
                {
                    Root = pb.transform, Label = "포장 박스", Gameplay = true, PreferRaised = true,
                    Origin = station != null ? station.transform.position : pb.transform.position, Radius = 2.2f
                });
            foreach (Day2EmptyBox eb in Object.FindObjectsByType<Day2EmptyBox>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                movables.Add(new Movable { Root = eb.transform, Label = "빈 박스 " + eb.name, Gameplay = true, Origin = eb.transform.position, Radius = 2.6f });
            foreach (Transform t in all.Where(x => x != null && x.gameObject.activeInHierarchy && IsDecorRoot(x)))
                movables.Add(new Movable { Root = t, Label = "장식 상자 " + t.name, Origin = t.position, Radius = 2.6f });
            // 아트 모델의 상자 (작업실-상자 등)
            foreach (MeshRenderer r in all.Select(x => x.GetComponent<MeshRenderer>()))
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !r.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
                if (!mf.sharedMesh.name.Contains("상자") || r.GetComponentInParent<Day2EmptyBox>() != null || r.GetComponentInParent<Day2PackedBox>() != null ||
                    r.GetComponentInParent<Day2WorldItem>() != null) continue;
                if (r.bounds.size.x > 2f || r.bounds.size.z > 2f || r.bounds.size.y > 2f) continue;
                if (movables.Any(mv => r.transform.IsChildOf(mv.Root))) continue;
                movables.Add(new Movable { Root = r.transform, Label = "아트 상자 " + mf.sharedMesh.name, Origin = r.transform.position, Radius = 2.6f });
            }
            if (movables.Count == 0) return "옮길 상자 없음";

            var bounds = new Dictionary<Movable, Bounds>();
            foreach (Movable mv in movables.ToList())
            {
                if (MeshBounds(mv.Root, out Bounds b)) bounds[mv] = b;
                else movables.Remove(mv);
            }

            // ---- 장애물 삼각형 (보이는 모든 모델, 옮길 상자 제외) ----
            var regions = movables.Select(mv => { Bounds r = bounds[mv]; r.Encapsulate(mv.Origin); r.Expand(new Vector3(2f * mv.Radius + 1.5f, 6f, 2f * mv.Radius + 1.5f)); return r; }).ToList();
            var grid = new TriGrid();
            int rendererCount = 0;
            foreach (MeshRenderer r in all.Select(x => x.GetComponent<MeshRenderer>()))
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (movables.Any(mv => r.transform.IsChildOf(mv.Root))) continue;
                if (r.GetComponentInParent<TestCustomerNPC>(true) != null) continue;
                if (r.transform.GetComponentsInParent<Transform>(true).Any(p => p.name == "Counter Glass Wall")) continue;
                if (!r.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
                Bounds rb = r.bounds;
                if (!regions.Any(g => g.Intersects(rb))) continue;
                if (!TryVertices(mf.sharedMesh, out Vector3[] v, out int[] t)) continue;
                rendererCount++;
                Matrix4x4 m = r.transform.localToWorldMatrix;
                var w = new Vector3[v.Length];
                for (int i = 0; i < v.Length; i++) w[i] = m.MultiplyPoint3x4(v[i]);
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    Vector3 a = w[t[i]], b = w[t[i + 1]], c = w[t[i + 2]];
                    Vector3 n = Vector3.Cross(b - a, c - a);
                    if (n.sqrMagnitude < 1e-14f) continue;
                    Vector3 mn = Vector3.Min(a, Vector3.Min(b, c)), mx = Vector3.Max(a, Vector3.Max(b, c));
                    Bounds tb = new((mn + mx) * 0.5f, mx - mn);
                    if (!regions.Any(g => g.Intersects(tb))) continue;
                    float ny = Mathf.Abs(n.normalized.y);
                    grid.Tris.Add(new Tri { A = a, B = b, C = c, Min = mn, Max = mx, Horizontal = ny >= 0.5f, WallLike = ny < 0.3f && mx.y - mn.y > 1.6f });
                }
            }
            grid.Build();
            Physics.SyncTransforms();
            log.AppendLine($"  장애물 모델 {rendererCount}개, 삼각형 {grid.Tris.Count}개로 겹침 계산");

            // ---- 1차: 지금 자리가 괜찮은 상자는 그대로 (그리고 다른 상자의 장애물이 됨) ----
            var placed = new List<Bounds>();
            var bad = new List<Movable>();
            foreach (Movable mv in movables.OrderBy(q => bounds[q].min.y))
            {
                Bounds b = bounds[mv];
                bool ok = !mv.PreferRaised || b.min.y > 0.45f;   // 포장 박스는 바닥(책상 밑)에 있으면 안 보이므로 옮김
                ok = ok && Supported(grid, b, b.min.y, 0.03f) && !Hits(grid, placed, b, 0.012f);
                if (ok) placed.Add(b);
                else bad.Add(mv);
            }
            log.AppendLine($"  상자 {movables.Count}개 중 {movables.Count - bad.Count}개는 제자리 그대로");

            // ---- 2차: 겹치거나 뜬 상자 → 가까운 빈자리 ----
            int moved = 0, hidden = 0;
            foreach (Movable mv in bad.OrderByDescending(x => x.Gameplay).ThenByDescending(x => x.PreferRaised))
            {
                Bounds b = bounds[mv];
                if (TryFindSpot(grid, placed, mv, b, out Vector3 delta, out bool rotate, out float level))
                {
                    Undo.RecordObject(mv.Root, "Box Place");
                    Vector3 centerBefore = b.center;
                    if (rotate)
                    {
                        mv.Root.RotateAround(new Vector3(centerBefore.x, b.min.y, centerBefore.z), Vector3.up, 90f);
                        MeshBounds(mv.Root, out b);
                        delta = new Vector3(centerBefore.x + delta.x - b.center.x, delta.y + (bounds[mv].min.y - b.min.y), centerBefore.z + delta.z - b.center.z);
                    }
                    mv.Root.position += delta;
                    MeshBounds(mv.Root, out Bounds nb);
                    placed.Add(nb);
                    moved++;
                    log.AppendLine($"  {mv.Label}: 옆으로 {new Vector2(delta.x, delta.z).magnitude * 100f:F0}cm, 높이 {nb.min.y:F2}m 면 위{(rotate ? ", 90° 돌림" : "")}");
                }
                else if (!mv.Gameplay)
                {
                    Undo.RecordObject(mv.Root.gameObject, "Box Hide");
                    mv.Root.gameObject.SetActive(false);
                    hidden++;
                    log.AppendLine($"  {mv.Label}: 겹치지 않는 자리가 없어 숨김");
                }
                else
                {
                    placed.Add(b);
                    log.AppendLine($"  {mv.Label}: 겹치지 않는 자리를 찾지 못해 그대로 (확인 필요)");
                }
            }
            return $"상자 {moved}개 겹치지 않는 자리로 옮김" + (hidden > 0 ? $", {hidden}개 숨김" : "");
        }

        private static bool TryFindSpot(TriGrid grid, List<Bounds> placed, Movable mv, Bounds b, out Vector3 delta, out bool rotate, out float level)
        {
            delta = Vector3.zero; rotate = false; level = 0f;
            float bestScore = float.MaxValue;
            Vector3 origin = mv.Origin;
            float refLevel = b.min.y;
            const float step = 0.1f;

            for (int pass = 0; pass < 2; pass++)
            {
                Vector3 size = pass == 0 ? b.size : new Vector3(b.size.z, b.size.y, b.size.x);
                int n = Mathf.CeilToInt(mv.Radius / step);
                for (int ix = -n; ix <= n; ix++)
                    for (int iz = -n; iz <= n; iz++)
                    {
                        float dx = ix * step, dz = iz * step;
                        float dist = Mathf.Sqrt(dx * dx + dz * dz);
                        if (dist > mv.Radius || dist >= bestScore) continue;
                        float cx = origin.x + dx, cz = origin.z + dz;
                        foreach (float h in SurfaceLevels(grid, cx, cz, Mathf.Max(b.max.y, 1.7f)))
                        {
                            if (h > 1.7f) continue;
                            float score = dist + (mv.PreferRaised ? (h < 0.45f ? 1.5f : 0f) : 0.8f * Mathf.Abs(h - refLevel)) + pass * 0.05f;
                            if (score >= bestScore) continue;
                            Bounds cand = new(new Vector3(cx, h + 0.004f + size.y * 0.5f, cz), size);
                            if (!Supported(grid, cand, h, 0.025f)) continue;
                            if (Hits(grid, placed, cand, 0.006f)) continue;
                            if (CrossesWall(grid, origin, new Vector3(cx, 0f, cz), h)) continue;
                            bestScore = score;
                            rotate = pass == 1;
                            level = h;
                            delta = new Vector3(cx - b.center.x, h + 0.004f - b.min.y, cz - b.center.z);
                        }
                    }
                if (bestScore < float.MaxValue && pass == 0 && bestScore < 1.2f) break;   // 돌리지 않고도 가까운 자리가 있으면 그대로
            }
            return bestScore < float.MaxValue;
        }

        /// <summary>(x,z) 세로선 아래로 놓을 수 있는 면 높이들 (위에서부터)</summary>
        internal static IEnumerable<float> SurfaceLevels(TriGrid grid, float x, float z, float maxY)
        {
            var hs = new List<float>();
            foreach (int i in grid.Query(new Vector3(x - 0.001f, -50f, z - 0.001f), new Vector3(x + 0.001f, maxY, z + 0.001f)))
            {
                Tri t = grid.Tris[i];
                if (!t.Horizontal) continue;
                if (HeightAt(t, x, z, out float h) && h <= maxY && !hs.Any(o => Mathf.Abs(o - h) < 0.02f)) hs.Add(h);
            }
            return hs.OrderByDescending(h => h);
        }

        internal static bool HeightAt(Tri t, float x, float z, out float h)
        {
            h = 0f;
            Vector2 p = new(x, z), a = new(t.A.x, t.A.z), b = new(t.B.x, t.B.z), c = new(t.C.x, t.C.z);
            float d = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
            if (Mathf.Abs(d) < 1e-12f) return false;
            float l1 = ((b.y - c.y) * (p.x - c.x) + (c.x - b.x) * (p.y - c.y)) / d;
            float l2 = ((c.y - a.y) * (p.x - c.x) + (a.x - c.x) * (p.y - c.y)) / d;
            float l3 = 1f - l1 - l2;
            if (l1 < -1e-4f || l2 < -1e-4f || l3 < -1e-4f) return false;
            h = l1 * t.A.y + l2 * t.B.y + l3 * t.C.y;
            return true;
        }

        /// <summary>바닥면 9곳이 모두 거의 같은 높이(level)의 면 위에 있는지</summary>
        internal static bool Supported(TriGrid grid, Bounds box, float level, float tol)
        {
            float hx = box.extents.x * 0.85f, hz = box.extents.z * 0.85f;
            foreach (float u in new[] { -1f, 0f, 1f })
                foreach (float w in new[] { -1f, 0f, 1f })
                {
                    float x = box.center.x + u * hx, z = box.center.z + w * hz;
                    float best = float.MinValue;
                    foreach (int i in grid.Query(new Vector3(x - 0.001f, level - 1f, z - 0.001f), new Vector3(x + 0.001f, level + tol, z + 0.001f)))
                    {
                        Tri t = grid.Tris[i];
                        if (!t.Horizontal) continue;
                        if (HeightAt(t, x, z, out float h) && h <= level + tol && h > best) best = h;
                    }
                    if (best < level - tol) return false;
                }
            return true;
        }

        /// <summary>상자(조금 줄인)가 보이는 모델 삼각형이나 이미 놓인 상자와 겹치는지</summary>
        internal static bool Hits(TriGrid grid, List<Bounds> placed, Bounds box, float shrink)
        {
            Vector3 c = box.center;
            Vector3 e = box.extents - new Vector3(shrink, shrink, shrink);
            if (e.x <= 0f || e.y <= 0f || e.z <= 0f) return false;
            Vector3 min = c - e, max = c + e;
            foreach (Bounds p in placed)
                if (p.max.x > min.x && p.min.x < max.x && p.max.y > min.y && p.min.y < max.y && p.max.z > min.z && p.min.z < max.z)
                    return true;
            foreach (int i in grid.Query(min, max))
            {
                Tri t = grid.Tris[i];
                if (TriBox(c, e, t.A, t.B, t.C)) return true;
            }
            return false;
        }

        /// <summary>찾기 시작점에서 후보 자리까지 사이에 벽이 있는지 (다른 방으로 넘어가지 않게)</summary>
        private static bool CrossesWall(TriGrid grid, Vector3 from, Vector3 to, float level)
        {
            float y = Mathf.Max(level, 0f) + 1.0f;
            Vector3 a = new(from.x, y, from.z), b = new(to.x, y, to.z);
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return false;
            Vector3 min = Vector3.Min(a, b) - Vector3.one * 0.01f, max = Vector3.Max(a, b) + Vector3.one * 0.01f;
            foreach (int i in grid.Query(min, max))
            {
                Tri t = grid.Tris[i];
                if (t.WallLike && SegTri(a, d, t.A, t.B, t.C)) return true;
            }
            // 그레이박스 벽 충돌(보이지 않아도 방 경계)
            foreach (RaycastHit hit in Physics.RaycastAll(a, d / len, len, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                string n = hit.collider.name;
                if (n.IndexOf("Wall", System.StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("Glass", System.StringComparison.OrdinalIgnoreCase) < 0)
                    return true;
            }
            return false;
        }

        private static bool SegTri(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 e1 = b - a, e2 = c - a;
            Vector3 p = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-10f) return false;
            float inv = 1f / det;
            Vector3 s = o - a;
            float u = Vector3.Dot(s, p) * inv;
            if (u < 0f || u > 1f) return false;
            Vector3 q = Vector3.Cross(s, e1);
            float v = Vector3.Dot(d, q) * inv;
            if (v < 0f || u + v > 1f) return false;
            float t = Vector3.Dot(e2, q) * inv;
            return t >= 0f && t <= 1f;
        }

        /// <summary>삼각형-상자 교차 (분리축 정리)</summary>
        internal static bool TriBox(Vector3 c, Vector3 e, Vector3 a0, Vector3 a1, Vector3 a2)
        {
            Vector3 v0 = a0 - c, v1 = a1 - c, v2 = a2 - c;
            Vector3 f0 = v1 - v0, f1 = v2 - v1, f2 = v0 - v2;
            Vector3[] boxAxes = { Vector3.right, Vector3.up, Vector3.forward };
            Vector3[] edges = { f0, f1, f2 };
            foreach (Vector3 ba in boxAxes)
                foreach (Vector3 f in edges)
                    if (Separated(Vector3.Cross(ba, f), e, v0, v1, v2)) return false;
            foreach (Vector3 ba in boxAxes)
                if (Separated(ba, e, v0, v1, v2)) return false;
            return !Separated(Vector3.Cross(f0, f1), e, v0, v1, v2);
        }

        private static bool Separated(Vector3 axis, Vector3 e, Vector3 v0, Vector3 v1, Vector3 v2)
        {
            if (axis.sqrMagnitude < 1e-12f) return false;
            float p0 = Vector3.Dot(v0, axis), p1 = Vector3.Dot(v1, axis), p2 = Vector3.Dot(v2, axis);
            float r = e.x * Mathf.Abs(axis.x) + e.y * Mathf.Abs(axis.y) + e.z * Mathf.Abs(axis.z);
            return Mathf.Max(p0, Mathf.Max(p1, p2)) < -r || Mathf.Min(p0, Mathf.Min(p1, p2)) > r;
        }
    }
}
