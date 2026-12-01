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
    /// v61 2·3일차 상호작용 오브젝트 정리 (한 번만 실행)
    ///  - 물품(담배·라이터·비누 등): 실제 크기라 너무 작아 보이고 잡기 어려웠음 → 작은 것은 1.5배(가장 긴 변 최소 15cm), 큰 것은 1.2배
    ///    바닥은 그대로 두고 키움 (손님 손 위·선반 위에 그대로 얹힘)
    ///  - 상호작용 상자(충돌)를 보이는 모양 크기에 맞춤 (허공을 눌러도 잡히거나, 보이지 않는 큰 상자에 부딪히던 것 방지)
    ///  - 공중에 뜬 것: 물품·빈 박스·포장 박스·박스 도장을 바로 아래 보이는 면(선반·책상·바닥) 위에 내려놓음
    ///    (꺼져 있는 오브젝트도 포함)
    /// </summary>
    public static class InteractableFitSetup
    {
        public const string Marker = "Interactable Fit (v61)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string MeshFolder = "Assets/Art/Items/Fitted";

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

            var items = Find<Day2WorldItem>(scene);
            var others = Find<Day2EmptyBox>(scene).Cast<Component>()
                .Concat(Find<Day2PackedBox>(scene))
                .Concat(Find<Day2BoxStampTool>(scene)).ToList();

            int resized = ResizeItems(items, log);
            int dropped = DropToSurfaces(scene, items.Cast<Component>().Concat(others).ToList(), log);

            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            string summary = $"물품 {resized}개 크기·상호작용 상자 맞춤, {dropped}개 면 위로 내려놓음";
            Debug.Log("[InteractableFit] " + summary + "\n" + log);
            return summary;
        }

        private static List<T> Find<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).ToList();

        // ---------------- 크기 ----------------

        private static int ResizeItems(List<Day2WorldItem> items, StringBuilder log)
        {
            if (!AssetDatabase.IsValidFolder(MeshFolder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Art/Items")) AssetDatabase.CreateFolder("Assets/Art", "Items");
                AssetDatabase.CreateFolder("Assets/Art/Items", "Fitted");
            }
            int n = 0;
            foreach (Day2WorldItem item in items)
            {
                if (!item.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
                Mesh src = mf.sharedMesh;
                Vector3 ls = item.transform.lossyScale;
                Vector3 L = new(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z));
                Bounds lb = src.bounds;
                Vector3 world = Vector3.Scale(lb.size, L);
                float longest = Mathf.Max(world.x, Mathf.Max(world.y, world.z));
                if (longest < 1e-4f) continue;
                float target = longest < 0.25f ? Mathf.Max(longest * 1.5f, 0.15f) : longest * 1.2f;
                float k = target / longest;

                Vector3[] v;
                try { v = src.vertices; } catch { continue; }
                float cx = lb.center.x, cz = lb.center.z, minY = lb.min.y;
                for (int i = 0; i < v.Length; i++)
                    v[i] = new Vector3(cx + (v[i].x - cx) * k, minY + (v[i].y - minY) * k, cz + (v[i].z - cz) * k);
                Mesh m = Object.Instantiate(src);
                m.name = src.name.Replace("(Clone)", "") + "_Fit";
                m.vertices = v;
                m.RecalculateBounds();
                string path = $"{MeshFolder}/{Sanitize(item.name)}_{item.GetInstanceID() & 0xffff:x4}.asset";
                if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(m, path);
                Undo.RecordObject(mf, "Interactable Fit");
                mf.sharedMesh = m;

                // 상호작용 상자 = 보이는 모양 + 여유 (너무 작으면 잡기 어려우니 최소 12cm)
                if (item.TryGetComponent(out BoxCollider bc))
                {
                    Undo.RecordObject(bc, "Interactable Fit");
                    Bounds nb = m.bounds;
                    Vector3 size = nb.size;
                    for (int a = 0; a < 3; a++)
                    {
                        float s = Mathf.Max(L[a], 1e-6f);
                        size[a] = Mathf.Max(size[a] + 0.03f / s, 0.12f / s);
                    }
                    bc.center = nb.center;
                    bc.size = size;
                }
                n++;
                log.AppendLine($"  {item.name}: 가장 긴 변 {longest * 100f:F0}cm → {target * 100f:F0}cm");
            }
            return n;
        }

        private static string Sanitize(string s)
        {
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Replace(' ', '_');
        }

        // ---------------- 공중에 뜬 것 내려놓기 ----------------

        private static Bounds WorldBounds(Transform t)
        {
            // 꺼져 있어도 메시와 변환으로 계산
            Bounds acc = default; bool any = false;
            foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds lb = mf.sharedMesh.bounds;
                Matrix4x4 m = mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 w = m.MultiplyPoint3x4(c);
                    if (!any) { acc = new Bounds(w, Vector3.zero); any = true; } else acc.Encapsulate(w);
                }
            }
            return any ? acc : new Bounds(t.position, Vector3.zero);
        }

        private static int DropToSurfaces(Scene scene, List<Component> targets, StringBuilder log)
        {
            if (targets.Count == 0) return 0;
            var targetSet = new HashSet<Transform>(targets.Select(c => c.transform));
            var area = new List<Bounds>();
            foreach (Component c in targets) { Bounds b = WorldBounds(c.transform); b.Expand(new Vector3(1f, 3f, 1f)); area.Add(b); }

            // 근처의 보이는 모양(선반·책상·탁자·바닥 등)에 잠깐 충돌을 붙임
            var temp = new List<MeshCollider>();
            foreach (MeshRenderer r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(false)))
            {
                if (!r.enabled || !r.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
                if (targetSet.Any(t => r.transform == t || r.transform.IsChildOf(t))) continue;
                if (r.name.Contains("Glass") || r.name.Contains("Void") || r.GetComponentInParent<TestCustomerNPC>() != null) continue;
                Bounds rb = r.bounds;
                if (!area.Any(a => a.Intersects(rb))) continue;
                var mc = r.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                temp.Add(mc);
            }
            Physics.SyncTransforms();
            int n = 0;
            try
            {
                foreach (Component c in targets)
                {
                    Transform t = c.transform;
                    if (targetSet.Any(o => o != t && t.IsChildOf(o))) continue;
                    Bounds b = WorldBounds(t);
                    if (b.size.sqrMagnitude < 1e-8f) continue;
                    // 바닥 몇 점에서 아래로 → 가장 높은 면
                    float surface = float.MinValue;
                    foreach (float u in new[] { -0.35f, 0f, 0.35f })
                        foreach (float w in new[] { -0.35f, 0f, 0.35f })
                        {
                            Vector3 o = new(b.center.x + u * b.size.x, b.min.y + 0.15f, b.center.z + w * b.size.z);
                            foreach (RaycastHit h in Physics.RaycastAll(o, Vector3.down, 2f, ~0, QueryTriggerInteraction.Ignore))
                            {
                                bool ok = h.collider is MeshCollider mc && temp.Contains(mc) || h.collider.name.Contains("Floor");
                                if (ok && h.point.y > surface) surface = h.point.y;
                            }
                        }
                    if (surface == float.MinValue) continue;
                    float delta = surface + 0.002f - b.min.y;
                    if (Mathf.Abs(delta) < 0.004f || delta > 0.12f) continue;   // 이미 맞음 / 크게 파묻힌 건 손대지 않음
                    Undo.RecordObject(t, "Interactable Fit");
                    t.position += new Vector3(0f, delta, 0f);
                    n++;
                    log.AppendLine($"  {t.name}: {(delta < 0 ? "떠 있던" : "파묻힌")} {Mathf.Abs(delta) * 100f:F1}cm → 면 위로");
                }
            }
            finally
            {
                foreach (MeshCollider mc in temp) if (mc != null) Object.DestroyImmediate(mc);
                Physics.SyncTransforms();
            }
            return n;
        }
    }
}
