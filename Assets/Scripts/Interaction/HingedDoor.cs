using UnityEngine;

namespace DeadLetter.Interaction
{
    public sealed class HingedDoor : MonoBehaviour, IInteractable, IInteractionPromptProvider, IConditionalInteractable
    {
        [SerializeField] private Transform hinge;
        [SerializeField] private float openAngle = 90f;
        [SerializeField, Min(1f)] private float rotationSpeed = 140f;
        [SerializeField] private Vector3 wallNormal = Vector3.forward;
        [SerializeField] private float positiveSideAngleSign = 1f;

        [Header("자동으로 닫힘 (창구 문은 제외)")]
        [SerializeField] private bool autoClose = true;
        [SerializeField, Min(0.5f)] private float autoCloseDelay = 2f;
        [Tooltip("플레이어가 문 가운데에서 이만큼 떨어져야 닫힌다 (문에 끼지 않게)")]
        [SerializeField, Min(0.3f)] private float autoCloseClearance = 1.5f;

        [Tooltip("끄면 플레이어가 열 수 없다 (손님 출입문). 손님 등 스크립트는 그대로 열 수 있음")]
        [SerializeField] private bool playerCanOpen = true;

        private float openedAt;
        private Vector3 centerInParent;   // 닫힌 문짝 가운데 (부모 기준)

        private Quaternion closedRotation;
        private Quaternion openRotation;
        private bool isOpen;
        private bool locked;

        public bool IsLocked => locked;
        public void SetLocked(bool value) { locked = value; if (value) CloseDoor(); }

        public string GetInteractionPrompt(GameObject interactor) => locked ? "잠긴 문" : isOpen ? "문 닫기" : "문 열기";

        private void Awake()
        {
            if (hinge == null)
                hinge = transform;

            closedRotation = hinge.localRotation;
            openRotation = closedRotation * Quaternion.Euler(0f, Mathf.Abs(openAngle), 0f);

            // 손님이 들어오는 바깥 문은 플레이어가 열 수 없다
            if (name.StartsWith("Counter Exterior Door")) playerCanOpen = false;

            // 창구(손님이 드나드는 곳) 문은 자동으로 닫지 않는다
            for (Transform t = transform; t != null; t = t.parent)
                if (t.name.Contains("Counter") || t.name.Contains("창구")) { autoClose = false; break; }

            Bounds b = new Bounds(hinge.position, Vector3.zero);
            bool any = false;
            foreach (Renderer r in hinge.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            Vector3 c = any ? b.center : hinge.position;
            centerInParent = hinge.parent != null ? hinge.parent.InverseTransformPoint(c) : c;
        }

        private Vector3 DoorCenter => hinge.parent != null ? hinge.parent.TransformPoint(centerInParent) : centerInParent;

        private void TryAutoClose()
        {
            if (!autoClose || !isOpen || locked || Time.time - openedAt < autoCloseDelay) return;
            Camera cam = Camera.main;
            if (cam != null)
            {
                Vector3 d = cam.transform.position - DoorCenter;
                d.y = 0f;
                if (d.magnitude < autoCloseClearance) return;   // 아직 문 근처에 있음
            }
            isOpen = false;
        }

        private void Update()
        {
            if (hinge == null)
                return;

            TryAutoClose();
            Quaternion targetRotation = isOpen ? openRotation : closedRotation;
            hinge.localRotation = Quaternion.RotateTowards(
                hinge.localRotation,
                targetRotation,
                rotationSpeed * Time.deltaTime);
        }

        public bool CanInteract(GameObject interactor) => playerCanOpen;

        public void Interact(GameObject interactor)
        {
            if (locked || !playerCanOpen) return;
            if (isOpen)
                CloseDoor();
            else
                OpenFrom(interactor);

            Debug.Log($"{name} {(isOpen ? "opened" : "closed")}.", this);
        }

        public void OpenFrom(GameObject interactor)
        {
            if (locked || isOpen)
                return;

            if (interactor != null)
            {
                Vector3 localInteractor = hinge.InverseTransformPoint(interactor.transform.position);
                float pushedAngle = CalculatePushAngle(localInteractor, wallNormal, openAngle, positiveSideAngleSign);
                openRotation = closedRotation * Quaternion.Euler(0f, pushedAngle, 0f);
            }

            isOpen = true;
            openedAt = Time.time;
        }

        public void CloseDoor()
        {
            isOpen = false;
        }

        public static float CalculatePushAngle(Vector3 localInteractor, Vector3 normal, float angle, float positiveSideSign)
        {
            float side = Vector3.Dot(localInteractor, normal.normalized);
            float sideSign = Mathf.Abs(side) < 0.01f ? 1f : Mathf.Sign(side);
            return Mathf.Abs(angle) * sideSign * Mathf.Sign(positiveSideSign);
        }
    }
}
