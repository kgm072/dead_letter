using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// 작업실 우편함(MailboxVisual)에 우편함 텍스쳐(Mailbox_BaseColor.png)를 입힌다.
    /// 우편함 모델의 UV 가 이 텍스쳐의 빨간 우편함 조각들에 맞춰져 있다.
    /// 공포 분위기용 셰이더(DeadLetter/FlatDark)로 만들어 다른 물체와 같은 밝기로 보이게 한다.
    /// </summary>
    public static class MailboxTextureSetup
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string TexturePath = "Assets/Art/Textures/Mailbox_BaseColor.png";
        private const string MaterialPath = "Assets/Art/Materials/Mailbox_Workshop.mat";
        private const string VisualName = "MailboxVisual";

        public static string Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            AssetDatabase.ImportAsset(TexturePath, ImportAssetOptions.ForceSynchronousImport);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
            if (tex == null) return "우편함 텍스쳐 파일이 없음";

            Shader shader = Shader.Find("DeadLetter/FlatDark");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!AssetDatabase.IsValidFolder("Assets/Art/Materials")) AssetDatabase.CreateFolder("Assets/Art", "Materials");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (mat == null)
            {
                mat = new Material(shader) { name = "Mailbox_Workshop" };
                AssetDatabase.CreateAsset(mat, MaterialPath);
            }
            mat.shader = shader;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_SelfBrightness")) mat.SetFloat("_SelfBrightness", 0f);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 2f);
            EditorUtility.SetDirty(mat);

            int n = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != VisualName) continue;
                foreach (MeshRenderer r in t.GetComponentsInChildren<MeshRenderer>(true))
                {
                    Undo.RecordObject(r, "Mailbox Texture");
                    var mats = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                    for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                    r.sharedMaterials = mats;
                    EditorUtility.SetDirty(r);
                    n++;
                }
            }
            if (n == 0) return "우편함(MailboxVisual)을 찾지 못함";
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            return $"우편함 텍스쳐 적용 ({n}개)";
        }
    }
}
