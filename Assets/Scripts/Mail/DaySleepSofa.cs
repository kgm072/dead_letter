using DeadLetter.Interaction;
using UnityEngine;

namespace DeadLetter.Mail
{
    public sealed class DaySleepSofa : MonoBehaviour, IInteractable, IInteractionPromptProvider
    {
        [SerializeField] private LetterTaskState taskState;
        [SerializeField] private DayCycleManager dayCycle;

        private string message;
        private float messageUntil;
        private GUIStyle messageStyle;

        public string GetInteractionPrompt(GameObject interactor) => "소파에서 잠자기";

        public void Interact(GameObject interactor)
        {
            if (taskState == null || dayCycle == null)
                return;

            if (!taskState.RequiredDayComplete)
            {
                int remaining = Mathf.Max(0, taskState.RequiredRequestsPerDay - taskState.CompletedRequests);
                ShowMessage($"아직 필수 업무가 {remaining}건 남았습니다.");
                return;
            }

            int finishedDay = taskState.CurrentDay;
            if (finishedDay == 3)
            {
                var ending = FindAnyObjectByType<DeadLetter.Endings.EndingFlowController>();
                if (ending == null || !ending.TryStartNormal())
                    ShowMessage("마지막 민원인의 대화와 퇴장이 끝난 뒤 잠들 수 있습니다.");
                return;
            }
            if (dayCycle.TryAdvanceDay())
                ShowMessage($"DAY {finishedDay} 종료. DAY {taskState.CurrentDay} 업무를 시작합니다.");
        }

        private void OnGUI()
        {
            if (string.IsNullOrEmpty(message) || Time.time > messageUntil)
                return;

            messageStyle ??= new GUIStyle(GUI.skin.label)
            {
                font = KoreanGuiFont.Get(),
                fontSize = 21,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                normal = { textColor = new Color(0.96f, 0.92f, 0.84f, 1f) }
            };
            float y = TestCustomerNPC.AnyDialogueShowing ? Screen.height * 0.13f : Screen.height - 155f; // 대사창과 겹치지 않게
            Rect panel = new Rect(Screen.width * 0.5f - 330f, y, 660f, 80f);
            Color previous = GUI.color;
            GUI.color = new Color(0.025f, 0.02f, 0.03f, 0.94f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = previous;
            GUI.Label(panel, message, messageStyle);
        }

        private void ShowMessage(string value)
        {
            message = value;
            messageUntil = Time.time + 4f;
        }
    }
}
