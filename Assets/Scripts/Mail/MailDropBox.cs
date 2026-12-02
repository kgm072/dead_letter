using DeadLetter.Interaction;
using UnityEngine;

namespace DeadLetter.Mail
{
    public sealed class MailDropBox : MonoBehaviour, IInteractable, IInteractionPromptProvider
    {
        [SerializeField] private LetterTaskState taskState;
        [SerializeField] private DayCycleManager dayCycle;

        private string message;
        private float messageUntil;
        private GUIStyle messageStyle;

        public string GetInteractionPrompt(GameObject interactor) => "우편함 사용";

        public void Interact(GameObject interactor)
        {
            if (taskState == null || !taskState.HasLetter)
            {
                ShowMessage("발송할 편지가 없습니다.");
                return;
            }

            if (taskState.LetterMailed)
            {
                ShowMessage("편지를 이미 우편함에 넣었습니다. 민원인에게 결과를 알려 주세요.");
                return;
            }

            if (!taskState.HasOnlyRequiredStamps)
            {
                ShowMessage("우표 구성이 올바르지 않습니다. 작업대에서 수정해 주세요.");
                return;
            }

            if (!taskState.PostmarkApplied)
            {
                ShowMessage("편지용 도장이 필요합니다.");
                return;
            }

            if (taskState.TryMailLetter())
            {
                dayCycle ??= FindAnyObjectByType<DayCycleManager>();
                ShowMessage(dayCycle != null && dayCycle.IsPackageDayActive
                    ? "편지 처리 완료. 박스 업무를 계속 진행하세요."
                    : "발송 접수 완료. 민원인에게 돌아가 상호작용하세요.");
            }
        }

        // 알림은 UI 시안의 오른쪽 NOTICE 로 표시 (PaperNotice)

        private void ShowMessage(string value)
        {
            DeadLetter.UI.PaperNotice.Show(value, 4f);
            message = value;
            messageUntil = Time.time + 4f;
        }
    }
}
