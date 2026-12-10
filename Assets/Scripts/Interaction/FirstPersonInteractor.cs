using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadLetter.Interaction
{
    public sealed class FirstPersonInteractor : MonoBehaviour
    {
        private const int RaycastBufferSize = 32;

        [SerializeField] private Camera playerCamera;
        [SerializeField, Min(0.1f)] private float interactionDistance = 3f;
        [SerializeField] private LayerMask interactionLayers = Physics.DefaultRaycastLayers;
        [Tooltip("창구 너머 손님·손님이 든 물품처럼 멀리서도 고를 수 있는 대상의 최대 거리")]
        [SerializeField, Min(0.1f)] private float longReachDistance = 5.5f;
        [Tooltip("작은 물체를 조금 빗맞혀도 잡히도록 하는 보정 반경")]
        [SerializeField, Min(0f)] private float aimAssistRadius = 0.12f;
        [Tooltip("손님 쪽을 대충 바라봐도 고를 수 있는 각도(도)")]
        [SerializeField, Range(0f, 30f)] private float longReachAssistAngle = 12f;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        [SerializeField] private bool debugRaycast;
        private Collider lastLoggedCollider;
#endif

        private IInteractable currentInteractable;
        private string currentPrompt = string.Empty;
        private readonly RaycastHit[] raycastHits = new RaycastHit[RaycastBufferSize];
        private readonly RaycastHit[] sphereHits = new RaycastHit[RaycastBufferSize];
        private readonly RaycastHit[] lineHits = new RaycastHit[RaycastBufferSize];
        private float firstBlockDistance = float.PositiveInfinity;
        private ILongReachInteractable[] longReachCandidates;
        private float nextCandidateRefresh;

        public bool HasInteractionTarget => currentInteractable != null;
        public string CurrentPrompt => currentPrompt;

        public float InteractionDistance
        {
            get => interactionDistance;
            set => interactionDistance = Mathf.Max(0.1f, value);
        }

        private float LongReach => Mathf.Max(interactionDistance, longReachDistance);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public void DebugRefreshTarget()
        {
            FindInteractable(true);
        }
#endif

        private void Update()
        {
            Mouse mouse = Mouse.current;
            bool cursorLocked = Cursor.lockState == CursorLockMode.Locked;

            FindInteractable(cursorLocked);

            bool rightClicked = mouse != null && mouse.rightButton.wasPressedThisFrame;
            if (InteractionBlocked) { ClearTarget(); return; }   // 대화 중
            if (currentInteractable != null && rightClicked)
                currentInteractable.Interact(gameObject);
        }

        private void OnEnable()
        {
            InteractionBlocked = false;
        }

        private void OnDisable()
        {
            ClearTarget();
        }

        /// <summary>대화 중처럼 다른 물체와 상호작용하면 안 될 때 true</summary>
        public static bool InteractionBlocked;

        private void FindInteractable(bool cursorLocked)
        {
            ClearTarget();

            if (!cursorLocked || playerCamera == null)
                return;

            Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
            if (RayPick(ray))
                return;
            // 정확히 조준하지 않아도: 작은 박스·물품은 살짝 빗맞혀도 잡히게
            if (SpherePick(ray))
                return;
            // 창구 자리에서 손님(또는 손님이 내민 물품) 쪽을 바라보면 고르게
            LongReachAssistPick(ray);
        }

        // ── 1) 정확한 레이 ──
        private bool RayPick(Ray ray)
        {
            firstBlockDistance = float.PositiveInfinity;
            int hitCount = Physics.RaycastNonAlloc(ray, raycastHits, LongReach, interactionLayers, QueryTriggerInteraction.Ignore);
            if (hitCount == 0)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                DrawDebugRay(ray, LongReach, false);
                LogDebugHit(null, null, 0f);
#endif
                return false;
            }

            SortHitsByDistance(raycastHits, hitCount);
            firstBlockDistance = raycastHits[0].distance;
            IInteractionRaycastPassthrough passthroughBlocker = null;
            for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
            {
                RaycastHit hit = raycastHits[hitIndex];
                // (v142) 가구를 감싼 보이지 않는 '몸 막이' 상자(이름 'Collider - ...', 보이는 모델 없음)는 상호작용 광선이 그냥 통과
                //  (창구 책상의 막이 상자가 모니터 아래쪽을 가려서 모니터 윗부분만 상호작용되던 문제)
                if (IsInvisibleBlocker(hit.collider))
                    continue;
                MonoBehaviour[] behaviours = hit.collider.GetComponentsInParent<MonoBehaviour>();
                IInteractionRaycastPassthrough hitPassthrough = null;
                foreach (MonoBehaviour behaviour in behaviours)
                {
                    if (behaviour is IInteractionRaycastPassthrough passthrough)
                        hitPassthrough = passthrough;

                    if (behaviour is not IInteractable interactable)
                        continue;
                    if (hit.distance > interactionDistance && !AllowsLongReach(behaviour))
                        continue;
                    if (behaviour is IConditionalInteractable conditional && !conditional.CanInteract(gameObject))
                        continue;
                    if (passthroughBlocker != null &&
                        !passthroughBlocker.AllowsInteractionRaycastPassthrough(behaviour))
                    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                        DrawDebugRay(ray, hit.distance, false);
                        LogDebugHit(hit.collider, null, hit.distance);
#endif
                        return false;
                    }

                    // (v135) 넓힌 판정 상자(모니터·컨베이어 전체)는 그 안에 있는 진짜 상호작용 물체(박스 등)를 가리지 않게
                    if (InteractionReachProxy.IsProxy(behaviour) && TryPickInsideProxy(hitIndex, hitCount, hit.collider))
                        return true;
                    SetTarget(interactable, behaviour);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    DrawDebugRay(ray, hit.distance, true);
                    LogDebugHit(hit.collider, behaviour, hit.distance);
#endif
                    return true;
                }

                if (hitPassthrough != null && passthroughBlocker == null)
                {
                    passthroughBlocker = hitPassthrough;
                    continue;
                }

                // 책상·모니터 너머의 손님처럼, 바로 뒤(2.5m 안)에 있는 '가려져도 되는' 상대는 그대로 고른다
                if (TryPickBehindObstacle(hitIndex, hitCount, hit.distance))
                    return true;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
                DrawDebugRay(ray, hit.distance, false);
                LogDebugHit(hit.collider, null, hit.distance);
#endif
                return false;
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            DrawDebugRay(ray, LongReach, false);
            LogDebugHit(null, null, 0f);
#endif
            return false;
        }

        private static bool IsInvisibleBlocker(Collider c)
        {
            if (c == null || !c.name.StartsWith("Collider - ")) return false;
            return !c.TryGetComponent(out Renderer r) || !r.enabled;
        }

        private bool TryPickInsideProxy(int proxyIndex, int hitCount, Collider proxyBox)
        {
            for (int i = proxyIndex + 1; i < hitCount; i++)
            {
                RaycastHit h = raycastHits[i];
                if (h.distance > interactionDistance) break;
                if (!proxyBox.bounds.Contains(h.point)) break;   // 상자 밖이면 끝
                foreach (MonoBehaviour behaviour in h.collider.GetComponentsInParent<MonoBehaviour>())
                {
                    if (behaviour is not IInteractable interactable) continue;
                    if (InteractionReachProxy.IsProxy(behaviour)) continue;
                    if (behaviour is IConditionalInteractable conditional && !conditional.CanInteract(gameObject)) continue;
                    SetTarget(interactable, behaviour);
                    return true;
                }
            }
            return false;
        }

        private bool TryPickBehindObstacle(int blockerIndex, int hitCount, float blockerDistance)
        {
            for (int i = blockerIndex + 1; i < hitCount; i++)
            {
                RaycastHit h = raycastHits[i];
                if (h.distance - blockerDistance > 2.5f) break;
                // 보이는 모델 안쪽에 묻힌 상호작용 상자(모니터 등)는 바로 뒤(35cm 안)면 그대로 고름
                bool embedded = h.distance - blockerDistance <= 0.35f && h.distance <= interactionDistance;
                foreach (MonoBehaviour behaviour in h.collider.GetComponentsInParent<MonoBehaviour>())
                {
                    if (behaviour is not IInteractable interactable) continue;
                    if (!embedded && behaviour is not IInteractableThroughObstacles && !AllowsLongReach(behaviour)) continue;
                    if (behaviour is IConditionalInteractable conditional && !conditional.CanInteract(gameObject)) continue;
                    SetTarget(interactable, behaviour);
                    return true;
                }
            }
            return false;
        }

        // ── 2) 살짝 빗맞힌 작은 물체 ──
        private bool SpherePick(Ray ray)
        {
            if (aimAssistRadius <= 0f)
                return false;

            int count = Physics.SphereCastNonAlloc(ray, aimAssistRadius, sphereHits, interactionDistance,
                interactionLayers, QueryTriggerInteraction.Ignore);
            if (count == 0)
                return false;
            SortHitsByDistance(sphereHits, count);

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = sphereHits[i];
                if (hit.distance <= 0f) continue;                       // 시작부터 겹친 것(내 몸 등)
                if (hit.distance > firstBlockDistance + 0.25f) break;  // 정확한 레이가 막힌 곳보다 한참 뒤는 안 됨
                foreach (MonoBehaviour behaviour in hit.collider.GetComponentsInParent<MonoBehaviour>())
                {
                    if (behaviour is not IInteractable interactable) continue;
                    if (behaviour is IConditionalInteractable conditional && !conditional.CanInteract(gameObject)) continue;
                    SetTarget(interactable, behaviour);
                    return true;
                }
            }
            return false;
        }

        // ── 3) 창구 너머 손님 / 손님이 내민 물품: 그쪽을 대충 바라보면 고름 ──
        private bool LongReachAssistPick(Ray ray)
        {
            if (longReachAssistAngle <= 0f)
                return false;

            if (longReachCandidates == null || Time.unscaledTime >= nextCandidateRefresh)
            {
                MonoBehaviour[] all = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                var list = new System.Collections.Generic.List<ILongReachInteractable>();
                foreach (MonoBehaviour b in all)
                    if (b is ILongReachInteractable lr) list.Add(lr);
                longReachCandidates = list.ToArray();
                nextCandidateRefresh = Time.unscaledTime + 1f;
            }

            float bestScore = float.PositiveInfinity;
            MonoBehaviour best = null;
            foreach (ILongReachInteractable candidate in longReachCandidates)
            {
                if (candidate is not MonoBehaviour behaviour || behaviour == null || !behaviour.isActiveAndEnabled) continue;
                if (!candidate.AllowsLongReach) continue;
                if (behaviour is not IInteractable) continue;
                if (behaviour is IConditionalInteractable conditional && !conditional.CanInteract(gameObject)) continue;

                Vector3 aim = candidate.AimPoint;
                Vector3 to = aim - ray.origin;
                float distance = to.magnitude;
                if (distance < 0.05f || distance > LongReach) continue;
                float angle = Vector3.Angle(ray.direction, to);
                // 가까이 있는 큰 대상은 각도를 조금 더 넉넉히
                float allowed = Mathf.Max(longReachAssistAngle, Mathf.Rad2Deg * Mathf.Atan2(candidate.AimRadius, distance));
                if (angle > allowed) continue;
                if (BlockedByWall(ray.origin, aim, distance, behaviour)) continue;

                float score = angle / allowed + distance * 0.02f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = behaviour;
                }
            }

            if (best == null)
                return false;
            SetTarget((IInteractable)best, best);
            return true;
        }

        // 벽(이름에 Wall이 들어간 큰 구조물)·문이 사이에 있으면 다른 방으로 보고 고르지 않음
        private bool BlockedByWall(Vector3 from, Vector3 to, float distance, MonoBehaviour target)
        {
            int count = Physics.RaycastNonAlloc(new Ray(from, (to - from) / distance), lineHits, distance,
                interactionLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider c = lineHits[i].collider;
                if (c == null || c.transform.IsChildOf(target.transform)) continue;
                string n = c.gameObject.name;
                if (n.IndexOf("Wall", System.StringComparison.OrdinalIgnoreCase) >= 0 &&
                    n.IndexOf("Glass", System.StringComparison.OrdinalIgnoreCase) < 0)
                    return true;
                if (c.GetComponentInParent<HingedDoor>() != null)
                    return true;
            }
            return false;
        }

        private static bool AllowsLongReach(MonoBehaviour behaviour)
        {
            return behaviour is IInteractableThroughObstacles ||
                   behaviour is ILongReachInteractable lr && lr.AllowsLongReach;
        }

        private void SetTarget(IInteractable interactable, MonoBehaviour behaviour)
        {
            currentInteractable = interactable;
            currentPrompt = behaviour is IInteractionPromptProvider promptProvider
                ? promptProvider.GetInteractionPrompt(gameObject)
                : "상호작용";
        }

        private static void SortHitsByDistance(RaycastHit[] hits, int count)
        {
            for (int index = 1; index < count; index++)
            {
                RaycastHit current = hits[index];
                int insertionIndex = index - 1;
                while (insertionIndex >= 0 && hits[insertionIndex].distance > current.distance)
                {
                    hits[insertionIndex + 1] = hits[insertionIndex];
                    insertionIndex--;
                }

                hits[insertionIndex + 1] = current;
            }
        }

        private void ClearTarget()
        {
            currentInteractable = null;
            currentPrompt = string.Empty;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private void DrawDebugRay(Ray ray, float distance, bool interactable)
        {
            if (debugRaycast)
                Debug.DrawRay(ray.origin, ray.direction * distance, interactable ? Color.green : Color.yellow);
        }

        private void LogDebugHit(Collider hitCollider, MonoBehaviour interactable, float distance)
        {
            if (!debugRaycast || hitCollider == lastLoggedCollider)
                return;

            lastLoggedCollider = hitCollider;
            if (hitCollider == null)
            {
                Debug.Log($"[Interaction Raycast] No hit within {LongReach:F2}m. LayerMask={interactionLayers.value}", this);
                return;
            }

            string interactableName = interactable != null ? interactable.gameObject.name : "None";
            string interactableType = interactable != null ? interactable.GetType().Name : "None";
            Debug.Log(
                $"[Interaction Raycast] Collider={hitCollider.name}, Position={hitCollider.transform.position}, " +
                $"Interactable={interactableName} ({interactableType}), Distance={distance:F2}m, " +
                $"LayerMask={interactionLayers.value}",
                hitCollider);
        }
#endif
    }
}
