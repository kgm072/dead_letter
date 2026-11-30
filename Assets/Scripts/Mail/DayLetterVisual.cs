using DeadLetter.Characters;
using UnityEngine;

namespace DeadLetter.Mail
{
    /// <summary>
    /// 손님이 들고 오는 편지의 외형을 일차·손님에 맞는 편지 모델로 바꾼다.
    /// 1일차(또는 모델이 없는 경우)는 원래 모양을 그대로 쓴다.
    /// 자동 설정(Day23ObjectSetup)이 값을 채운다.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(500)] // 손님 팔 동작 뒤에 손 위치를 따라가기
    public sealed class DayLetterVisual : MonoBehaviour
    {
        [SerializeField] private Mesh originalMesh;
        [SerializeField] private Material originalMaterial;
        [SerializeField] private Renderer[] originalDetails;   // 예: 임시 봉인(Letter Seal)
        [SerializeField] private string[] customerIds;           // mascot, drunk_driver, model_student, bad_construction, troublemaker
        [SerializeField] private Mesh[] day2Meshes;
        [SerializeField] private Mesh[] day3Meshes;
        [SerializeField] private Material day2Material;
        [SerializeField] private Material day3Material;
        [SerializeField] private Mesh day1Mesh;                  // 1일차 공통 편지
        [SerializeField] private Material day1Material;

        private Vector3 restLocalPosition;
        private Quaternion restLocalRotation;
        private bool restCached;
        private CustomerVisualSet visuals;

        public void ConfigureDay1(Mesh mesh, Material material)
        {
            day1Mesh = mesh;
            day1Material = material;
        }

        [Tooltip("손바닥 위에 올렸을 때 편지를 뒤로 눕히는 각도 (0 = 세움, 90 = 완전히 눕힘)")]
        [SerializeField, Range(0f, 90f)] private float palmTilt = 88f;

        private void LateUpdate()
        {
            if (!restCached) { restLocalPosition = transform.localPosition; restLocalRotation = transform.localRotation; restCached = true; }
            if (visuals == null) visuals = GetComponentInParent<CustomerVisualSet>();
            CustomerProceduralAnimator anim = visuals != null ? visuals.CurrentAnimator : null;
            float w = anim != null && anim.ProceduralPose ? anim.RightHoldWeight : 0f;
            if (w > 0.05f)
            {
                float k = Mathf.Clamp01(w * 1.5f);
                // 몸을 돌린 만큼 편지도 같이 돌려서 손 위에서 제자리 유지
                Quaternion rest = anim.BodyTurn * (transform.parent.rotation * restLocalRotation);
                // 손바닥 위에 올려 앞면이 위·앞(플레이어 쪽)을 보게 눕힘
                // 인형탈(손바닥이 아래)은 장갑에 끼워 세워 든다
                Quaternion onPalm = Quaternion.AngleAxis(anim.PalmDown ? -8f : -palmTilt, anim.BodyRight) * rest;
                transform.SetPositionAndRotation(
                    Vector3.Lerp(transform.parent.TransformPoint(restLocalPosition), anim.LetterPoint, k),
                    Quaternion.Slerp(rest, onPalm, k));
            }
            else
            {
                transform.localPosition = restLocalPosition;
                transform.localRotation = restLocalRotation;
            }
        }

        public void Configure(Mesh original, Material originalMat, Renderer[] details, string[] ids,
            Mesh[] day2, Mesh[] day3, Material mat2, Material mat3)
        {
            originalMesh = original;
            originalMaterial = originalMat;
            originalDetails = details;
            customerIds = ids;
            day2Meshes = day2;
            day3Meshes = day3;
            day2Material = mat2;
            day3Material = mat3;
        }

        public void Apply(int day, string customerId)
        {
            if (!TryGetComponent(out MeshFilter filter) || !TryGetComponent(out MeshRenderer meshRenderer))
                return;

            Mesh mesh = null;
            Material material = null;
            int index = customerIds != null ? System.Array.IndexOf(customerIds, customerId) : -1;
            if (index >= 0)
            {
                if (day == 2 && day2Meshes != null && index < day2Meshes.Length) { mesh = day2Meshes[index]; material = day2Material; }
                else if (day >= 3 && day3Meshes != null && index < day3Meshes.Length) { mesh = day3Meshes[index]; material = day3Material; }
            }
            if (mesh == null && day <= 1) { mesh = day1Mesh; material = day1Material; }

            bool useModel = mesh != null && material != null;
            filter.sharedMesh = useModel ? mesh : originalMesh;
            meshRenderer.sharedMaterial = useModel ? material : originalMaterial;
            if (originalDetails != null)
                foreach (Renderer detail in originalDetails)
                    if (detail != null)
                        detail.enabled = !useModel;
        }
    }
}
