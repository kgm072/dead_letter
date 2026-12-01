using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeadLetter.Interaction;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// v74 — 지금까지 '이름으로 못 찾아서' 아무 일도 안 했던 수정들을 다시 실행
    ///  (오브젝트 이름·메시 이름을 둘 다 보고, 그래도 없으면 위치로 찾음)
    ///  1) 창구 모니터·키보드: 제자리에서 같은 비율로 줄임 (원래 크기의 85%)
    ///  2) 신원 조회 모니터 상호작용 범위 넓힘
    ///  3) 컨베이어 위 장식 상자 삭제(끔)
    ///  4) 창고 빈 박스 → 선반 칸 사이
    ///  5) 작업실 상자 → 컨베이어 각도
    ///  끝나면 결과를 창으로 보여 주고 Assets/Editor/DeadLetter_Report.txt 에 남김.
    ///  메뉴 Tools > DEAD LETTER > 창구·상자 수정 다시 실행 으로 언제든 다시 실행 가능(모니터·키보드는 이미 줄었으면 그대로).
    /// </summary>
    public static class CounterRedoSetup
    {
        public const string Marker = "Counter Redo (v75)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string ReportPath = "Assets/Editor/DeadLetter_Report.txt";
        private const float SizeVsOriginal = 0.85f;

        public static string Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == Marker)) return "이미 적용되어 있습니다.";
            string r = DoAll(scene, false);
            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            return r;
        }

        [MenuItem("Tools/DEAD LETTER/창구·상자 수정 다시 실행")]
        public static void RunFromMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            DoAll(scene, true);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
        }

        private static string DoAll(Scene scene, bool showDialog)
        {
            var log = new StringBuilder();
            var lines = new List<string>();
            Bounds? mon = null, kb = null;
            // 진단: 어떤 씬을 고치고 있는지, 빌드에 들어가는 씬이 무엇인지
            log.AppendLine($"고치는 씬: {scene.path} (오브젝트 {scene.GetRootGameObjects().Sum(g => g.GetComponentsInChildren<Transform>(true).Length)}개)");
            log.AppendLine("빌드 설정의 씬: " + string.Join(", ", EditorBuildSettings.scenes.Select(x => (x.enabled ? "" : "(꺼짐)") + x.path)));

            lines.Add(Try("모니터·키보드", () => ShrinkMonitorKeyboard(log, out mon, out kb), log));
            lines.Add(Try("모니터 상호작용 범위", () => CounterFinalFixSetup.WidenIdentityRange(mon, kb, log), log));
            lines.Add(Try("컨베이어 위 상자", () => ConveyorBoxRemoveSetup.RemoveConveyorBoxes(scene, log), log));
            lines.Add(Try("창고 선반 박스", () => GlassShelfAlignSetup.ShelfBoxes(scene, log), log));
            lines.Add(Try("작업실 상자 각도", () => GlassShelfAlignSetup.AlignWorkshopBoxes(scene, log), log));

            string summary = string.Join("\n", lines);
            try { File.WriteAllText(ReportPath, summary + "\n\n" + log); AssetDatabase.ImportAsset(ReportPath); } catch { }
            Debug.Log("[CounterRedo]\n" + summary + "\n" + log);
            if (showDialog) EditorUtility.DisplayDialog("DEAD LETTER — 수정 결과", summary + "\n\n자세한 내용: Assets/Editor/DeadLetter_Report.txt", "확인");
            return summary.Replace("\n", " / ");
        }

        private delegate string Job();

        private static string Try(string label, System.Func<string> f, StringBuilder log)
        {
            try { return $"• {label}: {f()}"; }
            catch (System.Exception e) { log.AppendLine($"{label} 오류: {e}"); Debug.LogException(e); return $"• {label}: 오류 — {e.Message}"; }
        }

        // ---------------- 모니터·키보드 ----------------

        private static string ShrinkMonitorKeyboard(StringBuilder log, out Bounds? newMon, out Bounds? newKb)
        {
            newMon = null; newKb = null;
            MeshRenderer desk = SceneNameUtil.FindCounterDesk();
            if (desk == null) return "창구 책상을 찾지 못함 (이름·위치 둘 다)";
            MeshFilter mf = desk.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return $"창구 책상 '{desk.name}'에 모델이 없음";
            Mesh cur = mf.sharedMesh;
            string assetPath = AssetDatabase.GetAssetPath(cur);
            bool isOriginal = assetPath.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);
            log.AppendLine($"창구 책상: '{desk.name}' 메시 '{cur.name}' ({assetPath}) 원본 모델 {isOriginal}");
            if (!cur.isReadable && AssetImporter.GetAtPath(assetPath) is ModelImporter mi)
            {
                mi.isReadable = true; mi.SaveAndReimport();
                cur = mf.sharedMesh;
            }
            Vector3[] v; int[] tris;
            try { v = cur.vertices; tris = cur.triangles; } catch (System.Exception e) { return "모델을 읽지 못함: " + e.Message; }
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
                log.AppendLine($"  덩어리 {cnt[kv.Key]}점 크기 {kv.Value.size.x:F2}x{kv.Value.size.y:F2}x{kv.Value.size.z:F2} 가운데 {kv.Value.center.x:F2},{kv.Value.center.y:F2},{kv.Value.center.z:F2}");
            if (wb.Count < 3) return $"책상 모델 '{cur.name}'이 덩어리로 나뉘지 않아 모니터를 따로 줄일 수 없음";

            int body = cnt.OrderByDescending(kv => kv.Value).First().Key;
            float top = wb[body].max.y;
            var monKv = wb.Where(kv => kv.Key != body).OrderByDescending(kv => kv.Value.max.y).First();
            var mon = new HashSet<int> { monKv.Key };
            Bounds monB = monKv.Value;
            // 받침·목: 모니터 바로 밑 조각
            Bounds foot = monB; foot.Expand(new Vector3(0.12f, 0f, 0.12f));
            foreach (var kv in wb)
            {
                if (kv.Key == body || mon.Contains(kv.Key)) continue;
                Vector3 c = kv.Value.center;
                if (c.x > foot.min.x && c.x < foot.max.x && c.z > foot.min.z && c.z < foot.max.z && kv.Value.min.y > top - 0.05f && kv.Value.max.y <= monB.max.y)
                    mon.Add(kv.Key);
            }
            foreach (int g in mon) monB.Encapsulate(wb[g]);
            float monW = Mathf.Max(monB.size.x, monB.size.z);
            Vector2 mc = new(monB.center.x, monB.center.z);

            var kbList = wb.Where(kv => kv.Key != body && !mon.Contains(kv.Key))
                .Where(kv => kv.Value.size.y < monB.size.y * 0.7f)
                .Where(kv => (new Vector2(kv.Value.center.x, kv.Value.center.z) - mc).magnitude < 1.6f)
                .Where(kv => Mathf.Max(kv.Value.size.x, kv.Value.size.z) > monW * 0.5f)
                .Where(kv => kv.Value.size.x * kv.Value.size.z < monB.size.x * monB.size.z * 6f)
                .OrderByDescending(kv => kv.Value.size.x * kv.Value.size.z).ToList();
            var kbSet = new HashSet<int>();
            Bounds kbB = default;
            if (kbList.Count > 0)
            {
                kbB = kbList[0].Value; kbSet.Add(kbList[0].Key);
                Bounds area = kbB;
                foreach (var kv in wb)
                {
                    if (kv.Key == body || mon.Contains(kv.Key) || kbSet.Contains(kv.Key)) continue;
                    Vector3 c = kv.Value.center;
                    if (c.x > area.min.x && c.x < area.max.x && c.z > area.min.z && c.z < area.max.z && kv.Value.max.y < area.max.y + 0.05f) kbSet.Add(kv.Key);
                }
                foreach (int g in kbSet) kbB.Encapsulate(wb[g]);
            }

            bool deskScaled = SceneManager.GetActiveScene().GetRootGameObjects().Any(g => g.name.StartsWith("Layout & Desks"));
            float full = (deskScaled ? 1f / 1.3f : 1f) * SizeVsOriginal;
            // 원본 모델이면 둘 다 줄임. 이미 바뀐 모델이면 키보드만 모니터 비율(약 1.25배 폭)에 맞춤
            float monS = isOriginal ? full : 1f;
            float kbS = 1f;
            if (kbSet.Count > 0)
            {
                if (isOriginal) kbS = full;
                else
                {
                    float ratio = Mathf.Max(kbB.size.x, kbB.size.z) / Mathf.Max(1e-4f, monW);
                    if (ratio > 1.35f) kbS = 1.25f / ratio;
                }
            }
            if (monS >= 0.999f && kbS >= 0.999f)
            {
                newMon = monB; if (kbSet.Count > 0) newKb = kbB;
                return kbSet.Count > 0 ? "모니터·키보드 이미 알맞은 크기" : "모니터는 이미 줄어 있고 키보드를 찾지 못함 (보고서 확인)";
            }

            Vector3 monPivot = new(monB.center.x, monB.min.y, monB.center.z);
            Vector3 kbPivot = kbSet.Count > 0 ? new Vector3(kbB.center.x, kbB.min.y, kbB.center.z) : Vector3.zero;
            for (int i = 0; i < v.Length; i++)
            {
                int g = Find(i);
                Vector3 w = l2w.MultiplyPoint3x4(v[i]);
                if (mon.Contains(g)) w = monPivot + (w - monPivot) * monS;
                else if (kbSet.Contains(g)) w = kbPivot + (w - kbPivot) * kbS;
                else continue;
                v[i] = w2l.MultiplyPoint3x4(w);
            }
            Mesh m = Object.Instantiate(cur);
            m.name = cur.name + "_Small_v74";
            m.vertices = v;
            m.RecalculateBounds();
            const string folder = "Assets/Art/Models/Fitted";
            if (!AssetDatabase.IsValidFolder(folder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Art/Models")) AssetDatabase.CreateFolder("Assets/Art", "Models");
                AssetDatabase.CreateFolder("Assets/Art/Models", "Fitted");
            }
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/CounterDesk_Small_v74.asset");
            AssetDatabase.CreateAsset(m, path);
            Undo.RecordObject(mf, "Counter Desk");
            mf.sharedMesh = m;
            if (mf.TryGetComponent(out MeshCollider mcol)) { Undo.RecordObject(mcol, "Counter Desk"); mcol.sharedMesh = m; }

            newMon = new Bounds(monPivot + (monB.center - monPivot) * monS, monB.size * monS);
            if (kbSet.Count > 0) newKb = new Bounds(kbPivot + (kbB.center - kbPivot) * kbS, kbB.size * kbS);
            string kbText = kbSet.Count > 0 ? $"키보드 {kbS:F2}배" : "키보드 못 찾음";
            return $"모니터 {monS:F2}배, {kbText} (제자리에서)";
        }
    }
}
