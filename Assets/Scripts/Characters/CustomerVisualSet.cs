using System;
using System.Collections.Generic;
using System.Globalization;
using DeadLetter.Atmosphere;
using UnityEngine;

namespace DeadLetter.Characters
{
    /// <summary>
    /// 손님 NPC 하나가 (일차, 손님 ID)에 따라 다른 캐릭터 모델을 보여 주게 한다.
    /// TestCustomerNPC.BeginCustomer()에서 Show(day, customerId)를 호출한다.
    /// 등록된 모델이 없으면 기존 그레이박스 인형탈(placeholderParts)을 그대로 보여 준다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CustomerVisualSet : MonoBehaviour
    {
        [Serializable]
        public sealed class Entry
        {
            [Tooltip("1~3. 0이면 모든 일차에 사용")]
            [Range(0, 3)] public int day = 1;
            [Tooltip("DayCycleManager의 손님 ID (mascot, drunk_driver, model_student, bad_construction, troublemaker)")]
            public string customerId;
            [Tooltip("FBX 모델 또는 프리팹")]
            public GameObject model;
            [Tooltip("모델 전체에 입힐 재질 (URP Lit). 비어 있으면 FBX 재질에 baseMap만 덮어쓴다.")]
            public Material material;
            [Tooltip("모델 전체에 입힐 텍스처 (Base Map)")]
            public Texture2D baseMap;
            [Tooltip("눈 감은 텍스처. 비워 두면 깜빡이지 않는다 (인형탈)")]
            public Texture2D eyesClosedMap;
            [Tooltip("게임 안에서의 키 (m)")]
            [Min(0.3f)] public float height = 1.72f;
            [Tooltip("방향이 틀어져 보이면 여기서 돌린다 (도)")]
            public float extraYaw;
            [Tooltip("T포즈에서 팔을 내리는 각도. 리깅 가중치가 나쁜 모델은 크게 내리면 옷이 찢어져 보이므로 줄인다.")]
            [Range(0f, 88f)] public float armDownAngle = 74f;
            [Tooltip("반대쪽 다리/팔 뼈에 잘못 묶인 정점을 자동으로 고친다")]
            public bool repairSkinWeights = true;
            [Tooltip("Human: 사람처럼 걷기 / Waddle: 인형탈처럼 뒤뚱뒤뚱")]
            public CustomerProceduralAnimator.MotionStyle motionStyle = CustomerProceduralAnimator.MotionStyle.Human;
            [Tooltip("손바닥이 아래(바닥)를 보게 한다 (인형탈)")]
            public bool palmDown;
            [Tooltip("T포즈에서 손바닥이 향하는 방향 (x=몸 바깥, y=위, z=앞)")]
            public Vector3 palmNormalHint = new(0f, -1f, 0f);
        }

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private static readonly string[] VisualFloorMeshNames = { "복도", "비밀의방", "작업실", "창고", "창구", "탕비실" };
        private const string FloorMarkerPrefix = "Floor Standard Y=";

        [SerializeField] private List<Entry> entries = new();
        [Tooltip("실제 모델이 나올 때 렌더러를 끌 그레이박스 인형탈 부품들 (콜라이더는 유지)")]
        [SerializeField] private List<GameObject> placeholderParts = new();
        [Tooltip("NPC 정면이 로컬 -Z인지 여부. TestCustomerNPC의 modelForwardYawOffset이 180이면 켠다.")]
        [SerializeField] private bool npcFacesNegativeZ = true;

        [Header("바닥 맞춤")]
        [Tooltip("최종 맵 바닥(눈에 보이는 바닥) 높이를 자동으로 찾는다. 'Floor Standard Y=...' 오브젝트 이름에서 읽는다.")]
        [SerializeField] private bool autoDetectVisualFloor = true;
        [Tooltip("자동 탐색 실패 시 사용할 눈에 보이는 바닥 높이 (m)")]
        [SerializeField] private float visualFloorHeight = 0.1993f;
        [Tooltip("발바닥을 추가로 올리거나 내린다 (m). 살짝 뜨면 음수, 묻히면 양수.")]
        [SerializeField] private float extraFootOffset = 0.005f;

        private GameObject currentInstance;
        private string currentKey;
        private Func<bool> talkingQuery;
        private MaterialPropertyBlock block;

        private bool floorDataReady;
        private readonly List<Bounds> visualFloorAreas = new();
        private float detectedVisualFloorY;
        private readonly RaycastHit[] hits = new RaycastHit[16];

        public IReadOnlyList<Entry> Entries => entries;

        public void SetTalkingQuery(Func<bool> query) => talkingQuery = query;

        // ---------- 물건 들기 / 건네기 / 받기 ----------
        // (오른손 편지, 왼손 작은 물품, 두 손 큰 물품)
        private Func<(bool right, bool left, bool both)> holdingQuery;
        public void SetHoldingQuery(Func<(bool right, bool left, bool both)> query) => holdingQuery = query;
        public CustomerProceduralAnimator CurrentAnimator =>
            currentInstance != null ? currentInstance.GetComponent<CustomerProceduralAnimator>() : null;
        public void PlayOffer() => PlayOffer(CustomerProceduralAnimator.Arm.Right);
        public void PlayOffer(CustomerProceduralAnimator.Arm arm) { CustomerProceduralAnimator a = CurrentAnimator; if (a != null) a.PlayOffer(arm); }
        public void PlayReceive() { CustomerProceduralAnimator a = CurrentAnimator; if (a != null) a.PlayReceive(); }

        private void Update()
        {
            CustomerProceduralAnimator anim = CurrentAnimator;
            if (anim == null) return;
            (bool right, bool left, bool both) h = holdingQuery != null ? holdingQuery() : (false, false, false);
            anim.SetHolding(h.right, h.left, h.both);
        }

        /// <summary>이전 버전 호환용 (1일차로 간주)</summary>
        public void Show(string customerId) => Show(1, customerId);

        public void Show(int day, string customerId)
        {
            Entry entry = FindEntry(day, customerId);
            string key = entry != null ? $"{entry.day}:{customerId}" : null;

            if (currentInstance != null && entry != null && currentKey == key)
            {
                currentInstance.GetComponent<CustomerProceduralAnimator>()?.ResetMotion();
                return;
            }

            ClearInstance();
            SetPlaceholderVisible(entry == null);
            if (entry == null)
                return;

            currentKey = key;
            currentInstance = Instantiate(entry.model, transform);
            currentInstance.name = $"Customer Model (DAY {day} {customerId})";
            currentInstance.transform.localPosition = Vector3.zero;
            currentInstance.transform.localRotation = Quaternion.identity;
            currentInstance.transform.localScale = Vector3.one;
            foreach (Collider col in currentInstance.GetComponentsInChildren<Collider>(true))
                col.enabled = false; // 상호작용 판정은 NPC 루트의 캡슐 콜라이더가 담당

            Renderer[] renderers = currentInstance.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in renderers)
            {
                if (entry.material != null)
                {
                    // FBX에서 온 재질(3ds Max Physical 등)은 셰이더가 제각각이라 URP Lit 재질로 통일한다
                    Material[] mats = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                    for (int i = 0; i < mats.Length; i++) mats[i] = entry.material;
                    r.sharedMaterials = mats;
                }
                if (r is SkinnedMeshRenderer smr)
                {
                    if (entry.repairSkinWeights)
                        CustomerSkinRepair.Repair(smr);
                    CustomerSkinRepair.WeldSeams(smr);   // 옷 이음새 벌어짐 방지 (익사자 셔츠 앞섶 등)
                    smr.updateWhenOffscreen = true;   // 크기/애니메이션 변경 후 일부가 사라지는 현상 방지
                    smr.quality = SkinQuality.Bone4;
                }
            }
            if (entry.material == null)
                ApplyTexture(renderers, entry.baseMap);

            // 1) 크기: 메시 실제 높이를 목표 키에 맞춘다
            Bounds bounds = MeasureBounds(currentInstance);
            if (bounds.size.y > 0.0001f)
                currentInstance.transform.localScale = Vector3.one * (entry.height / bounds.size.y);

            // 2) 방향: 모델 정면을 NPC 진행 방향에 맞춘다
            Vector3 desired = npcFacesNegativeZ ? -transform.forward : transform.forward;
            Vector3 modelForward = CustomerProceduralAnimator.EstimateForward(currentInstance.transform);
            float yaw = Vector3.SignedAngle(Vector3.ProjectOnPlane(modelForward, Vector3.up),
                Vector3.ProjectOnPlane(desired, Vector3.up), Vector3.up);
            currentInstance.transform.rotation =
                Quaternion.AngleAxis(yaw + entry.extraYaw, Vector3.up) * currentInstance.transform.rotation;

            // 3) 발바닥(메시 최저점)을 NPC 위치 높이에 맞추고 가운데 정렬.
            //    실제 바닥 높이 보정은 CustomerProceduralAnimator가 매 프레임 한다.
            bounds = MeasureBounds(currentInstance);
            currentInstance.transform.position += new Vector3(transform.position.x - bounds.center.x,
                transform.position.y - bounds.min.y,
                transform.position.z - bounds.center.z);

            // 4) 애니메이션 + 바닥 맞춤
            CustomerProceduralAnimator anim = currentInstance.GetComponent<CustomerProceduralAnimator>();
            if (anim == null)
                anim = currentInstance.AddComponent<CustomerProceduralAnimator>();
            anim.ArmDownAngle = entry.armDownAngle;
            anim.Style = entry.motionStyle;
            anim.SetPalmDown(entry.palmDown, entry.palmNormalHint);
            anim.Initialize(transform, entry.height, talkingQuery, GroundHeightAt);

            // 5) 눈 깜빡임 (눈 감은 텍스처가 있는 캐릭터만)
            if (entry.eyesClosedMap != null && entry.baseMap != null)
            {
                CustomerBlink blink = currentInstance.GetComponent<CustomerBlink>();
                if (blink == null)
                    blink = currentInstance.AddComponent<CustomerBlink>();
                blink.Initialize(renderers, entry.baseMap, entry.eyesClosedMap);
            }

            // 공포 분위기(텍스처 색 그대로 + 어둠) 재질로 바로 변환
            HorrorAtmosphere.ApplyTo(currentInstance, true);
        }

        public void Hide()
        {
            ClearInstance();
            SetPlaceholderVisible(true);
        }

        private Entry FindEntry(int day, string customerId)
        {
            Entry anyDay = null;
            foreach (Entry e in entries)
            {
                if (e == null || e.model == null || !string.Equals(e.customerId, customerId, StringComparison.Ordinal))
                    continue;
                if (e.day == day)
                    return e;
                if (e.day == 0 && anyDay == null)
                    anyDay = e;
            }
            return anyDay;
        }

        private void ApplyTexture(Renderer[] renderers, Texture tex)
        {
            if (tex == null) return;
            block ??= new MaterialPropertyBlock();
            foreach (Renderer r in renderers)
            {
                r.GetPropertyBlock(block);
                block.SetTexture(BaseMapId, tex);
                block.SetTexture(MainTexId, tex);
                block.SetColor(BaseColorId, Color.white);
                block.SetColor(ColorId, Color.white);
                r.SetPropertyBlock(block);
            }
        }

        /// <summary>
        /// 해당 위치에서 발이 디뎌야 할 높이.
        /// 물리 바닥(그레이박스 콜라이더)과 최종 맵의 눈에 보이는 바닥 중 높은 쪽을 쓴다.
        /// </summary>
        public float GroundHeightAt(Vector3 position)
        {
            EnsureFloorData();

            float y = position.y;
            int count = Physics.RaycastNonAlloc(position + Vector3.up * 1.0f, Vector3.down, hits, 3f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                Collider c = hits[i].collider;
                if (c == null || c.transform.IsChildOf(transform)) continue;
                float hy = hits[i].point.y;
                if (hy > position.y + 0.35f) continue; // 책상, 선반 같은 높은 물체는 무시
                if (hy > best) best = hy;
            }
            if (!float.IsNegativeInfinity(best))
                y = best;

            foreach (Bounds area in visualFloorAreas)
            {
                if (position.x >= area.min.x && position.x <= area.max.x &&
                    position.z >= area.min.z && position.z <= area.max.z)
                {
                    y = Mathf.Max(y, detectedVisualFloorY);
                    break;
                }
            }
            return y + extraFootOffset;
        }

        private void EnsureFloorData()
        {
            if (floorDataReady) return;
            floorDataReady = true;
            visualFloorAreas.Clear();
            detectedVisualFloorY = visualFloorHeight;

            if (!autoDetectVisualFloor)
                return;

            bool markerFound = false;
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include))
            {
                if (!t.name.StartsWith(FloorMarkerPrefix, StringComparison.Ordinal)) continue;
                string value = t.name.Substring(FloorMarkerPrefix.Length).TrimEnd('m', ' ');
                if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                {
                    detectedVisualFloorY = parsed;
                    markerFound = true;
                }
                break;
            }

            foreach (MeshRenderer r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
            {
                if (!r.enabled) continue;
                if (Array.IndexOf(VisualFloorMeshNames, r.gameObject.name) < 0) continue;
                visualFloorAreas.Add(r.bounds);
            }

            if (!markerFound && visualFloorAreas.Count > 0)
                Debug.Log($"[CustomerVisualSet] 바닥 기준 오브젝트를 못 찾아 기본값 {visualFloorHeight:F4}m 사용");
        }

        private void ClearInstance()
        {
            if (currentInstance != null)
            {
                if (Application.isPlaying) Destroy(currentInstance);
                else DestroyImmediate(currentInstance);
            }
            currentInstance = null;
            currentKey = null;
        }

        private void SetPlaceholderVisible(bool visible)
        {
            foreach (GameObject part in placeholderParts)
            {
                if (part == null) continue;
                foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
                    r.enabled = visible;
            }
        }

        /// <summary>
        /// 현재 뼈 위치 기준으로 실제 스키닝된 정점의 월드 경계 상자를 직접 계산한다.
        /// (BakeMesh의 스케일 처리 방식에 영향받지 않음. 3ds Max Biped 모델 크기 오류 수정)
        /// </summary>
        private static Bounds MeasureBounds(GameObject root)
        {
            bool has = false;
            Bounds result = default;

            void Add(Vector3 p)
            {
                if (!has) { result = new Bounds(p, Vector3.zero); has = true; }
                else result.Encapsulate(p);
            }

            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    Mesh mesh = smr.sharedMesh;
                    Transform[] bones = smr.bones;
                    if (mesh.isReadable && bones != null && bones.Length > 0)
                    {
                        Vector3[] verts = mesh.vertices;
                        BoneWeight[] weights = mesh.boneWeights;
                        Matrix4x4[] bindposes = mesh.bindposes;
                        if (weights.Length == verts.Length && bindposes.Length >= bones.Length)
                        {
                            Matrix4x4 fallback = smr.transform.localToWorldMatrix;
                            Matrix4x4[] skin = new Matrix4x4[bones.Length];
                            for (int i = 0; i < bones.Length; i++)
                                skin[i] = bones[i] != null ? bones[i].localToWorldMatrix * bindposes[i] : fallback;

                            for (int v = 0; v < verts.Length; v++)
                            {
                                BoneWeight w = weights[v];
                                Vector3 p = Vector3.zero;
                                float total = 0f;
                                Accumulate(ref p, ref total, skin, w.boneIndex0, w.weight0, verts[v]);
                                Accumulate(ref p, ref total, skin, w.boneIndex1, w.weight1, verts[v]);
                                Accumulate(ref p, ref total, skin, w.boneIndex2, w.weight2, verts[v]);
                                Accumulate(ref p, ref total, skin, w.boneIndex3, w.weight3, verts[v]);
                                Add(total > 0.0001f ? p / total : fallback.MultiplyPoint3x4(verts[v]));
                            }
                            continue;
                        }
                    }
                    // 정점을 읽을 수 없으면 렌더러 경계로 대신한다
                    Bounds b = smr.bounds;
                    Add(b.min); Add(b.max);
                }
                else if (renderer is MeshRenderer && renderer.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null && mf.sharedMesh.isReadable)
                {
                    Matrix4x4 m = renderer.transform.localToWorldMatrix;
                    foreach (Vector3 v in mf.sharedMesh.vertices)
                        Add(m.MultiplyPoint3x4(v));
                }
            }
            return result;
        }

        private static void Accumulate(ref Vector3 p, ref float total, Matrix4x4[] skin, int index, float weight, Vector3 vertex)
        {
            if (weight <= 0f || index < 0 || index >= skin.Length) return;
            p += skin[index].MultiplyPoint3x4(vertex) * weight;
            total += weight;
        }
    }
}
