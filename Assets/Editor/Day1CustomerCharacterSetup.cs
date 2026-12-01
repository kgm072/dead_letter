using System.Collections.Generic;
using System.Linq;
using DeadLetter.Characters;
using DeadLetter.Mail;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// 1~3일차 손님 캐릭터(5명 x 3일)를 임포트 설정하고, 게임 씬의 손님 NPC에 연결한다.
    /// 메뉴: Tools/DEAD LETTER/Characters/Setup Customers (DAY 1-3)
    /// 여러 번 실행해도 안전하다 (그레이박스를 다시 생성한 뒤에도 이 메뉴만 다시 누르면 된다).
    /// </summary>
    public static class CustomerCharacterSetup
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string CustomerObjectName = "Test Mascot Customer";
        private const string CharacterRoot = "Assets/Art/Characters";

        // true: 손님 캐릭터를 조명 영향 없이 텍스처에 그린 색 그대로 보여준다 (URP Unlit).
        // false: 조명을 받는 일반 재질 (URP Lit).
        private const bool CharactersUnlit = true;

        // armDown: 팔 내리는 각도. 모범생은 가중치를 다시 계산한 FBX로 교체해서 다른 사람 캐릭터와 같은 74도.
        // 인형탈은 Biped 뼈대 + 팔 가중치가 손에 몰려 있어서 전용 '뒤뚱 걷기'(Waddle)를 쓰고 팔은 40도만 내린다.
        private static readonly (string id, string name, float height, float armDown)[] CustomerTypes =
        {
            ("mascot", "Mascot", 1.70f, 40f),                // 인형탈 (뒤뚱 걷기)
            ("drunk_driver", "OfficeWorker", 1.75f, 74f),    // 직장인 (음주운전)
            ("model_student", "Student", 1.66f, 74f),        // 학생 (모범생, 가중치 다시 계산한 모델)
            ("bad_construction", "Laborer", 1.74f, 74f),     // 노동자 (부실공사)
            ("troublemaker", "Drowned", 1.70f, 74f),         // 익사자
        };

        private struct CustomerAsset
        {
            public int day;
            public string id;
            public float height;
            public float armDown;
            public string modelPath;
            public string baseMapPath;
            public string closedMapPath;
            public string materialPath;
        }

        private static IEnumerable<CustomerAsset> Customers()
        {
            for (int day = 1; day <= 3; day++)
            {
                foreach (var c in CustomerTypes)
                {
                    string folder = $"{CharacterRoot}/Day{day}";
                    yield return new CustomerAsset
                    {
                        day = day,
                        id = c.id,
                        height = c.height,
                        // 3일차 모범생은 외투가 넓어서 팔을 74도로 내리면 소매가 옆구리를 뚫는다 → 63도
                        armDown = (day == 3 && c.id == "model_student") ? 63f : c.armDown,
                        modelPath = $"{folder}/Day{day}_{c.name}.fbx",
                        baseMapPath = $"{folder}/Day{day}_{c.name}_BaseMap.png",
                        closedMapPath = $"{folder}/Day{day}_{c.name}_BaseMap_EyesClosed.png",
                        materialPath = $"{folder}/Materials/Day{day}_{c.name}.mat",
                    };
                }
            }
        }

        [MenuItem("Tools/DEAD LETTER/Characters/Setup Customers (DAY 1-3)")]
        public static void Setup() => Run(true);

        /// <summary>interactive=false: 대화상자 없이 실행 (자동 설정용). 성공하면 true.</summary>
        public static bool Run(bool interactive)
        {
            List<string> report = new();

            // 1) FBX 임포트 설정
            foreach (CustomerAsset c in Customers())
            {
                string path = c.modelPath;
                ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null)
                {
                    report.Add($"[없음] {path}");
                    continue;
                }

                bool changed = false;
                if (!importer.isReadable) { importer.isReadable = true; changed = true; }
                if (importer.animationType != ModelImporterAnimationType.Human)
                {
                    importer.animationType = ModelImporterAnimationType.Human;
                    importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    changed = true;
                }
                if (importer.materialImportMode == ModelImporterMaterialImportMode.None)
                {
                    importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                    changed = true;
                }
                if (changed)
                    importer.SaveAndReimport();

                Avatar avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
                if (avatar == null || !avatar.isValid || !avatar.isHuman)
                {
                    // 휴머노이드 자동 매핑 실패 → Generic으로 되돌림 (절차적 애니메이션은 뼈 이름으로 동작)
                    importer.animationType = ModelImporterAnimationType.Generic;
                    importer.SaveAndReimport();
                    report.Add($"[Generic] DAY{c.day} {c.id}: 휴머노이드 아바타 자동 생성 실패, Generic으로 임포트");
                }
                else
                {
                    report.Add($"[OK] DAY{c.day} {c.id}");
                }
                if (AssetDatabase.LoadAssetAtPath<Texture2D>(c.baseMapPath) == null)
                    report.Add($"  [텍스처 없음] {c.baseMapPath}");
                else if (CreateOrUpdateMaterial(c) == null)
                    report.Add($"  [재질 생성 실패] {c.materialPath}");
            }

            // 2) 씬의 손님 NPC에 연결
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (interactive ? !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo() : scene.isDirty)
                    return false;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            TestCustomerNPC npc = Object.FindObjectsByType<TestCustomerNPC>(FindObjectsInactive.Include)
                .FirstOrDefault(n => n.gameObject.name == CustomerObjectName)
                ?? Object.FindObjectsByType<TestCustomerNPC>(FindObjectsInactive.Include).FirstOrDefault();
            if (npc == null)
            {
                if (interactive)
                    EditorUtility.DisplayDialog("DAY 1-3 Customers", $"씬에서 TestCustomerNPC를 찾지 못했습니다.\n{ScenePath}", "확인");
                return false;
            }

            CustomerVisualSet visualSet = npc.GetComponent<CustomerVisualSet>();
            if (visualSet == null)
                visualSet = Undo.AddComponent<CustomerVisualSet>(npc.gameObject);

            SerializedObject so = new SerializedObject(visualSet);
            SerializedProperty entries = so.FindProperty("entries");
            entries.ClearArray();
            int index = 0;
            foreach (CustomerAsset c in Customers())
            {
                GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(c.modelPath);
                if (model == null) continue;
                entries.InsertArrayElementAtIndex(index);
                SerializedProperty e = entries.GetArrayElementAtIndex(index);
                FillEntry(e, c, model);
                index++;
            }

            SerializedProperty parts = so.FindProperty("placeholderParts");
            parts.ClearArray();
            int p = 0;
            foreach (Transform child in npc.transform)
            {
                if (!child.name.StartsWith("Mascot ")) continue;
                parts.InsertArrayElementAtIndex(p);
                parts.GetArrayElementAtIndex(p).objectReferenceValue = child.gameObject;
                p++;
            }

            SerializedProperty facesNegZ = so.FindProperty("npcFacesNegativeZ");
            SerializedObject npcSo = new SerializedObject(npc);
            SerializedProperty yawOffset = npcSo.FindProperty("modelForwardYawOffset");
            if (yawOffset != null)
                facesNegZ.boolValue = Mathf.Abs(Mathf.DeltaAngle(yawOffset.floatValue, 180f)) < 90f;
            so.ApplyModifiedProperties();

            SerializedProperty visualRef = npcSo.FindProperty("visualSet");
            if (visualRef != null)
            {
                visualRef.objectReferenceValue = visualSet;
                npcSo.ApplyModifiedProperties();
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            report.Add($"손님 NPC '{npc.name}'에 모델 {index}개, 그레이박스 부품 {p}개 연결");
            string text = string.Join("\n", report);
            Debug.Log("[CustomerCharacterSetup]\n" + text);
            if (interactive)
                EditorUtility.DisplayDialog("DAY 1-3 Customers", text, "확인");
            return true;
        }

        /// <summary>
        /// 캐릭터마다 URP Lit 재질을 하나씩 만든다 (FBX 재질 대신 사용).
        /// 인형탈 FBX는 3ds Max Physical 재질이라 텍스처 슬롯 이름이 달라서 텍스처가 안 들어갔었다.
        /// </summary>
        private static Material CreateOrUpdateMaterial(CustomerAsset c)
        {
            // 단색(flat) 텍스처는 압축하면 경계가 뭉개지므로 고품질 압축(BC7)으로 가져온다
            foreach (string texPath in new[] { c.baseMapPath, c.closedMapPath })
            {
                if (AssetImporter.GetAtPath(texPath) is TextureImporter ti &&
                    (ti.textureCompression != TextureImporterCompression.CompressedHQ || !ti.sRGBTexture))
                {
                    ti.textureCompression = TextureImporterCompression.CompressedHQ;
                    ti.sRGBTexture = true;
                    ti.SaveAndReimport();
                }
            }

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(c.baseMapPath);
            if (tex == null) return null;

            // 텍스쳐 그대로 보이면서 그림자는 드리우는 전용 셰이더 (없으면 URP Unlit)
            Shader lit = CharactersUnlit
                ? (Shader.Find("DeadLetter/CharacterUnlit") ?? Shader.Find("Universal Render Pipeline/Unlit"))
                : Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) return null;

            string folder = System.IO.Path.GetDirectoryName(c.materialPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(folder) && !AssetDatabase.IsValidFolder(folder))
            {
                string parent = System.IO.Path.GetDirectoryName(folder)?.Replace('\\', '/');
                AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(folder));
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(c.materialPath);
            if (mat == null)
            {
                mat = new Material(lit);
                AssetDatabase.CreateAsset(mat, c.materialPath);
            }
            mat.shader = lit;
            mat.SetTexture("_BaseMap", tex);
            mat.SetTexture("_MainTex", tex);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetColor("_Color", Color.white);
            mat.SetFloat("_Smoothness", 0.12f);
            mat.SetFloat("_Metallic", 0f);
            // 양면 렌더링: 얇은 옷자락/찢어진 천 조각이 뒤에서 보면 구멍처럼 사라지지 않도록
            mat.SetFloat("_Cull", 0f);
            mat.doubleSidedGI = true;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        private static void FillEntry(SerializedProperty e, CustomerAsset c, GameObject model)
        {
            e.FindPropertyRelative("day").intValue = c.day;
            e.FindPropertyRelative("customerId").stringValue = c.id;
            e.FindPropertyRelative("model").objectReferenceValue = model;
            e.FindPropertyRelative("material").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>(c.materialPath);
            e.FindPropertyRelative("baseMap").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>(c.baseMapPath);
            e.FindPropertyRelative("eyesClosedMap").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>(c.closedMapPath);
            e.FindPropertyRelative("height").floatValue = c.height;
            e.FindPropertyRelative("extraYaw").floatValue = 0f;
            e.FindPropertyRelative("armDownAngle").floatValue = c.armDown;
            e.FindPropertyRelative("repairSkinWeights").boolValue = true;
            // 인형탈: 손바닥(발바닥 패드)이 아래를 보게. T포즈에서 패드는 앞-아래(0, -0.55, 0.84)를 본다.
            e.FindPropertyRelative("palmDown").boolValue = c.id == "mascot";
            e.FindPropertyRelative("palmNormalHint").vector3Value = c.id == "mascot"
                ? new Vector3(0f, -0.55f, 0.84f)
                : new Vector3(0f, -1f, 0f);
            e.FindPropertyRelative("motionStyle").enumValueIndex = c.id == "mascot"
                ? (int)CustomerProceduralAnimator.MotionStyle.Waddle
                : (int)CustomerProceduralAnimator.MotionStyle.Human;
        }

        [MenuItem("Tools/DEAD LETTER/Characters/Preview Customers In Scene View")]
        public static void Preview()
        {
            // 씬 뷰에서 15명(5명 x 3일)을 줄지어 세워 크기/방향/텍스처를 확인한다.
            // 플레이 모드에서 실행하면 숨쉬기와 눈 깜빡임까지 볼 수 있다.
            GameObject root = new GameObject("Customer Preview (delete me)");
            Undo.RegisterCreatedObjectUndo(root, "Preview Customers");
            foreach (CustomerAsset c in Customers())
            {
                GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(c.modelPath);
                if (model == null) continue;
                GameObject holder = new GameObject($"DAY{c.day} {c.id}");
                holder.transform.SetParent(root.transform, false);
                int column = System.Array.FindIndex(CustomerTypes, t => t.id == c.id);
                holder.transform.localPosition = new Vector3(column * 1.2f, 0f, (c.day - 1) * 2f);
                holder.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                CustomerVisualSet set = holder.AddComponent<CustomerVisualSet>();
                SerializedObject so = new SerializedObject(set);
                SerializedProperty entries = so.FindProperty("entries");
                entries.InsertArrayElementAtIndex(0);
                FillEntry(entries.GetArrayElementAtIndex(0), c, model);
                so.FindProperty("autoDetectVisualFloor").boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
                set.Show(c.day, c.id);
            }
            Selection.activeGameObject = root;
            SceneView.lastActiveSceneView?.FrameSelected();
        }
    }
}
