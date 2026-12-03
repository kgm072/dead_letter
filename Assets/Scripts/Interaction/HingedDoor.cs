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

        /// <summary>닫고 영원히 잠금 — 상호작용 표시도 사라짐 (비밀의 방: 탈출 불가)</summary>
        public void SealShut()
        {
            locked = true;
            playerCanOpen = false;
            CloseDoor();
        }

        public string GetInteractionPrompt(GameObject interactor) => locked ? "잠긴 문" : isOpen ? "문 닫기" : "문 열기";

        private void Awake()
        {
            if (hinge == null)
                hinge = transform;

            closedRotation = hinge.localRotation;
            openRotation = closedRotation * Quaternion.Euler(0f, Mathf.Abs(openAngle), 0f);

            // 손님이 들어오는 바깥 문은 플레이어가 열 수 없다
            if (name.StartsWith("Counter Exterior Door")) playerCanOpen = false;

            // 손님이 드나드는 바깥 문만 자동으로 닫지 않는다 (손님 스크립트가 열고 닫음).
            // 창구로 들어가는 복도 문(Counter Hall Door)은 다른 문처럼 자동으로 닫힘 → 작업실 쪽에서 민원인이 일자로 보이지 않게
            for (Transform t = transform; t != null; t = t.parent)
                if (t.name.StartsWith("Counter Exterior Door")) { autoClose = false; break; }

            CoverFrameGap();

            Bounds b = new Bounds(hinge.position, Vector3.zero);
            bool any = false;
            foreach (Renderer r in hinge.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            Vector3 c = any ? b.center : hinge.position;
            centerInParent = hinge.parent != null ? hinge.parent.InverseTransformPoint(c) : c;
        }

        /// <summary>
        /// 닫힌 문과 문틀 사이 세로 틈이 보이지 않게, 문짝을 폭 방향으로 양쪽 3cm씩 넓힌다.
        /// (문짝 모델들을 하나로 묶어 폭 방향으로만 늘림 — 문틀 안으로 살짝 들어가므로 닫혔을 때 틈이 가려짐)
        /// </summary>
        private void CoverFrameGap()
        {
            if (hinge == null || hinge.childCount == 0 || hinge.Find("Door Leaf (Gap Cover)") != null) return;
            var parts = new System.Collections.Generic.List<Transform>();
            foreach (Transform c in hinge)
                if (c.GetComponentInChildren<Renderer>(true) != null) parts.Add(c);
            if (parts.Count == 0) return;

            // 문짝 경계 (힌지 기준 좌표)
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (Transform part in parts)
                foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
                {
                    Bounds b = r.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 w = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        Vector3 l = hinge.InverseTransformPoint(w);
                        min = Vector3.Min(min, l); max = Vector3.Max(max, l);
                    }
                }
            Vector3 size = max - min;
            // 폭 방향 = 수평 두 축 중 긴 쪽 (세로는 y)
            bool alongX = size.x >= size.z;
            float width = alongX ? size.x : size.z;
            if (width < 0.4f || width > 3f) return;
            float k = (width + 0.06f) / width;

            var leaf = new GameObject("Door Leaf (Gap Cover)").transform;
            leaf.SetParent(hinge, false);
            leaf.localPosition = (min + max) * 0.5f;
            leaf.localRotation = Quaternion.identity;
            leaf.localScale = Vector3.one;
            foreach (Transform part in parts) part.SetParent(leaf, true);
            leaf.localScale = alongX ? new Vector3(k, 1f, 1f) : new Vector3(1f, 1f, k);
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

        private bool soundState, soundStateReady;

        private void Update()
        {
            if (hinge == null)
                return;

            TryAutoClose();
            // 문 여닫는 소리 (상태가 바뀔 때만, 시작 상태는 소리 없음)
            if (!soundStateReady) { soundState = isOpen; soundStateReady = true; }
            else if (soundState != isOpen)
            {
                soundState = isOpen;
                DeadLetter.Atmosphere.GameSfx.PlayAt("Door", DoorCenter + Vector3.up * 1f, 0.9f, isOpen ? Random.Range(0.97f, 1.04f) : Random.Range(0.86f, 0.92f));
            }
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
