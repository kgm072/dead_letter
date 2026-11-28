using System.Collections.Generic;
using System.Linq;
using DeadLetter.Atmosphere;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// 공포 분위기를 게임 씬에 '저장'한다 (플레이하지 않아도 씬 화면이 게임과 같게 보임).
    /// - 모든 물체 재질을 FlatDark 재질 에셋으로 교체 (Assets/Art/Materials/FlatDark/)
    /// - 천장 등: 흰색 + 부드러운 그림자, 방향광: 끔
    /// - 기존 Global Volume 끔, 안개 끔, 공포 화면 효과 프로필 에셋 + Volume 추가
    /// - HorrorAtmosphere 오브젝트 설치
    /// 실행 전에 씬을 Assets/_Backups 에 백업한다. 자동 설정(DeadLetterAutoSetup)이 한 번 실행한다.
    /// </summary>
    public static class HorrorAtmosphereSetup
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string ShaderPath = "Assets/Shaders/DeadLetterFlatDark.shader";
        private const string MaterialFolder = "Assets/Art/Materials/FlatDark";
        private const string ProfilePath = "Assets/Settings/HorrorAtmosphereProfile.asset";
        private const string BackupFolder = "Assets/_Backups";
        private const string ObjectName = "Horror Atmosphere";
        public const string AppliedMarker = "Horror Atmosphere Applied (Baked)";
        // 방(복도 제외) 밝기: 주 조명 세기 배율 + 그림자 없는 보조광(원래 세기 대비)
        private const float RoomLightBoost = 1.15f;  // v26: 1.5 → 1.15 (방 조금 더 어둡게)
        private const float RoomFillRatio = 0.4f;    // v26: 0.8 → 0.4 (구석은 더 어둡게)
        private const float OldFillRatio = 0.8f;     // v25 이전에 만든 보조광 비율 (원래 세기 계산용)
        private const float RoomLightRange = 6.5f;   // v26: 9.5 → 6.5 (등 아래만 밝고 금방 어두워짐)
        public const string MoodMarker = "Horror Mood Applied (v26)";
        private const string FillSuffix = " (Room Fill)";

        [MenuItem("Tools/DEAD LETTER/Atmosphere/Apply Horror Atmosphere To Scene")]
        public static void BakeMenu()
        {
            string result = Bake(true);
            EditorUtility.DisplayDialog("Horror Atmosphere", result, "확인");
        }

        [MenuItem("Tools/DEAD LETTER/Atmosphere/Restore Scene Before Horror Atmosphere")]
        public static void RestoreMenu()
        {
            if (!System.IO.Directory.Exists(BackupFolder)) return;
            string backup = System.IO.Directory.GetFiles(BackupFolder, "SampleScene_BeforeHorrorAtmosphere_*.unity")
                .OrderByDescending(f => f).FirstOrDefault()?.Replace('\\', '/');
            if (backup == null)
            {
                EditorUtility.DisplayDialog("복원", "백업을 찾을 수 없습니다.", "확인");
                return;
            }
            if (!EditorUtility.DisplayDialog("복원", $"이 백업으로 게임 씬을 되돌릴까요?\n{backup}", "되돌리기", "취소")) return;
            System.IO.File.Copy(backup, ScenePath, true);
            AssetDatabase.ImportAsset(ScenePath, ImportAssetOptions.ForceUpdate);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        public static string Bake(bool interactive)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (shader == null) return $"셰이더를 찾을 수 없습니다: {ShaderPath}";

            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (interactive ? !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo() : scene.isDirty)
                    return "취소됨 (저장되지 않은 씬)";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            // 백업
            EditorSceneManager.SaveScene(scene);
            if (!AssetDatabase.IsValidFolder(BackupFolder)) AssetDatabase.CreateFolder("Assets", "_Backups");
            string backupPath = $"{BackupFolder}/SampleScene_BeforeHorrorAtmosphere_{System.DateTime.Now:yyyyMMdd_HHmmss}.unity";
            AssetDatabase.CopyAsset(ScenePath, backupPath);

            // HorrorAtmosphere 오브젝트
            GameObject go = scene.GetRootGameObjects().FirstOrDefault(g => g.GetComponent<HorrorAtmosphere>() != null);
            if (go == null)
            {
                go = new GameObject(ObjectName);
                SceneManager.MoveGameObjectToScene(go, scene);
            }
            HorrorAtmosphere atmo = go.GetComponent<HorrorAtmosphere>();
            if (atmo == null) atmo = go.AddComponent<HorrorAtmosphere>();
            atmo.FlatShader = shader;

            // 1) 재질 교체
            EnsureFolder(MaterialFolder);
            var map = new Dictionary<Material, Material>();
            int replaced = 0, created = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer || r is SpriteRenderer || r is SkinnedMeshRenderer) continue;
                    Material[] mats = r.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        Material src = mats[i];
                        if (src == null) continue;
                        if (!map.TryGetValue(src, out Material dst))
                        {
                            dst = atmo.BuildFlat(src);
                            if (dst != src)
                            {
                                // 같은 원본 재질이면 항상 같은 파일 (다시 실행해도 중복 생성 안 함)
                                string path = $"{MaterialFolder}/{Sanitize(src.name)}_{StableId(src)}.mat";
                                Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
                                if (existing != null)
                                {
                                    existing.shader = dst.shader;
                                    existing.CopyPropertiesFromMaterial(dst);
                                    EditorUtility.SetDirty(existing);
                                    Object.DestroyImmediate(dst);
                                    dst = existing;
                                }
                                else
                                {
                                    AssetDatabase.CreateAsset(dst, path);
                                    created++;
                                }
                            }
                            map[src] = dst;
                        }
                        if (dst != src) { mats[i] = dst; changed = true; }
                    }
                    if (changed)
                    {
                        Undo.RecordObject(r, "Horror Atmosphere");
                        r.sharedMaterials = mats;
                        replaced++;
                    }
                }
            }

            // 1-b) 문틀/문 위 임시 상자(그레이박스) 숨기기
            //      사용자 맵 모델에 문틀과 문 위 벽이 이미 있어서, 임시 상자가 그 위를 덮어 텍스쳐가 이상하게 보였다.
            //      보이는 것만 끄고 충돌(Collider)은 그대로 둔다.
            int frames = 0;
            var frameName = new System.Text.RegularExpressions.Regex(
                @"^(Counter Hall|Counter Exterior|Workshop Hall|Storage Hall|Storage Exterior|Pantry Hall|Hidden Room) Door (Lintel|Left Post|Right Post|Near Post|Far Post)$");
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r.enabled || !frameName.IsMatch(r.name)) continue;
                Undo.RecordObject(r, "Horror Atmosphere");
                r.enabled = false;
                frames++;
            }

            // 1-c) 문 높이 맞추기: 문 모델이 바닥(0.1993m)보다 0.2m 낮게 놓여 있어 문 위에 빈틈이 생겼다.
            //      맵 모델에서 문 아래 = 바닥 높이이므로, 문 모델 아래가 바닥 높이에 오도록 올린다. (충돌/경첩은 그대로)
            const float VisualFloorY = 0.1993f;
            int doorsRaised = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                string mp = AssetDatabase.GetAssetPath(mf.sharedMesh);
                if (!mp.EndsWith("DeadLetter_FinalMap.fbx") && !mp.EndsWith("DeadLetter_FinalMap_Latest.fbx")) continue;
                if (!mf.sharedMesh.name.Contains("문") || mf.GetComponentInParent<Transform>() == null) continue;
                Bounds b = mf.sharedMesh.bounds;
                Matrix4x4 m = mf.transform.localToWorldMatrix;
                float minY = float.MaxValue;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    minY = Mathf.Min(minY, m.MultiplyPoint3x4(c).y);
                }
                float dy = VisualFloorY - minY;
                if (dy < 0.05f || dy > 0.4f) continue; // 이미 맞거나 다른 경우는 건드리지 않음
                Undo.RecordObject(mf.transform, "Horror Atmosphere");
                mf.transform.position += new Vector3(0f, dy, 0f);
                doorsRaised++;
            }

            // 2) 조명
            int lamps = 0, off = 0, rooms = 0;
            bool moodApplied = scene.GetRootGameObjects().Any(g => g.name == MoodMarker);
            Light[] allLights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include);
            var existingFills = new HashSet<string>(allLights.Where(x => x.name.EndsWith(FillSuffix)).Select(x => x.name));
            foreach (Light l in allLights)
            {
                if (l.gameObject.scene != scene) continue;
                Undo.RecordObject(l, "Horror Atmosphere");
                if (l.type == LightType.Point || l.type == LightType.Spot)
                {
                    bool isFill = l.name.EndsWith(FillSuffix);
                    l.color = Color.white;
                    l.shadows = isFill ? LightShadows.None : LightShadows.Soft;
                    Light oldFill = isFill ? null : allLights.FirstOrDefault(x => x.name == l.name + FillSuffix);
                    if (!isFill && l.enabled && IsRoomLight(l) && oldFill != null && !moodApplied)
                    {
                        // 예전 설정(1.5배 + 보조광 0.8)으로 만든 방 → 새 설정으로 다시 맞춤
                        Undo.RecordObject(oldFill, "Horror Atmosphere");
                        float original = oldFill.intensity / OldFillRatio;
                        l.intensity = original * RoomLightBoost;
                        oldFill.intensity = original * RoomFillRatio;
                        oldFill.range = RoomLightRange * 1.1f;
                        l.range = Mathf.Min(l.range, RoomLightRange);
                        rooms++;
                    }
                    if (!isFill && l.enabled && IsRoomLight(l) && oldFill == null && !existingFills.Contains(l.name + FillSuffix))
                    {
                        l.range = Mathf.Min(l.range, RoomLightRange);
                        // 방이 너무 어두움 → 주 조명을 올리고, 그림자 진 구석용 보조광 추가 (복도는 그대로)
                        float original = l.intensity;
                        l.intensity = original * RoomLightBoost;
                        var fgo = new GameObject(l.name + FillSuffix);
                        Undo.RegisterCreatedObjectUndo(fgo, "Horror Atmosphere");
                        fgo.transform.SetParent(l.transform.parent, false);
                        fgo.transform.SetPositionAndRotation(l.transform.position, l.transform.rotation);
                        Light fill = fgo.AddComponent<Light>();
                        fill.type = LightType.Point;
                        fill.color = Color.white;
                        fill.intensity = original * RoomFillRatio;
                        fill.range = l.range * 1.1f;
                        fill.shadows = LightShadows.None;
                        fill.renderMode = LightRenderMode.ForcePixel;
                        rooms++;
                    }
                    l.shadowStrength = 1f;
                    l.shadowBias = 0.03f;
                    l.shadowNormalBias = 0.3f;
                    lamps++;
                }
                else if (l.enabled)
                {
                    l.enabled = false;
                    off++;
                }
            }

            // 3) 화면 효과
            VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                EnsureFolder("Assets/Settings");
                AssetDatabase.CreateAsset(profile, ProfilePath);
                atmo.FillProfile(profile);
                foreach (VolumeComponent c in profile.components)
                {
                    c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                    AssetDatabase.AddObjectToAsset(c, profile);
                }
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssets();
            }

            Volume volume = go.GetComponentInChildren<Volume>(true);
            if (volume == null)
            {
                var vgo = new GameObject("Horror Atmosphere Volume");
                vgo.transform.SetParent(go.transform, false);
                volume = vgo.AddComponent<Volume>();
            }
            volume.isGlobal = true;
            volume.priority = 100f;
            volume.sharedProfile = profile;
            volume.enabled = true;
            atmo.SetBakedVolume(profile, volume);

            int volumesOff = 0;
            foreach (Volume v in Object.FindObjectsByType<Volume>(FindObjectsInactive.Include))
            {
                if (v == volume || v.gameObject.scene != scene || !v.enabled) continue;
                Undo.RecordObject(v, "Horror Atmosphere");
                v.enabled = false;
                volumesOff++;
            }
            RenderSettings.fog = false;

            DeadLetterAutoSetup.ConfigureSsao();

            if (!moodApplied)
            {
                var mood = new GameObject(MoodMarker) { tag = "EditorOnly" };
                SceneManager.MoveGameObjectToScene(mood, scene);
            }
            if (!scene.GetRootGameObjects().Any(g => g.name == AppliedMarker))
            {
                var marker = new GameObject(AppliedMarker) { tag = "EditorOnly" };
                SceneManager.MoveGameObjectToScene(marker, scene);
            }

            EditorUtility.SetDirty(atmo);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            string summary = $"공포 분위기를 씬에 적용했습니다. (방 조명 {rooms}곳 조정)\n" +
                             $"재질 교체: 렌더러 {replaced}개 (새 재질 {created}개, {MaterialFolder})\n" +
                             $"문틀 임시 상자 {frames}개 숨김, 문 {doorsRaised}개 높이 맞춤, 천장 등 {lamps}개 흰색+그림자, 방향광 {off}개 끔, 기존 볼륨 {volumesOff}개 끔, 안개 끔\n" +
                             $"백업: {backupPath}";
            Debug.Log("[HorrorAtmosphereSetup] " + summary);
            return summary;
        }

        // 예전 메뉴 이름 호환
        [MenuItem("Tools/DEAD LETTER/Atmosphere/Install Horror Atmosphere")]
        public static void Install() => BakeMenu();

        private static bool IsRoomLight(Light l)
        {
            string n = l.name;
            if (n.Contains("Hall") || n.Contains("Corridor") || n.Contains("복도")) return false; // 복도는 지금 밝기 유지
            if (n.Contains("Status")) return false; // 기계 상태 표시등
            return true;
        }

        private static void EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        private static string StableId(Object o)
        {
            string key = AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o, out string guid, out long lid)
                ? guid + ":" + lid
                : o.name;
            uint h = 2166136261;
            foreach (char c in key) { h ^= c; h *= 16777619; }
            return h.ToString("x8");
        }

        private static string Sanitize(string s)
        {
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }
    }
}
