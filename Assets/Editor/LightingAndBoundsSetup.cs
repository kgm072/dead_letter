using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// v40: 복도 조명 낮추기 + 그림자 품질 올리기 + 손님 출입문 밖으로 플레이어가 못 나가게 막기.
    /// 자동 설정(DeadLetterAutoSetup)에서 실행된다. 여러 번 실행해도 결과가 같다.
    /// </summary>
    public static class LightingAndBoundsSetup
    {
        public const string Marker = "Lighting & Bounds Applied (v40)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string BlockerName = "Customer Entrance Player Blocker";

        public static string Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            string pipe = ConfigurePipelineShadows();
            int lights = ConfigureLights(scene);
            string block = "출입문 투명 벽 없음 (v54 부터 창구 유리벽으로 대신함)";

            if (!scene.GetRootGameObjects().Any(g => g.name == Marker))
            {
                var marker = new GameObject(Marker) { tag = "EditorOnly" };
                SceneManager.MoveGameObjectToScene(marker, scene);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            return $"조명 {lights}개 조정, {pipe}, {block}";
        }

        // ---------- 그림자 품질 ----------
        private static string ConfigurePipelineShadows()
        {
            int n = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset"))
            {
                var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (asset == null) continue;
                var so = new SerializedObject(asset);
                void SetI(string name, int v) { SerializedProperty p = so.FindProperty(name); if (p != null) p.intValue = v; }
                void SetF(string name, float v) { SerializedProperty p = so.FindProperty(name); if (p != null) p.floatValue = v; }
                SetI("m_AdditionalLightsShadowmapResolution", 4096);   // 점광 그림자 해상도 2배
                SetI("m_AdditionalLightsShadowResolutionTierMedium", 512);
                SetI("m_AdditionalLightsShadowResolutionTierHigh", 1024);
                SetI("m_SoftShadowQuality", 3);                          // 부드러운 그림자 (높음)
                SetF("m_ShadowDistance", 30f);
                SetF("m_ShadowDepthBias", 0.6f);
                SetF("m_ShadowNormalBias", 0.6f);
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(asset);
                n++;
            }
            return $"그림자 설정 {n}개";
        }

        // ---------- 조명 ----------
        private static int ConfigureLights(Scene scene)
        {
            int n = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Light l in root.GetComponentsInChildren<Light>(true))
            {
                if (l.type != LightType.Point && l.type != LightType.Spot) continue;
                string name = l.name;
                bool fill = name.Contains("(Room Fill)");
                bool corridorExtra = name.Contains("Corridor Light 2");
                bool hall = name == "Hall Amber Light";
                bool corridor = name.Contains("Corridor Light") && !corridorExtra;

                Undo.RecordObject(l, "Lighting");
                if (hall) { l.intensity = 4.2f; l.range = Mathf.Min(l.range, 10f); }
                else if (corridor) { l.intensity = 3f; l.range = Mathf.Min(l.range, 8f); }
                else if (corridorExtra) { l.intensity = 2.2f; l.range = Mathf.Min(l.range, 7f); }

                if (fill || corridorExtra)
                {
                    l.shadows = LightShadows.None;   // 보조등은 그림자 없음 → 그림자 지도 해상도를 본등에 몰아줌
                }
                else
                {
                    l.shadows = LightShadows.Soft;
                    l.shadowStrength = 0.92f;
                    l.shadowNearPlane = 0.08f;
                    l.shadowBias = 0.03f;
                    l.shadowNormalBias = 0.3f;
                    if (l.TryGetComponent(out UniversalAdditionalLightData data))
                    {
                        var so = new SerializedObject(data);
                        SerializedProperty p = so.FindProperty("m_AdditionalLightsShadowResolutionTier");
                        if (p != null) { p.intValue = 1; so.ApplyModifiedPropertiesWithoutUndo(); } // 중간(512)
                    }
                }
                EditorUtility.SetDirty(l);
                n++;
            }
            return n;
        }

        // ---------- 손님 출입문 밖 막기 ----------
        private static string AddEntranceBlocker(Scene scene)
        {
            Transform pivot = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                pivot = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Counter Exterior Door Pivot");
                if (pivot != null) break;
            }
            if (pivot == null) return "손님 출입문을 찾지 못함";

            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true).Where(x => x.name == BlockerName).ToList())
                    Object.DestroyImmediate(t.gameObject);

            // 문짝 크기 (닫힌 상태)
            Bounds b = new Bounds(pivot.position, Vector3.zero);
            bool any = false;
            foreach (Collider c in pivot.GetComponentsInChildren<Collider>(true))
            {
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            foreach (Renderer r in pivot.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            // 바깥 방향 = 교차로(원점)에서 멀어지는 쪽, 문이 붙은 벽의 수직 방향
            Vector3 c0 = any ? b.center : pivot.position;
            bool alongZ = Mathf.Abs(c0.z) >= Mathf.Abs(c0.x);
            Vector3 outward = alongZ ? new Vector3(0, 0, Mathf.Sign(c0.z)) : new Vector3(Mathf.Sign(c0.x), 0, 0);
            float width = Mathf.Max(1.4f, (alongZ ? b.size.x : b.size.z) + 0.8f);

            var go = new GameObject(BlockerName);
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.position = new Vector3(c0.x, pivot.position.y + 1.5f, c0.z) + outward * 0.3f; // 문짝 바로 바깥 (문은 그대로 열리고 플레이어만 못 나감)
            go.transform.rotation = Quaternion.LookRotation(outward, Vector3.up);
            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(width + 1.2f, 3.2f, 0.4f);
            // 손님은 콜라이더와 상관없이 이동하므로 플레이어만 막힌다
            Undo.RegisterCreatedObjectUndo(go, "Blocker");
            return $"손님 출입문 바깥 막음 ({go.transform.position.x:F1}, {go.transform.position.z:F1})";
        }
    }
}
