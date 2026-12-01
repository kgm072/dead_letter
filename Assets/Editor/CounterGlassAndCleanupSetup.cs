using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DeadLetter.Interaction;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// v54
    ///  1) 보이지 않는 투명 블록 정리: 보이는 물체가 하나도 없는 자리에 남아 있는 충돌 상자(옛 임시 상자·선반 등)를 지운다.
    ///     벽·바닥·천장·문은 건드리지 않는다. 상호작용용(스크립트가 붙은) 상자는 지우지 않고 '몸은 통과, 상호작용은 됨'으로 바꾼다.
    ///  2) 창구 유리벽: 창구 책상의 손님 쪽 끝에 바닥~천장 반투명 유리벽을 세워 손님 쪽으로 못 가게 한다.
    ///     상호작용(바라보기)은 유리를 통과한다.
    /// 여러 번 실행해도 결과가 같다.
    /// </summary>
    public static class CounterGlassAndCleanupSetup
    {
        public const string Marker = "Counter Glass & Cleanup (v54)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string GlassName = "Counter Glass Wall";
        private const string GlassMatPath = "Assets/Art/Materials/CounterGlass.mat";
        private const string FrameMatPath = "Assets/Art/Materials/CounterGlassFrame.mat";
        private const int IgnoreRaycastLayer = 2;

        private static readonly Regex Structural = new(
            @"Wall|Floor|Ceiling|Door|Post|Lintel|Hinge|Leaf|Pivot|Approach|Hall|Corridor|Boundary|Threshold|Frame|Stair|Ground|Roof|Glass|Void|벽|바닥|천장|문",
            RegexOptions.IgnoreCase);

        public static string Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            var log = new StringBuilder();
            string clean = CleanInvisibleBlocks(scene, log);
            string glass = BuildCounterGlass(scene, log);

            if (!scene.GetRootGameObjects().Any(g => g.name == Marker))
            {
                var marker = new GameObject(Marker) { tag = "EditorOnly" };
                SceneManager.MoveGameObjectToScene(marker, scene);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[CounterGlassAndCleanup] " + clean + " / " + glass + "\n" + log);
            return clean + ", " + glass;
        }

        // ---------------- 1) 투명 블록 ----------------

        private static string CleanInvisibleBlocks(Scene scene, StringBuilder log)
        {
            int removed = 0, passThrough = 0;

            // 예전에 만든 손님 출입문 투명 벽 (유리벽으로 대신함)
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true).Where(x => x.name == "Customer Entrance Player Blocker").ToList())
                {
                    Object.DestroyImmediate(t.gameObject);
                    removed++;
                    log.AppendLine("  지움: 손님 출입문 투명 벽");
                }

            // 보이는 메시들 (월드 정점은 필요할 때만 계산)
            var visible = new List<(Renderer r, Mesh mesh)>();
            var skinned = new List<Bounds>();
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || r.name == GlassName) continue;
                if (r is SkinnedMeshRenderer sk) { skinned.Add(sk.bounds); continue; }
                if (r is MeshRenderer && r.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null) visible.Add((r, mf.sharedMesh));
            }
            var worldVerts = new Dictionary<Renderer, Vector3[]>();
            Vector3[] VertsOf(Renderer r, Mesh m)
            {
                if (worldVerts.TryGetValue(r, out Vector3[] v)) return v;
                Vector3[] local;
                try { local = m.vertices; } catch { local = System.Array.Empty<Vector3>(); }
                Matrix4x4 l2w = r.transform.localToWorldMatrix;
                v = new Vector3[local.Length];
                for (int i = 0; i < local.Length; i++) v[i] = l2w.MultiplyPoint3x4(local[i]);
                worldVerts[r] = v;
                return v;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name.Contains("Final Map Visuals")) continue;
                foreach (Collider col in root.GetComponentsInChildren<Collider>(false).ToList())
                {
                    if (col == null || !col.enabled || col.isTrigger || col is CharacterController) continue;
                    GameObject go = col.gameObject;
                    if (go.GetComponentInParent<DeadLetter.Player.FirstPersonController>() != null) continue;
                    if (IsUnder(go.transform, "Final Map Visuals") || IsUnder(go.transform, GlassName)) continue;
                    if (Structural.IsMatch(go.name) || (go.transform.parent != null && Structural.IsMatch(go.transform.parent.name))) continue;
                    if (go.TryGetComponent(out Renderer own) && own.enabled) continue;   // 자기 자신이 보임
                    Bounds b = col.bounds;
                    if (Mathf.Max(b.size.x, b.size.y, b.size.z) > 6f) continue;      // 큰 구조물

                    // 이 자리에 보이는 물체가 있는지: 상자 안에 보이는 메시의 꼭짓점이 몇 개라도 있으면 진짜 물체가 있는 것
                    Bounds probe = b; probe.Expand(0.08f);
                    bool occupied = skinned.Any(sb => sb.Contains(b.center));
                    if (!occupied)
                        foreach (var (r, mesh) in visible)
                        {
                            if (!r.bounds.Intersects(probe)) continue;
                            if (r.transform.IsChildOf(go.transform) && !r.enabled) continue;
                            int inside = 0;
                            foreach (Vector3 p in VertsOf(r, mesh))
                                if (probe.Contains(p) && ++inside >= 3) break;
                            if (inside >= 3) { occupied = true; break; }
                        }
                    if (occupied) continue;

                    string where = Path(go.transform);
                    if (HasGameplayScript(go))
                    {
                        // 상호작용용: 지우지 않고 플레이어 몸만 통과하게
                        if (!go.TryGetComponent(out PassThroughForPlayer _))
                        {
                            Undo.AddComponent<PassThroughForPlayer>(go);
                            passThrough++;
                            log.AppendLine($"  통과로 바꿈(상호작용 유지): {where}");
                        }
                    }
                    else
                    {
                        Undo.DestroyObjectImmediate(col);
                        removed++;
                        log.AppendLine($"  지움: {where}");
                    }
                }
            }
            return $"투명 블록 {removed}개 지움, {passThrough}개는 몸만 통과(상호작용 유지)";
        }

        private static bool HasGameplayScript(GameObject go)
        {
            // 자기 자신, 그리고 바로 위 부모(씬 맨 위 관리자 오브젝트는 제외)에 게임 스크립트가 있으면 상호작용용으로 본다
            if (HasScript(go.transform)) return true;
            Transform p = go.transform.parent;
            return p != null && p.parent != null && HasScript(p);
        }

        private static bool HasScript(Transform t)
        {
            foreach (MonoBehaviour mb in t.GetComponents<MonoBehaviour>())
                if (mb != null && !(mb is PassThroughForPlayer) && mb.GetType().Namespace != null && mb.GetType().Namespace.StartsWith("DeadLetter"))
                    return true;
            return false;
        }

        private static bool IsUnder(Transform t, string name)
        {
            for (; t != null; t = t.parent) if (t.name.Contains(name)) return true;
            return false;
        }

        private static string Path(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        // ---------------- 2) 창구 유리벽 ----------------

        /// <summary>책상 크기가 바뀐 뒤 유리벽을 다시 세울 때</summary>
        public static string RebuildGlass(Scene scene, StringBuilder log) => BuildCounterGlass(scene, log);

        private static string BuildCounterGlass(Scene scene, StringBuilder log)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true).Where(x => x.name == GlassName).ToList())
                    Object.DestroyImmediate(t.gameObject);

            // 창구 책상 (사용자 맵 모델의 '창구-책상')
            MeshRenderer desk = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(false))
                if (mf.sharedMesh != null && mf.sharedMesh.name.Contains("창구-책상") && mf.TryGetComponent(out MeshRenderer mr) && mr.enabled)
                { desk = mr; break; }
            if (desk == null) return "창구 책상을 찾지 못해 유리벽을 만들지 않음";
            Bounds d = desk.bounds;

            // 손님 쪽 = 손님 출입문(창구 바깥 문) 쪽
            Transform ext = FindTransform(scene, "Counter Exterior Door Pivot");
            if (ext == null) return "손님 출입문을 찾지 못해 유리벽을 만들지 않음";
            Vector3 toExt = ext.position - d.center; toExt.y = 0f;
            bool alongX = Mathf.Abs(toExt.x) > Mathf.Abs(toExt.z);
            Vector3 axis = alongX ? new Vector3(Mathf.Sign(toExt.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(toExt.z));

            // 방 크기: 창구 방 모델, 없으면 책상 주변
            Bounds room = new Bounds(d.center, d.size + new Vector3(6f, 2f, 6f));
            Transform roomT = FindTransform(scene, "창구", t => t.TryGetComponent(out Renderer rr) && rr.bounds.Contains(new Vector3(d.center.x, rr.bounds.center.y, d.center.z)));
            if (roomT != null) room = roomT.GetComponent<Renderer>().bounds;

            float plane = (alongX ? (axis.x > 0 ? d.max.x : d.min.x) : (axis.z > 0 ? d.max.z : d.min.z)) + (alongX ? axis.x : axis.z) * 0.04f;
            float sMin = (alongX ? room.min.z : room.min.x) + 0.02f;
            float sMax = (alongX ? room.max.z : room.max.x) - 0.02f;
            float floorY = d.min.y;
            float topY = room.max.y - 0.03f;
            if (topY - floorY < 2.2f) topY = floorY + 3f;
            float width = sMax - sMin, height = topY - floorY;
            Vector3 center = alongX ? new Vector3(plane, (floorY + topY) * 0.5f, (sMin + sMax) * 0.5f)
                                    : new Vector3((sMin + sMax) * 0.5f, (floorY + topY) * 0.5f, plane);

            var rootGo = new GameObject(GlassName) { layer = IgnoreRaycastLayer };
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            rootGo.transform.SetPositionAndRotation(center, Quaternion.LookRotation(axis, Vector3.up));
            var box = rootGo.AddComponent<BoxCollider>();   // 플레이어 몸만 막음 (Ignore Raycast 층 → 상호작용은 통과)
            box.size = new Vector3(width, height, 0.12f);

            Material glass = GetMaterial(GlassMatPath, "DeadLetter/Glass", m =>
            {
                m.SetColor("_BaseColor", new Color(0.55f, 0.68f, 0.72f, 0.12f));
                m.SetFloat("_EdgeOpacity", 0.12f);
                m.SetFloat("_Shine", 0.6f);
                m.renderQueue = 3000;
            });
            Material frame = GetMaterial(FrameMatPath, "DeadLetter/FlatDark", m =>
            {
                m.SetColor("_BaseColor", new Color(0.2f, 0.21f, 0.22f, 1f));
            });

            // 유리 한 장
            GameObject pane = GameObject.CreatePrimitive(PrimitiveType.Quad);
            pane.name = "Glass Pane";
            Object.DestroyImmediate(pane.GetComponent<Collider>());
            pane.layer = IgnoreRaycastLayer;
            pane.transform.SetParent(rootGo.transform, false);
            pane.transform.localScale = new Vector3(width, height, 1f);
            var pr = pane.GetComponent<MeshRenderer>();
            pr.sharedMaterial = glass;
            pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            pr.receiveShadows = false;

            // (검은 틀은 넣지 않음: 유리만)
            Undo.RegisterCreatedObjectUndo(rootGo, "Counter Glass");
            log.AppendLine($"  유리벽: 가운데 ({center.x:F2}, {center.z:F2}), 폭 {width:F2}m, 높이 {height:F2}m, 손님 쪽 방향 {axis}");
            return $"창구 유리벽 설치 (폭 {width:F1}m)";
        }

        private static void AddBar(Transform parent, Material mat, Vector3 localPos, Vector3 size)
        {
            GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = "Glass Frame";
            Object.DestroyImmediate(bar.GetComponent<Collider>());
            bar.layer = IgnoreRaycastLayer;
            bar.transform.SetParent(parent, false);
            bar.transform.localPosition = localPos;
            bar.transform.localScale = size;
            bar.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private static Material GetMaterial(string path, string shaderName, System.Action<Material> setup)
        {
            Shader sh = Shader.Find(shaderName);
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            if (!AssetDatabase.IsValidFolder("Assets/Art/Materials")) AssetDatabase.CreateFolder("Assets/Art", "Materials");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(sh);
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = sh;
            setup(m);
            EditorUtility.SetDirty(m);
            return m;
        }

        private static Transform FindTransform(Scene scene, string name, System.Func<Transform, bool> extra = null)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name && (extra == null || extra(t))) return t;
            return null;
        }
    }
}
