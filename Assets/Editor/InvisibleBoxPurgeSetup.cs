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
    /// v62 보이지 않는 상자·임시 범위 전부 정리 (한 번만 실행)
    ///  1) 보이지 않는 충돌 상자(옛 임시 상자·그레이박스 가구 등) → 전부 삭제
    ///     단, 게임 상호작용이 붙은 것(작업대·포장대·컨베이어 단말·우편함·신원 조회 모니터 등)은 지우면 기능이 사라지므로
    ///     '겹쳐 있는 보이는 모델' 크기에 딱 맞추고, 몸은 통과하게(상호작용만) 바꾼다.
    ///  2) 그 대신 보이는 가구(책상·선반·탁자·컨베이어·소파·냉장고·우편함 등)에 모양 그대로의 충돌을 붙인다
    ///     → 보이는 모양 그대로 부딪히고, 보이지 않는 곳에서 막히지 않음
    ///  벽·바닥·천장·문·유리벽은 그대로 둔다.
    /// </summary>
    public static class InvisibleBoxPurgeSetup
    {
        public const string Marker = "Invisible Box Purge (v62)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        private static readonly Regex Structural = new(
            @"Wall|Floor|Ceiling|Door|Post|Lintel|Hinge|Leaf|Pivot|Approach|Hall|Corridor|Boundary|Threshold|Stair|Ground|Roof|Glass|Void|벽|바닥|천장",
            RegexOptions.IgnoreCase);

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
            IEnumerable<Transform> all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();

            // 보이는 가구 모양 목록 (방 전체·복도 모델 제외)
            var visible = all.Select(t => t.GetComponent<MeshRenderer>())
                .Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy && r.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
                .Where(r => !IsShell(r) && !Excluded(r.transform))
                .ToList();

            // 1) 보이지 않는 충돌
            int deleted = 0, fitted = 0, kept = 0;
            foreach (Collider col in all.SelectMany(t => t.GetComponents<Collider>()).ToList())
            {
                if (col == null || col is CharacterController || col.isTrigger) continue;
                Transform t = col.transform;
                if (Excluded(t) || IsStructural(t)) continue;
                if (t.TryGetComponent(out Renderer own) && own.enabled) continue;          // 자기 모양이 보임
                if (t.GetComponentInParent<HingedDoor>() != null) continue;

                if (HasGameplayScript(t))
                {
                    // 상호작용은 살리고: 겹친 보이는 모델 크기에 맞추고 몸은 통과
                    Bounds cb = col.bounds;
                    MeshRenderer best = null; float bestV = 0f;
                    foreach (MeshRenderer r in visible)
                    {
                        if (r.transform.IsChildOf(t) && r.transform != t) { best = r; bestV = float.MaxValue; break; }   // 자기 자식 모델
                        float v = Overlap(cb, r.bounds);
                        if (v > bestV) { bestV = v; best = r; }
                    }
                    float colV = Mathf.Max(1e-5f, cb.size.x * cb.size.y * cb.size.z);
                    float visV = best != null ? best.bounds.size.x * best.bounds.size.y * best.bounds.size.z : 0f;
                    // 보이는 모델이 상호작용 범위와 비슷한 크기일 때만 맞춤 (책상 전체처럼 훨씬 크면 다른 물건을 가리므로 그대로)
                    if (best != null && col is BoxCollider bc && visV < colV * 3f && visV > colV * 0.25f)
                    {
                        Undo.RecordObject(bc, "Purge");
                        FitBox(bc, best.bounds);
                        fitted++;
                        log.AppendLine($"  맞춤(상호작용 유지, 몸 통과): {Path(t)} → '{best.name}' 크기");
                    }
                    else
                    {
                        kept++;
                        log.AppendLine($"  유지(상호작용, 몸 통과): {Path(t)}");
                    }
                    if (!t.TryGetComponent(out PassThroughForPlayer _)) Undo.AddComponent<PassThroughForPlayer>(t.gameObject);
                }
                else
                {
                    log.AppendLine($"  삭제: {Path(t)}");
                    Undo.DestroyObjectImmediate(col);
                    deleted++;
                }
            }

            // 2) 보이는 가구에 모양 그대로 충돌
            int added = 0;
            foreach (MeshRenderer r in visible)
            {
                if (r.GetComponent<Collider>() != null) continue;
                Bounds b = r.bounds;
                if (b.size.y < 0.15f && Mathf.Max(b.size.x, b.size.z) < 0.5f) continue;   // 작은 소품(종이·펜 등)은 안 붙임
                var mc = Undo.AddComponent<MeshCollider>(r.gameObject);
                mc.sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
                added++;
            }
            log.AppendLine($"  보이는 가구 {added}개에 모양 그대로 충돌 추가");

            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            string summary = $"보이지 않는 상자 {deleted}개 삭제, 상호작용 범위 {fitted}개 모델에 맞춤({kept}개 유지), 가구 {added}개에 실제 모양 충돌";
            Debug.Log("[InvisibleBoxPurge] " + summary + "\n" + log);
            return summary;
        }

        private static bool IsShell(Renderer r)
        {
            if (r.transform.parent != null && r.transform.parent.name.Contains("Final Map Visuals")) return true;   // 방·복도 전체 모델
            if (r.name.Contains("복도")) return true;
            Bounds b = r.bounds;
            return Mathf.Max(b.size.x, b.size.z) > 6f;
        }

        private static bool Excluded(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
            {
                string n = p.name;
                if (n.Contains("Counter Glass Wall") || n.Contains("Horror Events") || n.Contains("Ending")) return true;
                if (p.GetComponent<DeadLetter.Mail.TestCustomerNPC>() != null) return true;
                if (p.GetComponent<DeadLetter.Player.FirstPersonController>() != null) return true;
                if (p.GetComponent<DeadLetter.Mail.Day2WorldItem>() != null) return true;   // 물품은 v61 에서 맞춤
            }
            return false;
        }

        private static bool IsStructural(Transform t) =>
            Structural.IsMatch(t.name) || (t.parent != null && Structural.IsMatch(t.parent.name));

        private static bool HasGameplayScript(Transform t)
        {
            bool Has(Transform x) => x.GetComponents<MonoBehaviour>().Any(mb => mb != null && !(mb is PassThroughForPlayer) &&
                                                                              mb.GetType().Namespace != null && mb.GetType().Namespace.StartsWith("DeadLetter"));
            if (Has(t)) return true;
            Transform p = t.parent;
            return p != null && p.parent != null && Has(p);
        }

        private static float Overlap(Bounds a, Bounds b)
        {
            float x = Mathf.Max(0f, Mathf.Min(a.max.x, b.max.x) - Mathf.Max(a.min.x, b.min.x));
            float y = Mathf.Max(0f, Mathf.Min(a.max.y, b.max.y) - Mathf.Max(a.min.y, b.min.y));
            float z = Mathf.Max(0f, Mathf.Min(a.max.z, b.max.z) - Mathf.Max(a.min.z, b.min.z));
            return x * y * z;
        }

        private static void FitBox(BoxCollider bc, Bounds world)
        {
            world.Expand(0.03f);
            Transform t = bc.transform;
            Vector3 min = Vector3.one * float.MaxValue, max = Vector3.one * float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = world.center + Vector3.Scale(world.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 l = t.InverseTransformPoint(c);
                min = Vector3.Min(min, l); max = Vector3.Max(max, l);
            }
            bc.center = (min + max) * 0.5f;
            bc.size = max - min;
        }

        private static string Path(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
