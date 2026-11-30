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
    /// 공포 요소(방 바꾸기·복도 너머 얼굴·전등 깜빡이기)를 게임 씬에 넣는다.
    /// 얼굴 그림 1·2·3·6·8번을 반투명 재질로 만들어 'Horror Events' 오브젝트에 연결한다.
    /// </summary>
    public static class HorrorEventsSetup
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string FaceFolder = "Assets/Art/Horror/Faces";
        private static readonly int[] FaceNumbers = { 1, 2, 3, 6, 8 };
        private const string ObjectName = "Horror Events";

        [MenuItem("Tools/DEAD LETTER/Atmosphere/Apply Horror Events (방 바꾸기·얼굴·전등)")]
        public static void Menu() => EditorUtility.DisplayDialog("공포 요소", Run(true), "확인");

        public static string Run(bool interactive)
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (interactive ? !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo() : scene.isDirty)
                    return "취소됨 (저장되지 않은 씬)";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            var mats = new System.Collections.Generic.List<Material>();
            foreach (int n in FaceNumbers)
            {
                string texPath = $"{FaceFolder}/Face_{n}.png";
                if (AssetImporter.GetAtPath(texPath) is TextureImporter ti)
                {
                    bool changed = false;
                    if (!ti.alphaIsTransparency) { ti.alphaIsTransparency = true; changed = true; }
                    if (ti.wrapMode != TextureWrapMode.Clamp) { ti.wrapMode = TextureWrapMode.Clamp; changed = true; }
                    if (changed) ti.SaveAndReimport();
                }
                Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                if (tex == null) continue;
                string matPath = $"{FaceFolder}/Face_{n}.mat";
                Shader faceShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/DeadLetterFaceOverlay.shader")
                                    ?? Shader.Find("Universal Render Pipeline/Unlit");
                Material m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (m == null)
                {
                    m = new Material(faceShader) { name = $"Face_{n}" };
                    AssetDatabase.CreateAsset(m, matPath);
                }
                if (faceShader != null && m.shader != faceShader) m.shader = faceShader; // 양면·반투명 전용 셰이더
                m.SetTexture("_BaseMap", tex);
                m.mainTexture = tex;
                m.SetColor("_BaseColor", new Color(0.85f, 0.83f, 0.8f, 1f)); // 어두운 복도에서도 보이게
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                m.renderQueue = (int)RenderQueue.Transparent;
                EditorUtility.SetDirty(m);
                mats.Add(m);
            }

            GameObject go = scene.GetRootGameObjects().FirstOrDefault(g => g.GetComponent<HorrorEvents>() != null);
            if (go == null)
            {
                go = new GameObject(ObjectName);
                SceneManager.MoveGameObjectToScene(go, scene);
            }
            HorrorEvents ev = go.GetComponent<HorrorEvents>();
            if (ev == null) ev = go.AddComponent<HorrorEvents>();
            ev.Configure(mats.ToArray());
            // 예전에 저장된 값 대신 최신 기본값 (얼굴 크게, 더 많이 보이게)
            var so = new SerializedObject(ev);
            void SetF(string name, float v) { SerializedProperty sp = so.FindProperty(name); if (sp != null) sp.floatValue = v; }
            SetF("faceHeight", 1.25f);
            SetF("faceCenterY", 1.4f);
            SetF("facePeek", 0.75f);
            SetF("faceHideAtProgress", 0.25f);
            SetF("faceHideAfterMeters", 3f);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(ev);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            return $"공포 요소 설치: 얼굴 {mats.Count}종(1·2·3·6·8번), 방 바꾸기(3일차부터), 전등 깜빡이기";
        }

        public static bool IsInstalled(string sceneText) => sceneText.Contains("m_Name: " + ObjectName);
    }
}
