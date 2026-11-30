using DeadLetter.Characters;
using DeadLetter.Interaction;
using UnityEngine;

namespace DeadLetter.Mail
{
    public sealed class Day2WorldItem : MonoBehaviour, IInteractable, IConditionalInteractable, IInteractionPromptProvider
    {
        [SerializeField] private DayCycleManager dayCycle;
        [SerializeField] private string instanceId;
        [SerializeField] private string requestId;
        [SerializeField] private Day2ItemType itemType;
        [SerializeField] private Day2ItemSource source;

        private Renderer[] renderers;
        private Collider[] colliders;
        [SerializeField] private TestCustomerNPC customer;
        private DayCycleManager subscribedDayCycle;
        private Transform counterParent;
        private Vector3 counterLocalPosition;
        private Quaternion counterLocalRotation;
        private bool counterPoseCached;

        public string InstanceId => instanceId;
        public string RequestId => requestId;
        public Day2ItemType ItemType => itemType;
        public Day2ItemSource Source => source;
        public bool IsPresentedByCustomer => ShouldBeCarried();
        public Vector3 CounterWorldPosition => counterParent != null
            ? counterParent.TransformPoint(counterLocalPosition)
            : counterLocalPosition;

        /// <summary>두 손으로 드는 큰 물품</summary>
        public static bool IsBigItem(Day2ItemType type) =>
            type == Day2ItemType.BulliedUniform || type == Day2ItemType.SafetyHelmet ||
            type == Day2ItemType.InsulatedGloves || type == Day2ItemType.UnknownCargo;

        public string GetInteractionPrompt(GameObject interactor) => $"{Day2Labels.GetItemLabel(itemType)} 획득";

        private void Awake()
        {
            CacheCounterPose();
            renderers = GetComponentsInChildren<Renderer>(true);
            colliders = GetComponentsInChildren<Collider>(true);
            ResolveReferences();
        }

        private void OnEnable()
        {
            CacheCounterPose();
            ResolveReferences();
            EnsureStateSubscription();
            RefreshVisibility();
        }

        private void LateUpdate()
        {
            if (ShouldBeCarried())
                FollowCustomerHands();
        }

        private void OnDisable()
        {
            UnsubscribeFromStateChanges();

            RestoreCounterPose();
        }

        private void OnDestroy()
        {
            UnsubscribeFromStateChanges();
        }

        public bool CanInteract(GameObject interactor)
        {
            return IsVisible() && CanAcquire();
        }

        public void Interact(GameObject interactor)
        {
            bool fromCustomer = ShouldBeCarried();
            if (dayCycle != null && dayCycle.TryAcquireCurrentItem(instanceId, requestId, itemType, source))
            {
                // 손님이 들고 있던 물품이면 건네주는 동작
                if (fromCustomer && customer != null && customer.TryGetComponent(out CustomerVisualSet visuals))
                    visuals.PlayOffer(IsBigItem(itemType) ? CustomerProceduralAnimator.Arm.Both : CustomerProceduralAnimator.Arm.Left);
                RefreshVisibility();
            }
        }

        public void Configure(string newInstanceId, string newRequestId, Day2ItemType newItemType, Day2ItemSource newSource)
        {
            instanceId = newInstanceId;
            requestId = newRequestId;
            itemType = newItemType;
            source = newSource;
            CacheCounterPose();
            ResolveReferences();
            EnsureStateSubscription();
            RefreshVisibility();
        }

        private void ResolveReferences()
        {
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
            customer ??= FindAnyObjectByType<TestCustomerNPC>(FindObjectsInactive.Include);
        }

        private void EnsureStateSubscription()
        {
            if (!Application.isPlaying)
                return;

            if (subscribedDayCycle == dayCycle)
                return;

            if (subscribedDayCycle != null)
                subscribedDayCycle.PackageStateChanged -= RefreshVisibility;
            subscribedDayCycle = dayCycle;
            if (subscribedDayCycle != null)
                subscribedDayCycle.PackageStateChanged += RefreshVisibility;
        }

        private void UnsubscribeFromStateChanges()
        {
            if (subscribedDayCycle != null)
                subscribedDayCycle.PackageStateChanged -= RefreshVisibility;
            subscribedDayCycle = null;
        }

        private bool IsVisible()
        {
            if (dayCycle == null)
                return true;
            if (dayCycle.IsWorldItemClaimed(instanceId))
                return false;

            // Storage items remain staged in the storage room. Dispatch items are props
            // brought in by the matching customer, so unrelated counter items stay hidden.
            if (source != Day2ItemSource.Counter)
                return dayCycle.ShouldPresentWorldItem(requestId, source);

            return dayCycle.ShouldPresentWorldItem(requestId, source);
        }

        private void RefreshVisibility()
        {
            bool visible = IsVisible();
            bool carried = visible && ShouldBeCarried();
            renderers ??= GetComponentsInChildren<Renderer>(true);
            colliders ??= GetComponentsInChildren<Collider>(true);
            foreach (Renderer target in renderers)
                if (target != null)
                    target.enabled = visible;
            foreach (Collider target in colliders)
                if (target != null)
                    target.enabled = visible && (!carried || CanAcquire());

            if (carried)
                FollowCustomerHands();
            else
                RestoreCounterPose();
        }

        private bool ShouldBeCarried()
        {
            ResolveReferences();
            return source == Day2ItemSource.Counter &&
                   customer != null && customer.gameObject.activeInHierarchy &&
                   dayCycle != null && dayCycle.CurrentPackageRequest != null &&
                   string.Equals(
                       dayCycle.CurrentPackageRequest.Definition.RequestId,
                       requestId,
                       System.StringComparison.Ordinal) &&
                   !dayCycle.IsWorldItemClaimed(instanceId);
        }

        private bool CanAcquire()
        {
            return dayCycle != null &&
                   dayCycle.CanAcquireCurrentItem(instanceId, requestId, itemType, source, out _);
        }

        private void CacheCounterPose()
        {
            if (counterPoseCached)
                return;

            counterParent = transform.parent;
            counterLocalPosition = transform.localPosition;
            counterLocalRotation = transform.localRotation;
            counterPoseCached = true;
        }

        private void RestoreCounterPose()
        {
            if (!counterPoseCached || transform.parent != counterParent)
                return;

            transform.localPosition = counterLocalPosition;
            transform.localRotation = counterLocalRotation;
        }

        private void FollowCustomerHands()
        {
            if (customer == null)
                return;

            // 손님 손을 따라감: 큰 물품은 두 손 사이, 작은 물품은 왼손 위
            if (customer.TryGetComponent(out CustomerVisualSet visualSet))
            {
                CustomerProceduralAnimator anim = visualSet.CurrentAnimator;
                bool big = IsBigItem(itemType);
                float w = anim != null ? (big ? anim.BothHoldWeight : anim.LeftHoldWeight) : 0f;
                if (anim != null && anim.ProceduralPose && w > 0.3f)
                {
                    // 왼손에 두 개를 쥐면 살짝 옆으로 나눠 놓음
                    float side = itemType switch
                    {
                        Day2ItemType.Cigarettes => -0.035f,
                        Day2ItemType.Lighter => 0.035f,
                        Day2ItemType.Soap => -0.035f,
                        Day2ItemType.Bandage => 0.035f,
                        _ => 0f
                    };
                    Vector3 hold = (big ? anim.HoldPoint : anim.LeftItemPoint) + anim.BodyRight * side;
                    hold.y += 0.5f * Mathf.Abs(transform.lossyScale.y); // 물품 모델 바닥이 손바닥 위에 오게
                    transform.SetPositionAndRotation(hold, Quaternion.LookRotation(anim.BodyForward, Vector3.up));
                    return;
                }
            }

            // The current NPC mesh faces opposite its root +Z axis, hence the negative Z
            // offset. Separate offsets keep the mascot's two items readable in both hands.
            Vector3 carryOffset = itemType switch
            {
                Day2ItemType.Cigarettes => new Vector3(-0.17f, 1.05f, -0.24f),
                Day2ItemType.Lighter => new Vector3(0.17f, 1.08f, -0.24f),
                Day2ItemType.BulliedUniform => new Vector3(0f, 0.98f, -0.27f),
                Day2ItemType.DriverLicense => new Vector3(0f, 1.04f, -0.25f),
                Day2ItemType.Soap => new Vector3(-0.17f, 1.04f, -0.24f),
                Day2ItemType.Bandage => new Vector3(0.17f, 1.04f, -0.24f),
                _ => new Vector3(0f, 1.02f, -0.24f)
            };

            transform.SetPositionAndRotation(
                customer.transform.TransformPoint(carryOffset),
                customer.transform.rotation);
        }
    }
}
