using DeadLetter.Characters;
using DeadLetter.Interaction;
using UnityEngine;

namespace DeadLetter.Mail
{
    public sealed class Day2WorldItem : MonoBehaviour, IInteractable, IConditionalInteractable, IInteractionPromptProvider,
        ILongReachInteractable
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
            type == Day2ItemType.BulliedUniform || type == Day2ItemType.UnknownCargo;   // 안전모·장갑은 한 손으로

        public string GetInteractionPrompt(GameObject interactor)
        {
            // 손님이 여러 개를 내밀고 있으면 한 번에 받음
            if (ShouldBeCarried())
            {
                System.Collections.Generic.List<Day2WorldItem> batch = CollectCustomerBatch();
                if (batch.Count > 1)
                {
                    var labels = new System.Collections.Generic.List<string>();
                    foreach (Day2WorldItem item in batch) labels.Add(Day2Labels.GetItemLabel(item.itemType));
                    return $"{string.Join(" · ", labels)} 한 번에 받기";
                }
                return $"{Day2Labels.GetItemLabel(itemType)} 받기";
            }
            return $"{Day2Labels.GetItemLabel(itemType)} 획득";
        }

        // 창구 너머 손님이 내민 물품은 멀리서도 고를 수 있게
        public bool AllowsLongReach => ShouldBeCarried() && IsVisible();
        public Vector3 AimPoint => transform.position;
        public float AimRadius => 0.18f;

        private static Day2WorldItem[] allItems;

        /// <summary>같은 민원으로 손님이 지금 들고 있는, 받을 수 있는 물품 전부 (자기 자신 포함)</summary>
        private System.Collections.Generic.List<Day2WorldItem> CollectCustomerBatch()
        {
            var batch = new System.Collections.Generic.List<Day2WorldItem> { this };
            if (allItems == null || System.Array.Exists(allItems, x => x == null))
                allItems = FindObjectsByType<Day2WorldItem>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (Day2WorldItem other in allItems)
            {
                if (other == null || other == this || other.source != Day2ItemSource.Counter) continue;
                if (!string.Equals(other.requestId, requestId, System.StringComparison.Ordinal)) continue;
                if (!other.ShouldBeCarried() || !other.IsVisible() || !other.CanAcquire()) continue;
                if (batch.Exists(b => b.itemType == other.itemType)) continue;
                batch.Add(other);
            }
            return batch;
        }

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
            else
                SetPresentLook(false);
        }

        // ── QA: 민원인이 내미는 물품이 손 안에 묻혀 찾기 어려움 → 크게, 손 앞쪽으로, 은은하게 빛나게 ──
        private Vector3 baseScale;
        private bool baseScaleCached;
        private bool presentLook;
        private Light glint;

        private void SetPresentLook(bool on)
        {
            if (!baseScaleCached) { baseScale = transform.localScale; baseScaleCached = true; }
            if (on != presentLook)
            {
                presentLook = on;
                transform.localScale = on ? baseScale * 1.4f : baseScale;
            }
            bool shine = on && IsVisible() && CanAcquire();
            if (shine && glint == null)
            {
                var g = new GameObject("Present Glint");
                g.transform.SetParent(transform, false);
                glint = g.AddComponent<Light>();
                glint.type = LightType.Point;
                glint.color = new Color(1f, 0.86f, 0.62f);
                glint.range = 0.75f;
                glint.shadows = LightShadows.None;
            }
            if (glint != null)
            {
                glint.enabled = shine;
                if (shine)
                {
                    glint.transform.position = transform.position + Vector3.up * 0.12f;
                    glint.intensity = 1.1f + 0.6f * Mathf.Sin(Time.time * 3.2f);
                }
            }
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
            if (dayCycle == null)
                return;
            bool fromCustomer = ShouldBeCarried();
            if (fromCustomer)
            {
                // 손님이 내민 물품은 여러 개여도 한 번에 받음
                System.Collections.Generic.List<Day2WorldItem> batch = CollectCustomerBatch();
                if (!dayCycle.TryAcquireCustomerItemsTogether(batch))
                    return;
                bool anyBig = batch.Exists(x => IsBigItem(x.itemType));
                if (customer != null && customer.TryGetComponent(out CustomerVisualSet visuals))
                    visuals.PlayOffer(anyBig ? CustomerProceduralAnimator.Arm.Both : CustomerProceduralAnimator.Arm.Left);
                foreach (Day2WorldItem item in batch)
                    if (item != null) item.RefreshVisibility();
                return;
            }

            if (dayCycle.TryAcquireCurrentItem(instanceId, requestId, itemType, source))
                RefreshVisibility();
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
            SetPresentLook(false);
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
                    SetPresentLook(true);
                    // 손 앞쪽·조금 위로 꺼내 들어 잘 보이게
                    Vector3 hold = (big ? anim.HoldPoint : anim.LeftItemPoint) + anim.BodyRight * side + anim.BodyForward * 0.06f;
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

            SetPresentLook(true);
            transform.SetPositionAndRotation(
                customer.transform.TransformPoint(carryOffset + new Vector3(0f, 0.04f, -0.06f)),
                customer.transform.rotation);
        }
    }
}
