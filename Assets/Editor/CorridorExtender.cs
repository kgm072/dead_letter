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
    /// 복도 4개(교차점 → 각 방)를 2.5배로 늘린다. 방은 늘어난 만큼 통째로 바깥으로 옮긴다.
    ///
    /// 맵 기준 (현재 레이아웃):
    ///   교차점 안쪽 벽 = ±1.8m, 복도 끝(방 벽) = ±7m → 복도 길이 5.2m
    ///   늘린 뒤: 복도 길이 13m → 방 벽 = ±14.8m, 방은 7.8m 이동
    ///   비밀의 방은 북쪽 복도 서쪽 벽의 문을 따라 이동 (문 폭은 그대로 유지)
    ///
    /// 처리 방식:
    ///   - 방/교차점/비밀의 방 안의 물체: 통째로 이동 (모양 그대로)
    ///   - 복도 바닥/천장/벽(그레이박스 박스): 길이만 늘림
    ///   - 복도 최종 맵 메시(교차점을 지나는 메시): 정점을 늘려 새 메시로 저장
    ///   - 복도 중간에 천장 등 + 조명 추가
    /// 실행 전에 씬을 Assets/_Backups 에 백업한다. 한 번만 적용된다 (표시 오브젝트로 확인).
    /// </summary>
    public static class CorridorExtender
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string BackupFolder = "Assets/_Backups";
        private const string MeshFolder = "Assets/Art/Models/CorridorExtended";
        public const string MarkerName = "Corridor Extension Applied (User Map v2)";
        private const string OldMarkerName = "Corridor Extension Applied (x2.5)"; // 예전(균일 7.8m) 버전

        private const float Hub = 1.8f;          // 교차점 안쪽 벽
        private const float R = 2.05f;           // 이 안쪽(벽 두께 포함)은 그대로
        private const float ArmEnd = 7.0f;       // 현재 복도 끝 = 방 벽
        // 방 이동 거리 = 사용자가 3ds Max 에서 늘린 맵(DeadLetter_FinalMap.fbx 새 버전)의 방 위치와 같게
        //   창고(동 +X) 3329.4, 탕비실(서 -X) 2755.9, 작업실+비밀의방(북 +Z) 2937.7, 창구(남 -Z) 3439.5 (FBX 단위)
        //   FBX 1 단위 = 0.002377m (기존 문 간격 14m 로 맞춤)
        private const float DEast = 7.91f;
        private const float DWest = 6.55f;
        private const float DNorth = 6.98f;
        private const float DSouth = 8.18f;
        private static readonly Vector2 HiddenDoor = new(4.52f, 6.65f); // 북쪽 복도 비밀의 방 문 구간(z)

        // 추가로 더 늘리기 (2차): 각 복도 끝을 이만큼 더 바깥으로
        public const string ExtraMarkerName = "Corridor Extension Extra (+5m)";
        private const float ExtraLength = 5f;

        // ---- 이번에 적용하는 늘리기 값 (1차: 원래 맵 기준, 2차: 1차가 끝난 맵 기준) ----
        private static float armE = ArmEnd, armW = ArmEnd, armN = ArmEnd, armS = ArmEnd; // 지금 복도 끝(방 벽)
        private static float passE = DEast, passW = DWest, passN = DNorth, passS = DSouth; // 이번에 옮길 거리
        private static float hiddenOffset;  // 비밀의 방이 이미 북쪽으로 옮겨진 거리

        private static void UseFirstPass()
        {
            armE = armW = armN = armS = ArmEnd;
            passE = DEast; passW = DWest; passN = DNorth; passS = DSouth;
            hiddenOffset = 0f;
        }

        private static void UseExtraPass()
        {
            armE = ArmEnd + DEast; armW = ArmEnd + DWest; armN = ArmEnd + DNorth; armS = ArmEnd + DSouth;
            passE = passW = passN = passS = ExtraLength;
            hiddenOffset = DNorth;
        }

        private static float ArmEndFor(bool zAxis, bool positive) =>
            zAxis ? (positive ? armN : armS) : (positive ? armE : armW);

        private static readonly string[] HallPrefixes =
            { "North Hall", "South Hall", "East Hall", "West Hall", "North-South Hall", "East-West Hall" };

        // ---------- 늘리기 함수 ----------

        private static float ArmD(bool zAxis, bool positive) =>
            zAxis ? (positive ? passN : passS) : (positive ? passE : passW);

        private static float NewEnd(bool zAxis, bool positive) => ArmEndFor(zAxis, positive) + ArmD(zAxis, positive);

        // 교차점(R)~방 벽(ArmEnd)을 고르게 늘리고, 방 쪽은 통째로 D 만큼 이동
        private static float WarpUniform(float a, float d, float armEnd)
        {
            if (a <= R) return a;
            float k = (armEnd + d - R) / (armEnd - R);
            if (a <= armEnd) return R + (a - R) * k;
            return a + d;
        }

        private static float WarpNorth(float a)
        {
            // 사용자 맵처럼: 교차점~비밀의 방 문 사이만 늘리고, 문부터 끝까지는 작업실과 함께 통째로 이동
            float d0 = HiddenDoor.x + hiddenOffset;
            if (a <= R) return a;
            float k = (d0 + passN - R) / (d0 - R);
            if (a <= d0) return R + (a - R) * k;
            return a + passN;
        }

        private static float HiddenShift => passN;

        private static float WarpAxis(float v, bool zAxis)
        {
            if (zAxis) return v >= 0 ? WarpNorth(v) : -WarpUniform(-v, passS, armS);
            return v >= 0 ? WarpUniform(v, passE, armE) : -WarpUniform(-v, passW, armW);
        }

        private static bool InHiddenBox(Vector3 p) =>
            (p.x >= -10.6f && p.x <= -4.65f && p.z >= 4.6f + hiddenOffset && p.z <= 10.45f + hiddenOffset) ||   // 비밀의 방
            (p.x >= -4.85f && p.x <= -1.6f && p.z >= 4.4f + hiddenOffset && p.z <= 6.8f + hiddenOffset);         // 연결 통로 + 문

        /// <summary>한 점이 늘어난 맵에서 갈 위치</summary>
        private static Vector3 WarpPoint(Vector3 p, bool hidden)
        {
            if (hidden) return p + new Vector3(0f, 0f, HiddenShift);
            bool z = Mathf.Abs(p.z) >= Mathf.Abs(p.x);
            if (z) p.z = WarpAxis(p.z, true);
            else p.x = WarpAxis(p.x, false);
            return p;
        }

        // ---------- 메뉴 ----------

        [MenuItem("Tools/DEAD LETTER/Map/Extend Corridors (User Map)")]
        public static void ExtendMenu()
        {
            if (!EditorUtility.DisplayDialog("복도 늘리기",
                    "복도 4개를 새 맵(FBX)과 같은 길이로 늘리고 방을 바깥으로 옮깁니다.\n실행 전에 씬을 Assets/_Backups 에 백업합니다.\n계속할까요?",
                    "실행", "취소"))
                return;
            string report = Run(true);
            EditorUtility.DisplayDialog("복도 늘리기", report.Length > 1500 ? report.Substring(0, 1500) + "\n...(Console 참고)" : report, "확인");
        }

        [MenuItem("Tools/DEAD LETTER/Map/Restore Scene Before Corridor Extension")]
        public static void RestoreMenu()
        {
            string backup = LatestBackup();
            if (backup == null)
            {
                EditorUtility.DisplayDialog("복원", "백업을 찾을 수 없습니다.", "확인");
                return;
            }
            if (!EditorUtility.DisplayDialog("복원", $"이 백업으로 게임 씬을 되돌릴까요?\n{backup}", "되돌리기", "취소"))
                return;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            File.Copy(backup, ScenePath, true);
            AssetDatabase.ImportAsset(ScenePath, ImportAssetOptions.ForceUpdate);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log($"[CorridorExtender] 복원 완료: {backup}");
        }

        public static bool IsApplied()
        {
            Scene s = SceneManager.GetActiveScene();
            if (s.path != ScenePath) return false;
            return s.GetRootGameObjects().Any(g => g.name == MarkerName);
        }

        /// <summary>자동 설정용. 씬을 열고 아직 적용 안 됐으면 적용한다. 결과 메시지를 돌려준다.</summary>
        public static string Run(bool interactive)
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (interactive ? !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo() : scene.isDirty)
                    return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == MarkerName))
                return "이미 적용되어 있습니다.";
            UseFirstPass();

            // 예전 버전(모든 복도 7.8m)이 적용된 씬이면, 늘리기 전 원본 백업으로 되돌린 뒤 다시 한다
            if (scene.GetRootGameObjects().Any(g => g.name == OldMarkerName))
            {
                string original = EarliestBackup();
                if (original == null)
                    return "예전 복도 늘리기가 적용되어 있지만 원본 백업(Assets/_Backups/SampleScene_BeforeCorridorExtension_*)이 없어 건너뜁니다.";
                File.Copy(original, ScenePath, true);
                AssetDatabase.ImportAsset(ScenePath, ImportAssetOptions.ForceUpdate);
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                Debug.Log($"[CorridorExtender] 예전 복도 늘리기를 되돌림 (원본: {original})");
            }

            // 1) 백업
            if (!AssetDatabase.IsValidFolder(BackupFolder))
                AssetDatabase.CreateFolder("Assets", "_Backups");
            EditorSceneManager.SaveScene(scene);
            string backupPath = $"{BackupFolder}/SampleScene_BeforeCorridorExtension_{System.DateTime.Now:yyyyMMdd_HHmmss}.unity";
            AssetDatabase.CopyAsset(ScenePath, backupPath);

            // 2) 처리
            var log = new StringBuilder();
            var stats = new Dictionary<string, int>();
            foreach (GameObject root in scene.GetRootGameObjects())
                Process(root.transform, log, stats);

            // 3) 복도 조명 추가
            int added = AddCorridorLights(scene, log);

            // 4) 표시 오브젝트 + 저장
            var marker = new GameObject(MarkerName);
            marker.tag = "EditorOnly";
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            string summary =
                $"복도 늘리기 완료 (사용자 맵 기준: 창고 {DEast:F2}m, 탕비실 {DWest:F2}m, 작업실·비밀의 방 {DNorth:F2}m, 창구 {DSouth:F2}m 이동)\n" +
                $"통째로 이동: {Get(stats, "move")}개, 길이 늘림: {Get(stats, "stretch")}개, 메시 늘림: {Get(stats, "warp")}개, 복도 조명 추가: {added}개\n" +
                $"백업: {backupPath}\n";
            if (Get(stats, "warn") > 0) summary += $"확인 필요 {Get(stats, "warn")}개 (Console 참고)\n";
            Debug.Log("[CorridorExtender] " + summary + "\n" + log);
            return summary;
        }

        /// <summary>1차 연장이 끝난 맵에서 각 복도를 ExtraLength 만큼 더 늘린다.</summary>
        public static string RunExtra()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (!scene.GetRootGameObjects().Any(g => g.name == MarkerName)) return "1차 연장이 없어 건너뜀";
            if (scene.GetRootGameObjects().Any(g => g.name == ExtraMarkerName)) return "이미 적용되어 있습니다 (추가 연장).";
            // 실제로 1차 연장이 되어 있는지 문 위치로 확인 (복도 끝 문이 교차로에서 10m 이상)
            DeadLetter.Interaction.HingedDoor[] doors = Object.FindObjectsByType<DeadLetter.Interaction.HingedDoor>(FindObjectsInactive.Include);
            int far = doors.Count(d => d.name.Contains("Hall Door") && new Vector2(d.transform.position.x, d.transform.position.z).magnitude > 10f);
            if (far < 3) return "1차 연장 표시는 있지만 문 위치가 늘어나 있지 않아 추가 연장을 건너뜀";

            if (!AssetDatabase.IsValidFolder(BackupFolder)) AssetDatabase.CreateFolder("Assets", "_Backups");
            EditorSceneManager.SaveScene(scene);
            string backupPath = $"{BackupFolder}/SampleScene_BeforeExtraCorridor_{System.DateTime.Now:yyyyMMdd_HHmmss}.unity";
            AssetDatabase.CopyAsset(ScenePath, backupPath);

            UseExtraPass();
            try
            {
                var log = new StringBuilder();
                var stats = new Dictionary<string, int>();
                foreach (GameObject root in scene.GetRootGameObjects())
                    Process(root.transform, log, stats);
                int added = AddCorridorLights(scene, log, 0.25f, " 2");
                var marker = new GameObject(ExtraMarkerName) { tag = "EditorOnly" };
                SceneManager.MoveGameObjectToScene(marker, scene);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                string summary = $"복도 추가 연장 +{ExtraLength}m (모든 복도) · 통째로 이동 {Get(stats, "move")}개, 길이 늘림 {Get(stats, "stretch")}개, 메시 늘림 {Get(stats, "warp")}개, 조명 {added}개 추가\n백업: {backupPath}";
                Debug.Log("[CorridorExtender] " + summary + "\n" + log);
                return summary;
            }
            finally
            {
                UseFirstPass();
            }
        }

        private static int Get(Dictionary<string, int> d, string k) => d.TryGetValue(k, out int v) ? v : 0;
        private static void Count(Dictionary<string, int> d, string k) => d[k] = Get(d, k) + 1;

        // ---------- 분류 ----------

        private struct Element
        {
            public Vector3 center;
            public Bounds bounds;
            public bool hidden;
            public bool compact;   // 경계 상자 전체가 한 구역(같은 이동량) 안에 있음
            public Vector3 shift;  // compact일 때의 이동량
        }

        /// <summary>
        /// 통째로 옮길 때의 이동량. 방 벽 근처(복도 끝 0.35m 이내)는 방으로, 교차점 근처는 교차점으로 본다.
        /// </summary>
        private static Vector3 RigidShift(Vector3 c, bool hidden)
        {
            if (hidden) return new Vector3(0f, 0f, HiddenShift);
            bool z = Mathf.Abs(c.z) >= Mathf.Abs(c.x);
            float v = z ? c.z : c.x;
            float a = Mathf.Abs(v);
            float sign = v >= 0 ? 1f : -1f;
            float d = ArmD(z, v >= 0);
            if (a >= ArmEndFor(z, v >= 0) - 0.35f) return z ? new Vector3(0, 0, sign * d) : new Vector3(sign * d, 0, 0);
            if (Mathf.Abs(c.x) <= R + 0.3f && Mathf.Abs(c.z) <= R + 0.3f) return Vector3.zero;
            return WarpPoint(c, false) - c;
        }

        private static void Process(Transform t, StringBuilder log, Dictionary<string, int> stats)
        {
            if (t.name == MarkerName) return;

            // 복도 그레이박스 조각: 길이만 늘린다
            if (t.childCount == 0 && IsHallPiece(t) && TryStretch(t, log))
            {
                Count(stats, "stretch");
                return;
            }

            List<Element> elements = CollectElements(t);
            if (elements.Count == 0) return;

            // 하위 전체가 같은 만큼 움직이면 통째로 이동
            Vector3 first = Shift(elements[0]);
            bool rigid = elements.All(e => e.compact && (Shift(e) - first).sqrMagnitude < 1e-4f);
            if (rigid)
            {
                if (first.sqrMagnitude > 1e-8f)
                {
                    Undo.RecordObject(t, "Extend Corridors");
                    t.position += first;
                    Count(stats, "move");
                }
                return;
            }

            if (t.childCount > 0)
            {
                if (HasOwnGeometry(t))
                {
                    log.AppendLine($"  [확인] '{Path(t)}' 자식이 있는 물체 자체에 메시가 있어 그 메시는 옮기지 않았습니다.");
                    Count(stats, "warn");
                }
                // 자식들을 먼저 처리하면 부모가 안 움직이므로 위치 기준이 유지된다
                foreach (Transform child in t.Cast<Transform>().ToList())
                    Process(child, log, stats);
                return;
            }

            // 자식 없는 물체가 여러 구역에 걸쳐 있음
            Bounds b = elements[0].bounds;
            if (IsBox(t) && TryStretch(t, log)) { Count(stats, "stretch"); return; }
            if (b.min.x <= R && b.max.x >= -R && b.min.z <= R && b.max.z >= -R && TryWarpMesh(t, log))
            {
                Count(stats, "warp");
                return;
            }

            // 그 외(복도 안의 작은 물체 등): 중심 기준으로 이동
            Undo.RecordObject(t, "Extend Corridors");
            Vector3 c0 = elements[0].center;
            t.position += WarpPoint(c0, elements[0].hidden) - c0;
            Count(stats, "move");
        }

        private static Vector3 Shift(Element e) => e.shift;

        private static bool IsHallPiece(Transform t) =>
            HallPrefixes.Any(p => t.name.StartsWith(p)) && !t.name.Contains("Arrow") && IsBox(t);

        private static bool IsBox(Transform t)
        {
            if (t.GetComponent<BoxCollider>() != null) return true;
            var mf = t.GetComponent<MeshFilter>();
            return mf != null && mf.sharedMesh != null && mf.sharedMesh.name == "Cube";
        }

        private static bool HasOwnGeometry(Transform t) =>
            t.GetComponent<MeshFilter>() != null || t.GetComponent<Collider>() != null || t.GetComponent<SkinnedMeshRenderer>() != null;

        private static bool IsHiddenByName(Transform t, Vector3 c)
        {
            for (Transform p = t; p != null; p = p.parent)
            {
                string n = p.name;
                if ((n.Contains("Hidden") || n.Contains("비밀") || n.Contains("히든")) && c.x < -1.6f && c.z > 3.5f + hiddenOffset && c.z < 11f + hiddenOffset)
                    return true;
            }
            return false;
        }

        private static List<Element> CollectElements(Transform root)
        {
            var list = new List<Element>();
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                bool any = false;
                if (t.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
                {
                    Add(list, t, TransformBounds(mf.sharedMesh.bounds, t.localToWorldMatrix));
                    any = true;
                }
                else if (t.TryGetComponent(out SkinnedMeshRenderer smr) && smr.sharedMesh != null)
                {
                    Add(list, t, TransformBounds(smr.sharedMesh.bounds, t.localToWorldMatrix));
                    any = true;
                }
                if (t.TryGetComponent(out BoxCollider box))
                {
                    Add(list, t, TransformBounds(new Bounds(box.center, box.size), t.localToWorldMatrix));
                    any = true;
                }
                if (!any && (t == root || t.childCount == 0))
                    Add(list, t, new Bounds(t.position, Vector3.zero));
            }
            return list;
        }

        private static void Add(List<Element> list, Transform t, Bounds b)
        {
            bool hidden = InHiddenBox(b.center) || IsHiddenByName(t, b.center);
            Vector3 shift = RigidShift(b.center, hidden);
            bool compact = true;
            if (!hidden)
            {
                for (int i = 0; i < 4 && compact; i++)
                {
                    Vector3 corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, b.center.y, (i & 2) == 0 ? b.min.z : b.max.z);
                    if ((RigidShift(corner, false) - shift).sqrMagnitude > 1e-4f) compact = false;
                }
            }
            list.Add(new Element { center = b.center, bounds = b, hidden = hidden, compact = compact, shift = shift });
        }

        private static Bounds TransformBounds(Bounds local, Matrix4x4 m)
        {
            Vector3 c = local.center, e = local.extents;
            var b = new Bounds(m.MultiplyPoint3x4(c), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                b.Encapsulate(m.MultiplyPoint3x4(corner));
            }
            return b;
        }

        // ---------- 박스 늘리기 ----------

        private static bool TryStretch(Transform t, StringBuilder log)
        {
            Bounds b;
            if (t.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
                b = TransformBounds(mf.sharedMesh.bounds, t.localToWorldMatrix);
            else if (t.TryGetComponent(out BoxCollider box))
                b = TransformBounds(new Bounds(box.center, box.size), t.localToWorldMatrix);
            else return false;

            // 길게 뻗은 방향(가로 x 또는 z)
            bool zAxis = b.size.z >= b.size.x;
            int axis = zAxis ? 2 : 0;
            float min = zAxis ? b.min.z : b.min.x;
            float max = zAxis ? b.max.z : b.max.x;
            float nMin = WarpAxis(min, zAxis);
            float nMax = WarpAxis(max, zAxis);
            float oldLen = max - min, newLen = nMax - nMin;
            if (oldLen < 1e-4f) return false;

            // 월드 축과 나란한 로컬 축 찾기
            Vector3 worldAxis = zAxis ? Vector3.forward : Vector3.right;
            int localAxis = -1;
            for (int i = 0; i < 3; i++)
            {
                Vector3 dir = t.rotation * (i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward);
                if (Mathf.Abs(Vector3.Dot(dir, worldAxis)) > 0.99f) { localAxis = i; break; }
            }
            if (localAxis < 0)
            {
                log.AppendLine($"  [확인] '{Path(t)}' 회전되어 있어 길이를 늘리지 못했습니다.");
                return false;
            }

            Undo.RecordObject(t, "Extend Corridors");
            Vector3 s = t.localScale;
            s[localAxis] *= newLen / oldLen;
            t.localScale = s;

            // 늘린 뒤 경계 중심을 목표 위치로
            Bounds nb = mf != null && mf.sharedMesh != null
                ? TransformBounds(mf.sharedMesh.bounds, t.localToWorldMatrix)
                : TransformBounds(new Bounds(t.GetComponent<BoxCollider>().center, t.GetComponent<BoxCollider>().size), t.localToWorldMatrix);
            float currentCenter = zAxis ? nb.center.z : nb.center.x;
            Vector3 p = t.position;
            p[axis] += (nMin + nMax) * 0.5f - currentCenter;
            t.position = p;
            return true;
        }

        // ---------- 메시 늘리기 ----------

        private static bool TryWarpMesh(Transform t, StringBuilder log)
        {
            if (!t.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) return false;
            Mesh src = mf.sharedMesh;
            if (!MakeReadable(src))
            {
                log.AppendLine($"  [확인] '{Path(t)}' 메시를 읽을 수 없어 늘리지 못했습니다.");
                return false;
            }

            Mesh mesh = Object.Instantiate(src);
            mesh.name = src.name + "_Extended";
            Vector3[] v = mesh.vertices;
            Matrix4x4 l2w = t.localToWorldMatrix, w2l = t.worldToLocalMatrix;
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 w = l2w.MultiplyPoint3x4(v[i]);
                v[i] = w2l.MultiplyPoint3x4(WarpPoint(w, InHiddenBox(w)));
            }
            mesh.vertices = v;
            mesh.RecalculateBounds();

            if (!AssetDatabase.IsValidFolder(MeshFolder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Art/Models")) AssetDatabase.CreateFolder("Assets/Art", "Models");
                AssetDatabase.CreateFolder("Assets/Art/Models", "CorridorExtended");
            }
            string path = AssetDatabase.GenerateUniqueAssetPath($"{MeshFolder}/{Sanitize(t.name)}_Extended.asset");
            AssetDatabase.CreateAsset(mesh, path);

            Undo.RecordObject(mf, "Extend Corridors");
            mf.sharedMesh = mesh;
            if (t.TryGetComponent(out MeshCollider mc) && mc.sharedMesh == src)
            {
                Undo.RecordObject(mc, "Extend Corridors");
                mc.sharedMesh = mesh;
            }
            log.AppendLine($"  메시 늘림: '{Path(t)}' → {path}");
            return true;
        }

        private static bool MakeReadable(Mesh mesh)
        {
            if (mesh.isReadable) return true;
            string path = AssetDatabase.GetAssetPath(mesh);
            if (string.IsNullOrEmpty(path)) return false;
            if (AssetImporter.GetAtPath(path) is ModelImporter mi)
            {
                mi.isReadable = true;
                mi.SaveAndReimport();
            }
            else
            {
                var so = new SerializedObject(mesh);
                SerializedProperty p = so.FindProperty("m_IsReadable");
                if (p == null) return false;
                p.boolValue = true;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(mesh);
                AssetDatabase.SaveAssets();
            }
            return mesh.isReadable;
        }

        // ---------- 복도 조명 ----------

        private static int AddCorridorLights(Scene scene, StringBuilder log, float at = 0.5f, string suffix = "")
        {
            Transform light = FindByName(scene, "Hall Amber Light");
            Transform fixture = FindByName(scene, "Hall Ceiling Fixture");
            if (light == null) { log.AppendLine("  [확인] 'Hall Amber Light'가 없어 복도 조명을 추가하지 못했습니다."); return 0; }

            // 각 복도의 가운데
            var spots = new (string name, Vector3 offset)[]
            {
                ("North", new Vector3(0, 0, Mathf.Lerp(R, NewEnd(true, true), at))),
                ("South", new Vector3(0, 0, -Mathf.Lerp(R, NewEnd(true, false), at))),
                ("East", new Vector3(Mathf.Lerp(R, NewEnd(false, true), at), 0, 0)),
                ("West", new Vector3(-Mathf.Lerp(R, NewEnd(false, false), at), 0, 0))
            };
            int n = 0;
            foreach (var (dir, offset) in spots)
            {
                GameObject l = Object.Instantiate(light.gameObject, light.parent);
                l.name = $"{dir} Corridor Light{suffix}";
                l.transform.position = light.position + offset;
                if (l.TryGetComponent(out Light lc))
                {
                    lc.intensity = Mathf.Min(lc.intensity, 6f);
                    lc.range = Mathf.Min(lc.range, 9f);
                }
                Undo.RegisterCreatedObjectUndo(l, "Extend Corridors");
                n++;
                if (fixture != null)
                {
                    GameObject f = Object.Instantiate(fixture.gameObject, fixture.parent);
                    f.name = $"{dir} Corridor Ceiling Fixture{suffix}";
                    f.transform.position = fixture.position + offset;
                    Undo.RegisterCreatedObjectUndo(f, "Extend Corridors");
                }
            }
            return n;
        }

        private static Transform FindByName(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) return t;
            return null;
        }

        // ---------- 사용자 맵의 복도 메시 + 새 복도 텍스쳐 ----------

        public const string UserCorridorMarker = "User Corridor Mesh Applied";
        private const string MapFbxPath = "Assets/Art/Models/DeadLetter_FinalMap.fbx";
        public const string CorridorTexPath = "Assets/Art/Textures/FinalMap/복도_Room_v2.png";
        private const string UserCorridorName = "복도 (사용자 맵)";

        /// <summary>
        /// 늘린 복도(기존 메시를 잡아 늘린 것) 대신, 사용자가 3ds Max 에서 만든 복도 메시와 새 텍스쳐를 쓴다.
        /// 위치는 씬에 있는 FBX 문들의 위치로 맞추고, 바닥 높이는 기존 복도 바닥에 맞춘다.
        /// 새 텍스쳐(복도_Room_v2.png)가 없으면 아무것도 하지 않는다.
        /// </summary>
        public static string ApplyUserCorridor(Scene scene)
        {
            if (scene.GetRootGameObjects().Any(g => g.name == UserCorridorMarker)) return "이미 적용되어 있습니다.";
            // 텍스쳐는 기존 복도 텍스쳐 그대로 (UV 만 바뀜). 따로 새 텍스쳐를 넣으면 그걸 쓴다.
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(CorridorTexPath);
            // 메시를 읽을 수 있게 먼저 설정 (다시 불러오기가 일어나므로 FBX 를 읽기 전에)
            if (AssetImporter.GetAtPath(MapFbxPath) is ModelImporter mi && !mi.isReadable)
            {
                mi.isReadable = true;
                mi.SaveAndReimport();
            }
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(MapFbxPath);
            if (fbx == null) return "맵 FBX 를 찾을 수 없음";

            Transform[] nodes = fbx.GetComponentsInChildren<Transform>(true);
            Transform corridorNode = nodes.FirstOrDefault(t => t.name == "복도" && t.GetComponent<MeshFilter>() != null);
            if (corridorNode == null) return "FBX 안에 '복도' 메시가 없음";
            Matrix4x4 rootInv = fbx.transform.worldToLocalMatrix;
            Matrix4x4 Rel(Transform t) => rootInv * t.localToWorldMatrix;

            // 1) 씬의 FBX 문들로 FBX 전체의 위치 추정
            var pairs = new List<(Matrix4x4 scene, Matrix4x4 node)>();
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || AssetDatabase.GetAssetPath(mf.sharedMesh) != MapFbxPath) continue;
                Transform n = nodes.FirstOrDefault(t => t.TryGetComponent(out MeshFilter f) && f.sharedMesh == mf.sharedMesh);
                if (n == null || n == corridorNode) continue;
                pairs.Add((mf.transform.localToWorldMatrix, Rel(n)));
            }
            if (pairs.Count < 2) return $"기준이 될 FBX 문이 부족함 ({pairs.Count}개)";

            Matrix4x4 best = Matrix4x4.identity; int bestIn = -1; float bestErr = 0f;
            foreach (var cand in pairs)
            {
                Matrix4x4 W = cand.scene * cand.node.inverse;
                int inl = 0; float err = 0f;
                foreach (var p in pairs)
                {
                    float e = Vector3.Distance((W * p.node).GetColumn(3), p.scene.GetColumn(3));
                    if (e < 0.15f) { inl++; err += e; }
                }
                if (inl > bestIn) { bestIn = inl; best = W; bestErr = err / Mathf.Max(1, inl); }
            }
            if (bestIn < Mathf.Min(3, pairs.Count)) return $"FBX 문 위치가 서로 맞지 않아 건너뜀 (일치 {bestIn}/{pairs.Count})";

            // 2) 복도 메시를 월드 좌표로 구워서 새 메시 에셋으로
            Mesh src = corridorNode.GetComponent<MeshFilter>().sharedMesh;
            if (!MakeReadable(src)) return "복도 메시를 읽을 수 없음";
            Matrix4x4 M = best * Rel(corridorNode);
            Matrix4x4 N = M.inverse.transpose;
            Mesh mesh = Object.Instantiate(src);
            mesh.name = "복도_UserMap";
            Vector3[] v = mesh.vertices;
            Vector3[] nr = mesh.normals;
            for (int i = 0; i < v.Length; i++) v[i] = M.MultiplyPoint3x4(v[i]);
            if (nr != null && nr.Length == v.Length)
                for (int i = 0; i < nr.Length; i++) nr[i] = N.MultiplyVector(nr[i]).normalized;

            // 바닥 높이를 기존 복도 바닥에 맞춘다
            Renderer oldCorridor = FindOldCorridorRenderer(scene);
            float dy = 0f;
            if (oldCorridor != null)
            {
                float newMin = v.Min(p => p.y);
                dy = oldCorridor.bounds.min.y - newMin;
                if (Mathf.Abs(dy) < 0.5f)
                    for (int i = 0; i < v.Length; i++) v[i].y += dy;
                else dy = 0f;
            }
            mesh.vertices = v;
            if (nr != null && nr.Length == v.Length) mesh.normals = nr;
            if (M.determinant < 0f)
                for (int sm = 0; sm < mesh.subMeshCount; sm++)
                {
                    int[] tri = mesh.GetTriangles(sm);
                    for (int i = 0; i < tri.Length; i += 3) (tri[i + 1], tri[i + 2]) = (tri[i + 2], tri[i + 1]);
                    mesh.SetTriangles(tri, sm);
                }
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            if (!AssetDatabase.IsValidFolder(MeshFolder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Art/Models")) AssetDatabase.CreateFolder("Assets/Art", "Models");
                AssetDatabase.CreateFolder("Assets/Art/Models", "CorridorExtended");
            }
            string meshPath = $"{MeshFolder}/복도_UserMap.asset";
            AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(mesh, meshPath);

            // 3) 재질: 기존 복도 재질을 복사하고 텍스쳐만 새것으로
            Material baseMat = oldCorridor != null ? oldCorridor.sharedMaterial : null;
            Material mat = baseMat != null ? new Material(baseMat) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.name = "FinalMap_Corridor_UserMap";
            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            }
            // 새 UV 에 맞게 타일링/오프셋은 기본값
            if (mat.HasProperty("_BaseMap")) { mat.SetTextureScale("_BaseMap", Vector2.one); mat.SetTextureOffset("_BaseMap", Vector2.zero); }
            string matPath = "Assets/Art/Materials/FinalMap/FinalMap_Corridor_UserMap.mat";
            if (!AssetDatabase.IsValidFolder("Assets/Art/Materials/FinalMap")) matPath = "Assets/Art/Models/CorridorExtended/FinalMap_Corridor_UserMap.mat";
            AssetDatabase.DeleteAsset(matPath);
            AssetDatabase.CreateAsset(mat, matPath);

            // 4) 씬에 배치, 기존(늘린) 복도는 숨김
            // 메시가 이미 월드 좌표라 원점에 둔다 (씬 맨 위)
            var go = new GameObject(UserCorridorName);
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            go.isStatic = oldCorridor != null && oldCorridor.gameObject.isStatic;
            if (oldCorridor != null) oldCorridor.enabled = false;

            var marker = new GameObject(UserCorridorMarker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            string msg = $"사용자 복도 메시 적용 (기준 문 {bestIn}/{pairs.Count}개, 평균 오차 {bestErr * 100f:F1}cm, 바닥 높이 보정 {dy * 100f:F1}cm)";
            Debug.Log("[CorridorExtender] " + msg);
            return msg;
        }

        private static Renderer FindOldCorridorRenderer(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
                if (r.name == "복도" && r.transform.parent != null && r.transform.parent.name.Contains("Final Map Visuals"))
                    return r;
            return null;
        }

        /// <summary>자동 설정용: 게임 씬을 열어서 사용자 복도를 적용</summary>
        public static string RunUserCorridor()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            return ApplyUserCorridor(scene);
        }

        private static string EarliestBackup()
        {
            if (!Directory.Exists(BackupFolder)) return null;
            return Directory.GetFiles(BackupFolder, "SampleScene_BeforeCorridorExtension_*.unity")
                .OrderBy(f => f).FirstOrDefault()?.Replace('\\', '/');
        }

        private static string LatestBackup()
        {
            if (!Directory.Exists(BackupFolder)) return null;
            return Directory.GetFiles(BackupFolder, "SampleScene_BeforeCorridorExtension_*.unity")
                .OrderByDescending(f => f).FirstOrDefault()?.Replace('\\', '/');
        }

        private static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;

        private static string Sanitize(string s)
        {
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }
    }
}
