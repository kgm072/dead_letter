using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// v73 — 창구 키보드 줄이기 (확실하게)
    ///  - 씬의 '창구-책상' 모델 전부를 살펴, 모니터 앞의 키보드 덩어리를 모니터와 같은 비율이 되게 제자리에서 줄임
    ///  - 결과를 창(대화상자)으로 바로 보여 주고, Assets/Editor/DeadLetter_Report.txt 에도 남김
    ///  - 메뉴 Tools > DEAD LETTER > 창구 키보드 줄이기 로 언제든 다시 실행 가능
    /// </summary>
    public static class KeyboardForceSetup
    {
        public const string Marker = "Keyboard Force (v73)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string ReportPath = "Assets/Editor/DeadLetter_Report.txt";

        public static string Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == Marker)) return "이미 적용되어 있습니다.";
            string r = Shrink(scene, false);   // 결과 창은 v74(창구·상자 수정 다시 실행)에서 한 번에 보여 줌
            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return r;
        }

        [MenuItem("Tools/DEAD LETTER/창구 키보드 줄이기")]
        public static void RunFromMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            Shrink(scene, true);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static string Shrink(Scene scene, bool showDialog)
        {
            var log = new StringBuilder();
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MeshFilter>(true)).ToList();
            var desks = all.Where(f => f != null && f.sharedMesh != null && f.sharedMesh.name.Contains("창구-책상")).ToList();
            log.AppendLine($"창구-책상 모델 {desks.Count}개");
            int done = 0;
            string summary = "";
            foreach (MeshFilter mf in desks)
            {
                bool active = mf.gameObject.activeInHierarchy && mf.TryGetComponent(out MeshRenderer mr) && mr.enabled;
                log.AppendLine($"- {Path(mf.transform)} / 메시 '{mf.sharedMesh.name}' / 보임 {active} / 크기 {mf.transform.lossyScale}");
                if (!active) continue;
                string res = ShrinkOne(mf, log);
                summary += res + "\n";
                if (res.StartsWith("키보드")) done++;
            }
            if (desks.Count == 0) summary = "창구 책상 모델(창구-책상)을 씬에서 찾지 못했습니다.";

            try { File.WriteAllText(ReportPath, log.ToString()); AssetDatabase.ImportAsset(ReportPath); } catch { }
            Debug.Log("[KeyboardForce] " + summary + "\n" + log);
            if (showDialog)
                EditorUtility.DisplayDialog("DEAD LETTER — 창구 키보드", summary.Trim() + "\n\n자세한 내용: Assets/Editor/DeadLetter_Report.txt", "확인");
            return summary.Trim();
        }

        private static string Path(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static string ShrinkOne(MeshFilter mf, StringBuilder log)
        {
            Mesh cur = mf.sharedMesh;
            if (!cur.isReadable)
            {
                string p = AssetDatabase.GetAssetPath(cur);
                if (AssetImporter.GetAtPath(p) is ModelImporter mi) { mi.isReadable = true; mi.SaveAndReimport(); }
                cur = mf.sharedMesh;
            }
            Vector3[] v; int[] tris;
            try { v = cur.vertices; tris = cur.triangles; } catch (System.Exception e) { return "모델을 읽지 못함: " + e.Message; }
            if (v.Length == 0) return "모델이 비어 있음";
            Matrix4x4 l2w = mf.transform.localToWorldMatrix, w2l = mf.transform.worldToLocalMatrix;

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
                if (wb.TryGetValue(g, out Bounds bb)) { bb.Encapsulate(w); wb[g] = bb; } else wb[g] = new Bounds(w, Vector3.zero);
                cnt[g] = cnt.TryGetValue(g, out int cc) ? cc + 1 : 1;
            }
            foreach (var kv in wb.OrderByDescending(x => cnt[x.Key]))
                log.AppendLine($"    덩어리 {cnt[kv.Key]}점 크기 {kv.Value.size.x:F2}x{kv.Value.size.y:F2}x{kv.Value.size.z:F2} 가운데 {kv.Value.center.x:F2},{kv.Value.center.y:F2},{kv.Value.center.z:F2}");
            if (wb.Count < 3) return "책상 모델이 덩어리로 나뉘지 않음";

            int body = cnt.OrderByDescending(kv => kv.Value).First().Key;
            float top = wb[body].max.y;
            // 모니터 = 가장 높이 솟은 덩어리
            var monKv = wb.Where(kv => kv.Key != body).OrderByDescending(kv => kv.Value.max.y).First();
            Bounds mon = monKv.Value;
            float monW = Mathf.Max(mon.size.x, mon.size.z);
            Vector2 mc = new(mon.center.x, mon.center.z);

            // 키보드 = 모니터 근처(1.6m 안), 모니터보다 납작하고, 모니터 폭의 절반 이상인 것 중 바닥 면적 최대
            var kbList = wb.Where(kv => kv.Key != body && kv.Key != monKv.Key)
                .Where(kv => kv.Value.size.y < mon.size.y * 0.7f)
                .Where(kv => (new Vector2(kv.Value.center.x, kv.Value.center.z) - mc).magnitude < 1.6f)
                .Where(kv => Mathf.Max(kv.Value.size.x, kv.Value.size.z) > monW * 0.5f)
                .Where(kv => kv.Value.size.x * kv.Value.size.z < mon.size.x * mon.size.z * 6f)
                .OrderByDescending(kv => kv.Value.size.x * kv.Value.size.z).ToList();
            if (kbList.Count == 0) return "키보드를 찾지 못함 (보고서의 덩어리 목록 확인 필요)";
            Bounds kb = kbList[0].Value;
            var kbSet = new HashSet<int> { kbList[0].Key };
            foreach (var kv in wb)   // 키보드 위 자판 조각
            {
                if (kv.Key == body || kv.Key == monKv.Key || kbSet.Contains(kv.Key)) continue;
                Vector3 c = kv.Value.center;
                if (c.x > kb.min.x && c.x < kb.max.x && c.z > kb.min.z && c.z < kb.max.z && kv.Value.max.y < kb.max.y + 0.05f) kbSet.Add(kv.Key);
            }
            foreach (int g in kbSet) kb.Encapsulate(wb[g]);
            float kbW = Mathf.Max(kb.size.x, kb.size.z);

            // 원래 모델에서 키보드 폭은 모니터 폭의 약 1.23배 → 그 비율이 되도록 줄임
            const float targetRatio = 1.25f;
            float ratio = kbW / Mathf.Max(1e-4f, monW);
            log.AppendLine($"    모니터 폭 {monW:F2}m, 키보드 폭 {kbW:F2}m (비율 {ratio:F2})");
            if (ratio <= targetRatio * 1.08f) return $"키보드 이미 알맞은 크기 (모니터의 {ratio:F2}배)";
            float s = targetRatio / ratio;
            Vector3 pivot = new(kb.center.x, kb.min.y, kb.center.z);
            for (int i = 0; i < v.Length; i++)
            {
                if (!kbSet.Contains(Find(i))) continue;
                Vector3 w = l2w.MultiplyPoint3x4(v[i]);
                v[i] = w2l.MultiplyPoint3x4(pivot + (w - pivot) * s);
            }
            Mesh m = Object.Instantiate(cur);
            m.name = "창구-책상_KB_v73";
            m.vertices = v;
            m.RecalculateBounds();
            const string folder = "Assets/Art/Models/Fitted";
            if (!AssetDatabase.IsValidFolder(folder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Art/Models")) AssetDatabase.CreateFolder("Assets/Art", "Models");
                AssetDatabase.CreateFolder("Assets/Art/Models", "Fitted");
            }
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/CounterDesk_KB_v73.asset");
            AssetDatabase.CreateAsset(m, path);
            Undo.RecordObject(mf, "Keyboard");
            mf.sharedMesh = m;
            if (mf.TryGetComponent(out MeshCollider mcol)) { Undo.RecordObject(mcol, "Keyboard"); mcol.sharedMesh = m; }
            return $"키보드 줄임: 폭 {kbW:F2}m → {kbW * s:F2}m ({s:F2}배, 모니터의 {targetRatio:F2}배)";
        }
    }
}
