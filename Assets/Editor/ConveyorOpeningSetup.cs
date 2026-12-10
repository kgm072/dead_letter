using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// (v129) QA-03: 컨베이어 벨트 끝이 벽에 그냥 붙어 있어서 물품이 드나드는 설비처럼 안 보임
    ///  → 벨트 끝이 벽에 닿는 곳마다 벽에 검은 입출구(구멍처럼 보이는 검은 판)를 붙임.
    ///  - 컨베이어 모델(이름에 '컨베이어'/'콘베이어')의 꼭짓점으로 벨트 윗면 높이와 양 끝 폭을 잼
    ///  - 끝에서 벽 쪽으로 광선을 쏴서 벽이 60cm 안에 있을 때만 붙임
    ///  - 입출구: 벨트 폭보다 조금 넓게, 벨트 윗면 조금 아래부터 55cm 높이, 벽에서 1cm 띄움
    /// 씬 맨 위에 "Conveyor Openings (v129)" 가 생기고 그 아래에 검은 판이 들어감 (지우면 원래대로)
    /// </summary>
    public static class ConveyorOpeningSetup
    {
        public const string Marker = "Conveyor Openings (v135)";
        private const string OldMarker = "Conveyor Openings (v129)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string MatPath = "Assets/Art/Materials/ConveyorOpening_Black.mat";

        [MenuItem("Tools/Dead Letter/Map/컨베이어 입출구 (검은 구멍) 붙이기")]
        private static void Menu()
        {
            EditorUtility.DisplayDialog("컨베이어 입출구", Run(), "확인");
        }

        public static string Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == Marker)) return "이미 적용되어 있습니다.";
            // (v135) 예전(v129) 결과물은 지우고 다시 만듦
            foreach (GameObject g in scene.GetRootGameObjects())
                if (g.name == OldMarker) Object.DestroyImmediate(g);

            var belts = new List<MeshFilter>();
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    if (!IsConveyor(mf.name) && !IsConveyor(mf.sharedMesh.name) && !(mf.transform.parent != null && IsConveyor(mf.transform.parent.name))) continue;
                    if (IsGraybox(mf.transform)) continue;
                    var rr = mf.GetComponent<Renderer>();
                    if (rr == null || !rr.enabled || !mf.gameObject.activeInHierarchy) continue;
                    if (Mathf.Max(rr.bounds.size.x, rr.bounds.size.z) > 8f) continue;
                    belts.Add(mf);
                }
            if (belts.Count == 0) return "컨베이어 모델을 찾지 못했습니다 (이름에 '컨베이어/Conveyor'가 들어간 모델).";
            // 컨베이어 발송 단말기 근처(6m) 조각만 (다른 곳의 같은 이름 소품 제외)
            var term = Object.FindAnyObjectByType<DeadLetter.Mail.Day2ConveyorTerminal>(FindObjectsInactive.Include);
            if (term != null)
            {
                var near = belts.Where(mf => Vector3.Distance(mf.GetComponent<Renderer>().bounds.ClosestPoint(term.transform.position), term.transform.position) < 6f).ToList();
                if (near.Count > 0) belts = near;
            }

            // 꼭짓점 (월드 좌표)
            var pts = new List<Vector3>();
            foreach (MeshFilter mf in belts)
            {
                Vector3[] v;
                try { v = mf.sharedMesh.vertices; } catch { continue; }
                Matrix4x4 l2w = mf.transform.localToWorldMatrix;
                foreach (Vector3 p in v) pts.Add(l2w.MultiplyPoint3x4(p));
            }
            if (pts.Count < 8) return "컨베이어 모델의 꼭짓점을 읽지 못했습니다.";

            var b = new Bounds(pts[0], Vector3.zero);
            foreach (Vector3 p in pts) b.Encapsulate(p);
            float topY = b.max.y;
            float upper = b.min.y + b.size.y * 0.6f;                  // 윗부분(벨트·가장자리 턱)만 봄

            Physics.SyncTransforms();
            Material mat = BlackMaterial();
            var rootGo = new GameObject(Marker);
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            var log = new StringBuilder();
            int made = 0;

            Vector3[] dirs = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            foreach (Vector3 dir in dirs)
            {
                Vector3 side = Vector3.Cross(Vector3.up, dir).normalized;
                float face = Vector3.Dot(b.max, dir) > Vector3.Dot(b.min, dir) ? Vector3.Dot(b.max, dir) : Vector3.Dot(b.min, dir);
                // 이 면에 닿아 있는 윗부분 꼭짓점들 → 벨트 끝의 폭
                float l0 = float.MaxValue, l1 = float.MinValue; int cnt = 0;
                foreach (Vector3 p in pts)
                {
                    if (p.y < upper) continue;
                    if (face - Vector3.Dot(p, dir) > 0.08f) continue;
                    float l = Vector3.Dot(p, side);
                    l0 = Mathf.Min(l0, l); l1 = Mathf.Max(l1, l); cnt++;
                }
                if (cnt < 4) continue;
                float width = l1 - l0;
                if (width < 0.3f || width > 1.8f)
                {
                    log.AppendLine($"  {Dir(dir)} 면: 폭 {width:0.00}m → 벨트 끝이 아니라 옆면으로 보고 건너뜀");
                    continue;
                }
                // 벽이 바로 앞에 있는지 (여러 높이에서, 1m 안, 컨베이어 자신은 무시)
                float lm = (l0 + l1) * 0.5f;
                bool found = false; RaycastHit hit = default;
                foreach (float hy in new[] { topY + 0.2f, topY - 0.05f, topY + 0.5f, (b.min.y + topY) * 0.5f })
                {
                    Vector3 start = dir * (face - 0.3f) + side * lm;
                    start.y = hy;
                    foreach (RaycastHit hh in Physics.RaycastAll(start, dir, 1.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                    {
                        if (belts.Any(mf => hh.collider.transform == mf.transform || hh.collider.transform.IsChildOf(mf.transform) || mf.transform.IsChildOf(hh.collider.transform))) continue;
                        if (Mathf.Abs(Vector3.Dot(hh.normal, dir)) < 0.7f) continue;   // 벽처럼 마주 보는 면만
                        hit = hh; found = true; break;
                    }
                    if (found) break;
                }
                Vector3 wallPoint;
                if (found) wallPoint = hit.point;
                else
                {
                    // 벽 판정을 못 찾으면 벨트 끝 바로 바깥(1cm)에 붙임
                    wallPoint = dir * (face + 0.01f) + side * lm;
                    log.AppendLine($"  {Dir(dir)} 끝: 벽 충돌을 못 찾아 벨트 끝에 바로 붙임");
                }
                if (found && hit.distance > 1.0f)
                {
                    log.AppendLine($"  {Dir(dir)} 끝: 벽이 70cm보다 멀어 건너뜀");
                    continue;
                }
                float w = width + 0.12f, h = 0.55f;
                float bottom = topY - 0.1f;
                var q = GameObject.CreatePrimitive(PrimitiveType.Cube);   // (v135) 얇은 상자: 어느 쪽에서 봐도 보이게
                q.name = $"Conveyor Opening ({Dir(dir)})";
                Object.DestroyImmediate(q.GetComponent<Collider>());
                q.transform.SetParent(rootGo.transform, false);
                Vector3 c = wallPoint - dir * 0.015f;
                c.y = bottom + h * 0.5f;
                q.transform.position = c;
                q.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);   // 앞면이 방 쪽
                q.transform.localScale = new Vector3(w, h, 0.02f);
                var mr = q.GetComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                made++;
                log.AppendLine($"  {Dir(dir)} 끝: 검은 입출구 {w:0.00} x {h:0.00}m, {(found ? $"벽 '{hit.collider.name}'" : "벨트 끝")}");
            }

            if (made == 0)
            {
                Object.DestroyImmediate(rootGo);
                var marker = new GameObject(Marker) { tag = "EditorOnly" };   // 다시 시도하지 않게 표시만
                SceneManager.MoveGameObjectToScene(marker, scene);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            string msg = made > 0 ? $"컨베이어 입출구 {made}곳에 검은 구멍을 붙였습니다." : "벽에 닿은 컨베이어 끝을 찾지 못했습니다.";
            Debug.Log($"[ConveyorOpening v135] {msg} (컨베이어 '{belts[0].name}', 윗면 높이 {topY:0.00})\n{log}");
            return msg;
        }

        private static bool IsConveyor(string n) =>
            n.Contains("콘베이어") || n.Contains("컨베이어") || n.Contains("Conveyor") || n.Contains("conveyor") || n.Contains("Belt");

        private static string Dir(Vector3 d) => d.x > 0.5f ? "+X" : d.x < -0.5f ? "-X" : d.z > 0.5f ? "+Z" : "-Z";

        private static bool IsGraybox(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
                if (p.name.Contains("Graybox")) return true;
            return false;
        }

        private static Material BlackMaterial()
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (m != null) return m;
            Shader sh = Shader.Find("DeadLetter/FlatDark");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            m = new Material(sh) { name = "ConveyorOpening_Black" };
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", Texture2D.whiteTexture);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.black);
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.black);
            if (m.HasProperty("_SelfBrightness")) m.SetFloat("_SelfBrightness", 0f);
            if (!AssetDatabase.IsValidFolder("Assets/Art/Materials"))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Art")) AssetDatabase.CreateFolder("Assets", "Art");
                AssetDatabase.CreateFolder("Assets/Art", "Materials");
            }
            AssetDatabase.CreateAsset(m, MatPath);
            AssetDatabase.SaveAssets();
            return m;
        }
    }
}
