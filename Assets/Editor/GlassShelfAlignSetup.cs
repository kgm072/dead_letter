using System.Collections.Generic;
using System.Linq;
using System.Text;
using DeadLetter.Interaction;
using DeadLetter.Mail;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using TriGrid = DeadLetter.EditorTools.BoxMonitorGlassSetup.TriGrid;
using Tri = DeadLetter.EditorTools.BoxMonitorGlassSetup.Tri;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// v71 (한 번만 실행)
    ///  1) 창구 유리벽: 기존 것을 지우고 새로 만듦. 조명과 상관없이 항상 보이는 투명 재질 + 비스듬한 빛 반사 무늬.
    ///     몸은 막고(Default 층), 바라보고 상호작용은 통과.
    ///  2) 창고 빈 박스: 바닥이 아니라 창고 선반(칭고)의 판과 판 사이에 나란히 놓음 (칸 높이에 맞게 크기 조절)
    ///  3) 작업실 상자: 컨베이어 벨트가 돌아간 각도와 같은 각도로 돌림 (겹치면 살짝 옆으로)
    /// </summary>
    public static class GlassShelfAlignSetup
    {
        public const string Marker = "Glass, Shelf Boxes & Align (v71)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string GlassName = "Counter Glass Wall";
        private const string GlassMatPath = "Assets/Art/Materials/CounterGlass_Unlit.mat";
        private const string GlassTexPath = "Assets/Art/Textures/CounterGlass_Streaks.png";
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
            foreach ((string label, System.Func<string> f) in new (string, System.Func<string>)[]
                     {
                         ("유리벽", () => BuildGlass(scene, log)),
                         ("창고 선반 박스", () => ShelfBoxes(scene, log)),
                         ("작업실 상자 각도", () => AlignWorkshopBoxes(scene, log)),
                     })
            {
                try { results.Add(f()); }
                catch (System.Exception e) { Debug.LogException(e); results.Add($"{label} 실패: {e.Message}"); log.AppendLine($"  {label} 오류: {e}"); }
            }

            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            string summary = string.Join(", ", results);
            Debug.Log("[GlassShelfAlign] " + summary + "\n" + log);
            return summary;
        }

        private static List<Transform> All(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();

        // =====================================================================
        // 1) 유리벽
        // =====================================================================

        private static string BuildGlass(Scene scene, StringBuilder log)
        {
            List<Transform> all = All(scene);
            int removed = 0;
            foreach (Transform t in all.Where(x => x != null && x.name == GlassName).ToList())
            {
                if (t == null) continue;
                Undo.DestroyObjectImmediate(t.gameObject);
                removed++;
            }

            MeshRenderer desk = all.Select(t => t != null ? t.GetComponent<MeshRenderer>() : null)
                .FirstOrDefault(r => r != null && r.enabled && r.gameObject.activeInHierarchy &&
                                     r.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null && mf.sharedMesh.name.Contains("창구-책상"));
            if (desk == null) return "창구 책상을 찾지 못해 유리벽을 만들지 못함";
            Bounds d = desk.bounds;

            Transform wait = all.FirstOrDefault(t => t != null && t.name == "Counter Waiting Point");
            Transform ext = all.FirstOrDefault(t => t != null && t.name == "Counter Exterior Door Pivot");
            Transform customerSide = wait != null ? wait : ext;
            if (customerSide == null) return "손님 자리를 찾지 못해 유리벽을 만들지 못함";
            Vector3 to = customerSide.position - d.center; to.y = 0f;
            bool alongX = Mathf.Abs(to.x) > Mathf.Abs(to.z);
            float sign = alongX ? Mathf.Sign(to.x) : Mathf.Sign(to.z);
            Vector3 axis = alongX ? new Vector3(sign, 0f, 0f) : new Vector3(0f, 0f, sign);

            // 유리 위치: 책상 손님 쪽 끝 바로 앞. 단, 손님 서는 자리보다 30cm 이상 앞(직원 쪽)
            float deskEdge = (alongX ? (sign > 0 ? d.max.x : d.min.x) : (sign > 0 ? d.max.z : d.min.z)) + sign * 0.03f;
            float plane = deskEdge;
            if (wait != null)
            {
                float w = alongX ? wait.position.x : wait.position.z;
                if (sign * (w - plane) < 0.3f) plane = w - sign * 0.3f;
            }

            // 방 크기
            Bounds room = new(d.center, d.size + new Vector3(6f, 2f, 6f));
            Transform roomT = all.FirstOrDefault(t => t != null && t.name == "창구" && t.TryGetComponent(out Renderer rr) &&
                                                      rr.bounds.Contains(new Vector3(d.center.x, rr.bounds.center.y, d.center.z)));
            if (roomT != null) room = roomT.GetComponent<Renderer>().bounds;
            float sMin = (alongX ? room.min.z : room.min.x) + 0.02f;
            float sMax = (alongX ? room.max.z : room.max.x) - 0.02f;
            float floorY = d.min.y;
            float topY = room.max.y - 0.03f;
            if (topY - floorY < 2.2f || topY - floorY > 6f) topY = floorY + 3f;
            float width = sMax - sMin, height = topY - floorY;
            Vector3 center = alongX ? new Vector3(plane, (floorY + topY) * 0.5f, (sMin + sMax) * 0.5f)
                                    : new Vector3((sMin + sMax) * 0.5f, (floorY + topY) * 0.5f, plane);

            var rootGo = new GameObject(GlassName) { layer = 0 };
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            rootGo.transform.SetPositionAndRotation(center, Quaternion.LookRotation(axis, Vector3.up));
            var box = rootGo.AddComponent<BoxCollider>();   // 몸은 막음
            box.size = new Vector3(width, height, 0.12f);
            rootGo.AddComponent<GlassInteractionPassthrough>();   // 바라보고 상호작용은 통과

            GameObject pane = GameObject.CreatePrimitive(PrimitiveType.Quad);
            pane.name = "Glass Pane";
            Object.DestroyImmediate(pane.GetComponent<Collider>());
            pane.layer = 0;
            pane.transform.SetParent(rootGo.transform, false);
            pane.transform.localScale = new Vector3(width, height, 1f);
            MeshRenderer pr = pane.GetComponent<MeshRenderer>();
            pr.sharedMaterial = GlassMaterial(width, height);
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            Undo.RegisterCreatedObjectUndo(rootGo, "Counter Glass");

            log.AppendLine($"  유리벽: 기존 {removed}개 지우고 새로 만듦 — 가운데 ({center.x:F2}, {center.y:F2}, {center.z:F2}), " +
                           $"폭 {width:F2}m, 높이 {height:F2}m, 손님 쪽 {axis}, 책상 끝 {deskEdge:F2} / 유리 {plane:F2}");
            return "유리벽 새로 만듦";
        }

        private static Material GlassMaterial(float width, float height)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Transparent");
            var m = AssetDatabase.LoadAssetAtPath<Material>(GlassMatPath);
            if (m == null)
            {
                m = new Material(sh);
                AssetDatabase.CreateAsset(m, GlassMatPath);
            }
            m.shader = sh;
            // 텍스쳐: 반투명 + 빛 반사 줄
            AssetDatabase.ImportAsset(GlassTexPath);
            if (AssetImporter.GetAtPath(GlassTexPath) is TextureImporter ti)
            {
                bool changed = false;
                if (!ti.alphaIsTransparency) { ti.alphaIsTransparency = true; changed = true; }
                if (ti.wrapMode != TextureWrapMode.Clamp) { ti.wrapMode = TextureWrapMode.Clamp; changed = true; }
                if (ti.mipmapEnabled) { ti.mipmapEnabled = false; changed = true; }
                if (changed) ti.SaveAndReimport();
            }
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(GlassTexPath);
            if (tex != null)
            {
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            }
            Color tint = new(1f, 1f, 1f, 1f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            if (m.HasProperty("_Color")) m.SetColor("_Color", tint);

            // URP 투명 설정
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);   // 양면
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHATEST_ON");
            m.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(m);
            return m;
        }

        // =====================================================================
        // 공통: 장애물 삼각형
        // =====================================================================

        private static TriGrid BuildGrid(IEnumerable<MeshRenderer> renderers, Bounds region, System.Func<MeshRenderer, bool> skip)
        {
            var grid = new TriGrid();
            foreach (MeshRenderer r in renderers)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || skip(r)) continue;
                if (!r.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
                if (!region.Intersects(r.bounds)) continue;
                if (!BoxMonitorGlassSetup.TryVertices(mf.sharedMesh, out Vector3[] v, out int[] t)) continue;
                Matrix4x4 m = r.transform.localToWorldMatrix;
                var w = new Vector3[v.Length];
                for (int i = 0; i < v.Length; i++) w[i] = m.MultiplyPoint3x4(v[i]);
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    Vector3 a = w[t[i]], b = w[t[i + 1]], c = w[t[i + 2]];
                    Vector3 n = Vector3.Cross(b - a, c - a);
                    if (n.sqrMagnitude < 1e-14f) continue;
                    Vector3 mn = Vector3.Min(a, Vector3.Min(b, c)), mx = Vector3.Max(a, Vector3.Max(b, c));
                    if (!region.Intersects(new Bounds((mn + mx) * 0.5f, mx - mn))) continue;
                    float ny = Mathf.Abs(n.normalized.y);
                    grid.Tris.Add(new Tri { A = a, B = b, C = c, Min = mn, Max = mx, Horizontal = ny >= 0.5f, WallLike = ny < 0.3f && mx.y - mn.y > 1.6f });
                }
            }
            grid.Build();
            return grid;
        }

        private static List<MeshRenderer> VisibleRenderers(List<Transform> all) =>
            all.Where(t => t != null).Select(t => t.GetComponent<MeshRenderer>())
               .Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy).ToList();

        private static bool IsCustomerOrGlass(MeshRenderer r) =>
            r.GetComponentInParent<TestCustomerNPC>(true) != null ||
            r.transform.GetComponentsInParent<Transform>(true).Any(p => p.name == GlassName);

        // =====================================================================
        // 2) 창고 빈 박스 → 선반 칸 사이
        // =====================================================================

        internal static string ShelfBoxes(Scene scene, StringBuilder log)
        {
            List<Transform> all = All(scene);
            List<MeshRenderer> visible = VisibleRenderers(all);
            List<MeshRenderer> shelves = visible.Where(r => SceneNameUtil.HasAny(r, "칭고", "선반") && !SceneNameUtil.IsGraybox(r.transform)).ToList();
            if (shelves.Count == 0) return "창고 선반 모델(칭고)을 찾지 못함";
            List<Day2EmptyBox> boxes = Object.FindObjectsByType<Day2EmptyBox>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .OrderBy(b => b.name).ToList();
            if (boxes.Count == 0) return "빈 박스 없음";

            Bounds shelfB = shelves[0].bounds; foreach (MeshRenderer r in shelves) shelfB.Encapsulate(r.bounds);
            Bounds region = shelfB; region.Expand(new Vector3(2f, 2f, 2f));
            var boxRoots = boxes.Select(b => b.transform).ToList();
            TriGrid shelfGrid = BuildGrid(shelves, region, r => false);
            TriGrid grid = BuildGrid(visible, region, r => IsCustomerOrGlass(r) || boxRoots.Any(b => r.transform.IsChildOf(b)));
            // 그레이박스 시절 가구가 선반과 겹쳐 자리가 없을 때를 위한 두 번째 시도용 (그레이박스 모형 제외)
            TriGrid gridNoGraybox = BuildGrid(visible, region, r => IsCustomerOrGlass(r) || boxRoots.Any(b => r.transform.IsChildOf(b)) ||
                                                                     SceneNameUtil.IsGraybox(r.transform));
            log.AppendLine($"  창고 선반 {shelves.Count}개, 경계 {shelfB.min} ~ {shelfB.max}");

            // 선반 판 높이 (위를 보는 판 면)
            float floorY = shelfB.min.y;
            var levels = new List<(float h, Bounds area)>();
            foreach (Tri t in shelfGrid.Tris)
            {
                if (!t.Horizontal) continue;
                if (t.Max.y - t.Min.y > 0.01f) continue;
                float h = (t.Min.y + t.Max.y) * 0.5f;
                if (h < floorY + 0.03f || h > floorY + 2.0f) continue;
                Bounds tb = new((t.Min + t.Max) * 0.5f, t.Max - t.Min);
                int idx = levels.FindIndex(l => Mathf.Abs(l.h - h) < 0.02f);
                if (idx < 0) levels.Add((h, tb));
                else { Bounds a = levels[idx].area; a.Encapsulate(tb); levels[idx] = (levels[idx].h, a); }
            }
            levels = levels.OrderBy(l => l.h).ToList();
            log.AppendLine("  선반 판 높이: " + string.Join(", ", levels.Select(l => l.h.ToString("F2"))));
            if (levels.Count == 0) return "선반 판을 찾지 못함";

            var placed = new List<Bounds>();
            int moved = 0;
            foreach (Day2EmptyBox eb in boxes)
            {
                Transform root = eb.transform;
                if (!BoxMonitorGlassSetup.MeshBounds(root, out Bounds b)) continue;
                bool ok = TryShelfSpot(shelfGrid, grid, placed, levels, b.size, out Vector3 bottomCenter, out bool rotate, out float k);
                if (!ok)
                {
                    ok = TryShelfSpot(shelfGrid, gridNoGraybox, placed, levels, b.size, out bottomCenter, out rotate, out k);
                    if (ok) log.AppendLine($"  {root.name}: 그레이박스 모형이 선반과 겹쳐 있어 그것은 무시하고 놓음");
                }
                if (!ok)
                {
                    log.AppendLine($"  {root.name}: 선반 사이에 들어갈 자리를 찾지 못해 그대로");
                    placed.Add(b);
                    continue;
                }
                Undo.RecordObject(root, "Shelf Box");
                Vector3 pivot = new(b.center.x, b.min.y, b.center.z);
                if (rotate) root.RotateAround(pivot, Vector3.up, 90f);
                root.position = pivot + (root.position - pivot) * k;
                root.localScale *= k;
                BoxMonitorGlassSetup.MeshBounds(root, out Bounds nb);
                root.position += bottomCenter - new Vector3(nb.center.x, nb.min.y, nb.center.z);
                BoxMonitorGlassSetup.MeshBounds(root, out nb);
                placed.Add(nb);
                moved++;
                log.AppendLine($"  {root.name}: 선반 판 높이 {bottomCenter.y:F2}m 칸에 놓음, 크기 {k:F2}배{(rotate ? ", 90° 돌림" : "")}");
            }
            return $"창고 빈 박스 {moved}개 선반 칸에 놓음";
        }

        private static bool TryShelfSpot(TriGrid shelfGrid, TriGrid grid, List<Bounds> placed, List<(float h, Bounds area)> levels,
                                         Vector3 size, out Vector3 bottomCenter, out bool rotate, out float k)
        {
            bottomCenter = Vector3.zero; rotate = false; k = 1f;
            const float step = 0.05f;
            foreach ((float h, Bounds area) in levels)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    Vector3 sz = pass == 0 ? size : new Vector3(size.z, size.y, size.x);
                    for (float x = area.min.x + 0.02f; x <= area.max.x - 0.02f; x += step)
                        for (float z = area.min.z + 0.02f; z <= area.max.z - 0.02f; z += step)
                        {
                            // 바로 위 판(천장)까지의 높이
                            float ceil = float.MaxValue;
                            foreach (int i in shelfGrid.Query(new Vector3(x - 0.001f, h + 0.03f, z - 0.001f), new Vector3(x + 0.001f, h + 1.5f, z + 0.001f)))
                            {
                                Tri t = shelfGrid.Tris[i];
                                if (!t.Horizontal) continue;
                                if (BoxMonitorGlassSetup.HeightAt(t, x, z, out float hh) && hh > h + 0.03f && hh < ceil) ceil = hh;
                            }
                            if (ceil == float.MaxValue) continue;   // 위에 판이 없음 → '사이'가 아님
                            float kGap = Mathf.Min(1f, (ceil - h - 0.04f) / Mathf.Max(0.01f, sz.y));
                            if (kGap < 0.3f) continue;
                            foreach (float kk in new[] { kGap, kGap * 0.85f, kGap * 0.7f, kGap * 0.55f })
                            {
                                if (kk < 0.3f) break;
                                Vector3 s = sz * kk;
                                Bounds cand = new(new Vector3(x, h + 0.004f + s.y * 0.5f, z), s);
                                if (cand.min.x < area.min.x - 0.05f || cand.max.x > area.max.x + 0.05f ||
                                    cand.min.z < area.min.z - 0.05f || cand.max.z > area.max.z + 0.05f) continue;
                                if (!BoxMonitorGlassSetup.Supported(grid, cand, h, 0.02f)) continue;
                                if (BoxMonitorGlassSetup.Hits(grid, placed, cand, 0.005f)) continue;
                                bottomCenter = new Vector3(x, h + 0.004f, z);
                                rotate = pass == 1;
                                k = kk;
                                return true;
                            }
                        }
                }
            }
            return false;
        }

        // =====================================================================
        // 3) 작업실 상자 각도 = 컨베이어 각도
        // =====================================================================

        /// <summary>위·아래를 보는 면의 긴 모서리 방향으로 본 각도 (0~90도, 90도마다 같은 방향)</summary>
        private static bool DominantAngle(IEnumerable<MeshRenderer> renderers, out float angle)
        {
            var hist = new float[90];
            foreach (MeshRenderer r in renderers)
            {
                if (r == null || !r.TryGetComponent(out MeshFilter mf) || !BoxMonitorGlassSetup.TryVertices(mf.sharedMesh, out Vector3[] v, out int[] t)) continue;
                Matrix4x4 m = r.transform.localToWorldMatrix;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    Vector3 a = m.MultiplyPoint3x4(v[t[i]]), b = m.MultiplyPoint3x4(v[t[i + 1]]), c = m.MultiplyPoint3x4(v[t[i + 2]]);
                    Vector3 n = Vector3.Cross(b - a, c - a);
                    if (n.sqrMagnitude < 1e-14f || Mathf.Abs(n.normalized.y) < 0.9f) continue;
                    foreach ((Vector3 p, Vector3 q) in new[] { (a, b), (b, c), (c, a) })
                    {
                        Vector2 e = new(q.x - p.x, q.z - p.z);
                        float len = e.magnitude;
                        if (len < 0.03f) continue;
                        float ang = Mathf.Atan2(e.y, e.x) * Mathf.Rad2Deg;
                        int bin = ((Mathf.RoundToInt(ang) % 90) + 90) % 90;
                        hist[bin] += len;
                    }
                }
            }
            // 이웃 칸까지 합쳐 가장 많은 방향
            int best = -1; float bestV = 0f;
            for (int i = 0; i < 90; i++)
            {
                float s = hist[i] + 0.5f * (hist[(i + 1) % 90] + hist[(i + 89) % 90]);
                if (s > bestV) { bestV = s; best = i; }
            }
            angle = best;
            return best >= 0 && bestV > 0f;
        }

        private static bool IsDecorRoot(Transform t)
        {
            if (!DecorPrefixes.Any(p => t.name.StartsWith(p))) return false;
            if (t.parent != null && DecorPrefixes.Any(p => t.parent.name.StartsWith(p))) return false;
            return t.GetComponentsInChildren<MeshRenderer>(true).Any(r => r.enabled && r.gameObject.activeInHierarchy);
        }

        internal static string AlignWorkshopBoxes(Scene scene, StringBuilder log)
        {
            List<Transform> all = All(scene);
            List<MeshRenderer> visible = VisibleRenderers(all);
            List<MeshRenderer> conveyor = SceneNameUtil.FindConveyors();
            if (conveyor.Count == 0) return "컨베이어 모델을 찾지 못함";
            if (!DominantAngle(conveyor, out float convAngle)) return "컨베이어 각도를 계산하지 못함";
            Bounds cb = conveyor[0].bounds; foreach (MeshRenderer r in conveyor) cb.Encapsulate(r.bounds);
            Bounds room = cb; room.Expand(new Vector3(8f, 3f, 8f));

            // 작업실 상자: 아트 상자, 그레이박스 장식 상자, 포장 박스
            var roots = new List<Transform>();
            foreach (MeshRenderer r in visible)
            {
                if (!SceneNameUtil.Has(r, "상자") || SceneNameUtil.IsGraybox(r.transform)) continue;
                if (r.GetComponentInParent<Day2EmptyBox>() != null || r.GetComponentInParent<Day2WorldItem>() != null || r.GetComponentInParent<Day2PackedBox>() != null) continue;
                if (r.bounds.size.x > 2f || r.bounds.size.z > 2f) continue;
                roots.Add(r.transform);
            }
            roots.AddRange(all.Where(t => t != null && t.gameObject.activeInHierarchy && IsDecorRoot(t)));
            roots.AddRange(Object.FindObjectsByType<Day2PackedBox>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(p => p.transform));
            roots = roots.Distinct().Where(t => BoxMonitorGlassSetup.MeshBounds(t, out Bounds b) &&
                                                room.Contains(b.center) && Mathf.Abs(b.min.y - cb.min.y) < 2.5f).ToList();
            if (roots.Count == 0) return "작업실 상자 없음";

            TriGrid grid = BuildGrid(visible, room, r => IsCustomerOrGlass(r) || roots.Any(b => r.transform.IsChildOf(b)));
            var placed = new List<Bounds>();
            int rotated = 0;
            foreach (Transform t in roots)
            {
                List<MeshRenderer> own = t.GetComponentsInChildren<MeshRenderer>(false).ToList();
                if (!DominantAngle(own, out float boxAngle)) continue;
                float delta = convAngle - boxAngle;
                delta = ((delta + 45f) % 90f + 90f) % 90f - 45f;
                BoxMonitorGlassSetup.MeshBounds(t, out Bounds before);
                if (Mathf.Abs(delta) > 0.5f)
                {
                    Undo.RecordObject(t, "Align Box");
                    // atan2(z,x) 각도가 delta 만큼 늘려면 Y축으로 -delta 만큼 돌림
                    t.RotateAround(before.center, Vector3.up, -delta);
                }
                BoxMonitorGlassSetup.MeshBounds(t, out Bounds nb);
                // 돌려서 겹치면 같은 높이에서 살짝 옆으로
                if (BoxMonitorGlassSetup.Hits(grid, placed, nb, 0.008f))
                {
                    bool found = false;
                    for (float rad = 0.03f; rad <= 0.8f && !found; rad += 0.03f)
                        for (int a = 0; a < 24 && !found; a++)
                        {
                            float ang = a * Mathf.PI / 12f;
                            Vector3 off = new(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);
                            Bounds c = nb; c.center += off;
                            if (!BoxMonitorGlassSetup.Supported(grid, c, nb.min.y, 0.03f) || BoxMonitorGlassSetup.Hits(grid, placed, c, 0.008f)) continue;
                            Undo.RecordObject(t, "Align Box");
                            t.position += off;
                            nb = c;
                            found = true;
                        }
                    if (!found) log.AppendLine($"  {t.name}: 돌린 뒤 겹치지 않는 자리를 못 찾음 (돌리기만 함)");
                }
                placed.Add(nb);
                if (Mathf.Abs(delta) > 0.5f) rotated++;
                log.AppendLine($"  {t.name}: {delta:F1}° 돌려 컨베이어 각도({convAngle:F0}°)에 맞춤");
            }
            return $"작업실 상자 {rotated}개 컨베이어 각도로 돌림";
        }
    }
}
