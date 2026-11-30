using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DeadLetter.Atmosphere;
using DeadLetter.Mail;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// 2·3일차 물품/편지/풍선 모델과 텍스쳐를 게임 씬에 넣는다 (2·3일차 구현 기획서 기준).
    /// - 물품(Day2WorldItem): 임시 큐브 대신 물품 모델 (충돌/상호작용은 그대로)
    /// - 빈 박스/포장 박스/미상의 화물: 작업실 상자 모델, 박스 도장: 작업실 도장 모델
    /// - 포장대·컨베이어 단말의 임시 상자: 숨김 (작업실 모델에 책상·컨베이어가 있음)
    /// - 손님 편지: 2·3일차에는 손님별 편지 모델 (DayLetterVisual), 창구 트레이/작업실 편지 더미도 편지 모델
    /// - 3일차 인형탈 풍선: 풍선 모델, 택배: 상자 모델
    /// - 작업실 우편함: 작업실 텍스쳐
    /// 원래 임시 큐브 모양은 메시만 바꾸는 것이라 충돌·스크립트는 건드리지 않는다.
    /// </summary>
    public static class Day23ObjectSetup
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string Folder = "Assets/Art/Items";
        private const string GenFolder = "Assets/Art/Items/Generated";
        private const string Day2Fbx = Folder + "/Day2_Objects.fbx";
        private const string Day3Fbx = Folder + "/Day3_Objects.fbx";
        private const string Day2Tex = Folder + "/Day2_Objects_BaseColor.png";
        private const string Day3Tex = Folder + "/Day3_Objects_BaseColor.png";
        private const string WorkshopFbxGuid = "76540d609a0bdbf4e8368e67dcf5f2bc";      // 작업실.fbx
        private const string WorkshopMaterialGuid = "2ac022901a993224983aa3d36f28505b"; // 작업실_URP.mat
        private const string CounterFbxGuid = "a1d4f1f177662e845950ed95e2ef66c1";       // 창구.fbx
        private const string CounterMaterialGuid = "12f5bfaaa67cf554b88b33acaa85595a";  // 창구_URP.mat
        public const string Marker = "Day2-3 Objects Applied (v39)";

        private static readonly string[] CustomerIds = { "mascot", "drunk_driver", "model_student", "bad_construction", "troublemaker" };
        private static readonly string[] LetterOwner = { "인형탈", "직장인", "학생", "노동자", "익사자" }; // 같은 순서

        private static readonly Quaternion Flat = Quaternion.Euler(-90f, 0f, 0f); // 모델 앞면(+Z)이 위로

        private struct Part
        {
            public Mesh mesh;
            public Matrix4x4 matrix;
        }

        private struct ItemSpec
        {
            public int day;         // 2, 3 (0 = 작업실 상자)
            public string[] nodes;
            public float size;      // 가장 긴 변 (m)
            public bool flat;
            public ItemSpec(int day, float size, bool flat, params string[] nodes)
            { this.day = day; this.size = size; this.flat = flat; this.nodes = nodes; }
        }

        // Day2ItemType 순서
        private static readonly ItemSpec[] Items =
        {
            new(2, 0.10f, false, "담뱃갑", "담배꽁초"), // Cigarettes
            new(2, 0.08f, false, "라이터"),             // Lighter
            new(2, 0.12f, false, "숙취해소제"),          // HangoverRemedy
            new(2, 0.40f, false, "교복"),               // BulliedUniform
            new(2, 0.32f, false, "안전모"),             // SafetyHelmet
            new(2, 0.30f, false, "고무장갑"),           // InsulatedGloves
            new(3, 0.086f, true, "운전면허"),           // DriverLicense
            new(3, 0.09f, true, "비누"),               // Soap
            new(3, 0.075f, true, "반창고"),             // Bandage
            new(3, 0.22f, false, "소주"),               // Soju
            new(3, 0.20f, true, "마른안주"),            // DriedSnack
            new(0, 0f, false)                          // UnknownCargo → 상자
        };

        [MenuItem("Tools/DEAD LETTER/Objects/Apply Day 2-3 Object Models")]
        public static void Menu()
        {
            EditorUtility.DisplayDialog("2·3일차 오브젝트", Run(true), "확인");
        }

        /// <summary>압축 프로그램 때문에 '#Uc791' 처럼 바뀐 한글 파일 이름을 원래대로 되돌린다 (GUID 유지).</summary>
        public static string FixEncodedNames()
        {
            var rx = new Regex("#U([0-9a-fA-F]{4})");
            int n = 0;
            foreach (string path in AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith("Assets/")).OrderByDescending(p => p.Length).ToList())
            {
                string file = Path.GetFileNameWithoutExtension(path);
                if (!rx.IsMatch(file)) continue;
                string fixedName = rx.Replace(file, m => ((char)System.Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
                string err = AssetDatabase.RenameAsset(path, fixedName);
                if (string.IsNullOrEmpty(err)) n++;
                else Debug.LogWarning($"[Day23ObjectSetup] 이름 복구 실패 {path}: {err}");
            }
            if (n > 0) AssetDatabase.SaveAssets();
            return $"한글 파일 이름 {n}개 복구";
        }

        public static string Run(bool interactive)
        {
            if (!File.Exists(Day2Fbx) || !File.Exists(Day3Fbx)) return "2·3일차 모델 파일이 없습니다 (Assets/Art/Items)";

            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (interactive ? !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo() : scene.isDirty)
                    return "취소됨 (저장되지 않은 씬)";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == Marker)) return "이미 적용되어 있습니다.";

            string workshopFbx = AssetDatabase.GUIDToAssetPath(WorkshopFbxGuid);
            MakeReadable(Day2Fbx);
            MakeReadable(Day3Fbx);
            if (!string.IsNullOrEmpty(workshopFbx)) MakeReadable(workshopFbx);
            EnsureFolder(GenFolder);

            // 재질
            HorrorAtmosphere atmo = Object.FindAnyObjectByType<HorrorAtmosphere>(FindObjectsInactive.Include);
            Material mat2 = Flatten(atmo, LitMaterial("Day2Objects_URP", Day2Tex));
            Material mat3 = Flatten(atmo, LitMaterial("Day3Objects_URP", Day3Tex));
            Material workshopUrp = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(WorkshopMaterialGuid));
            Material matWs = workshopUrp != null ? Flatten(atmo, workshopUrp) : null;

            Dictionary<string, Part> p2 = LoadParts(Day2Fbx);
            Dictionary<string, Part> p3 = LoadParts(Day3Fbx);
            Dictionary<string, Part> pw = !string.IsNullOrEmpty(workshopFbx) ? LoadParts(workshopFbx) : new Dictionary<string, Part>();

            Mesh boxUnit = null;
            if (pw.TryGetValue("작업실-상자", out Part boxPart))
                boxUnit = Save(FitStretch(LargestIsland(Combine(new[] { boxPart }, Quaternion.identity))), "Box_Unit");
            Part stampPart = pw.TryGetValue("직업실-도장", out Part sp) ? sp : default;

            int items = 0, boxes = 0, stamps = 0, hidden = 0, letters = 0, decor = 0;
            var log = new System.Text.StringBuilder();

            // 1) 물품
            foreach (Day2WorldItem item in FindAll<Day2WorldItem>(scene))
            {
                var so = new SerializedObject(item);
                int type = so.FindProperty("itemType").intValue;
                if (type < 0 || type >= Items.Length) continue;
                ItemSpec spec = Items[type];
                if (!item.TryGetComponent(out MeshFilter mf) || !item.TryGetComponent(out MeshRenderer mr)) continue;
                Mesh mesh; Material mat;
                if (spec.day == 0)
                {
                    if (boxUnit == null || matWs == null) continue;
                    mesh = boxUnit; mat = matWs;
                }
                else
                {
                    Dictionary<string, Part> parts = spec.day == 2 ? p2 : p3;
                    var list = spec.nodes.Where(parts.ContainsKey).Select(n => parts[n]).ToList();
                    if (list.Count == 0) { log.AppendLine($"  모델 없음: {item.name}"); continue; }
                    mesh = Save(FitReal(Combine(list, spec.flat ? Flat : Quaternion.identity), spec.size, item.transform.lossyScale),
                        "Item_" + Sanitize(item.name));
                    mat = spec.day == 2 ? mat2 : mat3;
                }
                Assign(mf, mr, mesh, mat);
                items++;
            }

            // 2) 박스
            if (boxUnit != null && matWs != null)
            {
                foreach (Component c in FindAll<Day2EmptyBox>(scene).Cast<Component>().Concat(FindAll<Day2PackedBox>(scene)))
                    if (c.TryGetComponent(out MeshFilter mf) && c.TryGetComponent(out MeshRenderer mr)) { Assign(mf, mr, boxUnit, matWs); boxes++; }
            }

            // 3) 박스 도장
            if (stampPart.mesh != null && matWs != null)
            {
                foreach (Day2BoxStampTool st in FindAll<Day2BoxStampTool>(scene))
                {
                    if (!st.TryGetComponent(out MeshFilter mf) || !st.TryGetComponent(out MeshRenderer mr)) continue;
                    Mesh m = Save(FitInside(Combine(new[] { stampPart }, Quaternion.identity), st.transform.lossyScale), "Stamp_" + Sanitize(st.name));
                    Assign(mf, mr, m, matWs);
                    stamps++;
                }
            }

            // 4) 포장대 / 컨베이어 단말 임시 상자 숨김 (상호작용·충돌은 그대로)
            foreach (Component c in FindAll<Day2PackingStation>(scene).Cast<Component>().Concat(FindAll<Day2ConveyorTerminal>(scene)))
                if (c.TryGetComponent(out MeshRenderer mr) && mr.enabled) { Undo.RecordObject(mr, "Day23"); mr.enabled = false; hidden++; }

            // 4-b) 포장대 자리에 작업대(작업실-책상)와 같은 모델을 놓는다
            string deskMsg = PlacePackingDesk(scene);

            // 5) 편지 모델 (손님별, 세워진 상태용)
            Mesh[] letter2 = new Mesh[CustomerIds.Length];
            Mesh[] letter3 = new Mesh[CustomerIds.Length];
            GameObject customerLetter = FindByName(scene, "Customer Letter");
            if (customerLetter != null && customerLetter.TryGetComponent(out MeshFilter lmf) && customerLetter.TryGetComponent(out MeshRenderer lmr))
            {
                Transform seal = customerLetter.transform.Find("Letter Seal");
                bool sealBack = seal != null && seal.localPosition.z < 0f;
                Quaternion face = sealBack ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
                // 실제 편지 크기(가로 24cm)로, 손 사이 가운데에 오게
                Vector3 lossy = customerLetter.transform.lossyScale;
                const float LetterWidth = 0.24f;
                for (int i = 0; i < CustomerIds.Length; i++)
                {
                    if (p2.TryGetValue($"{LetterOwner[i]} 편지 2일차", out Part a))
                        letter2[i] = Save(FitCentered(Combine(new[] { a }, face), LetterWidth, lossy), $"Letter2_{CustomerIds[i]}");
                    if (p3.TryGetValue($"{LetterOwner[i]} 편지 3일차", out Part b))
                        letter3[i] = Save(FitCentered(Combine(new[] { b }, face), LetterWidth, lossy), $"Letter3_{CustomerIds[i]}");
                }
                // 1일차 편지: 창구 모델(창구-책상) 안의 편지 봉투 + 봉인, 창구 텍스쳐
                Mesh day1Letter = null;
                Material day1Mat = mat2;
                string counterFbx = AssetDatabase.GUIDToAssetPath(CounterFbxGuid);
                Material counterUrp = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(CounterMaterialGuid));
                if (!string.IsNullOrEmpty(counterFbx) && counterUrp != null)
                {
                    MakeReadable(counterFbx);
                    Dictionary<string, Part> pc = LoadParts(counterFbx);
                    if (pc.TryGetValue("창구-책상", out Part desk))
                    {
                        Mesh env = ExtractCounterLetter(desk.mesh);
                        if (env != null)
                        {
                            // 눕혀진 편지(앞면 +Y)를 세워서 앞면이 +Z 를 보게
                            var envPart = new Part { mesh = env, matrix = desk.matrix };
                            Quaternion stand = face * Quaternion.Euler(90f, 0f, 0f);
                            day1Letter = Save(FitCentered(Combine(new[] { envPart }, stand), LetterWidth, lossy), "Letter1_counter");
                            day1Mat = Flatten(atmo, counterUrp);
                        }
                    }
                }
                if (day1Letter == null && p2.TryGetValue("익사자 편지 2일차", out Part d1))
                    day1Letter = Save(FitCentered(Combine(new[] { d1 }, face), LetterWidth, lossy), "Letter1_common");
                DayLetterVisual lv = customerLetter.GetComponent<DayLetterVisual>();
                if (lv == null) lv = Undo.AddComponent<DayLetterVisual>(customerLetter);
                Renderer[] details = seal != null && seal.TryGetComponent(out Renderer sr) ? new[] { sr } : new Renderer[0];
                Mesh originalMesh = lmf.sharedMesh;
                Material originalMat = lmr.sharedMaterial;
                var lvSo = new SerializedObject(lv);
                if (lvSo.FindProperty("originalMesh").objectReferenceValue != null)
                {
                    // 다시 실행할 때: 처음 저장해 둔 원래 모양을 유지
                    originalMesh = (Mesh)lvSo.FindProperty("originalMesh").objectReferenceValue;
                    originalMat = (Material)lvSo.FindProperty("originalMaterial").objectReferenceValue;
                }
                lv.Configure(originalMesh, originalMat, details, CustomerIds, letter2, letter3, mat2, mat3);
                lv.ConfigureDay1(day1Letter, day1Mat);
                var tiltSo = new SerializedObject(lv);
                SerializedProperty tilt = tiltSo.FindProperty("palmTilt");
                if (tilt != null) { tilt.floatValue = 88f; tiltSo.ApplyModifiedPropertiesWithoutUndo(); } // 손바닥 위에 눕혀 얹기
                lv.Apply(1, CustomerIds[0]); // 씬에서도 바로 편지 모델로 보이게
                EditorUtility.SetDirty(lv);
                letters = letter2.Count(m => m != null) + letter3.Count(m => m != null);
            }

            // 6) 창구 트레이·작업실 편지 더미 (눕혀진 임시 편지)
            if (p2.TryGetValue("익사자 편지 2일차", out Part plain))
            {
                Mesh flatLetter = Save(FitStretch(Combine(new[] { plain }, Flat)), "Letter_FlatDecor");
                foreach (string parentName in new[] { "Counter Incoming Letter Tray", "Workshop Letters" })
                {
                    GameObject parent = FindByName(scene, parentName);
                    if (parent == null) continue;
                    foreach (Transform t in parent.transform)
                    {
                        if (!t.name.Contains("Envelope")) continue;
                        if (t.TryGetComponent(out MeshFilter mf) && t.TryGetComponent(out MeshRenderer mr)) { Assign(mf, mr, flatLetter, mat2); decor++; }
                    }
                }
            }

            // 7) 3일차 인형탈 풍선 / 택배
            string balloonMsg = "풍선 없음";
            Day3MascotBalloonSequence seq = FindAll<Day3MascotBalloonSequence>(scene).FirstOrDefault();
            if (seq != null && p3.TryGetValue("풍선", out Part bp))
            {
                Mesh balloon = Save(UnitHeightFromBottom(Combine(new[] { bp }, Quaternion.identity)), "Balloon_UnitHeight");
                Undo.RecordObject(seq, "Day23");
                seq.ConfigureModels(balloon, mat3, boxUnit, matWs);
                EditorUtility.SetDirty(seq);
                balloonMsg = "풍선·택배 모델 연결";
            }

            // 8) 작업실 우편함 텍스쳐
            string mailboxMsg = "우편함 없음";
            GameObject mailbox = FindByName(scene, "MailboxVisual");
            if (mailbox != null && matWs != null)
            {
                foreach (MeshRenderer r in mailbox.GetComponentsInChildren<MeshRenderer>(true))
                {
                    Undo.RecordObject(r, "Day23");
                    r.sharedMaterials = Enumerable.Repeat(matWs, Mathf.Max(1, r.sharedMaterials.Length)).ToArray();
                }
                mailboxMsg = "우편함에 작업실 텍스쳐";
            }

            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            string summary = $"2·3일차 오브젝트 적용: 물품 {items}개, 박스 {boxes}개, 박스 도장 {stamps}개, 임시 상자 숨김 {hidden}개, " +
                             $"손님 편지 모델 {letters}개, 편지 더미 {decor}개, {balloonMsg}, {mailboxMsg}, {deskMsg}";
            Debug.Log("[Day23ObjectSetup] " + summary + (log.Length > 0 ? "\n" + log : ""));
            return summary;
        }

        private const string PackingDeskName = "Packing Station Desk (작업대 모델)";

        private static string PlacePackingDesk(Scene scene)
        {
            Day2PackingStation station = FindAll<Day2PackingStation>(scene).FirstOrDefault();
            if (station == null) return "포장대 없음";
            MeshFilter source = FindAll<MeshFilter>(scene).FirstOrDefault(m =>
                m.sharedMesh != null && m.sharedMesh.name == "작업실-책상" && m.transform.root.name != PackingDeskName);
            if (source == null || !source.TryGetComponent(out MeshRenderer sourceRenderer)) return "작업대 모델을 찾지 못함";

            GameObject old = FindByName(scene, PackingDeskName);
            if (old != null) Object.DestroyImmediate(old);

            var root = new GameObject(PackingDeskName);
            SceneManager.MoveGameObjectToScene(root, scene);
            Undo.RegisterCreatedObjectUndo(root, "Day23");

            // 모양만 복사 (스크립트·충돌 없이)
            var visual = new GameObject("Desk Visual");
            visual.transform.SetParent(root.transform, false);
            visual.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            visual.transform.localScale = source.transform.lossyScale;
            Mesh deskOnly = StripComputer(source.sharedMesh, source.transform.localToWorldMatrix, out float deskBodyTopFraction);
            visual.AddComponent<MeshFilter>().sharedMesh = deskOnly != null ? deskOnly : source.sharedMesh;
            var mr = visual.AddComponent<MeshRenderer>();
            mr.sharedMaterials = sourceRenderer.sharedMaterials;
            visual.isStatic = source.gameObject.isStatic;

            // 앞뒤가 반대로 놓여 있어서 180° 돌림
            visual.transform.RotateAround(mr.bounds.center, Vector3.up, 180f);

            // 포장대 자리로 옮김: 바닥은 원래 작업대와 같은 높이, 가운데는 포장대 가운데
            Bounds src = sourceRenderer.bounds;
            Bounds cur = mr.bounds;
            Vector3 stationPos = station.transform.position;
            Vector3 target = new(stationPos.x, src.min.y, stationPos.z);
            visual.transform.position += target - new Vector3(cur.center.x, cur.min.y, cur.center.z);

            // 포장대 상호작용 상자를 책상 몸체 크기로 키운다 → 책상 어디를 봐도 E 로 포장, 부딪히기도 함
            Bounds b = mr.bounds;
            float bodyTop = b.min.y + b.size.y * deskBodyTopFraction;
            if (station.TryGetComponent(out BoxCollider sc))
            {
                Undo.RecordObject(sc, "Day23");
                Vector3 worldCenter = new(b.center.x, (b.min.y + bodyTop) * 0.5f, b.center.z);
                Vector3 worldSize = new(b.size.x, bodyTop - b.min.y + 0.04f, b.size.z);
                Vector3 ls = station.transform.lossyScale;
                sc.center = station.transform.InverseTransformPoint(worldCenter);
                sc.size = new Vector3(worldSize.x / Mathf.Abs(ls.x), worldSize.y / Mathf.Abs(ls.y), worldSize.z / Mathf.Abs(ls.z));
                EditorUtility.SetDirty(sc);
            }
            // 박스 도장들을 책상 윗면 위에 한 줄로 가지런히 놓는다 (원래 자리가 책상 밖이어도 책상 위로)
            var stamps = FindAll<Day2BoxStampTool>(scene).ToList();
            int settled = 0;
            if (stamps.Count > 0)
            {
                // 원래 줄 방향(도장들이 퍼져 있던 축) 순서를 유지
                float spreadX = stamps.Max(x => x.transform.position.x) - stamps.Min(x => x.transform.position.x);
                float spreadZ = stamps.Max(x => x.transform.position.z) - stamps.Min(x => x.transform.position.z);
                stamps = spreadX >= spreadZ ? stamps.OrderBy(x => x.transform.position.x).ToList() : stamps.OrderBy(x => x.transform.position.z).ToList();
                bool alongX = b.size.x >= b.size.z;               // 책상 긴 방향
                float length = (alongX ? b.size.x : b.size.z) * 0.7f;
                float depth = alongX ? b.size.z : b.size.x;
                Vector3 axis = alongX ? Vector3.right : Vector3.forward;
                Vector3 side = alongX ? Vector3.forward : Vector3.right;
                // 플레이어 쪽(책상 가운데에서 작업실 입구=교차로 방향) 가장자리 가까이에 놓는다
                Vector3 toHub = new Vector3(-b.center.x, 0f, -b.center.z);
                float sideSign = Vector3.Dot(toHub, side) >= 0f ? 1f : -1f;
                Vector3 lineCenter = new Vector3(b.center.x, 0f, b.center.z) + side * sideSign * depth * 0.2f;
                float step = stamps.Count > 1 ? Mathf.Min(0.3f, length / (stamps.Count - 1)) : 0f;
                for (int i = 0; i < stamps.Count; i++)
                {
                    Transform st = stamps[i].transform;
                    Undo.RecordObject(st, "Day23");
                    // 도장 모양의 실제 바닥 높이를 기준으로
                    float bottomOffset = 0.5f * Mathf.Abs(st.lossyScale.y);
                    Renderer[] rs = st.GetComponentsInChildren<Renderer>(true);
                    if (rs.Length > 0)
                    {
                        Bounds rb = rs[0].bounds;
                        foreach (Renderer r in rs) rb.Encapsulate(r.bounds);
                        bottomOffset = st.position.y - rb.min.y;
                    }
                    Vector3 p = lineCenter + axis * ((i - (stamps.Count - 1) * 0.5f) * step);
                    p.y = bodyTop + bottomOffset + 0.003f;
                    st.position = p;
                    EditorUtility.SetDirty(st);
                    settled++;
                }
            }
            return $"포장대에 작업대 모델 배치 ({target.x:F2}, {target.z:F2}), 도장 {settled}개 책상 위로";
        }

        /// <summary>
        /// 작업대 모델에서 컴퓨터(모니터·키보드 등)를 뺀 메시. 책상 몸체(가장 큰 덩어리)와
        /// 모니터에서 멀리 떨어진 소품(종이 더미)은 남긴다.
        /// </summary>
        private static Mesh StripComputer(Mesh src, Matrix4x4 toWorld, out float bodyTopFraction)
        {
            bodyTopFraction = 1f;
            if (src == null) return null;
            if (!src.isReadable) return null;
            Vector3[] v = src.vertices; Vector3[] n = src.normals; Vector2[] u = src.uv; int[] t = src.triangles;
            int[] parent = new int[v.Length];
            for (int i = 0; i < v.Length; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            var key = new Dictionary<Vector3Int, int>();
            float q = 2000f / Mathf.Max(1e-6f, src.bounds.size.magnitude);
            for (int i = 0; i < v.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(v[i].x * q), Mathf.RoundToInt(v[i].y * q), Mathf.RoundToInt(v[i].z * q));
                if (key.TryGetValue(k, out int j)) parent[Find(i)] = Find(j); else key[k] = i;
            }
            for (int i = 0; i < t.Length; i += 3) { parent[Find(t[i])] = Find(t[i + 1]); parent[Find(t[i])] = Find(t[i + 2]); }

            // 덩어리별 월드 경계
            var bounds = new Dictionary<int, Bounds>();
            var count = new Dictionary<int, int>();
            for (int i = 0; i < v.Length; i++)
            {
                int r = Find(i);
                Vector3 w = toWorld.MultiplyPoint3x4(v[i]);
                if (bounds.TryGetValue(r, out Bounds b)) { b.Encapsulate(w); bounds[r] = b; } else bounds[r] = new Bounds(w, Vector3.zero);
                count[r] = count.TryGetValue(r, out int c) ? c + 1 : 1;
            }
            if (bounds.Count < 2) return null;
            int body = count.OrderByDescending(kv => kv.Value).First().Key;
            Bounds bodyB = bounds[body];
            int monitor = bounds.Keys.Where(k => k != body).OrderByDescending(k => bounds[k].size.y).First();
            Vector2 mc = new(bounds[monitor].center.x, bounds[monitor].center.z);
            float radius = 0.3f * Mathf.Max(bodyB.size.x, bodyB.size.z);
            var remove = new HashSet<int>(bounds.Keys.Where(k => k != body &&
                Vector2.Distance(new Vector2(bounds[k].center.x, bounds[k].center.z), mc) < radius));

            // 남는 것 전체 높이 중 책상 몸체 윗면 비율 (종이 더미 등은 위로 더 튀어나옴)
            float keptMin = float.MaxValue, keptMax = float.MinValue;
            foreach (var kv in bounds) if (!remove.Contains(kv.Key)) { keptMin = Mathf.Min(keptMin, kv.Value.min.y); keptMax = Mathf.Max(keptMax, kv.Value.max.y); }
            bodyTopFraction = keptMax > keptMin ? Mathf.Clamp01((bodyB.max.y - keptMin) / (keptMax - keptMin)) : 1f;

            // 남는 삼각형이 쓰는 정점만 옮겨 담는다 (지운 모니터 정점이 남으면 경계 상자가 커져서 높이 계산이 틀어짐)
            var map = new Dictionary<int, int>();
            var nv = new List<Vector3>(); var nn = new List<Vector3>(); var nu = new List<Vector2>(); var nt = new List<int>();
            for (int i = 0; i < t.Length; i += 3)
            {
                if (remove.Contains(Find(t[i]))) continue;
                for (int k = 0; k < 3; k++)
                {
                    int o = t[i + k];
                    if (!map.TryGetValue(o, out int ni))
                    {
                        ni = nv.Count; map[o] = ni; nv.Add(v[o]);
                        nn.Add(n.Length == v.Length ? n[o] : Vector3.up);
                        nu.Add(u.Length == v.Length ? u[o] : Vector2.zero);
                    }
                    nt.Add(ni);
                }
            }
            var m = new Mesh { name = "PackingDesk_NoComputer" };
            if (nv.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(nv);
            m.SetNormals(nn);
            m.SetUVs(0, nu);
            m.SetTriangles(nt, 0);
            m.RecalculateBounds();
            return Save(m, "PackingDesk_NoComputer");
        }

        /// <summary>창구-책상 메시 안에서 편지 봉투와 그 위의 봉인을 골라낸다 (창구 텍스쳐의 봉투 그림 영역)</summary>
        private static Mesh ExtractCounterLetter(Mesh src)
        {
            if (src == null || !src.isReadable) return null;
            Vector3[] v = src.vertices; Vector3[] n = src.normals; Vector2[] u = src.uv; int[] t = src.triangles;
            if (u.Length != v.Length) return null;
            int[] parent = new int[v.Length];
            for (int i = 0; i < v.Length; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            var key = new Dictionary<Vector3Int, int>();
            float q = 4000f / Mathf.Max(1e-6f, src.bounds.size.magnitude);
            for (int i = 0; i < v.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(v[i].x * q), Mathf.RoundToInt(v[i].y * q), Mathf.RoundToInt(v[i].z * q));
                if (key.TryGetValue(k, out int j)) parent[Find(i)] = Find(j); else key[k] = i;
            }
            for (int i = 0; i < t.Length; i += 3) { parent[Find(t[i])] = Find(t[i + 1]); parent[Find(t[i])] = Find(t[i + 2]); }

            var uvMin = new Dictionary<int, Vector2>(); var uvMax = new Dictionary<int, Vector2>();
            var center = new Dictionary<int, Vector3>(); var cnt = new Dictionary<int, int>();
            for (int i = 0; i < v.Length; i++)
            {
                int r = Find(i);
                uvMin[r] = uvMin.TryGetValue(r, out Vector2 a) ? Vector2.Min(a, u[i]) : u[i];
                uvMax[r] = uvMax.TryGetValue(r, out Vector2 b) ? Vector2.Max(b, u[i]) : u[i];
                center[r] = center.TryGetValue(r, out Vector3 c) ? c + v[i] : v[i];
                cnt[r] = cnt.TryGetValue(r, out int m) ? m + 1 : 1;
            }
            bool Inside(int r, float u0, float v0, float u1, float v1) =>
                uvMin[r].x >= u0 && uvMin[r].y >= v0 && uvMax[r].x <= u1 && uvMax[r].y <= v1;
            var envelopes = uvMin.Keys.Where(r => Inside(r, 0.45f, 0.50f, 0.63f, 0.74f)).OrderByDescending(r => cnt[r]).ThenBy(r => r).ToList();
            if (envelopes.Count == 0) return null;
            int env = envelopes[0];
            Vector3 ec = center[env] / cnt[env];
            int seal = uvMin.Keys.Where(r => Inside(r, 0.38f, 0.50f, 0.47f, 0.58f))
                .OrderBy(r => Vector3.Distance(center[r] / cnt[r], ec)).DefaultIfEmpty(-1).First();

            var map = new Dictionary<int, int>(); var nv = new List<Vector3>(); var nn = new List<Vector3>(); var nu = new List<Vector2>(); var nt = new List<int>();
            for (int i = 0; i < t.Length; i += 3)
            {
                int r = Find(t[i]);
                if (r != env && r != seal) continue;
                for (int k = 0; k < 3; k++)
                {
                    int o = t[i + k];
                    if (!map.TryGetValue(o, out int ni)) { ni = nv.Count; map[o] = ni; nv.Add(v[o]); nn.Add(n.Length == v.Length ? n[o] : Vector3.up); nu.Add(u[o]); }
                    nt.Add(ni);
                }
            }
            var mesh = new Mesh();
            mesh.SetVertices(nv); mesh.SetNormals(nn); mesh.SetUVs(0, nu); mesh.SetTriangles(nt, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        // ---------- 도우미 ----------

        private static IEnumerable<T> FindAll<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<T>(true));

        private static GameObject FindByName(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) return t.gameObject;
            return null;
        }

        private static void Assign(MeshFilter mf, MeshRenderer mr, Mesh mesh, Material mat)
        {
            Undo.RecordObject(mf, "Day23");
            Undo.RecordObject(mr, "Day23");
            mf.sharedMesh = mesh;
            mr.sharedMaterials = new[] { mat };
            EditorUtility.SetDirty(mf);
            EditorUtility.SetDirty(mr);
        }

        private static void MakeReadable(string path)
        {
            if (AssetImporter.GetAtPath(path) is ModelImporter mi && !mi.isReadable)
            {
                mi.isReadable = true;
                mi.SaveAndReimport();
            }
        }

        private static Dictionary<string, Part> LoadParts(string fbxPath)
        {
            var result = new Dictionary<string, Part>();
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (asset == null) return result;
            GameObject inst = Object.Instantiate(asset);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            inst.transform.localScale = Vector3.one;
            Matrix4x4 rootInv = inst.transform.worldToLocalMatrix;
            foreach (MeshFilter mf in inst.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || result.ContainsKey(mf.name)) continue;
                result[mf.name] = new Part { mesh = mf.sharedMesh, matrix = rootInv * mf.transform.localToWorldMatrix };
            }
            Object.DestroyImmediate(inst);
            return result;
        }

        private static Mesh Combine(IEnumerable<Part> parts, Quaternion orient)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            foreach (Part p in parts)
            {
                Matrix4x4 m = Matrix4x4.Rotate(orient) * p.matrix;
                Matrix4x4 nm = m.inverse.transpose;
                Vector3[] pv = p.mesh.vertices; Vector3[] pn = p.mesh.normals; Vector2[] pu = p.mesh.uv;
                int b = v.Count;
                for (int i = 0; i < pv.Length; i++)
                {
                    v.Add(m.MultiplyPoint3x4(pv[i]));
                    n.Add(pn.Length == pv.Length ? nm.MultiplyVector(pn[i]).normalized : Vector3.up);
                    uv.Add(pu.Length == pv.Length ? pu[i] : Vector2.zero);
                }
                bool flip = m.determinant < 0f;
                for (int s = 0; s < p.mesh.subMeshCount; s++)
                {
                    int[] t = p.mesh.GetTriangles(s);
                    for (int i = 0; i < t.Length; i += 3)
                    {
                        tri.Add(b + t[i]);
                        tri.Add(b + (flip ? t[i + 2] : t[i + 1]));
                        tri.Add(b + (flip ? t[i + 1] : t[i + 2]));
                    }
                }
            }
            var mesh = new Mesh();
            if (v.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetUVs(0, uv); mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>메시 안에서 서로 붙어 있는 덩어리 중 가장 큰 것 하나만 남긴다 (상자 여러 개 중 하나).</summary>
        private static Mesh LargestIsland(Mesh src)
        {
            Vector3[] v = src.vertices; int[] t = src.triangles;
            var key = new Dictionary<Vector3Int, int>();
            int[] parent = new int[v.Length];
            for (int i = 0; i < v.Length; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
            float q = 1000f / Mathf.Max(1e-6f, src.bounds.size.magnitude);
            for (int i = 0; i < v.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(v[i].x * q), Mathf.RoundToInt(v[i].y * q), Mathf.RoundToInt(v[i].z * q));
                if (key.TryGetValue(k, out int j)) Union(i, j); else key[k] = i;
            }
            for (int i = 0; i < t.Length; i += 3) { Union(t[i], t[i + 1]); Union(t[i], t[i + 2]); }
            var count = new Dictionary<int, int>();
            for (int i = 0; i < t.Length; i += 3) { int r = Find(t[i]); count[r] = count.TryGetValue(r, out int c) ? c + 1 : 1; }
            if (count.Count <= 1) return src;
            int best = count.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).First().Key;
            var map = new Dictionary<int, int>(); var nv = new List<Vector3>(); var nn = new List<Vector3>(); var nu = new List<Vector2>(); var nt = new List<int>();
            Vector3[] n = src.normals; Vector2[] u = src.uv;
            for (int i = 0; i < t.Length; i += 3)
            {
                if (Find(t[i]) != best) continue;
                for (int k = 0; k < 3; k++)
                {
                    int o = t[i + k];
                    if (!map.TryGetValue(o, out int ni)) { ni = nv.Count; map[o] = ni; nv.Add(v[o]); nn.Add(n[o]); nu.Add(u[o]); }
                    nt.Add(ni);
                }
            }
            var m = new Mesh();
            m.SetVertices(nv); m.SetNormals(nn); m.SetUVs(0, nu); m.SetTriangles(nt, 0);
            m.RecalculateBounds();
            return m;
        }

        // 크기 1 정육면체(-0.5~0.5)에 꽉 차게 (축마다 늘임)
        private static Mesh FitStretch(Mesh m)
        {
            Bounds b = m.bounds;
            Vector3 s = new(Mathf.Max(b.size.x, 1e-6f), Mathf.Max(b.size.y, 1e-6f), Mathf.Max(b.size.z, 1e-6f));
            return Remap(m, p => new Vector3((p.x - b.center.x) / s.x, (p.y - b.center.y) / s.y, (p.z - b.center.z) / s.z), s);
        }

        // 실제 크기(가장 긴 변 = size m), 임시 큐브 바닥에 놓이게. 부모 크기만큼 나눠서 로컬 좌표로
        private static Mesh FitReal(Mesh m, float size, Vector3 lossy)
        {
            Bounds b = m.bounds;
            float k = size / Mathf.Max(1e-6f, Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)));
            Vector3 L = new(Mathf.Max(Mathf.Abs(lossy.x), 1e-6f), Mathf.Max(Mathf.Abs(lossy.y), 1e-6f), Mathf.Max(Mathf.Abs(lossy.z), 1e-6f));
            return Remap(m, p => new Vector3((p.x - b.center.x) * k / L.x,
                                                 ((p.y - b.min.y) * k - 0.5f * L.y) / L.y,
                                                 (p.z - b.center.z) * k / L.z), new Vector3(L.x / k, L.y / k, L.z / k));
        }

        // 임시 큐브 안에 비율 유지하며 최대로, 바닥 맞춤
        private static Mesh FitInside(Mesh m, Vector3 lossy)
        {
            Bounds b = m.bounds;
            Vector3 L = new(Mathf.Abs(lossy.x), Mathf.Abs(lossy.y), Mathf.Abs(lossy.z));
            float k = Mathf.Min(L.x / Mathf.Max(b.size.x, 1e-6f), Mathf.Min(L.y / Mathf.Max(b.size.y, 1e-6f), L.z / Mathf.Max(b.size.z, 1e-6f)));
            return FitReal(m, k * Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)), lossy);
        }

        // 실제 크기(가장 긴 변 = size m), 가운데 정렬
        private static Mesh FitCentered(Mesh m, float size, Vector3 lossy)
        {
            Bounds b = m.bounds;
            float k = size / Mathf.Max(1e-6f, Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)));
            Vector3 L = new(Mathf.Max(Mathf.Abs(lossy.x), 1e-6f), Mathf.Max(Mathf.Abs(lossy.y), 1e-6f), Mathf.Max(Mathf.Abs(lossy.z), 1e-6f));
            return Remap(m, p => new Vector3((p.x - b.center.x) * k / L.x, (p.y - b.center.y) * k / L.y, (p.z - b.center.z) * k / L.z),
                new Vector3(L.x / k, L.y / k, L.z / k));
        }

        // 아래 끝(줄 끝)이 원점, 높이 1
        private static Mesh UnitHeightFromBottom(Mesh m)
        {
            Bounds b = m.bounds;
            float k = 1f / Mathf.Max(1e-6f, b.size.y);
            return Remap(m, p => new Vector3((p.x - b.center.x) * k, (p.y - b.min.y) * k, (p.z - b.center.z) * k), Vector3.one / k);
        }

        // normalScale: 노멀에 곱할 값 (위치를 축마다 1/normalScale 로 줄였을 때)
        private static Mesh Remap(Mesh m, System.Func<Vector3, Vector3> f, Vector3 normalScale)
        {
            Vector3[] v = m.vertices; Vector3[] n = m.normals;
            for (int i = 0; i < v.Length; i++) v[i] = f(v[i]);
            for (int i = 0; i < n.Length; i++) n[i] = Vector3.Scale(n[i], normalScale).normalized;
            m.vertices = v; m.normals = n;
            m.RecalculateBounds();
            m.RecalculateTangents();
            return m;
        }

        private static Mesh Save(Mesh m, string name)
        {
            string path = $"{GenFolder}/{name}.asset";
            m.name = name;
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static Material LitMaterial(string name, string texPath)
        {
            string path = $"{Folder}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(sh) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // 공포 분위기 셰이더 버전 (게임의 다른 물체와 같은 밝기 처리)
        private static Material Flatten(HorrorAtmosphere atmo, Material src)
        {
            if (atmo == null || src == null) return src;
            Material flat = atmo.BuildFlat(src);
            if (flat == src) return src;
            string path = $"{GenFolder}/{Sanitize(src.name)}_Flat.mat";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(flat, path);
            return flat;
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

        private static string Sanitize(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Replace(' ', '_');
        }
    }
}
