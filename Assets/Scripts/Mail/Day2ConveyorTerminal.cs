using DeadLetter.Interaction;
using UnityEngine;

namespace DeadLetter.Mail
{
    public sealed class Day2ConveyorTerminal : MonoBehaviour, IInteractable, IConditionalInteractable, IInteractionPromptProvider
    {
        [SerializeField] private DayCycleManager dayCycle;

        public string GetInteractionPrompt(GameObject interactor)
        {
            Day2RequestRuntimeState request = dayCycle != null ? dayCycle.CurrentPackageRequest : null;
            if (request != null && request.Definition.RequestType == MailRequestType.Receive)
                return "수령 박스는 컨베이어 X — 창구 민원인에게 직접 전달";
            if (dayCycle != null && !dayCycle.CanDispatchCurrentPackage(out string reason))
                return $"컨베이어 발송 불가 — {reason}";
            return "발송 박스 컨베이어 발송";
        }

        private void Awake()
        {
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
        }

        public bool CanInteract(GameObject interactor)
        {
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
            if (dayCycle == null)
                return false;
            if (dayCycle.CanDispatchCurrentPackage(out _))
                return true;
            // 포장한 박스가 있으면, 발송할 수 없는 이유(수령 박스 등)를 알려 주기 위해 바라보면 안내가 뜨게
            Day2RequestRuntimeState request = dayCycle.CurrentPackageRequest;
            return request != null && request.Packed && !request.ConveyorDispatched &&
                   !request.DeliveredToCustomer && !request.Completed;
        }

        public void Interact(GameObject interactor)
        {
            dayCycle?.TryDispatchCurrentPackage();
        }
    }
}
