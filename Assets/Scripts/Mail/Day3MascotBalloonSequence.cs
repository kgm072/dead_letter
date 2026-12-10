using System.Collections;
using UnityEngine;

namespace DeadLetter.Mail
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TestCustomerNPC))]
    public sealed class Day3MascotBalloonSequence : MonoBehaviour
    {
        [SerializeField, Min(0.1f)] private float lidOpenDuration = 0.7f;
        [SerializeField, Min(0.5f)] private float balloonRiseDuration = 3.2f;
        [SerializeField, Min(0.2f)] private float balloonRiseHeight = 1.7f;

        [Header("모델 (자동 설정이 채움, 비어 있으면 기본 도형)")]
        [SerializeField] private Mesh balloonModelMesh;      // 줄 아래 끝이 원점, 높이 1
        [SerializeField] private Material balloonModelMaterial;
        [SerializeField, Min(0.1f)] private float balloonModelHeight = 0.9f;
        [SerializeField] private Mesh cargoBoxMesh;          // 크기 1 정육면체에 맞춘 상자
        [SerializeField] private Material cargoBoxMaterial;

        public void ConfigureModels(Mesh balloonMesh, Material balloonMat, Mesh cargoMesh, Material cargoMat)
        {
            balloonModelMesh = balloonMesh;
            balloonModelMaterial = balloonMat;
            cargoBoxMesh = cargoMesh;
            cargoBoxMaterial = cargoMat;
        }

        private bool UseBalloonModel => balloonModelMesh != null && balloonModelMaterial != null;
        private Vector3 FinalBalloonScale => UseBalloonModel ? Vector3.one * balloonModelHeight : balloonFinalScale;

        private TestCustomerNPC customer;
        private DayCycleManager dayCycle;
        private Transform visualRoot;
        private Transform leftLid;
        private Transform rightLid;
        private Transform balloon;
        private Transform balloonString;
        private readonly Vector3 balloonFinalScale = new(0.32f, 0.42f, 0.32f);
        private Material boxMaterial;
        private Material balloonMaterial;
        private Coroutine sequenceRoutine;
        private bool hasPlayed;

        public bool IsPlaying => sequenceRoutine != null;
        /// <summary>(v144) 상자를 들고 있는 중 (두 손 들기 자세에 씀)</summary>
        public bool HoldingBox => visualRoot != null && visualRoot.gameObject.activeSelf;
        public bool HasPlayed => hasPlayed;

        private void Awake()
        {
            ResolveReferences();
            EnsureVisuals();
            HideVisuals();
        }

        private void OnEnable()
        {
            ResolveReferences();
            customer.DialogueEventReached -= HandleDialogueEvent;
            customer.DialogueEventReached += HandleDialogueEvent;
        }

        private void OnDisable()
        {
            if (customer != null)
            {
                customer.DialogueEventReached -= HandleDialogueEvent;
                if (customer.DialogueEventGateActive)
                    customer.SetDialogueEventGate(false);
            }

            if (sequenceRoutine != null)
                StopCoroutine(sequenceRoutine);
            sequenceRoutine = null;
            hasPlayed = false;
            HideVisuals();
        }

        private void OnDestroy()
        {
            if (visualRoot != null)
            {
                if (Application.isPlaying)
                    Destroy(visualRoot.gameObject);
                else
                    DestroyImmediate(visualRoot.gameObject);
            }
            DestroyMaterial(boxMaterial);
            DestroyMaterial(balloonMaterial);
        }

        // (v136) 상자를 인형탈 손에 든 채로: 열리는 동안·열린 뒤에도 손 위치를 따라감 (책상과 겹치지 않게)
        private void LateUpdate()
        {
            if (visualRoot != null && visualRoot.gameObject.activeSelf)
                PlaceRevealInFrontOfCustomer();
        }

        private void HandleDialogueEvent(string eventId)
        {
            TryStartForDialogueEvent(eventId);
        }

        public bool TryStartForDialogueEvent(string eventId)
        {
            if (eventId != CustomerDialogueCatalog.DayThreeRedBalloonEvent || hasPlayed || IsPlaying)
                return false;

            ResolveReferences();
            Day2RequestRuntimeState request = dayCycle != null ? dayCycle.CurrentDayThreeRequest : null;
            if (request == null || request.Definition.RequestId != Day3RequestCatalog.MascotRequestId ||
                !request.DeliveredToCustomer)
                return false;

            customer.SetDialogueEventGate(true);
            sequenceRoutine = StartCoroutine(PlaySequence());
            return true;
        }

        private IEnumerator PlaySequence()
        {
            EnsureVisuals();
            visualRoot.gameObject.SetActive(true);
            PlaceRevealInFrontOfCustomer();

            leftLid.localRotation = Quaternion.identity;
            rightLid.localRotation = Quaternion.identity;
            balloon.gameObject.SetActive(true);
            balloon.localPosition = new Vector3(0f, 0.24f, 0f);
            balloon.localScale = FinalBalloonScale * 0.08f;
            balloonString.gameObject.SetActive(false);

            float elapsed = 0f;
            while (elapsed < lidOpenDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float progress = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / lidOpenDuration));
                leftLid.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(0f, 105f, progress));
                rightLid.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(0f, -105f, progress));
                yield return null;
            }

            balloonString.gameObject.SetActive(!UseBalloonModel); // 모델에는 줄이 포함되어 있음
            Vector3 start = new(0f, 0.24f, 0f);
            Vector3 end = start + Vector3.up * balloonRiseHeight;
            elapsed = 0f;
            while (elapsed < balloonRiseDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float normalized = Mathf.Clamp01(elapsed / balloonRiseDuration);
                float eased = Mathf.SmoothStep(0f, 1f, normalized);
                Vector3 position = Vector3.Lerp(start, end, eased);
                position.x += Mathf.Sin(normalized * Mathf.PI * 3f) * 0.035f;
                balloon.localPosition = position;
                balloon.localScale = Vector3.Lerp(
                    FinalBalloonScale * 0.08f,
                    FinalBalloonScale,
                    Mathf.Clamp01(normalized * 3f));
                UpdateString(position);
                yield return null;
            }

            // (v136) 다 올라온 뒤 풍선 꼬리가 천장 아래 남던 것:
            //  상자에서 풀려나 줄(꼬리)까지 통째로 천장 위로 완전히 빠져나갈 때까지 올라간 뒤 사라짐
            balloonString.gameObject.SetActive(false);   // 상자에 묶인 줄은 풀림
            float ceiling = CeilingAbove(visualRoot.position + Vector3.up * 0.35f);
            Vector3 from = balloon.localPosition;
            float flyAway = 0f;
            while (flyAway < 3f)
            {
                flyAway += Time.unscaledDeltaTime;
                balloon.localPosition = from + Vector3.up * (flyAway * 0.9f + flyAway * flyAway * 1.6f);
                // 모델의 원점이 줄 아래 끝 → 원점이 천장보다 높아지면 꼬리까지 다 빠져나간 것
                float tail = UseBalloonModel ? balloon.position.y : balloon.position.y - balloon.lossyScale.y * 0.5f;
                if (tail > ceiling + 0.05f) break;
                yield return null;
            }
            balloon.gameObject.SetActive(false);

            hasPlayed = true;
            sequenceRoutine = null;
            customer.SetDialogueEventGate(false);
        }

        private void ResolveReferences()
        {
            customer ??= GetComponent<TestCustomerNPC>();
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
        }

        /// <summary>풍선 위 천장 높이 (못 찾으면 6m 위)</summary>
        private float CeilingAbove(Vector3 from)
        {
            foreach (RaycastHit h in Physics.RaycastAll(from, Vector3.up, 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (!h.collider.transform.IsChildOf(transform)) return Mathf.Min(h.point.y, from.y + 10f);
            return from.y + 6f;
        }

        private void PlaceRevealInFrontOfCustomer()
        {
            // (v136) 인형탈이 상자를 손에 든 채로 열도록: 두 손 사이(없으면 몸 앞 가슴 높이)에 상자를 둠
            Camera cam = Camera.main;
            Vector3 toward = cam != null ? cam.transform.position - transform.position : -transform.forward;
            toward.y = 0f;
            if (toward.sqrMagnitude <= 0.0001f) toward = -transform.forward;
            toward.Normalize();

            // (v144) 다른 손님이 큰 물품을 두 손으로 드는 것과 같은 자세 → 두 손 사이(HoldPoint)에 상자를 둠
            var visual = GetComponent<DeadLetter.Characters.CustomerVisualSet>();
            DeadLetter.Characters.CustomerProceduralAnimator pa = visual != null ? visual.CurrentAnimator : null;
            if (pa != null && pa.BothHoldWeight > 0.3f)
            {
                Vector3 fwdBody = pa.BodyForward; fwdBody.y = 0f;
                if (fwdBody.sqrMagnitude < 0.001f) fwdBody = toward;
                visualRoot.position = pa.HoldPoint - Vector3.up * 0.13f;
                visualRoot.rotation = Quaternion.LookRotation(fwdBody.normalized, Vector3.up);
                return;
            }

            Bounds body = default; bool any = false;
            foreach (Renderer r in GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r is ParticleSystemRenderer) continue;
                if (visualRoot != null && r.transform.IsChildOf(visualRoot)) continue;
                if (!any) { body = r.bounds; any = true; } else body.Encapsulate(r.bounds);
            }
            if (!any) { PlaceRevealBesideMonitor(); return; }

            // 앞쪽으로 몸 두께의 절반 + 상자 깊이 절반만큼 (몸에 파묻히지 않게)
            float front = Mathf.Abs(body.extents.x * toward.x) + Mathf.Abs(body.extents.z * toward.z);
            Vector3 hold = new Vector3(body.center.x, body.min.y + body.size.y * 0.56f, body.center.z) + toward * (front * 0.6f + 0.2f);
            Animator anim = GetComponentInChildren<Animator>();
            if (anim != null && anim.isHuman)
            {
                Transform lh = anim.GetBoneTransform(HumanBodyBones.LeftHand), rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
                if (lh != null && rh != null)
                {
                    Vector3 mid = (lh.position + rh.position) * 0.5f;
                    if (Mathf.Abs(mid.y - hold.y) < body.size.y * 0.3f) hold = new Vector3(hold.x, mid.y, hold.z);
                }
            }
            // 상자 바닥이 손 높이 조금 아래 (상자 중심이 0.13 위)
            Vector3 pivot = hold - Vector3.up * 0.1f;
            // 아래에 책상이 있으면 책상 위로 (겹치지 않게)
            foreach (RaycastHit h in Physics.RaycastAll(pivot + Vector3.up * 0.6f, Vector3.down, 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.transform.IsChildOf(transform) || h.normal.y < 0.7f) continue;   // 위를 향한 면(책상 윗면)만
                if (h.point.y > pivot.y - 0.02f) pivot.y = h.point.y + 0.03f;
            }
            visualRoot.position = pivot;
            visualRoot.rotation = Quaternion.LookRotation(toward, Vector3.up);
        }

        private void PlaceRevealBesideMonitor()
        {
            Camera playerCamera = Camera.main;
            Vector3 towardPlayer = playerCamera != null
                ? playerCamera.transform.position - transform.position
                : -transform.forward;
            towardPlayer.y = 0f;
            if (towardPlayer.sqrMagnitude <= 0.0001f)
                towardPlayer = -transform.forward;
            towardPlayer.Normalize();
            Vector3 counterSide = Vector3.Cross(Vector3.up, towardPlayer).normalized;

            // Offset the parcel beside the counter monitor; a centered parcel is
            // fully occluded by the existing monitor from the first-person view.
            visualRoot.position = transform.position + towardPlayer * 0.78f +
                                  counterSide * 0.82f + Vector3.up * 0.82f;
            visualRoot.rotation = Quaternion.LookRotation(towardPlayer, Vector3.up);
        }

        private void EnsureVisuals()
        {
            if (visualRoot != null)
                return;

            GameObject rootObject = new("Day 3 Mascot Parcel Reveal");
            visualRoot = rootObject.transform;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            boxMaterial = new Material(shader) { name = "Runtime Unknown Cargo Box" };
            balloonMaterial = new Material(shader) { name = "Runtime Red Balloon" };
            SetMaterialColor(boxMaterial, new Color(0.24f, 0.12f, 0.065f, 1f));
            SetMaterialColor(balloonMaterial, new Color(0.58f, 0.015f, 0.02f, 1f));

            Transform cargo = CreatePrimitive("Sealed Cargo Box", visualRoot, new Vector3(0f, 0.13f, 0f),
                new Vector3(0.64f, 0.26f, 0.48f), boxMaterial);
            if (cargoBoxMesh != null && cargoBoxMaterial != null)
            {
                cargo.GetComponent<MeshFilter>().sharedMesh = cargoBoxMesh;
                cargo.GetComponent<Renderer>().sharedMaterial = cargoBoxMaterial;
            }
            leftLid = CreatePrimitive("Left Lid", visualRoot, new Vector3(-0.165f, 0.29f, 0f),
                new Vector3(0.31f, 0.045f, 0.48f), boxMaterial);
            rightLid = CreatePrimitive("Right Lid", visualRoot, new Vector3(0.165f, 0.29f, 0f),
                new Vector3(0.31f, 0.045f, 0.48f), boxMaterial);

            balloon = CreatePrimitive("Red Balloon", visualRoot, new Vector3(0f, 0.24f, 0f),
                FinalBalloonScale, balloonMaterial, PrimitiveType.Sphere);
            if (UseBalloonModel)
            {
                balloon.GetComponent<MeshFilter>().sharedMesh = balloonModelMesh;
                balloon.GetComponent<Renderer>().sharedMaterial = balloonModelMaterial;
            }
            balloonString = CreatePrimitive("Balloon String", visualRoot, Vector3.zero,
                new Vector3(0.008f, 0.25f, 0.008f), boxMaterial, PrimitiveType.Cylinder);
        }

        private static Transform CreatePrimitive(
            string objectName,
            Transform parent,
            Vector3 localPosition,
            Vector3 localScale,
            Material material,
            PrimitiveType primitiveType = PrimitiveType.Cube)
        {
            GameObject instance = GameObject.CreatePrimitive(primitiveType);
            instance.name = objectName;
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = localPosition;
            instance.transform.localScale = localScale;
            if (instance.TryGetComponent(out Collider collider))
                Destroy(collider);
            instance.GetComponent<Renderer>().sharedMaterial = material;
            return instance.transform;
        }

        private void UpdateString(Vector3 balloonPosition)
        {
            Vector3 boxTop = new(0f, 0.3f, 0f);
            Vector3 center = (boxTop + balloonPosition) * 0.5f;
            float length = Mathf.Max(0.02f, balloonPosition.y - boxTop.y);
            balloonString.localPosition = center;
            balloonString.localScale = new Vector3(0.008f, length * 0.5f, 0.008f);
        }

        private void HideVisuals()
        {
            if (visualRoot != null)
                visualRoot.gameObject.SetActive(false);
        }

        private static void SetMaterialColor(Material material, Color color)
        {
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);
        }

        private static void DestroyMaterial(Material material)
        {
            if (material == null)
                return;
            if (Application.isPlaying)
                Destroy(material);
            else
                DestroyImmediate(material);
        }
    }
}
