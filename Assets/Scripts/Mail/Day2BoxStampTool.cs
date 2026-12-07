using DeadLetter.Interaction;
using UnityEngine;

namespace DeadLetter.Mail
{
    public static class Day2BoxStampSelection
    {
        public static LetterStamp Selected { get; private set; }

        public static void Select(LetterStamp stamp)
        {
            Selected = stamp;
        }

        public static void Clear()
        {
            Selected = LetterStamp.None;
        }
    }

    public sealed class Day2BoxStampTool : MonoBehaviour, IInteractable, IConditionalInteractable, IInteractionPromptProvider
    {
        [SerializeField] private DayCycleManager dayCycle;
        [SerializeField] private LetterStamp pictogram;

        public LetterStamp Pictogram => pictogram;
        public string GetInteractionPrompt(GameObject interactor) => $"{Day2Labels.GetStampLabel(pictogram)} 박스 도장 선택";

        private void Awake()
        {
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
        }

        public bool CanInteract(GameObject interactor)
        {
            // 박스 도장은 이제 박스를 우클릭해서 여는 '도장 고르기 창'으로만 찍는다 (작업대 도장은 장식)
            return false;
#pragma warning disable CS0162
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
            Day2RequestRuntimeState state = dayCycle != null ? dayCycle.CurrentPackageRequest : null;
            return state != null && state.RequestAccepted && state.Packed && !state.HasOnlyRequiredBoxPictograms &&
                   !state.ConveyorDispatched && !state.DeliveredToCustomer && !state.Completed;
        }

        public void Interact(GameObject interactor)
        {
            if (CanInteract(interactor))
            {
                Day2BoxStampSelection.Select(pictogram);
                DeadLetter.UI.UiSfx.Play(DeadLetter.UI.UiSfx.Tear);   // 도장 집기
            }
        }

        public void Configure(LetterStamp newPictogram)
        {
            pictogram = newPictogram;
        }
    }
}
