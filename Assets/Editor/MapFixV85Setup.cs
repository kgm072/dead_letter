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
    /// v85 맵 수정
    ///  1) 복도 천장 등(조명 박스)이 천장 위(맵 바깥)에 있어 빛만 보이던 문제 → 실제 복도 천장 바로 아래로 내림.
    ///     짝이 되는 빛(Point Light)도 등 바로 아래로.
    ///     (예전 v56 맞추기는 천장 면이 위를 향한 메시라 광선이 못 맞혀서 그대로 남았던 것 → 뒷면도 맞히게 해서 다시 잼)
    ///  2) 탕비실 가구(오른쪽 선반 등)가 바닥에 파묻힌 것 → 탕비실 실제 바닥 높이를 재서 바닥 위로 올림.
    /// 자동으로 한 번 실행되고, 메뉴 Tools > DEAD LETTER > 맵 수정 (복도 조명·탕비실 선반) 으로 다시 실행 가능 (결과 창 표시).
    /// </summary>
    public static class MapFixV85Setup
    {
        public const string Marker = "Map Fix Lamps & Pantry Shelf (v85)";
        public const string EmbedMarker = "Corridor Lamps Embedded (v87)";
        /// <summary>등 두께 중 천장 속에 묻히는 비율 (0 = 천장 바로 아래에 딱 붙음, 0.5 = 절반이 천장 속)</summary>
        public const float LampEmbed = 0.5f;
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        public static string Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == Marker)) return "이미 적용되어 있습니다.";
            string r = Fix(scene, true);
            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return r;
        }

        /// <summary>v87: 이미 v85 가 적용된 씬에서 복도 등만 천장 속으로 조금 묻음 (천장과 등 사이 그림자 없애기)</summary>
        public static string RunLampEmbed()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == EmbedMarker)) return "이미 적용되어 있습니다.";
            var log = new StringBuilder();
            bool prevBack = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            string r;
            try { r = FixCorridorLamps(scene, log); }
            finally { Physics.queriesHitBackfaces = prevBack; }
            Debug.Log("[MapFix v87] " + r + "\n" + log);
            var marker = new GameObject(EmbedMarker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return r;
        }

        // ---------------- v88: 복도 조명 밝기 낮추기 ----------------
        public const string DimMarker = "Corridor Lights Dimmed (v88)";
        /// <summary>복도 빛 밝기에 곱하는 값 (0.65 = 35% 어둡게)</summary>
        public const float CorridorLightScale = 0.65f;

        private static bool IsCorridorLight(Transform t) =>
            t.GetComponent<Light>() != null && (t.name == "Hall Amber Light" || t.name.Contains("Corridor Light"));

        private static string ScaleCorridorLights(Scene scene, float k)
        {
            int n = 0;
            var lines = new List<string>();
            foreach (Transform t in All(scene).Where(IsCorridorLight).ToList())
            {
                Light l = t.GetComponent<Light>();
                Undo.RecordObject(l, "Corridor Light Dim");
                float before = l.intensity;
                l.intensity = before * k;
                EditorUtility.SetDirty(l);
                lines.Add($"  {t.name}: {before:F2} → {l.intensity:F2}");
                n++;
            }
            Debug.Log($"[MapFix] 복도 조명 {n}개 밝기 x{k:F2}\n" + string.Join("\n", lines));
            return $"복도 조명 {n}개 밝기 x{k:F2}";
        }

        public static string RunCorridorDim()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == DimMarker)) return "이미 적용되어 있습니다.";
            string r = ScaleCorridorLights(scene, CorridorLightScale);
            var marker = new GameObject(DimMarker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return r;
        }

        [MenuItem("Tools/DEAD LETTER/복도 조명 더 어둡게 (x0.8)")]
        private static void DimMore() => ScaleFromMenu(0.8f);

        [MenuItem("Tools/DEAD LETTER/복도 조명 더 밝게 (x1.25)")]
        private static void BrightenMore() => ScaleFromMenu(1.25f);

        private static void ScaleFromMenu(float k)
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("복도 조명", "플레이를 멈춘 다음 눌러 주세요.", "확인"); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            string r = ScaleCorridorLights(scene, k);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            EditorUtility.DisplayDialog("복도 조명", r + "\n(씬 저장됨, 자세한 값은 Console 창)", "확인");
        }

        // ---------------- v91: 예전 임시(그레이박스) 맵 바닥 정리 ----------------
        public const string OldMapMarker = "Old Graybox Floors Cleaned (v91)";
        private const string GrayboxRoot = "DEAD LETTER - Graybox";
        private static readonly System.Text.RegularExpressions.Regex FloorLike =
            new(@"Floor|Threshold|Approach|Ground|Stair|Step|Ramp|바닥|문턱|계단", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        public static string RunOldMapCleanup()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == OldMapMarker)) return "이미 적용되어 있습니다.";
            string r = CleanOldFloors(scene, true);
            var marker = new GameObject(OldMapMarker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return r;
        }

        // ---------------- v93: v91 바닥 정리 되돌리기 (문을 못 지나가던 문제) ----------------
        public const string RevertMarker = "Old Floors Restored (v93)";

        public static string RunRevertOldFloors()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == RevertMarker)) return "이미 적용되어 있습니다.";
            string r = RestoreOldFloors(scene, true);
            var marker = new GameObject(RevertMarker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            // v91 정리가 다시 실행되지 않게 표시도 남겨 둠
            if (!scene.GetRootGameObjects().Any(g => g.name == OldMapMarker))
            {
                var m2 = new GameObject(OldMapMarker) { tag = "EditorOnly" };
                SceneManager.MoveGameObjectToScene(m2, scene);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return r;
        }

        [MenuItem("Tools/DEAD LETTER/임시 맵 바닥 원래대로 (문 통과 안 될 때)")]
        private static void RevertMenu()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("맵 바닥", "플레이를 멈춘 다음 눌러 주세요.", "확인"); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            RestoreOldFloors(scene, true);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        /// <summary>
        /// 임시 맵의 바닥 상자는 원래 모두 윗면 높이 0 (임시 맵 기준)이었다.
        /// v91 이 끈 바닥은 다시 켜고, 높이를 바꾼 바닥은 원래 높이(윗면 0)로 되돌린다.
        /// </summary>
        private static string RestoreOldFloors(Scene scene, bool showDialog)
        {
            var log = new StringBuilder();
            Transform gray = All(scene).FirstOrDefault(t => t.name == GrayboxRoot && t.parent == null);
            if (gray == null) return "임시 맵(DEAD LETTER - Graybox)을 찾지 못함 — 되돌릴 것 없음";
            float baseY = gray.position.y;
            int on = 0, moved = 0;
            foreach (Transform t in gray.GetComponentsInChildren<Transform>(true))
            {
                if (t == gray || !t.name.EndsWith("Floor")) continue;
                if (!t.TryGetComponent(out Collider c)) continue;
                if (t.GetComponents<MonoBehaviour>().Any(m => m != null)) continue;
                if (!t.gameObject.activeSelf)
                {
                    Undo.RecordObject(t.gameObject, "Restore Floors");
                    t.gameObject.SetActive(true);
                    on++;
                    log.AppendLine($"  다시 켬: {t.name}");
                }
            }
            Physics.SyncTransforms();
            foreach (Transform t in gray.GetComponentsInChildren<Transform>(true))
            {
                if (t == gray || !t.name.EndsWith("Floor") || !t.gameObject.activeInHierarchy) continue;
                if (!t.TryGetComponent(out Collider c) || !c.enabled) continue;
                if (t.GetComponents<MonoBehaviour>().Any(m => m != null)) continue;
                float dy = baseY - c.bounds.max.y;
                if (Mathf.Abs(dy) > 0.004f && Mathf.Abs(dy) < 0.5f)
                {
                    Undo.RecordObject(t, "Restore Floors");
                    t.position += new Vector3(0f, dy, 0f);
                    moved++;
                    log.AppendLine($"  높이 원래대로 {dy:+0.000;-0.000}m: {t.name}");
                }
            }
            string msg = $"임시 맵 바닥 원래대로: 다시 켬 {on}개, 높이 되돌림 {moved}개";
            Debug.Log("[MapFix v93] " + msg + "\n" + log);
            if (showDialog) EditorUtility.DisplayDialog("DEAD LETTER — 임시 맵 바닥 원래대로", msg + "\n\n(자세한 목록은 Console 창)", "확인");
            return msg;
        }

        // ---------------- v95: 문 통로에 걸리는 충돌체 없애기 ----------------
        public const string DoorwayMarker = "Doorways Cleared (v95)";

        public static string RunClearDoorways()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == DoorwayMarker)) return "이미 적용되어 있습니다.";
            string r = ClearDoorways(scene, true);
            var marker = new GameObject(DoorwayMarker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return r;
        }

        [MenuItem("Tools/DEAD LETTER/문 통로 걸림 없애기")]
        private static void ClearDoorwaysMenu()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("문 통로", "플레이를 멈춘 다음 눌러 주세요.", "확인"); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            ClearDoorways(scene, true);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        /// <summary>
        /// 모든 문(손님 바깥문 제외)의 통로 — 닫힌 문짝 자리에서 앞뒤 0.7m, 문 폭(양옆 4cm 여유), 바닥 바로 위~문 높이 —
        /// 안에 들어와 있는 충돌체를 끈다 (보이는 모습은 그대로, 몸만 안 걸림).
        /// 바닥(윗면이 통로 아래)·문짝 자체·스크립트가 붙은 상호작용 물체는 건드리지 않는다.
        /// </summary>
        private static string ClearDoorways(Scene scene, bool showDialog)
        {
            var log = new StringBuilder();
            var doors = All(scene).Select(t => t.GetComponent<DeadLetter.Interaction.HingedDoor>()).Where(d => d != null).ToList();
            int cleared = 0, kept = 0, checkedDoors = 0;
            Physics.SyncTransforms();
            foreach (var door in doors)
            {
                Transform dt = door.transform;
                bool exterior = false;
                for (Transform p = dt; p != null; p = p.parent) if (p.name.StartsWith("Counter Exterior Door")) exterior = true;
                if (exterior) continue;

                var so = new SerializedObject(door);
                Transform hinge = so.FindProperty("hinge")?.objectReferenceValue as Transform;
                if (hinge == null) hinge = dt;
                Renderer[] rs = hinge.GetComponentsInChildren<Renderer>(true);
                if (rs.Length == 0) continue;
                // 문짝 경계 (문 기준 축으로)
                Quaternion rot = Quaternion.Euler(0f, hinge.eulerAngles.y, 0f);
                Vector3 mn = Vector3.positiveInfinity, mx = Vector3.negativeInfinity;
                foreach (Renderer r in rs)
                {
                    Bounds b = r.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 w = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        Vector3 l = Quaternion.Inverse(rot) * (w - hinge.position);
                        mn = Vector3.Min(mn, l); mx = Vector3.Max(mx, l);
                    }
                }
                Vector3 size = mx - mn;
                bool alongX = size.x >= size.z;               // 문 폭 방향
                float width = alongX ? size.x : size.z;
                if (width < 0.5f || width > 3f || size.y < 1.5f) continue;
                checkedDoors++;
                Vector3 centerLocal = (mn + mx) * 0.5f;
                Vector3 center = hinge.position + rot * centerLocal;
                float floorY = hinge.position.y + mn.y;
                float bottom = floorY + 0.03f, top = floorY + size.y - 0.08f;
                center.y = (bottom + top) * 0.5f;
                Vector3 half = alongX
                    ? new Vector3(width * 0.5f - 0.04f, (top - bottom) * 0.5f, 0.7f)
                    : new Vector3(0.7f, (top - bottom) * 0.5f, width * 0.5f - 0.04f);

                var leafCols = new HashSet<Collider>(door.GetComponentsInChildren<Collider>(true));
                foreach (Collider c in Physics.OverlapBox(center, half, rot, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (c == null || leafCols.Contains(c) || c is CharacterController) continue;
                    if (c.GetComponentInParent<DeadLetter.Interaction.HingedDoor>() != null) continue;
                    if (c.GetComponentInParent<DeadLetter.Player.FirstPersonController>() != null) continue;
                    if (c.bounds.max.y <= bottom + 0.01f) continue;     // 바닥
                    if (c.GetComponents<MonoBehaviour>().Any(m => m != null))
                    {
                        kept++;
                        log.AppendLine($"  [그대로·상호작용 물체] {door.name} 통로: {c.name}");
                        continue;
                    }
                    Bounds cbw = c.bounds;
                    bool big = Mathf.Max(cbw.size.x, cbw.size.z) > width + 0.6f;
                    if (big)
                    {
                        // 벽처럼 긴 충돌체: 통째로 끄면 벽을 뚫고 나가므로, 문 폭만큼만 구멍을 내서 양쪽 두 조각으로 나눔
                        if (c is BoxCollider bc && CarveDoorway(bc, rot, alongX, center, width, log, door.name))
                        {
                            cleared++;
                            continue;
                        }
                        kept++;
                        log.AppendLine($"  [그대로·큰 충돌체라 못 자름] {door.name} 통로: {c.name} ({c.GetType().Name})");
                        continue;
                    }
                    Undo.RecordObject(c, "Clear Doorway");
                    c.enabled = false;
                    EditorUtility.SetDirty(c);
                    cleared++;
                    log.AppendLine($"  끔: {door.name} 통로에 걸리던 '{c.name}' ({c.GetType().Name})");
                }
            }
            string msg = $"문 {checkedDoors}개 통로 검사: 걸리던 충돌체 {cleared}개 끔" + (kept > 0 ? $", 상호작용 물체 {kept}개는 그대로" : "");
            Debug.Log("[MapFix v95] " + msg + "\n" + log);
            if (showDialog) EditorUtility.DisplayDialog("DEAD LETTER — 문 통로 걸림 없애기", msg + "\n\n" + (log.Length > 0 ? log.ToString() : "(걸리는 것 없음)"), "확인");
            return msg;
        }

        /// <summary>
        /// 긴 상자 충돌체(벽)를 문 폭 구간만 비우고 양쪽 두 상자로 나눈다. 원래 상자는 끔.
        /// 상자가 문과 같은 방향(수평 회전 5도 이내)일 때만.
        /// </summary>
        private static bool CarveDoorway(BoxCollider bc, Quaternion doorRot, bool alongX, Vector3 doorCenter, float width, StringBuilder log, string doorName)
        {
            Transform t = bc.transform;
            float yawDiff = Mathf.Abs(Mathf.DeltaAngle(t.eulerAngles.y, doorRot.eulerAngles.y)) % 90f;
            if (yawDiff > 5f && yawDiff < 85f) return false;
            if (Mathf.Abs(t.eulerAngles.x) > 1f && Mathf.Abs(t.eulerAngles.x - 360f) > 1f) return false;
            if (Mathf.Abs(t.eulerAngles.z) > 1f && Mathf.Abs(t.eulerAngles.z - 360f) > 1f) return false;

            // 상자 8 꼭짓점 → 문 기준 좌표의 범위
            Vector3 mn = Vector3.positiveInfinity, mx = Vector3.negativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                Vector3 l = bc.center + Vector3.Scale(bc.size * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 w = t.TransformPoint(l);
                Vector3 d = Quaternion.Inverse(doorRot) * (w - doorCenter);
                mn = Vector3.Min(mn, d); mx = Vector3.Max(mx, d);
            }
            float a0 = alongX ? mn.x : mn.z, a1 = alongX ? mx.x : mx.z;
            float g0 = -width * 0.5f - 0.02f, g1 = width * 0.5f + 0.02f;   // 비울 구간 (문 폭)
            if (a1 <= g0 || a0 >= g1) return false;

            Undo.RecordObject(bc, "Carve Doorway");
            bc.enabled = false;
            EditorUtility.SetDirty(bc);
            int made = 0;
            void Piece(float p0, float p1, string side)
            {
                if (p1 - p0 < 0.02f) return;
                var go = new GameObject($"{t.name} (문 옆 {side})");
                Undo.RegisterCreatedObjectUndo(go, "Carve Doorway");
                go.transform.SetParent(t.parent, true);
                Vector3 c = alongX ? new Vector3((p0 + p1) * 0.5f, (mn.y + mx.y) * 0.5f, (mn.z + mx.z) * 0.5f)
                                   : new Vector3((mn.x + mx.x) * 0.5f, (mn.y + mx.y) * 0.5f, (p0 + p1) * 0.5f);
                go.transform.SetPositionAndRotation(doorCenter + doorRot * c, doorRot);
                go.layer = t.gameObject.layer;
                var nb = go.AddComponent<BoxCollider>();
                nb.size = alongX ? new Vector3(p1 - p0, mx.y - mn.y, mx.z - mn.z) : new Vector3(mx.x - mn.x, mx.y - mn.y, p1 - p0);
                nb.sharedMaterial = bc.sharedMaterial;
                made++;
            }
            Piece(a0, g0, "왼쪽");
            Piece(g1, a1, "오른쪽");
            log.AppendLine($"  구멍 냄: {doorName} 통로를 막던 벽 충돌체 '{t.name}' → 문 폭만 비우고 {made}조각으로 나눔");
            return true;
        }

        // ---------------- v97: 문 앞뒤 낮은 턱(걸려 넘어가는 물체) 없애기 ----------------
        public const string LowObstacleMarker = "Low Obstacles Near Doors Cleared (v97)";

        public static string RunClearLowObstacles()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == LowObstacleMarker)) return "이미 적용되어 있습니다.";
            string r = ClearLowObstacles(scene, true);
            var marker = new GameObject(LowObstacleMarker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return r;
        }

        [MenuItem("Tools/DEAD LETTER/문 앞 낮은 턱 없애기")]
        private static void ClearLowObstaclesMenu()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("낮은 턱", "플레이를 멈춘 다음 눌러 주세요.", "확인"); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            ClearLowObstacles(scene, true);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        /// <summary>
        /// 발밑에 걸려 덜컥거리며 느려지게 만드는 낮은 충돌체(윗면이 바닥에서 2~45cm)를 끈다.
        ///  - 모든 문 주변 2.5m 안
        ///  - 탕비실 안의 낮은 가구(깔개·매트 등, 높이 30cm 미만) — v85 에서 탕비실 가구를 보이는 바닥 높이로 올리면서
        ///    충돌 바닥(높이 0)보다 튀어나와 문턱처럼 걸리게 된 것
        /// 보이는 모습은 그대로, 몸만 안 걸림. 바닥·문짝·상호작용 물체는 건드리지 않음.
        /// </summary>
        private static string ClearLowObstacles(Scene scene, bool showDialog)
        {
            var log = new StringBuilder();
            Transform gray = All(scene).FirstOrDefault(t => t.name == GrayboxRoot && t.parent == null);
            float floorY = gray != null ? gray.position.y : 0f;
            var doors = All(scene).Select(t => t.GetComponent<DeadLetter.Interaction.HingedDoor>()).Where(d => d != null).ToList();
            Transform pantry = All(scene).FirstOrDefault(t => t.name == "탕비실" && t.GetComponent<Renderer>() != null);
            Bounds pantryB = pantry != null ? pantry.GetComponent<Renderer>().bounds : new Bounds(Vector3.one * 99999f, Vector3.zero);
            int off = 0;
            foreach (Collider c in All(scene).Select(t => t.GetComponent<Collider>()).Where(c => c != null).ToList())
            {
                if (!c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy || c is CharacterController) continue;
                if (c.GetComponentInParent<DeadLetter.Interaction.HingedDoor>() != null) continue;
                if (c.GetComponentInParent<DeadLetter.Player.FirstPersonController>() != null) continue;
                if (c.GetComponents<MonoBehaviour>().Any(m => m != null)) continue;
                Bounds b = c.bounds;
                float topAbove = b.max.y - floorY;
                if (topAbove <= 0.02f || topAbove > 0.45f) continue;            // 바닥이거나 충분히 높은 물체
                if (Mathf.Max(b.size.x, b.size.z) > 6f) continue;               // 큰 바닥판
                bool nearDoor = doors.Any(d =>
                {
                    Vector3 dc = d.transform.position;
                    Vector3 cp = b.ClosestPoint(new Vector3(dc.x, b.center.y, dc.z));
                    return Vector2.Distance(new Vector2(cp.x, cp.z), new Vector2(dc.x, dc.z)) < 2.5f;
                });
                bool pantryLow = c.name.StartsWith("탕비실-") && b.size.y < 0.3f &&
                                 b.center.x > pantryB.min.x && b.center.x < pantryB.max.x && b.center.z > pantryB.min.z && b.center.z < pantryB.max.z;
                if (!nearDoor && !pantryLow) continue;
                Undo.RecordObject(c, "Clear Low Obstacle");
                c.enabled = false;
                EditorUtility.SetDirty(c);
                off++;
                log.AppendLine($"  끔: '{c.name}' (바닥 위 {topAbove * 100f:F0}cm{(pantryLow ? ", 탕비실 낮은 가구" : ", 문 근처")})");
            }
            string msg = $"문 앞·탕비실 낮은 턱 {off}개 끔";
            Debug.Log("[MapFix v97] " + msg + "\n" + log);
            if (showDialog) EditorUtility.DisplayDialog("DEAD LETTER — 낮은 턱 없애기", msg + "\n\n" + (log.Length > 0 ? log.ToString() : "(걸리는 낮은 물체 없음)"), "확인");
            return msg;
        }

        // ---------------- v98: 탕비실 보이는 바닥을 실제 밟는 바닥 높이에 맞추기 ----------------
        public const string PantryFloorMarker = "Pantry Floor Aligned (v98)";

        public static string RunAlignPantryFloor()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == PantryFloorMarker)) return "이미 적용되어 있습니다.";
            string r = AlignPantryFloor(scene, true);
            var marker = new GameObject(PantryFloorMarker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return r;
        }

        [MenuItem("Tools/DEAD LETTER/탕비실 바닥 높이 맞추기")]
        private static void AlignPantryFloorMenu()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("탕비실 바닥", "플레이를 멈춘 다음 눌러 주세요.", "확인"); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            AlignPantryFloor(scene, true);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        /// <summary>
        /// 탕비실 방 모델의 보이는 바닥이 실제로 밟는 충돌 바닥보다 높거나 낮으면,
        /// 방 모델과 탕비실 가구(탕비실-…)를 통째로 그만큼 내리거나 올려 딱 맞춘다.
        /// → 발이 바닥에 묻혀 보이지 않고, 가구 충돌도 원래 높이로 돌아가 문턱처럼 걸리지 않음.
        /// v97 에서 꺼 둔 탕비실 낮은 가구 충돌도 다시 켬 (이제 바닥과 딱 맞으므로).
        /// </summary>
        private static string AlignPantryFloor(Scene scene, bool showDialog)
        {
            var log = new StringBuilder();
            List<Transform> all = All(scene).ToList();
            Transform room = all.FirstOrDefault(t => t.name == "탕비실" && t.GetComponent<MeshFilter>() != null);
            if (room == null) return "탕비실 방 모델을 찾지 못함";
            Bounds rb = room.GetComponent<Renderer>().bounds;

            List<MeshCollider> temp = AddTempColliders(new[] { room });
            bool prevBack = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            Physics.SyncTransforms();
            var vis = new List<float>();
            var col = new List<float>();
            try
            {
                MeshCollider rc = temp.Count > 0 ? temp[0] : null;
                for (int ix = 1; ix < 8; ix++)
                for (int iz = 1; iz < 8; iz++)
                {
                    var o = new Vector3(Mathf.Lerp(rb.min.x, rb.max.x, ix / 8f), rb.min.y + 1.3f, Mathf.Lerp(rb.min.z, rb.max.z, iz / 8f));
                    float v = float.MinValue, c = float.MinValue;
                    foreach (RaycastHit h in Physics.RaycastAll(o, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        if (h.collider == rc) { if (h.point.y > v) v = h.point.y; continue; }
                        // 실제로 밟는 바닥 = 스크립트 없는, 넓고 얇은 충돌체 (가구 제외)
                        Bounds b = h.collider.bounds;
                        if (h.collider.isTrigger || h.collider.name.StartsWith("탕비실")) continue;
                        if (b.size.y > 0.6f || Mathf.Max(b.size.x, b.size.z) < 2f) continue;
                        if (h.point.y > c) c = h.point.y;
                    }
                    if (v > float.MinValue) vis.Add(v);
                    if (c > float.MinValue) col.Add(c);
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = prevBack;
                foreach (MeshCollider mc in temp) if (mc != null) Object.DestroyImmediate(mc);
            }
            if (vis.Count < 5 || col.Count < 5) return $"탕비실 바닥을 충분히 못 잼 (보이는 바닥 {vis.Count}곳, 밟는 바닥 {col.Count}곳) — 건너뜀";
            vis.Sort(); col.Sort();
            float visY = vis[vis.Count / 2], colY = col[col.Count / 2];
            float dy = colY - visY;
            log.AppendLine($"  보이는 바닥 {visY:F3} / 밟는 바닥 {colY:F3} → {dy * 100f:+0.0;-0.0}cm 이동");
            if (Mathf.Abs(dy) < 0.004f) return "탕비실 바닥이 이미 맞음";
            if (Mathf.Abs(dy) > 0.6f) return $"탕비실 바닥 차이가 너무 큼({dy:F2}m) — 다른 층일 수 있어 건너뜀";

            // 방 모델 + 탕비실 가구 (부모가 이미 옮겨지는 것은 빼고)
            var set = all.Where(t => t == room || t.name.StartsWith("탕비실-")).ToList();
            var hs = new HashSet<Transform>(set);
            int moved = 0;
            foreach (Transform t in set)
            {
                bool parentMoves = false;
                for (Transform p = t.parent; p != null; p = p.parent) if (hs.Contains(p)) { parentMoves = true; break; }
                if (parentMoves) continue;
                Undo.RecordObject(t, "Align Pantry Floor");
                t.position += new Vector3(0f, dy, 0f);
                moved++;
            }
            // v97 이 꺼 둔 탕비실 낮은 가구 충돌 다시 켜기
            int reon = 0;
            foreach (Transform t in set)
                foreach (Collider c in t.GetComponents<Collider>())
                    if (!c.enabled && !c.isTrigger && c.bounds.size.y < 0.3f) { Undo.RecordObject(c, "Align Pantry Floor"); c.enabled = true; reon++; }
            string msg = $"탕비실 바닥 맞춤: 보이는 바닥을 {dy * 100f:+0.0;-0.0}cm 옮겨 밟는 바닥과 일치 (방 모델·가구 {moved}개 이동, 낮은 가구 충돌 {reon}개 다시 켬)";
            Debug.Log("[MapFix v98] " + msg + "\n" + log);
            if (showDialog) EditorUtility.DisplayDialog("DEAD LETTER — 탕비실 바닥 높이 맞추기", msg, "확인");
            return msg;
        }

        // ---------------- v99: v95·v97 충돌 끄기 되돌리기 + 탕비실 바닥은 보이는 것만 복도 높이로 ----------------
        public const string V99Marker = "Door Colliders Restored & Pantry Visual Raised (v99)";

        public static string RunV99()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == V99Marker)) return "이미 적용되어 있습니다.";
            string a = RestoreDoorColliders(scene);
            string b = RaisePantryVisual(scene);
            var marker = new GameObject(V99Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            EditorUtility.DisplayDialog("DEAD LETTER — v99", a + "\n\n" + b + "\n\n(자세한 내용은 Console 창)", "확인");
            return a + " / " + b;
        }

        [MenuItem("Tools/DEAD LETTER/탕비실 바닥 (보이는 것만) 복도 높이로 올리기")]
        private static void RaisePantryVisualMenu()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("탕비실 바닥", "플레이를 멈춘 다음 눌러 주세요.", "확인"); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            string r = RaisePantryVisual(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            EditorUtility.DisplayDialog("탕비실 바닥", r, "확인");
        }

        /// <summary>v95(문 통로)·v97(문 앞 낮은 턱)에서 끈 충돌체를 다시 켜고, v95 가 벽에 낸 구멍 조각은 지우고 원래 벽을 다시 켠다.</summary>
        private static string RestoreDoorColliders(Scene scene)
        {
            var log = new StringBuilder();
            List<Transform> all = All(scene).ToList();
            int removed = 0, wallsOn = 0, on = 0;
            // 1) 벽 구멍 조각 지우고 원래 벽 켜기
            foreach (Transform t in all.Where(t => t != null && (t.name.EndsWith("(문 옆 왼쪽)") || t.name.EndsWith("(문 옆 오른쪽)"))).ToList())
            {
                string orig = t.name.Substring(0, t.name.LastIndexOf(" (문 옆", System.StringComparison.Ordinal));
                Transform parent = t.parent;
                Transform o = parent != null ? parent.Cast<Transform>().FirstOrDefault(x => x.name == orig)
                                             : scene.GetRootGameObjects().Select(g => g.transform).FirstOrDefault(x => x.name == orig);
                if (o != null && o.TryGetComponent(out BoxCollider bc) && !bc.enabled) { Undo.RecordObject(bc, "Restore"); bc.enabled = true; wallsOn++; log.AppendLine($"  벽 다시 켬: {orig}"); }
                Undo.DestroyObjectImmediate(t.gameObject);
                removed++;
            }
            // 2) 문 근처에서 꺼진 충돌체 다시 켜기 (v95·v97 이 끌 수 있었던 범위와 같은 조건)
            var doors = all.Select(t => t != null ? t.GetComponent<DeadLetter.Interaction.HingedDoor>() : null).Where(d => d != null).ToList();
            foreach (Collider c in all.Where(t => t != null).Select(t => t.GetComponent<Collider>()).Where(c => c != null))
            {
                if (c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy || c is CharacterController) continue;
                if (c.GetComponents<MonoBehaviour>().Any(m => m != null)) continue;
                if (c.GetComponentInParent<DeadLetter.Interaction.HingedDoor>() != null) continue;
                Bounds b = c.bounds;
                bool near = doors.Any(d =>
                {
                    Vector3 dc = d.transform.position;
                    Vector3 cp = b.ClosestPoint(new Vector3(dc.x, b.center.y, dc.z));
                    return Vector2.Distance(new Vector2(cp.x, cp.z), new Vector2(dc.x, dc.z)) < 2.5f;
                });
                bool pantryItem = c.name.StartsWith("탕비실-") && !c.name.EndsWith("(충돌만)");
                if (!near && !pantryItem) continue;
                Undo.RecordObject(c, "Restore");
                c.enabled = true;
                EditorUtility.SetDirty(c);
                on++;
                log.AppendLine($"  충돌 다시 켬: {c.name}");
            }
            string msg = $"문 근처 충돌 원래대로: 다시 켬 {on}개, 벽 구멍 조각 {removed}개 지우고 벽 {wallsOn}개 다시 켬";
            Debug.Log("[MapFix v99] " + msg + "\n" + log);
            return msg;
        }

        /// <summary>
        /// 탕비실 보이는 바닥을 바로 옆 복도의 보이는 바닥 높이로 올린다 (단차 없앰).
        /// 밟는 판정(충돌)은 그대로: 탕비실 가구의 충돌은 '충돌 전용' 복제본을 원래 자리에 남기고 보이는 모델만 올림.
        /// (스크립트가 붙은 가구는 상호작용이 끊기지 않게 통째로 올림)
        /// </summary>
        private static string RaisePantryVisual(Scene scene)
        {
            var log = new StringBuilder();
            List<Transform> all = All(scene).ToList();
            Transform room = all.FirstOrDefault(t => t.name == "탕비실" && t.GetComponent<MeshFilter>() != null);
            if (room == null) return "탕비실 방 모델을 찾지 못함";
            Bounds rb = room.GetComponent<Renderer>().bounds;
            List<Transform> corridors = all.Where(t => t.name.Contains("복도") && t.GetComponent<MeshFilter>() != null).ToList();
            if (corridors.Count == 0) return "복도 모델을 찾지 못함";

            // 탕비실 문 (방에서 가장 가까운 문)
            var door = all.Select(t => t.GetComponent<DeadLetter.Interaction.HingedDoor>()).Where(d => d != null)
                          .OrderBy(d => Vector3.Distance(rb.ClosestPoint(d.transform.position), d.transform.position)).FirstOrDefault();
            if (door == null) return "탕비실 문을 찾지 못함";
            Vector3 dp = door.transform.position;
            Vector3 inward = rb.center - dp; inward.y = 0f;
            inward = Mathf.Abs(inward.x) > Mathf.Abs(inward.z) ? new Vector3(Mathf.Sign(inward.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(inward.z));
            Vector3 side = new(inward.z, 0f, -inward.x);

            List<MeshCollider> roomCol = AddTempColliders(new[] { room });
            List<MeshCollider> corCol = AddTempColliders(corridors);
            var roomSet = new HashSet<Collider>(roomCol);
            var corSet = new HashSet<Collider>(corCol);
            bool prevBack = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            Physics.SyncTransforms();
            var pr = new List<float>(); var cr = new List<float>();
            try
            {
                for (int i = -2; i <= 2; i++)
                {
                    Vector3 lat = side * (i * 0.25f);
                    foreach (float d in new[] { 0.8f, 1.2f, 1.6f })
                    {
                        float yIn = HighestHit(dp + inward * d + lat, roomSet, dp.y);
                        float yOut = HighestHit(dp - inward * d + lat, corSet, dp.y);
                        if (!float.IsNaN(yIn)) pr.Add(yIn);
                        if (!float.IsNaN(yOut)) cr.Add(yOut);
                    }
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = prevBack;
                foreach (MeshCollider mc in roomCol.Concat(corCol)) if (mc != null) Object.DestroyImmediate(mc);
            }
            if (pr.Count < 3 || cr.Count < 3) return $"문 앞뒤 바닥을 충분히 못 잼 (탕비실 {pr.Count}곳, 복도 {cr.Count}곳) — 건너뜀";
            pr.Sort(); cr.Sort();
            float dy = cr[cr.Count / 2] - pr[pr.Count / 2];
            log.AppendLine($"  문 안쪽 탕비실 바닥 {pr[pr.Count / 2]:F3} / 문 밖 복도 바닥 {cr[cr.Count / 2]:F3}");
            if (Mathf.Abs(dy) < 0.004f) return "탕비실과 복도 바닥 높이가 이미 같음";
            if (Mathf.Abs(dy) > 0.6f) return $"높이 차이가 너무 큼({dy:F2}m) — 건너뜀";

            var set = all.Where(t => t == room || (t.name.StartsWith("탕비실-") && !t.name.EndsWith("(충돌만)"))).ToList();
            var hs = new HashSet<Transform>(set);
            int moved = 0, proxies = 0;
            foreach (Transform t in set)
            {
                bool parentMoves = false;
                for (Transform p = t.parent; p != null; p = p.parent) if (hs.Contains(p)) { parentMoves = true; break; }
                if (parentMoves) continue;
                // 스크립트 없는 물체: 충돌은 제자리에 남김 (충돌 전용 복제본)
                foreach (Transform sub in t.GetComponentsInChildren<Transform>(true))
                {
                    if (sub.GetComponents<MonoBehaviour>().Any(m => m != null)) continue;
                    foreach (Collider c in sub.GetComponents<Collider>())
                    {
                        if (!c.enabled) continue;
                        var go = new GameObject(sub.name + " (충돌만)");
                        Undo.RegisterCreatedObjectUndo(go, "Pantry Visual Raise");
                        // 올라가는 물체 바깥(맨 위 물체의 부모)에 같은 월드 자리·크기로 둠 → 같이 올라가지 않음
                        go.transform.SetParent(t.parent, false);
                        Vector3 ps = t.parent != null ? t.parent.lossyScale : Vector3.one;
                        Vector3 ls = sub.lossyScale;
                        go.transform.localScale = new Vector3(ls.x / (Mathf.Abs(ps.x) > 1e-5f ? ps.x : 1f), ls.y / (Mathf.Abs(ps.y) > 1e-5f ? ps.y : 1f), ls.z / (Mathf.Abs(ps.z) > 1e-5f ? ps.z : 1f));
                        go.transform.SetPositionAndRotation(sub.position, sub.rotation);
                        go.layer = sub.gameObject.layer;
                        Collider copy = (Collider)go.AddComponent(c.GetType());
                        EditorUtility.CopySerialized(c, copy);
                        Undo.RecordObject(c, "Pantry Visual Raise");
                        c.enabled = false;
                        proxies++;
                    }
                }
                Undo.RecordObject(t, "Pantry Visual Raise");
                t.position += new Vector3(0f, dy, 0f);
                moved++;
            }
            string msg = $"탕비실 보이는 바닥을 {dy * 100f:+0.0;-0.0}cm 옮겨 복도와 높이 맞춤 (모델·가구 {moved}개, 밟는 판정은 그대로 — 충돌 복제본 {proxies}개)";
            Debug.Log("[MapFix v99] " + msg + "\n" + log);
            return msg;
        }

        private static float HighestHit(Vector3 xz, HashSet<Collider> only, float baseY)
        {
            float best = float.MinValue;
            foreach (RaycastHit h in Physics.RaycastAll(new Vector3(xz.x, baseY + 1.3f, xz.z), Vector3.down, 3f, ~0, QueryTriggerInteraction.Collide))
                if (only.Contains(h.collider) && h.point.y > best && h.point.y < baseY + 0.8f) best = h.point.y;
            return best > float.MinValue ? best : float.NaN;
        }

        // ---------------- v101: v99 '충돌만' 복제본 되돌리기 → 판정 정확히 원래 자리, 보이는 모양만 위로 ----------------
        public const string V101Marker = "Pantry Furniture Collision Exact (v101)";

        public static string RunV101()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == V101Marker)) return "이미 적용되어 있습니다.";
            string r = FixPantryProxies(scene);
            var marker = new GameObject(V101Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            EditorUtility.DisplayDialog("DEAD LETTER — 탕비실 판정 원래대로", r + "\n\n(자세한 내용은 Console 창)", "확인");
            return r;
        }

        /// <summary>
        /// v99 는 가구 충돌을 '충돌만' 복제본으로 남겼는데, 맵 모델의 뒤집힌 크기(-99.65)·회전 때문에
        /// 복제본 크기·방향이 원래와 어긋나 문 앞에 엉뚱한 충돌이 생길 수 있었다.
        /// → 복제본을 모두 지우고, 가구를 원래 충돌 자리로 정확히 되돌린 뒤(원래 충돌 다시 켬),
        ///    보이는 모양만 '가구의 자식'으로 복사해서 위로 올린다 (부모 변환을 그대로 물려받아 어긋날 수 없음).
        /// </summary>
        private static string FixPantryProxies(Scene scene)
        {
            var log = new StringBuilder();
            List<Transform> all = All(scene).ToList();
            List<Transform> proxies = all.Where(t => t.name.EndsWith(" (충돌만)")).ToList();
            var originals = all.Where(t => t.name.StartsWith("탕비실-") && !t.name.EndsWith("(충돌만)")).ToList();

            // 1) v99 가 올린 높이 = 원래 가구 위치 - 복제본 위치 (가운데값)
            var dys = new List<float>();
            foreach (Transform p in proxies)
            {
                string on = p.name.Substring(0, p.name.Length - " (충돌만)".Length);
                Transform o = originals.FirstOrDefault(x => x.name == on);
                if (o != null) dys.Add(o.position.y - p.position.y);
            }
            float dy = 0f;
            if (dys.Count > 0) { dys.Sort(); dy = dys[dys.Count / 2]; }
            log.AppendLine($"  v99 복제본 {proxies.Count}개, 올린 높이 {dy * 100f:F1}cm");

            // 2) 복제본 지우고, 가구(맨 위 것만)를 dy 만큼 내려 원래 충돌 자리로, 꺼진 충돌 다시 켬
            foreach (Transform p in proxies) Undo.DestroyObjectImmediate(p.gameObject);
            var hs = new HashSet<Transform>(originals);
            var tops = originals.Where(t => { for (Transform q = t.parent; q != null; q = q.parent) if (hs.Contains(q)) return false; return true; }).ToList();
            int restored = 0, visuals = 0, whole = 0;
            if (Mathf.Abs(dy) > 0.002f && Mathf.Abs(dy) < 0.6f)
            {
                foreach (Transform t in tops)
                {
                    bool scripted = t.GetComponentsInChildren<MonoBehaviour>(true).Any(m => m != null);
                    if (scripted) { whole++; continue; }   // 스크립트 있는 가구는 v99 처럼 통째로 올린 채 둠
                    Undo.RecordObject(t, "Pantry Exact");
                    t.position -= new Vector3(0f, dy, 0f);
                    foreach (Collider c in t.GetComponentsInChildren<Collider>(true))
                        if (!c.enabled && !c.isTrigger) { Undo.RecordObject(c, "Pantry Exact"); c.enabled = true; }
                    restored++;
                    // 3) 보이는 모양만 자식 복사본으로 dy 위에
                    foreach (MeshRenderer mr in t.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (mr.name.EndsWith(" (보이는 것)") || !mr.enabled) continue;
                        MeshFilter mf = mr.GetComponent<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null) continue;
                        var go = new GameObject(mr.name + " (보이는 것)");
                        Undo.RegisterCreatedObjectUndo(go, "Pantry Exact");
                        go.layer = mr.gameObject.layer;
                        go.transform.SetParent(mr.transform, false);
                        go.transform.localPosition = mr.transform.InverseTransformVector(new Vector3(0f, dy, 0f));
                        go.transform.localRotation = Quaternion.identity;
                        go.transform.localScale = Vector3.one;
                        go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                        var nr = go.AddComponent<MeshRenderer>();
                        EditorUtility.CopySerialized(mr, nr);
                        Undo.RecordObject(mr, "Pantry Exact");
                        mr.enabled = false;
                        visuals++;
                    }
                }
            }
            string msg = $"탕비실 가구 판정을 정확히 원래 자리로 되돌림: 가구 {restored}개 (보이는 모양 {visuals}개는 {dy * 100f:F1}cm 위에 복사), 스크립트 가구 {whole}개는 그대로";
            Debug.Log("[MapFix v101] " + msg + "\n" + log);
            return msg;
        }

        // ---------------- v102: 문 윗틀(Lintel)이 낮아 머리가 걸리던 것 ----------------
        public const string LintelMarker = "Door Lintels Raised (v102)";
        private const float LintelClearance = 2.25f;   // 바닥에서 윗틀 아랫면까지 최소 높이 (m)

        public static string RunRaiseLintels()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == LintelMarker)) return "이미 적용되어 있습니다.";
            string r = RaiseLintels(scene, true);
            var marker = new GameObject(LintelMarker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return r;
        }

        /// <summary>
        /// 문 윗틀 충돌(… Door Lintel) 아랫면이 바닥에서 2.25m 보다 낮으면 윗면은 그대로 두고 아랫면만 올린다.
        /// 탕비실 문 윗틀은 2.04m 로 다른 문(2.17m)보다 낮아서 지날 때 머리가 걸렸음 (Console [걸림] 로그로 확인).
        /// </summary>
        private static string RaiseLintels(Scene scene, bool showDialog)
        {
            var log = new StringBuilder();
            Transform gray = All(scene).FirstOrDefault(t => t.name == GrayboxRoot && t.parent == null);
            float floorY = gray != null ? gray.position.y : 0f;
            int n = 0;
            foreach (Transform t in All(scene).Where(t => t.name.EndsWith("Door Lintel")).ToList())
            {
                if (!t.TryGetComponent(out BoxCollider bc)) continue;
                Bounds b = bc.bounds;
                float want = floorY + LintelClearance;
                if (b.min.y >= want - 0.005f) continue;
                if (b.max.y <= want + 0.05f) { log.AppendLine($"  [건너뜀·너무 얇음] {t.name}"); continue; }
                // 축이 기울지 않은 상자만 (윗틀은 수평)
                Vector3 up = t.TransformVector(Vector3.up);
                if (Mathf.Abs(Mathf.Abs(Vector3.Dot(up.normalized, Vector3.up)) - 1f) > 0.01f) { log.AppendLine($"  [건너뜀·기울어짐] {t.name}"); continue; }
                float oldBottom = b.min.y, top = b.max.y;
                float k = (top - want) / (top - oldBottom);         // 높이 비율
                Undo.RecordObject(t, "Raise Lintel");
                Vector3 ls = t.localScale;
                t.localScale = new Vector3(ls.x, ls.y * k, ls.z);
                Physics.SyncTransforms();
                float shift = top - bc.bounds.max.y;                // 윗면이 원래 자리에 오게
                t.position += new Vector3(0f, shift, 0f);
                n++;
                log.AppendLine($"  {t.name}: 아랫면 {oldBottom - floorY:F2}m → {want - floorY:F2}m");
            }
            string msg = n > 0 ? $"문 윗틀 {n}개를 바닥에서 {LintelClearance:F2}m 위로 올림 (머리 걸림 해결)" : "낮은 문 윗틀 없음";
            Debug.Log("[MapFix v102] " + msg + "\n" + log);
            if (showDialog) EditorUtility.DisplayDialog("DEAD LETTER — 문 윗틀", msg + "\n\n" + log, "확인");
            return msg;
        }

        // ---------------- v103: 비밀의 방 임시 맵 소품(퓨즈박스 등) 끄기 ----------------
        public const string HiddenPropsMarker = "Hidden Room Graybox Props Off (v103)";

        public static string RunHideHiddenProps()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == HiddenPropsMarker)) return "이미 적용되어 있습니다.";
            var log = new StringBuilder();
            int n = 0;
            foreach (Transform t in All(scene).ToList())
            {
                if (System.Array.IndexOf(DeadLetter.Interaction.DeadLetterRuntimeFixes.HiddenGrayboxProps, t.name) < 0) continue;
                if (!t.gameObject.activeSelf) continue;
                Undo.RecordObject(t.gameObject, "Hide Hidden Props");
                t.gameObject.SetActive(false);   // 지우지 않고 끔 (임시 맵 생성기가 다시 만들지 않게)
                n++;
                log.AppendLine("  끔: " + t.name);
            }
            var marker = new GameObject(HiddenPropsMarker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            string msg = $"비밀의 방 임시 소품·빨간 조명 {n}개 끔 (퓨즈박스·엔진·파이프·공구함)";
            Debug.Log("[MapFix v103] " + msg + "\n" + log);
            return msg;
        }

        // (v93: 문을 못 지나가게 만들어 메뉴에서 뺌)
        private static void OldMapCleanupMenu()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("맵 정리", "플레이를 멈춘 다음 눌러 주세요.", "확인"); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            CleanOldFloors(scene, true);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        /// <summary>
        /// 실제로 보이는 맵(Final Map Visuals)은 충돌이 없고, 발밑 충돌은 예전 임시 맵의 바닥 상자가 맡고 있다.
        /// 그 바닥 상자 높이가 보이는 바닥과 어긋나 있으면 턱·구덩이가 생겨 '아래 바닥에 끼는' 문제가 난다.
        ///  - 보이는 바닥 위에 있는 임시 바닥 상자: 윗면을 보이는 바닥 높이에 딱 맞춤
        ///  - 보이는 맵 밖(아래에 보이는 바닥이 없는 곳)에 남아 있는 임시 맵 조각: 끔
        ///  - 보이는 바닥보다 0.3m 넘게 아래 묻혀 있는 상자: 끔 (떨어졌을 때 그 사이에 끼는 원인)
        /// </summary>
        private static string CleanOldFloors(Scene scene, bool showDialog)
        {
            var log = new StringBuilder();
            List<Transform> all = All(scene).ToList();
            Transform visuals = all.FirstOrDefault(t => t.name == "Final Map Visuals (Visual Only)");
            if (visuals == null) return "보이는 맵(Final Map Visuals)을 찾지 못해 건너뜀";
            Transform gray = all.FirstOrDefault(t => t.name == GrayboxRoot && t.parent == null);

            // 후보: 임시 맵(또는 보이는 맵 밖)의 바닥류 충돌 상자 — 스크립트가 붙은 것은 건드리지 않음
            var candidates = new List<Collider>();
            foreach (Transform t in all)
            {
                if (t.IsChildOf(visuals)) continue;
                if (gray != null ? !t.IsChildOf(gray) : !FloorLike.IsMatch(t.name)) continue;
                if (!t.TryGetComponent(out Collider c) || c.isTrigger || !c.enabled || !t.gameObject.activeInHierarchy) continue;
                if (t.GetComponents<MonoBehaviour>().Any(m => m != null)) continue;
                if (!FloorLike.IsMatch(t.name)) continue;   // 바닥류 이름만 (책상·탁자 같은 상자는 건드리지 않음)
                candidates.Add(c);
            }
            if (candidates.Count == 0) return "임시 맵 바닥 상자를 찾지 못함 (정리할 것 없음)";

            List<MeshCollider> temp = AddTempColliders(visuals.GetComponentsInChildren<MeshFilter>(true).Select(m => m.transform));
            var tempSet = new HashSet<Collider>(temp);
            bool prevBack = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            Physics.SyncTransforms();
            int aligned = 0, disabled = 0;
            try
            {
                float VisualFloorAt(Vector3 xz, float fromY)
                {
                    float best = float.MinValue;
                    foreach (RaycastHit h in Physics.RaycastAll(new Vector3(xz.x, fromY, xz.z), Vector3.down, 6f, ~0, QueryTriggerInteraction.Collide))
                        if (tempSet.Contains(h.collider) && h.point.y > best) best = h.point.y;
                    return best > float.MinValue ? best : float.NaN;
                }

                foreach (Collider c in candidates)
                {
                    Bounds b = c.bounds;
                    // 상자 위 여러 곳(가운데 + 네 모서리 안쪽)에서 보이는 바닥을 잼
                    var ys = new List<float>();
                    foreach (Vector2 o in new[] { Vector2.zero, new Vector2(-0.35f, -0.35f), new Vector2(0.35f, -0.35f), new Vector2(-0.35f, 0.35f), new Vector2(0.35f, 0.35f) })
                    {
                        Vector3 q = new(b.center.x + o.x * b.size.x, 0f, b.center.z + o.y * b.size.z);
                        float y = VisualFloorAt(q, b.max.y + 1.5f);
                        if (!float.IsNaN(y) && y < b.max.y + 1.2f) ys.Add(y);
                    }
                    Transform t = c.transform;
                    if (ys.Count == 0)
                    {
                        // 보이는 맵 밖 → 예전 임시 맵 조각
                        Undo.RecordObject(t.gameObject, "Old Map Cleanup");
                        t.gameObject.SetActive(false);
                        disabled++;
                        log.AppendLine($"  끔(맵 밖): {t.name}  윗면 {b.max.y:F2}");
                        continue;
                    }
                    ys.Sort();
                    float floor = ys[ys.Count / 2];
                    float diff = floor - b.max.y;
                    if (diff < -0.35f)
                    {
                        // 보이는 바닥보다 한참 위 (계단·단 같은 것일 수 있음) → 그대로 둠
                        log.AppendLine($"  그대로(바닥보다 {-diff:F2}m 위): {t.name}");
                    }
                    else if (diff > 0.3f)
                    {
                        // 보이는 바닥보다 한참 아래 묻힘
                        Undo.RecordObject(t.gameObject, "Old Map Cleanup");
                        t.gameObject.SetActive(false);
                        disabled++;
                        log.AppendLine($"  끔(바닥 아래 {diff:F2}m): {t.name}");
                    }
                    else if (Mathf.Abs(diff) > 0.01f)
                    {
                        Undo.RecordObject(t, "Old Map Cleanup");
                        t.position += new Vector3(0f, diff, 0f);
                        aligned++;
                        log.AppendLine($"  높이 맞춤 {diff:+0.000;-0.000}m: {t.name}");
                    }
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = prevBack;
                foreach (MeshCollider mc in temp) if (mc != null) Object.DestroyImmediate(mc);
            }
            string msg = $"예전 임시 맵 바닥 {candidates.Count}개 검사: 높이 맞춤 {aligned}개, 끔 {disabled}개";
            Debug.Log("[MapFix v91] " + msg + "\n" + log);
            if (showDialog) EditorUtility.DisplayDialog("DEAD LETTER — 예전 임시 맵 정리", msg + "\n\n(자세한 목록은 Console 창)", "확인");
            return msg;
        }

        [MenuItem("Tools/DEAD LETTER/맵 수정 (복도 조명·탕비실 선반)")]
        public static void RunFromMenu()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("맵 수정", "플레이를 멈춘 다음 눌러 주세요.", "확인"); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            Fix(scene, true);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        // ---------------- 공통 ----------------

        private static IEnumerable<Transform> All(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true));

        private static bool TryBounds(Transform t, out Bounds b)
        {
            b = default;
            bool any = false;
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return any;
        }

        /// <summary>이 메시들에 잠깐 충돌체를 붙임 (맵 모양은 보이기만 하는 메시라 충돌체가 없음)</summary>
        private static List<MeshCollider> AddTempColliders(IEnumerable<Transform> targets)
        {
            var list = new List<MeshCollider>();
            foreach (Transform t in targets)
            {
                if (!t.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
                var mc = t.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                mc.hideFlags = HideFlags.DontSave;
                list.Add(mc);
            }
            return list;
        }

        private static string Fix(Scene scene, bool showDialog)
        {
            var log = new StringBuilder();
            bool prevBack = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;   // 천장/바닥 면이 어느 쪽을 보든 맞힘
            string lamps, shelf;
            try
            {
                lamps = FixCorridorLamps(scene, log);
                shelf = FixPantryFurniture(scene, log);
            }
            finally
            {
                Physics.queriesHitBackfaces = prevBack;
            }
            string msg = lamps + "\n" + shelf;
            Debug.Log("[MapFix v85] " + msg + "\n" + log);
            if (showDialog) EditorUtility.DisplayDialog("DEAD LETTER — 맵 수정", msg + "\n\n(자세한 내용은 Console 창)", "확인");
            return msg.Replace("\n", " / ");
        }

        // ---------------- 1) 복도 천장 등 ----------------

        private static string FixCorridorLamps(Scene scene, StringBuilder log)
        {
            List<Transform> all = All(scene).ToList();
            // 복도 모양 메시 (사용자 맵 복도 + 늘린 조각)
            List<Transform> corridorMeshes = all.Where(t => t.name.Contains("복도") && t.GetComponent<MeshFilter>() != null).ToList();
            List<Transform> fixtures = all.Where(t => t.name == "Hall Ceiling Fixture" || t.name.Contains("Corridor Ceiling Fixture")).ToList();
            if (fixtures.Count == 0) return "복도 천장 등: 찾지 못함";
            if (corridorMeshes.Count == 0) log.AppendLine("  [확인] 복도 메시('복도' 이름)를 못 찾아 천장 상자(Ceiling)만 기준으로 씀");

            List<MeshCollider> temp = AddTempColliders(corridorMeshes);
            var ok = new HashSet<Collider>(temp);
            foreach (Transform t in all)
                if (t.name.Contains("Ceiling") && !t.name.Contains("Fixture") && t.TryGetComponent(out Collider c)) ok.Add(c);
            Physics.SyncTransforms();

            int moved = 0, skipped = 0;
            try
            {
                foreach (Transform f in fixtures)
                {
                    if (!TryBounds(f, out Bounds fb)) continue;
                    // 바닥 근처(1.4m)에서 위로 쏴서 처음 맞는 천장
                    float ceil = float.NaN;
                    var origin = new Vector3(fb.center.x, 1.4f, fb.center.z);
                    float best = float.MaxValue;
                    foreach (RaycastHit h in Physics.RaycastAll(origin, Vector3.up, 6f, ~0, QueryTriggerInteraction.Collide))
                        if (ok.Contains(h.collider) && h.point.y > 1.9f && h.point.y < best) best = h.point.y;
                    if (best < float.MaxValue) ceil = best;
                    if (float.IsNaN(ceil)) { skipped++; log.AppendLine($"  [건너뜀] {f.name}: 위쪽 천장을 못 찾음 (윗면 {fb.max.y:F2})"); continue; }

                    // 등 윗부분을 천장 속에 묻음 → 천장과 등 사이 틈·그림자가 안 생김
                    float dy = (ceil + fb.size.y * LampEmbed) - fb.max.y;
                    if (Mathf.Abs(dy) > 0.004f)
                    {
                        Undo.RecordObject(f, "Map Fix");
                        f.position += new Vector3(0f, dy, 0f);
                        moved++;
                        log.AppendLine($"  {f.name}: {dy:+0.000;-0.000}m → 천장 {ceil:F2} 에 {LampEmbed * 100f:F0}% 묻힘");
                    }
                    // 보이게
                    if (!f.gameObject.activeSelf) f.gameObject.SetActive(true);
                    foreach (Renderer r in f.GetComponentsInChildren<Renderer>(true))
                    {
                        r.enabled = true;
                        // 빛나는 등이 스스로 그림자를 만들거나 받아 천장과 등 사이가 시커멓게 되지 않게
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        r.receiveShadows = false;
                    }

                    // 짝이 되는 빛 → 등 바로 아래
                    string lightName = f.name == "Hall Ceiling Fixture" ? "Hall Amber Light" : f.name.Replace("Corridor Ceiling Fixture", "Corridor Light");
                    Transform l = all.FirstOrDefault(t => t.name == lightName && t.GetComponent<Light>() != null);
                    if (l == null)
                    {
                        // 이름이 안 맞으면 가장 가까운 빛
                        l = all.Where(t => t.GetComponent<Light>() != null)
                               .OrderBy(t => Vector2.Distance(new Vector2(t.position.x, t.position.z), new Vector2(fb.center.x, fb.center.z)))
                               .FirstOrDefault(t => Vector2.Distance(new Vector2(t.position.x, t.position.z), new Vector2(fb.center.x, fb.center.z)) < 0.8f);
                    }
                    if (l != null)
                    {
                        TryBounds(f, out fb);
                        float ly = fb.min.y - 0.12f;
                        if (Mathf.Abs(l.position.y - ly) > 0.004f)
                        {
                            Undo.RecordObject(l, "Map Fix");
                            l.position = new Vector3(l.position.x, ly, l.position.z);
                        }
                    }
                }
            }
            finally
            {
                foreach (MeshCollider mc in temp) if (mc != null) Object.DestroyImmediate(mc);
            }
            return $"복도 천장 등 {fixtures.Count}개 중 {moved}개를 천장에 붙임(일부 묻힘)" + (skipped > 0 ? $" ({skipped}개는 천장을 못 찾아 그대로)" : "");
        }

        // ---------------- 2) 탕비실 가구 바닥 위로 ----------------

        private static string FixPantryFurniture(Scene scene, StringBuilder log)
        {
            List<Transform> all = All(scene).ToList();
            List<Transform> furniture = all.Where(t => t.name.StartsWith("탕비실-") && t.GetComponent<Renderer>() != null).ToList();
            Transform room = all.FirstOrDefault(t => t.name == "탕비실" && t.GetComponent<MeshFilter>() != null);
            if (furniture.Count == 0) return "탕비실 가구: 찾지 못함";
            if (room == null) return "탕비실 방 모델을 못 찾아 가구 높이 맞추기 건너뜀";

            List<MeshCollider> temp = AddTempColliders(new[] { room });
            Physics.SyncTransforms();
            int raised = 0;
            try
            {
                if (temp.Count == 0) return "탕비실 방 모델에 메시가 없어 건너뜀";
                MeshCollider roomCol = temp[0];
                Bounds rb = room.GetComponent<Renderer>().bounds;

                // 방 안 여러 곳에서 아래로 쏴서 바닥 높이 (가운데값)
                var floors = new List<float>();
                float y0 = rb.min.y + 1.2f;
                for (int ix = 1; ix < 8; ix++)
                for (int iz = 1; iz < 8; iz++)
                {
                    var o = new Vector3(Mathf.Lerp(rb.min.x, rb.max.x, ix / 8f), y0, Mathf.Lerp(rb.min.z, rb.max.z, iz / 8f));
                    float best = float.MinValue;
                    foreach (RaycastHit h in Physics.RaycastAll(o, Vector3.down, 3f, ~0, QueryTriggerInteraction.Collide))
                        if (h.collider == roomCol && h.point.y > best) best = h.point.y;
                    if (best > float.MinValue) floors.Add(best);
                }
                if (floors.Count == 0) return "탕비실 바닥을 못 찾아 건너뜀";
                floors.Sort();
                float floorY = floors[floors.Count / 2];
                log.AppendLine($"  탕비실 바닥 높이 {floorY:F3} (측정 {floors.Count}곳)");

                foreach (Transform t in furniture)
                {
                    Bounds b = t.GetComponent<Renderer>().bounds;
                    if (b.size.y > 2.6f) continue;                  // 방 크기 같은 큰 것 제외
                    float sink = floorY - b.min.y;
                    if (sink <= 0.005f || sink > 0.8f) continue;    // 안 파묻혔거나, 너무 크게 다르면(다른 층) 건드리지 않음
                    Undo.RecordObject(t, "Map Fix");
                    t.position += new Vector3(0f, sink, 0f);
                    raised++;
                    log.AppendLine($"  {t.name}: {sink:F3}m 올림");
                }
            }
            finally
            {
                foreach (MeshCollider mc in temp) if (mc != null) Object.DestroyImmediate(mc);
            }
            return raised > 0 ? $"탕비실 가구 {raised}개를 바닥 위로 올림" : "탕비실 가구: 파묻힌 것 없음";
        }
    }
}
