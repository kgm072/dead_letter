using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DeadLetter.Mail
{
    public sealed class DayCycleManager : MonoBehaviour
    {
        private readonly struct CustomerDefinition
        {
            public CustomerDefinition(string id, string displayName, LetterStamp requiredStamps)
            {
                Id = id;
                DisplayName = displayName;
                RequiredStamps = requiredStamps;
            }

            public string Id { get; }
            public string DisplayName { get; }
            public LetterStamp RequiredStamps { get; }
        }

        [SerializeField] private LetterTaskState taskState;
        [SerializeField] private TestCustomerNPC customer;
        [SerializeField, Min(0f)] private float nextCustomerDelay = 2f;

        private readonly List<CustomerDefinition> dayOneOrder = new();
        private readonly List<Day2RequestRuntimeState> dayTwoRequests = new();
        private readonly List<Day2RequestRuntimeState> dayTwoOrder = new();
        private readonly List<Day2RequestRuntimeState> dayThreeRequests = new();
        private readonly List<Day2RequestRuntimeState> dayThreeOrder = new();
        private readonly Dictionary<string, string> claimedWorldItemOwners = new();
        private readonly Dictionary<string, string> claimedBoxOwners = new();
        private readonly HashSet<string> verifiedDayOneCustomers = new();
        private readonly HashSet<string> verifiedDayTwoRequests = new();
        private int nextCustomerIndex;
        private bool transitionInProgress;
        private bool customerActive;
        private Day2RequestRuntimeState currentPackageRequest;
        private string currentLetterId = string.Empty;
        private string currentCustomerId = string.Empty;
        private string currentCustomerDisplayName = string.Empty;
        private string identityCheckCustomerId = string.Empty;
        private string identityLookedUpCustomerId = string.Empty;
        private bool identityInformationMatches;

        public IReadOnlyList<Day2RequestRuntimeState> DayTwoRequests => dayTwoRequests;
        public IReadOnlyList<Day2RequestRuntimeState> DayTwoOrder => dayTwoOrder;
        public IReadOnlyList<Day2RequestRuntimeState> DayThreeRequests => dayThreeRequests;
        public IReadOnlyList<Day2RequestRuntimeState> DayThreeOrder => dayThreeOrder;
        public Day2RequestRuntimeState CurrentPackageRequest => currentPackageRequest;
        public Day2RequestRuntimeState CurrentDayTwoRequest => IsDayTwoActive ? currentPackageRequest : null;
        public Day2RequestRuntimeState CurrentDayThreeRequest => IsDayThreeActive ? currentPackageRequest : null;
        public string CurrentLetterId => currentLetterId;
        public string CurrentCustomerId => currentCustomerId;
        public string CurrentCustomerDisplayName => currentCustomerDisplayName;
        public bool IsDayTwoActive => taskState != null && taskState.CurrentDay == 2;
        public bool IsDayThreeActive => taskState != null && taskState.CurrentDay == 3;
        public bool IsPackageDayActive => IsDayTwoActive || IsDayThreeActive;
        public bool IsDayThreeComplete => IsDayThreeActive && taskState.RequiredDayComplete;
        public bool AllCustomersDeparted => !customerActive && string.IsNullOrEmpty(currentCustomerId);
        public bool WaitingForNextCustomer => IsPackageDayActive && !customerActive &&
                                              taskState != null && !taskState.RequiredDayComplete;
        public bool CanUseDayOneIdentityMonitor => taskState != null && taskState.CurrentDay == 1 &&
                                                   customerActive && !string.IsNullOrEmpty(currentCustomerId) &&
                                                   string.Equals(identityCheckCustomerId, currentCustomerId,
                                                       System.StringComparison.Ordinal);
        public bool CurrentDayOneIdentityVerified => CanUseDayOneIdentityMonitor &&
                                                     verifiedDayOneCustomers.Contains(currentCustomerId);
        public bool CurrentDayOneIdentityRequired => CanUseDayOneIdentityMonitor &&
                                                     !CurrentDayOneIdentityVerified;
        public bool CurrentDayOneIdentityLookedUp => CanUseDayOneIdentityMonitor &&
            string.Equals(identityLookedUpCustomerId, currentCustomerId, System.StringComparison.Ordinal);
        public bool CurrentDayOneIdentityMatches => CurrentDayOneIdentityLookedUp && identityInformationMatches;
        public bool CanUseCurrentIdentityMonitor => CanUseDayOneIdentityMonitor || CanUseDayTwoIdentityMonitor || CanUseDayThreeIdentityMonitor;
        public bool CanUseDayThreeIdentityMonitor => IsDayThreeActive && customerActive && currentPackageRequest != null &&
            string.Equals(identityCheckCustomerId, currentCustomerId, System.StringComparison.Ordinal);
        public bool CurrentDayThreeIdentityVerified => CanUseDayThreeIdentityMonitor &&
            verifiedDayTwoRequests.Contains(currentPackageRequest.Definition.RequestId);
        public bool CanUseDayTwoIdentityMonitor => IsDayTwoActive && customerActive && currentPackageRequest != null &&
            string.Equals(identityCheckCustomerId, currentCustomerId, System.StringComparison.Ordinal);
        public bool CurrentIdentityVerified => CurrentDayOneIdentityVerified || CurrentDayTwoIdentityVerified || CurrentDayThreeIdentityVerified;
        public bool CurrentIdentityRequired => CanUseCurrentIdentityMonitor && !CurrentIdentityVerified;
        public bool CurrentIdentityLookedUp => CanUseCurrentIdentityMonitor &&
            string.Equals(identityLookedUpCustomerId, currentCustomerId, System.StringComparison.Ordinal);
        public bool CurrentIdentityMatches => CurrentIdentityLookedUp && identityInformationMatches;
        public bool CurrentDayTwoIdentityVerified => CanUseDayTwoIdentityMonitor &&
            verifiedDayTwoRequests.Contains(currentPackageRequest.Definition.RequestId);

        public event System.Action DayTwoStateChanged;
        public event System.Action DayThreeStateChanged;
        public event System.Action PackageStateChanged;
        public event System.Action<string> ActionFeedback;

        public bool IsDayOneIdentityVerified(string customerId)
        {
            return !string.IsNullOrWhiteSpace(customerId) && verifiedDayOneCustomers.Contains(customerId);
        }

        public bool CanAcceptDayOneLetter(string customerId)
        {
            return taskState == null || taskState.CurrentDay != 1 ||
                   (string.Equals(currentCustomerId, customerId, System.StringComparison.Ordinal) &&
                    IsDayOneIdentityVerified(customerId));
        }

        public bool CanAcceptCurrentLetter(string customerId)
        {
            // 2·3일차: 모니터 신원 확인(접수 승인) 후에만 편지·민원을 받음
            if (IsPackageDayActive)
                return (CurrentDayTwoIdentityVerified || CurrentDayThreeIdentityVerified) &&
                       string.Equals(currentCustomerId, customerId, System.StringComparison.Ordinal);
            return CanAcceptDayOneLetter(customerId);
        }

        public bool LookUpCurrentIdentity(out string message)
        {
            if (IsPackageDayActive)
            {
                identityLookedUpCustomerId = string.Empty;
                identityInformationMatches = false;
                if (!CanUseDayTwoIdentityMonitor && !CanUseDayThreeIdentityMonitor)
                {
                    message = "조회할 민원인이 없습니다.";
                    return false;
                }

                Day2RequestDefinition actual = currentPackageRequest.Definition;
                var catalog = IsDayThreeActive ? Day3RequestCatalog.CreateDefinitions() : Day2RequestCatalog.CreateDefinitions();
                Day2RequestDefinition registered = catalog.FirstOrDefault(candidate =>
                    string.Equals(candidate.RequestId, actual.RequestId, System.StringComparison.Ordinal));
                // (표시 이름은 대사 화자 이름과 다를 수 있어 비교하지 않음 — 민원인 ID 로 확인)
                if (registered == null || actual.Day != taskState.CurrentDay ||
                    !string.Equals(actual.CustomerId, currentCustomerId, System.StringComparison.Ordinal) ||
                    !string.Equals(registered.CustomerId, actual.CustomerId, System.StringComparison.Ordinal) ||
                    registered.RequestType != actual.RequestType ||
                    !registered.RequestedItems.SequenceEqual(actual.RequestedItems) ||
                    registered.RequiredPictograms != actual.RequiredPictograms ||
                    (taskState.HasLetter && (!string.Equals(taskState.CustomerId, currentCustomerId, System.StringComparison.Ordinal) ||
                                             !string.Equals(taskState.LetterId, currentLetterId, System.StringComparison.Ordinal))))
                {
                    message = "현재 민원과 등록된 업무·물품 정보가 일치하지 않습니다.";
                    NotifyPackageStateChanged();
                    return false;
                }

                identityLookedUpCustomerId = currentCustomerId;
                identityInformationMatches = true;
                message = "정보 일치";
                NotifyPackageStateChanged();
                return true;
            }
            return LookUpCurrentDayOneIdentity(out message);
        }

        public bool ConfirmCurrentIdentity()
        {
            if (IsPackageDayActive)
            {
                if (!CurrentIdentityMatches || currentPackageRequest == null)
                    return false;
                if (CurrentDayTwoIdentityVerified || CurrentDayThreeIdentityVerified)
                    return true;
                verifiedDayTwoRequests.Add(currentPackageRequest.Definition.RequestId);
                NotifyPackageStateChanged();
                return Succeed("접수 승인 완료");
            }
            return ConfirmCurrentDayOneIdentity();
        }

        /// <summary>2·3일차(택배 업무일) 민원인 신원 확인 요청</summary>
        public void NotifyPackageIdentityCheckRequested(string customerId)
        {
            if (!IsPackageDayActive || !customerActive || currentPackageRequest == null ||
                !string.Equals(currentCustomerId, customerId, System.StringComparison.Ordinal))
                return;
            identityCheckCustomerId = customerId;
            NotifyPackageStateChanged();
        }

        public void NotifyDayTwoIdentityCheckRequested(string customerId)
        {
            if (!IsDayTwoActive || !customerActive || currentPackageRequest == null ||
                !string.Equals(currentCustomerId, customerId, System.StringComparison.Ordinal))
                return;
            identityCheckCustomerId = customerId;
            NotifyPackageStateChanged();
        }

        public bool LookUpCurrentDayOneIdentity(out string message)
        {
            identityLookedUpCustomerId = string.Empty;
            identityInformationMatches = false;
            if (!CanUseDayOneIdentityMonitor)
            {
                message = "조회할 민원인이 없습니다.";
                return false;
            }

            CustomerDefinition definition = dayOneOrder.FirstOrDefault(entry =>
                string.Equals(entry.Id, currentCustomerId, System.StringComparison.Ordinal));
            if (string.IsNullOrEmpty(definition.Id) ||
                !string.Equals(definition.DisplayName, currentCustomerDisplayName, System.StringComparison.Ordinal) ||
                (taskState.HasLetter && !string.Equals(taskState.CustomerId, currentCustomerId, System.StringComparison.Ordinal)))
            {
                message = "현재 민원과 등록 정보가 일치하지 않습니다.";
                return false;
            }

            identityLookedUpCustomerId = currentCustomerId;
            identityInformationMatches = true;
            message = "정보 일치";
            NotifyPackageStateChanged();
            return true;
        }

        public void NotifyDayOneIdentityCheckRequested(string customerId)
        {
            if (taskState == null || taskState.CurrentDay != 1 || !customerActive ||
                !string.Equals(currentCustomerId, customerId, System.StringComparison.Ordinal))
                return;

            identityCheckCustomerId = customerId;
            NotifyPackageStateChanged();
        }

        public bool ConfirmCurrentDayOneIdentity()
        {
            if (!CurrentDayOneIdentityMatches)
                return false;
            if (CurrentDayOneIdentityVerified)
                return true;

            verifiedDayOneCustomers.Add(currentCustomerId);
            NotifyPackageStateChanged();
            return Succeed("신원 확인 완료");
        }

        public string GetCurrentOrderSummary()
        {
            if (taskState == null)
                return string.Empty;
            return taskState.CurrentDay switch
            {
                2 => string.Join(" → ", dayTwoOrder.Select(request => request.Definition.CustomerDisplayName)),
                3 => string.Join(" → ", dayThreeOrder.Select(request => request.Definition.CustomerDisplayName)),
                _ => string.Join(" → ", dayOneOrder.Select(request => request.DisplayName))
            };
        }

        /// <summary>오늘 민원 목록 (업무 목록 HUD용): 이름, 완료 여부, 지금 처리 중인지, 이미 왔는지</summary>
        public List<(string label, bool done, bool current, bool appeared)> GetTodayRequestList()
        {
            var list = new List<(string, bool, bool, bool)>();
            if (taskState == null)
                return list;
            if (IsPackageDayActive)
            {
                foreach (Day2RequestRuntimeState request in GetCurrentPackageOrder())
                {
                    bool current = ReferenceEquals(request, currentPackageRequest);
                    string kind = request.Definition.RequestType == MailRequestType.Dispatch ? "발송" : "수령";
                    list.Add(($"{request.Definition.CustomerDisplayName} {kind}", request.Completed, current,
                        request.HasAppeared || request.Completed || current));
                }
                return list;
            }

            for (int i = 0; i < dayOneOrder.Count; i++)
            {
                bool current = string.Equals(dayOneOrder[i].Id, currentCustomerId, System.StringComparison.Ordinal);
                bool appeared = i < nextCustomerIndex;
                list.Add(($"{dayOneOrder[i].DisplayName} 편지", appeared && !current, current, appeared));
            }
            return list;
        }

        public bool IsRequestPartOfCurrentDay(string requestId)
        {
            if (string.IsNullOrWhiteSpace(requestId))
                return false;
            return GetCurrentPackageRequests().Any(request =>
                string.Equals(request.Definition.RequestId, requestId, System.StringComparison.Ordinal));
        }

        public bool ShouldPresentWorldItem(string requestId, Day2ItemSource source)
        {
            if (!IsPackageDayActive || string.IsNullOrWhiteSpace(requestId))
                return false;

            Day2RequestRuntimeState request = GetCurrentPackageRequests().FirstOrDefault(candidate =>
                string.Equals(candidate.Definition.RequestId, requestId, System.StringComparison.Ordinal));
            if (request == null)
                return false;

            if (source == Day2ItemSource.Counter)
                return ReferenceEquals(request, currentPackageRequest);

            return !request.Definition.RequiresRelatedRequestCompletionForItems ||
                   IsRelatedRequestComplete(request.Definition.RelatedRequestId);
        }

        private void Awake()
        {
            if (taskState != null)
                taskState.Changed += HandleTaskStateChanged;
        }

        private void OnDestroy()
        {
            if (taskState != null)
                taskState.Changed -= HandleTaskStateChanged;
        }

        private void Start()
        {
            PrepareDay();
        }

        public void NotifyCustomerDeparted()
        {
            if (!customerActive || taskState == null || !taskState.LetterMailed)
                return;

            if (IsPackageDayActive && (currentPackageRequest == null || !currentPackageRequest.Completed))
                return;

            customerActive = false;
            if (!taskState.CompleteCurrentRequest())
                return;
            currentPackageRequest = null;
            currentLetterId = string.Empty;
            currentCustomerId = string.Empty;
            currentCustomerDisplayName = string.Empty;
            if (!taskState.RequiredDayComplete)
                StartCoroutine(BeginNextCustomerAfterDelay());
        }

        public void NotifyRequestAccepted(string letterId)
        {
            if (taskState == null || !IsPackageDayActive || currentPackageRequest == null ||
                !string.Equals(currentLetterId, letterId, System.StringComparison.Ordinal))
                return;
            currentPackageRequest.AcceptRequest();
            HandleTaskStateChanged();
            NotifyPackageStateChanged();
        }

        public bool IsWorldItemClaimed(string instanceId)
        {
            return !string.IsNullOrWhiteSpace(instanceId) && claimedWorldItemOwners.ContainsKey(instanceId);
        }

        public bool IsBoxClaimed(string boxId)
        {
            return !string.IsNullOrWhiteSpace(boxId) && claimedBoxOwners.ContainsKey(boxId);
        }

        public bool CanAcquireCurrentItem(
            string instanceId,
            string requestId,
            Day2ItemType item,
            Day2ItemSource source,
            out string reason)
        {
            if (!TryGetAcceptedCurrentRequest(requestId, out Day2RequestRuntimeState request, out reason))
                return false;
            if (!request.Definition.ItemRequirementsConfirmed)
            {
                reason = "현재 민원의 물품 기획이 아직 확정되지 않았습니다.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(instanceId))
            {
                reason = "물품 식별값이 없습니다.";
                return false;
            }
            if (claimedWorldItemOwners.ContainsKey(instanceId))
            {
                reason = "이미 사용한 물품입니다.";
                return false;
            }
            Day2ItemSource requiredSource = request.Definition.RequestType == MailRequestType.Dispatch
                ? Day2ItemSource.Counter
                : Day2ItemSource.Storage;
            if (source != requiredSource)
            {
                reason = requiredSource == Day2ItemSource.Counter
                    ? "발송 물품은 창구에서 받아야 합니다."
                    : "수령 물품은 창고에서 확보해야 합니다.";
                return false;
            }
            if (!request.Definition.RequestedItems.Contains(item))
            {
                reason = "현재 민원의 요청 물품이 아닙니다.";
                return false;
            }
            if (request.SecuredItems.Contains(item))
            {
                reason = "이미 확보한 물품입니다.";
                return false;
            }
            if (request.Definition.RequiresRelatedRequestCompletionForItems &&
                !IsRelatedRequestComplete(request.Definition.RelatedRequestId))
            {
                reason = "연계된 선행 민원이 아직 완료되지 않았습니다.";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        public bool TryAcquireCurrentItem(string instanceId, string requestId, Day2ItemType item, Day2ItemSource source)
        {
            if (!CanAcquireCurrentItem(instanceId, requestId, item, source, out string reason))
                return Fail(reason);

            if (!currentPackageRequest.SecureItem(item, instanceId))
                return Fail("물품 상태를 기록하지 못했습니다.");

            claimedWorldItemOwners.Add(instanceId, currentPackageRequest.Definition.RequestId);
            NotifyPackageStateChanged();
            return Succeed($"{Day2Labels.GetItemLabel(item)} 확보 완료");
        }

        /// <summary>손님이 내민 물품 여러 개를 한 번에 확보 (알림은 한 번만)</summary>
        public bool TryAcquireCustomerItemsTogether(IReadOnlyList<Day2WorldItem> items)
        {
            if (items == null || items.Count == 0)
                return false;
            var labels = new List<string>();
            string firstReason = null;
            foreach (Day2WorldItem item in items)
            {
                if (item == null)
                    continue;
                if (!CanAcquireCurrentItem(item.InstanceId, item.RequestId, item.ItemType, item.Source, out string reason))
                {
                    firstReason ??= reason;
                    continue;
                }
                if (!currentPackageRequest.SecureItem(item.ItemType, item.InstanceId))
                    continue;
                claimedWorldItemOwners.Add(item.InstanceId, currentPackageRequest.Definition.RequestId);
                labels.Add(Day2Labels.GetItemLabel(item.ItemType));
            }

            if (labels.Count == 0)
                return Fail(firstReason ?? "물품을 받지 못했습니다.");
            NotifyPackageStateChanged();
            return Succeed($"{string.Join(" · ", labels)} 확보 완료");
        }

        public bool CanAcquireEmptyBox(string boxId, out string reason)
        {
            if (!TryGetAcceptedCurrentRequest(string.Empty, out Day2RequestRuntimeState request, out reason, false))
                return false;
            if (string.IsNullOrWhiteSpace(boxId))
            {
                reason = "박스 식별값이 없습니다.";
                return false;
            }
            if (claimedBoxOwners.ContainsKey(boxId))
            {
                reason = "이미 사용한 박스입니다.";
                return false;
            }
            if (request.EmptyBoxSecured)
            {
                reason = "현재 민원에 이미 빈 박스를 연결했습니다.";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        public bool TryAcquireEmptyBox(string boxId)
        {
            if (!CanAcquireEmptyBox(boxId, out string reason))
                return Fail(reason);
            if (!currentPackageRequest.SecureEmptyBox(boxId))
                return Fail("빈 박스 상태를 기록하지 못했습니다.");

            claimedBoxOwners.Add(boxId, currentPackageRequest.Definition.RequestId);
            NotifyPackageStateChanged();
            return Succeed("빈 박스 확보 완료");
        }

        public bool CanPackCurrentRequest(out string reason)
        {
            if (!TryGetAcceptedCurrentRequest(string.Empty, out Day2RequestRuntimeState request, out reason, false))
                return false;
            if (!request.Definition.ItemRequirementsConfirmed)
            {
                reason = "현재 민원의 수령 물품이 아직 확정되지 않았습니다.";
                return false;
            }
            if (!request.ItemsSecured)
            {
                reason = "요청 물품을 모두 확보해야 합니다.";
                return false;
            }
            if (!request.EmptyBoxSecured)
            {
                reason = "창고에서 빈 박스를 확보해야 합니다.";
                return false;
            }
            if (request.Packed)
            {
                reason = "이미 포장한 민원입니다.";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        public bool TryPackCurrentRequest()
        {
            if (!CanPackCurrentRequest(out string reason))
                return Fail(reason);
            if (!currentPackageRequest.TryPack())
                return Fail("포장 상태를 기록하지 못했습니다.");

            NotifyPackageStateChanged();
            return Succeed(currentPackageRequest.Definition.RequestType == MailRequestType.Dispatch
                ? "포장 완료 — [발송 박스] 도장·편지 처리 후 컨베이어 벨트로 보내세요."
                : "포장 완료 — [수령 박스] 컨베이어 X. 도장·편지 처리 후 창구 민원인에게 직접 전달하세요.");
        }

        public bool CanApplyBoxPictogram(LetterStamp pictogram, out string reason)
        {
            if (!TryGetAcceptedCurrentRequest(string.Empty, out Day2RequestRuntimeState request, out reason, false))
                return false;
            if (!request.Packed)
            {
                reason = "먼저 물품을 포장해야 합니다.";
                return false;
            }
            if (request.ConveyorDispatched || request.DeliveredToCustomer || request.Completed)
            {
                reason = "이미 인계된 박스에는 날인할 수 없습니다.";
                return false;
            }
            int value = (int)pictogram;
            if (value <= 0 || (value & (value - 1)) != 0)
            {
                reason = "박스 도장은 한 종류씩 선택해야 합니다.";
                return false;
            }
            if ((request.AppliedBoxPictograms & pictogram) == pictogram)
            {
                reason = "이미 찍은 박스 도장입니다.";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        public bool TryApplyBoxPictogram(LetterStamp pictogram)
        {
            if (!CanApplyBoxPictogram(pictogram, out string reason))
                return Fail(reason);
            if (!currentPackageRequest.ApplyBoxPictogram(pictogram))
                return Fail("박스 도장 상태를 기록하지 못했습니다.");

            NotifyPackageStateChanged();
            return Succeed($"박스에 {Day2Labels.GetStampLabel(pictogram)} 도장을 찍었습니다.");
        }

        public bool CanToggleBoxPictogram(LetterStamp pictogram, out string reason)
        {
            int value = (int)pictogram;
            if (value <= 0 || (value & (value - 1)) != 0)
            {
                reason = "박스 도장은 한 종류씩 선택해야 합니다.";
                return false;
            }

            Day2RequestRuntimeState request = currentPackageRequest;
            if (request != null && (request.AppliedBoxPictograms & pictogram) == pictogram)
            {
                if (request.ConveyorDispatched || request.DeliveredToCustomer || request.Completed)
                {
                    reason = "이미 인계된 박스의 도장은 수정할 수 없습니다.";
                    return false;
                }
                reason = string.Empty;
                return request.Packed;
            }
            return CanApplyBoxPictogram(pictogram, out reason);
        }

        public bool TryToggleBoxPictogram(LetterStamp pictogram)
        {
            if (!CanToggleBoxPictogram(pictogram, out string reason))
                return Fail(reason);

            bool alreadyApplied = (currentPackageRequest.AppliedBoxPictograms & pictogram) == pictogram;
            bool changed = alreadyApplied
                ? currentPackageRequest.RemoveBoxPictogram(pictogram)
                : currentPackageRequest.ApplyBoxPictogram(pictogram);
            if (!changed)
                return Fail("박스 도장 상태를 변경하지 못했습니다.");

            NotifyPackageStateChanged();
            string label = Day2Labels.GetStampLabel(pictogram);
            return Succeed(alreadyApplied
                ? $"박스에서 {label} 도장을 제거했습니다."
                : $"박스에 {label} 도장을 찍었습니다.");
        }

        public bool CanDispatchCurrentPackage(out string reason)
        {
            if (!TryGetAcceptedCurrentRequest(string.Empty, out Day2RequestRuntimeState request, out reason, false))
                return false;
            if (request.Definition.RequestType != MailRequestType.Dispatch)
            {
                reason = "수령 민원은 컨베이어가 아니라 민원인에게 전달해야 합니다.";
                return false;
            }
            if (!request.Packed)
            {
                reason = "먼저 박스를 포장해야 합니다.";
                return false;
            }
            if (!request.HasOnlyRequiredBoxPictograms)
            {
                reason = "박스의 필수 픽토그램 도장을 확인하세요.";
                return false;
            }
            if (taskState == null || !taskState.LetterMailed || !request.LetterProcessingComplete)
            {
                reason = "편지 우표·도장을 마치고 우편함에 넣어야 합니다.";
                return false;
            }
            if (request.ConveyorDispatched)
            {
                reason = "이미 발송한 박스입니다.";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        public bool TryDispatchCurrentPackage()
        {
            if (!CanDispatchCurrentPackage(out string reason))
                return Fail(reason);
            if (!currentPackageRequest.TryRecordConveyorDispatch())
                return Fail("컨베이어 발송 상태를 기록하지 못했습니다.");

            NotifyPackageStateChanged();
            return Succeed("컨베이어 발송 완료 — 창구에서 민원인에게 알려 주세요.");
        }

        public bool CanFinishCurrentCustomer(string customerId, string letterId)
        {
            if (taskState == null || !taskState.LetterMailed)
                return false;
            if (!IsPackageDayActive)
                return true;
            if (!MatchesCurrentPackageRequest(customerId, letterId))
                return false;

            return currentPackageRequest.Definition.RequestType == MailRequestType.Dispatch
                ? currentPackageRequest.ConveyorDispatched && !currentPackageRequest.CompletionNoticeGiven
                : currentPackageRequest.Packed && currentPackageRequest.LetterProcessingComplete &&
                  currentPackageRequest.HasOnlyRequiredBoxPictograms && !currentPackageRequest.DeliveredToCustomer;
        }

        public bool TryFinishCurrentCustomer(string customerId, string letterId)
        {
            if (!CanFinishCurrentCustomer(customerId, letterId))
                return false;
            if (!IsPackageDayActive)
                return true;

            bool completed = currentPackageRequest.Definition.RequestType == MailRequestType.Dispatch
                ? currentPackageRequest.TryRecordCompletionNotice()
                : currentPackageRequest.TryDeliverTo(customerId);
            if (completed)
            {
                NotifyPackageStateChanged();
                Succeed(currentPackageRequest.Definition.RequestType == MailRequestType.Dispatch
                    ? "발송 완료 안내를 전달했습니다."
                    : "해당 민원인에게 포장 물품을 전달했습니다.");
            }
            return completed;
        }

        public bool TryAdvanceDay()
        {
            if (transitionInProgress || taskState == null || !taskState.RequiredDayComplete)
                return false;

            // DAY 3 completion is an explicit ending-entry point; this stage does not auto-run an ending.
            if (taskState.CurrentDay >= 3)
                return false;

            transitionInProgress = true;
            StopAllCoroutines();
            if (customer != null)
                customer.HideUntilNextCustomer();
            taskState.BeginNextDay();
            PrepareDay();
            transitionInProgress = false;
            return true;
        }

        private void PrepareDay()
        {
            StopAllCoroutines();
            dayOneOrder.Clear();
            dayTwoRequests.Clear();
            dayTwoOrder.Clear();
            dayThreeRequests.Clear();
            dayThreeOrder.Clear();
            claimedWorldItemOwners.Clear();
            claimedBoxOwners.Clear();
            verifiedDayOneCustomers.Clear();
            verifiedDayTwoRequests.Clear();
            identityCheckCustomerId = string.Empty;
            identityLookedUpCustomerId = string.Empty;
            identityInformationMatches = false;
            currentPackageRequest = null;
            currentLetterId = string.Empty;
            currentCustomerId = string.Empty;
            currentCustomerDisplayName = string.Empty;

            if (taskState != null)
            {
                if (taskState.CurrentDay == 3)
                    PrepareDayThree();
                else if (taskState.CurrentDay == 2)
                    PrepareDayTwo();
                else
                    PrepareDayOne();
            }

            nextCustomerIndex = 0;
            customerActive = false;
            StartCoroutine(BeginNextCustomerWhenPlayerAtCounter());
            NotifyPackageStateChanged();
        }

        private void PrepareDayOne()
        {
            dayOneOrder.Add(new CustomerDefinition("mascot", "인형탈", LetterStamp.Fire | LetterStamp.Shock));
            dayOneOrder.Add(new CustomerDefinition("drunk_driver", CustomerNames.DrunkDriver, LetterStamp.Shock | LetterStamp.Alcohol));
            dayOneOrder.Add(new CustomerDefinition("model_student", "모범생", LetterStamp.Medicine));
            dayOneOrder.Add(new CustomerDefinition("bad_construction", CustomerNames.BadConstruction, LetterStamp.Electricity | LetterStamp.Shock));
            dayOneOrder.Add(new CustomerDefinition("troublemaker", CustomerNames.Drowned, LetterStamp.Water));

            for (int index = dayOneOrder.Count - 1; index > 0; index--)
            {
                int swapIndex = Random.Range(0, index + 1);
                (dayOneOrder[index], dayOneOrder[swapIndex]) = (dayOneOrder[swapIndex], dayOneOrder[index]);
            }
        }

        private void PrepareDayTwo()
        {
            IReadOnlyList<Day2RequestDefinition> definitions = Day2RequestCatalog.CreateDefinitions();
            dayTwoRequests.AddRange(definitions.Select(definition => new Day2RequestRuntimeState(definition)));
            Dictionary<string, Day2RequestRuntimeState> requestsById = dayTwoRequests.ToDictionary(
                request => request.Definition.RequestId,
                request => request);
            int seed = Random.Range(0, int.MaxValue);
            foreach (Day2RequestDefinition definition in Day2RequestCatalog.CreateRandomOrder(seed))
                dayTwoOrder.Add(requestsById[definition.RequestId]);
        }

        private void PrepareDayThree()
        {
            IReadOnlyList<Day2RequestDefinition> definitions = Day3RequestCatalog.CreateDefinitions();
            dayThreeRequests.AddRange(definitions.Select(definition => new Day2RequestRuntimeState(definition)));
            Dictionary<string, Day2RequestRuntimeState> requestsById = dayThreeRequests.ToDictionary(
                request => request.Definition.RequestId,
                request => request);
            int seed = Random.Range(0, int.MaxValue);
            foreach (Day2RequestDefinition definition in Day3RequestCatalog.CreateRandomOrder(seed))
                dayThreeOrder.Add(requestsById[definition.RequestId]);
        }

        private IEnumerator BeginNextCustomerAfterDelay()
        {
            yield return new WaitForSeconds(nextCustomerDelay);
            yield return BeginNextCustomerWhenPlayerAtCounter();
        }

        /// <summary>
        /// 민원인은 플레이어가 창구에 도착한 뒤에 등장·접근한다
        /// (다음 일차로 이동하는 도중이나 다른 방에 있을 때 먼저 나타나 대화가 시작되지 않게).
        /// </summary>
        private IEnumerator BeginNextCustomerWhenPlayerAtCounter()
        {
            while (!PlayerAtCounter())
                yield return new WaitForSeconds(0.25f);
            yield return new WaitForSeconds(0.8f);
            BeginNextCustomer();
        }

        private Transform counterPoint;
        private bool counterPointSearched;

        private bool PlayerAtCounter()
        {
            if (!counterPointSearched)
            {
                counterPointSearched = true;
                foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (t.name == "Counter Waiting Point") { counterPoint = t; break; }
            }
            Camera cam = Camera.main;
            if (counterPoint == null || cam == null)
                return true;   // 찾을 수 없으면 예전처럼 바로
            Vector3 d = cam.transform.position - counterPoint.position;
            d.y = 0f;
            return d.magnitude < 5.5f;
        }

        private void BeginNextCustomer()
        {
            if (customer == null || taskState == null || taskState.RequiredDayComplete)
                return;

            if (IsPackageDayActive)
            {
                IReadOnlyList<Day2RequestRuntimeState> order = GetCurrentPackageOrder();
                if (nextCustomerIndex >= order.Count)
                    return;

                currentPackageRequest = order[nextCustomerIndex++];
                BeginPackageCustomer(currentPackageRequest);
                NotifyPackageStateChanged();
                return;
            }

            if (nextCustomerIndex >= dayOneOrder.Count)
                return;

            CustomerDefinition dayOneDefinition = dayOneOrder[nextCustomerIndex++];
            BeginDayOneCustomer(dayOneDefinition);
        }

        private void BeginDayOneCustomer(CustomerDefinition dayOneDefinition)
        {
            identityCheckCustomerId = string.Empty;
            identityLookedUpCustomerId = string.Empty;
            identityInformationMatches = false;
            string letterId = $"day_{taskState.CurrentDay:00}_{dayOneDefinition.Id}";
            currentCustomerId = dayOneDefinition.Id;
            currentCustomerDisplayName = dayOneDefinition.DisplayName;
            customerActive = true;
            customer.BeginCustomer(
                dayOneDefinition.Id,
                dayOneDefinition.DisplayName,
                letterId,
                dayOneDefinition.RequiredStamps,
                this);
        }

        private bool MatchesCurrentPackageRequest(string customerId, string letterId)
        {
            return currentPackageRequest != null &&
                   string.Equals(currentPackageRequest.Definition.CustomerId, customerId, System.StringComparison.Ordinal) &&
                   string.Equals(currentLetterId, letterId, System.StringComparison.Ordinal);
        }

        private void HandleTaskStateChanged()
        {
            if (taskState == null || !IsPackageDayActive || currentPackageRequest == null)
                return;
            currentPackageRequest.SetLetterProcessingState(taskState.AttachedStamps, taskState.PostmarkApplied);
            NotifyPackageStateChanged();
        }

        private bool TryGetAcceptedCurrentRequest(
            string requestId,
            out Day2RequestRuntimeState request,
            out string reason,
            bool requireRequestId = true)
        {
            request = currentPackageRequest;
            if (!IsPackageDayActive || request == null)
            {
                reason = "택배 민원이 진행 중일 때만 사용할 수 있습니다.";
                return false;
            }
            if (requireRequestId && !string.Equals(request.Definition.RequestId, requestId, System.StringComparison.Ordinal))
            {
                reason = "현재 민원에 연결된 물품이 아닙니다.";
                return false;
            }
            if (!request.RequestAccepted)
            {
                reason = "먼저 창구에서 민원을 접수해야 합니다.";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        private bool IsRelatedRequestComplete(string requestId)
        {
            return GetCurrentPackageRequests().Any(request =>
                request.Definition.RequestId == requestId && request.Completed);
        }

        private IReadOnlyList<Day2RequestRuntimeState> GetCurrentPackageRequests()
        {
            if (IsDayThreeActive)
                return dayThreeRequests;
            if (IsDayTwoActive)
                return dayTwoRequests;
            return System.Array.Empty<Day2RequestRuntimeState>();
        }

        private IReadOnlyList<Day2RequestRuntimeState> GetCurrentPackageOrder()
        {
            if (IsDayThreeActive)
                return dayThreeOrder;
            if (IsDayTwoActive)
                return dayTwoOrder;
            return System.Array.Empty<Day2RequestRuntimeState>();
        }

        private void NotifyPackageStateChanged()
        {
            PackageStateChanged?.Invoke();
            if (IsDayTwoActive)
                DayTwoStateChanged?.Invoke();
            if (IsDayThreeActive)
                DayThreeStateChanged?.Invoke();
        }

        /// <summary>화면 알림만 띄움 (성공/실패 판정 없이)</summary>
        public void Announce(string message)
        {
            ActionFeedback?.Invoke(message);
        }

        private bool Fail(string message)
        {
            ActionFeedback?.Invoke(message);
            return false;
        }

        private bool Succeed(string message)
        {
            ActionFeedback?.Invoke(message);
            return true;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public bool DebugStartDay(int day)
        {
            if (taskState == null || customer == null || day < 1 || day > 3)
                return false;

            StopAllCoroutines();
            customer.HideUntilNextCustomer();
            taskState.DebugResetForDay(day);
            PrepareDay();
            return true;
        }

        public bool DebugRegenerateCurrentDay()
        {
            return taskState != null && DebugStartDay(Mathf.Clamp(taskState.CurrentDay, 1, 3));
        }

        public bool DebugResetCurrentDay()
        {
            return taskState != null && DebugStartDay(Mathf.Clamp(taskState.CurrentDay, 1, 3));
        }

        public bool DebugSelectDayTwoRequest(string requestId)
        {
            return DebugSelectPackageRequest(requestId, 2);
        }

        public bool DebugSelectDayThreeRequest(string requestId)
        {
            return DebugSelectPackageRequest(requestId, 3);
        }

        public bool DebugSelectDayOneCustomer(string customerId)
        {
            if (taskState == null || customer == null || string.IsNullOrWhiteSpace(customerId))
                return false;
            if (taskState.CurrentDay != 1 && !DebugStartDay(1))
                return false;

            int selectedIndex = dayOneOrder.FindIndex(definition => definition.Id == customerId);
            if (selectedIndex < 0)
                return false;

            StopAllCoroutines();
            customer.HideUntilNextCustomer();
            taskState.DebugClearCurrentRequest();
            currentPackageRequest = null;
            nextCustomerIndex = selectedIndex + 1;
            customerActive = true;
            BeginDayOneCustomer(dayOneOrder[selectedIndex]);
            NotifyPackageStateChanged();
            return true;
        }

        public bool DebugSelectPackageRequest(string requestId, int day)
        {
            if (taskState == null || customer == null)
                return false;
            if ((day != 2 && day != 3) || (taskState.CurrentDay != day && !DebugStartDay(day)))
                return false;

            IReadOnlyList<Day2RequestRuntimeState> requests = GetCurrentPackageRequests();
            IReadOnlyList<Day2RequestRuntimeState> order = GetCurrentPackageOrder();
            Day2RequestRuntimeState selected = requests.FirstOrDefault(
                request => request.Definition.RequestId == requestId);
            if (selected == null)
                return false;

            StopAllCoroutines();
            customer.HideUntilNextCustomer();
            taskState.DebugClearCurrentRequest();
            selected.Reset();
            if (day == 2)
                verifiedDayTwoRequests.Remove(selected.Definition.RequestId);
            ReleaseClaimsForRequest(selected.Definition.RequestId);
            currentPackageRequest = selected;
            int orderIndex = IndexOfRequest(order, selected);
            nextCustomerIndex = orderIndex >= 0 ? orderIndex + 1 : order.Count;
            BeginPackageCustomer(selected);
            NotifyPackageStateChanged();
            return true;
        }

        public bool DebugRestartCurrentRequest()
        {
            if (taskState != null && taskState.CurrentDay == 1)
                return DebugSelectDayOneCustomer(currentCustomerId);
            return currentPackageRequest != null &&
                   DebugSelectPackageRequest(currentPackageRequest.Definition.RequestId, currentPackageRequest.Definition.Day);
        }

        public bool DebugAcceptCurrentRequest()
        {
            if (taskState == null || currentPackageRequest == null || taskState.HasLetter)
                return false;
            Day2RequestDefinition definition = currentPackageRequest.Definition;
            if (!taskState.TryReceiveLetter(
                    currentLetterId,
                    definition.CustomerId,
                    definition.CustomerDisplayName,
                    definition.RequiredPictograms))
                return false;
            NotifyRequestAccepted(currentLetterId);
            return currentPackageRequest.RequestAccepted;
        }

        public bool DebugSecureAllCurrentItems()
        {
            if (currentPackageRequest == null || !currentPackageRequest.Definition.ItemRequirementsConfirmed)
                return false;
            if (currentPackageRequest.Definition.RequiresRelatedRequestCompletionForItems &&
                !IsRelatedRequestComplete(currentPackageRequest.Definition.RelatedRequestId))
                return false;
            foreach (Day2ItemType item in currentPackageRequest.Definition.RequestedItems)
                currentPackageRequest.SecureItem(item);
            NotifyPackageStateChanged();
            return currentPackageRequest.ItemsSecured;
        }

        public bool DebugSecureCurrentBox()
        {
            bool result = currentPackageRequest != null &&
                          currentPackageRequest.SecureEmptyBox($"debug_box_{currentPackageRequest.Definition.RequestId}");
            if (result) NotifyPackageStateChanged();
            return result;
        }

        public bool DebugPackCurrentRequest()
        {
            bool result = currentPackageRequest != null && currentPackageRequest.TryPack();
            if (result) NotifyPackageStateChanged();
            return result;
        }

        public bool DebugProcessCurrentLetter()
        {
            if (taskState == null || currentPackageRequest == null || !taskState.HasLetter)
                return false;

            foreach (LetterStamp stamp in GetIndividualStamps(currentPackageRequest.Definition.RequiredPictograms))
                taskState.AttachStamp(stamp);
            if (!taskState.PostmarkApplied)
                taskState.ApplyPostmark();
            if (!taskState.LetterMailed)
                taskState.TryMailLetter();
            currentPackageRequest.SetLetterProcessingState(taskState.AttachedStamps, taskState.PostmarkApplied);
            NotifyPackageStateChanged();
            return taskState.LetterMailed;
        }

        public bool DebugApplyCurrentBoxPictograms()
        {
            if (currentPackageRequest == null)
                return false;
            foreach (LetterStamp stamp in GetIndividualStamps(currentPackageRequest.Definition.RequiredPictograms))
                currentPackageRequest.ApplyBoxPictogram(stamp);
            NotifyPackageStateChanged();
            return currentPackageRequest.HasOnlyRequiredBoxPictograms;
        }

        public bool DebugDispatchCurrentRequest()
        {
            bool result = currentPackageRequest != null && currentPackageRequest.TryRecordConveyorDispatch();
            if (result) NotifyPackageStateChanged();
            return result;
        }

        public bool DebugDeliverCurrentRequest(string customerId)
        {
            bool result = currentPackageRequest != null && currentPackageRequest.TryDeliverTo(customerId);
            if (result) NotifyPackageStateChanged();
            return result;
        }

        public bool DebugRecordCurrentCompletionNotice()
        {
            bool result = currentPackageRequest != null && currentPackageRequest.TryRecordCompletionNotice();
            if (result) NotifyPackageStateChanged();
            return result;
        }

        private static int IndexOfRequest(IReadOnlyList<Day2RequestRuntimeState> order, Day2RequestRuntimeState request)
        {
            for (int index = 0; index < order.Count; index++)
            {
                if (ReferenceEquals(order[index], request))
                    return index;
            }
            return -1;
        }

        private void ReleaseClaimsForRequest(string requestId)
        {
            foreach (string key in claimedWorldItemOwners.Where(pair => pair.Value == requestId).Select(pair => pair.Key).ToArray())
                claimedWorldItemOwners.Remove(key);
            foreach (string key in claimedBoxOwners.Where(pair => pair.Value == requestId).Select(pair => pair.Key).ToArray())
                claimedBoxOwners.Remove(key);
        }

        private static IEnumerable<LetterStamp> GetIndividualStamps(LetterStamp stamps)
        {
            foreach (LetterStamp value in System.Enum.GetValues(typeof(LetterStamp)))
            {
                if (value != LetterStamp.None && (stamps & value) == value)
                    yield return value;
            }
        }
#endif

        private void BeginPackageCustomer(Day2RequestRuntimeState request)
        {
            identityCheckCustomerId = string.Empty;
            identityLookedUpCustomerId = string.Empty;
            identityInformationMatches = false;
            Day2RequestDefinition definition = request.Definition;
            request.MarkAppeared();
            currentLetterId = $"{definition.RequestId}_letter";
            currentCustomerId = definition.CustomerId;
            currentCustomerDisplayName = definition.CustomerDisplayName;
            customerActive = true;
            customer.BeginCustomer(
                definition.CustomerId,
                definition.CustomerDisplayName,
                currentLetterId,
                definition.RequiredPictograms,
                this);
        }
    }
}
