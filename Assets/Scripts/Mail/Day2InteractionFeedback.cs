using UnityEngine;

namespace DeadLetter.Mail
{
    public sealed class Day2InteractionFeedback : MonoBehaviour
    {
        [SerializeField] private DayCycleManager dayCycle;
        private string message;
        private float messageUntil;
        private GUIStyle messageStyle;

        private void OnEnable()
        {
            dayCycle ??= FindAnyObjectByType<DayCycleManager>();
            if (dayCycle != null)
                dayCycle.ActionFeedback += Show;
        }

        private void OnDisable()
        {
            if (dayCycle != null)
                dayCycle.ActionFeedback -= Show;
        }

        private void Show(string value)
        {
            DeadLetter.UI.PaperNotice.Show(value, value != null && value.Contains("들었습니다") ? 5.5f : 3.5f);
            message = value;
            messageUntil = Time.time + 3.5f;
        }

        // 알림은 UI 시안의 오른쪽 NOTICE 로 표시 (PaperNotice)
    }
}
