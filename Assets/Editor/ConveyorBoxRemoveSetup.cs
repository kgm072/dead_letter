using System.Collections.Generic;
using System.Linq;
using System.Text;
using DeadLetter.Interaction;
using DeadLetter.Mail;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using TriGrid = DeadLetter.EditorTools.BoxMonitorGlassSetup.TriGrid;
using Tri = DeadLetter.EditorTools.BoxMonitorGlassSetup.Tri;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// v72 (한 번만 실행)
    ///  - 컨베이어 벨트 위(또는 벨트에 파묻힌) 장식 상자를 삭제(끔)
    ///    대상: 아트 모델 상자(작업실-상자 등), 그레이박스 시절 소포 상자. 게임에 쓰는 박스(빈 박스·포장 박스·물품)는 건드리지 않음
    ///  - 씬에 남아 있던 예전 창구 유리는 지움 (이제 게임이 시작될 때 CounterGlassRuntime 이 새로 만듦)
    /// </summary>
    public static class ConveyorBoxRemoveSetup
    {
        public const string Marker = "Conveyor Box Remove (v72)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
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
            string a, b;
            try { a = RemoveConveyorBoxes(scene, log); } catch (System.Exception e) { Debug.LogException(e); a = "컨베이어 상자 실패: " + e.Message; }
            try { b = RemoveOldGlass(scene, log); } catch (System.Exception e) { Debug.LogException(e); b = "예전 유리 정리 실패: " + e.Message; }

            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"[ConveyorBoxRemove] {a}, {b}\n{log}");
            return a + ", " + b;
        }

        private static List<Transform> All(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();

        private static bool IsConveyor(MeshRenderer r)
        {
            if (r.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null &&
                (mf.sharedMesh.name.Contains("콘베이어") || mf.sharedMesh.name.Contains("컨베이어")))
                return true;
            for (Transform t = r.transform; t != null; t = t.parent)
                if (t.name.Contains("Conveyor") && t.GetComponentInParent<Day2ConveyorTerminal>() == null) return true;
            return false;
        }

        internal static string RemoveConveyorBoxes(Scene scene, StringBuilder log)
        {
            List<Transform> all = All(scene);
            var visible = all.Where(t => t != null).Select(t => t.GetComponent<MeshRenderer>())
                .Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy).ToList();
            List<MeshRenderer> conveyors = SceneNameUtil.FindConveyors();
            conveyors.AddRange(visible.Where(r => SceneNameUtil.IsGraybox(r.transform) && IsConveyor(r)));
            if (conveyors.Count == 0) return "컨베이어 모델 없음";

            var grid = new TriGrid();
            foreach (MeshRenderer r in conveyors)
            {
                if (!r.TryGetComponent(out MeshFilter mf) || !BoxMonitorGlassSetup.TryVertices(mf.sharedMesh, out Vector3[] v, out int[] t)) continue;
                Matrix4x4 m = r.transform.localToWorldMatrix;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    Vector3 p0 = m.MultiplyPoint3x4(v[t[i]]), p1 = m.MultiplyPoint3x4(v[t[i + 1]]), p2 = m.MultiplyPoint3x4(v[t[i + 2]]);
                    Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
                    if (n.sqrMagnitude < 1e-14f || Mathf.Abs(n.normalized.y) < 0.7f) continue;
                    grid.Tris.Add(new Tri { A = p0, B = p1, C = p2, Min = Vector3.Min(p0, Vector3.Min(p1, p2)), Max = Vector3.Max(p0, Vector3.Max(p1, p2)), Horizontal = true });
                }
            }
            grid.Build();

            // 장식 상자 후보
            var roots = new List<Transform>();
            foreach (MeshRenderer r in visible)
            {
                if (!SceneNameUtil.HasAny(r, "상자", "Parcel", "Cardboard", "Box")) continue;
                if (conveyors.Contains(r)) continue;
                if (r.GetComponentInParent<Day2EmptyBox>() != null || r.GetComponentInParent<Day2PackedBox>() != null ||
                    r.GetComponentInParent<Day2WorldItem>() != null || r.GetComponentInParent<MailDropBox>() != null) continue;
                if (r.bounds.size.x > 2f || r.bounds.size.z > 2f) continue;
                roots.Add(r.transform);
            }
            foreach (Transform t in all)
            {
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                if (!DecorPrefixes.Any(p => t.name.StartsWith(p))) continue;
                if (t.parent != null && DecorPrefixes.Any(p => t.parent.name.StartsWith(p))) continue;
                roots.Add(t);
            }
            roots = roots.Distinct().ToList();

            int removed = 0;
            foreach (Transform t in roots)
            {
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                if (!BoxMonitorGlassSetup.MeshBounds(t, out Bounds b)) continue;
                bool onBelt = false;
                foreach (float u in new[] { -0.35f, 0f, 0.35f })
                    foreach (float w in new[] { -0.35f, 0f, 0.35f })
                    {
                        float x = b.center.x + u * b.size.x, z = b.center.z + w * b.size.z;
                        foreach (int i in grid.Query(new Vector3(x - 0.001f, b.min.y - 0.3f, z - 0.001f), new Vector3(x + 0.001f, b.max.y, z + 0.001f)))
                        {
                            if (BoxMonitorGlassSetup.HeightAt(grid.Tris[i], x, z, out float h) && h >= b.min.y - 0.25f && h <= b.max.y)
                            { onBelt = true; break; }
                        }
                        if (onBelt) break;
                    }
                if (!onBelt) continue;
                Undo.RecordObject(t.gameObject, "Remove Conveyor Box");
                t.gameObject.SetActive(false);
                removed++;
                log.AppendLine($"  삭제(끔): {t.name}  ({b.center.x:F2}, {b.min.y:F2}, {b.center.z:F2})");
            }
            return $"컨베이어 위 상자 {removed}개 삭제";
        }

        private static string RemoveOldGlass(Scene scene, StringBuilder log)
        {
            int n = 0;
            foreach (Transform t in All(scene).Where(x => x != null && x.name == "Counter Glass Wall").ToList())
            {
                if (t == null) continue;
                Undo.DestroyObjectImmediate(t.gameObject);
                n++;
            }
            log.AppendLine($"  예전 창구 유리 {n}개 지움 (게임 시작 때 새로 생김)");
            return $"예전 유리 {n}개 정리";
        }
    }
}
