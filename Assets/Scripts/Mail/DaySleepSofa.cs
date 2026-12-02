using System.Collections;
using DeadLetter.Interaction;
using DeadLetter.Player;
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

        // 잠자기 연출 중인지 (연타해도 한 번만 처리)
        private bool sleeping;
        private float lastInteract = -10f;
        private float eyelid;      // 0 = 눈 뜸, 1 = 완전히 감음

        public void Interact(GameObject interactor)
        {
            if (taskState == null || dayCycle == null)
                return;
            if (sleeping || Time.unscaledTime - lastInteract < 0.6f)
                return;
            lastInteract = Time.unscaledTime;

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
            StartCoroutine(SleepRoutine(interactor, finishedDay));
        }

        /// <summary>
        /// 화면 고정 → 눈꺼풀이 천천히 감기듯 암전 → (캄캄할 때 다음 날로) → 알람 → 깜빡이며 천천히 눈을 뜸
        /// </summary>
        private IEnumerator SleepRoutine(GameObject interactor, int finishedDay)
        {
            sleeping = true;
            FirstPersonController controller = interactor != null ? interactor.GetComponent<FirstPersonController>() : null;
            var picker = interactor != null ? interactor.GetComponent<FirstPersonInteractor>() : null;
            if (controller != null) controller.SetInputEnabled(false);
            if (picker != null) picker.enabled = false;
            Cursor.visible = false;

            yield return Eyelid(0f, 1f, 1.8f);               // 천천히 감김
            yield return new WaitForSecondsRealtime(1.2f);   // 캄캄한 채로 잠깐

            bool advanced = dayCycle.TryAdvanceDay();
            if (advanced)
                DeadLetter.Atmosphere.GameSfx.Play2D("WakeAlarm", 0.8f);   // 기상 알람
            yield return new WaitForSecondsRealtime(0.9f);

            // 깜빡이며 눈 뜨기
            yield return Eyelid(1f, 0.55f, 0.7f);
            yield return Eyelid(0.55f, 0.95f, 0.35f);
            yield return Eyelid(0.95f, 0f, 1.4f);

            if (picker != null) picker.enabled = true;
            if (controller != null) controller.SetInputEnabled(true);
            if (advanced)
                ShowMessage($"DAY {finishedDay} 종료. DAY {taskState.CurrentDay} 업무를 시작합니다.");
            sleeping = false;
        }

        private IEnumerator Eyelid(float from, float to, float seconds)
        {
            for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
            {
                float k = t / seconds;
                eyelid = Mathf.Lerp(from, to, k * k * (3f - 2f * k));
                yield return null;
            }
            eyelid = to;
        }

        private void OnGUI()
        {
            if (eyelid <= 0.001f) return;
            GUI.depth = -2000;
            float h = Screen.height, w = Screen.width;
            float cover = Mathf.Clamp01(eyelid) * (h * 0.5f + 40f);
            Color prev = GUI.color;
            GUI.color = Color.black;
            // 위·아래 눈꺼풀 (가운데가 둥글게 먼저 닫히는 느낌으로 여러 겹)
            for (int i = 0; i < 6; i++)
            {
                float inset = w * 0.08f * i;
                float extra = cover * 0.06f * (5 - i) * (1f - eyelid * eyelid);   // 다 감으면 가장자리까지 완전히 덮음
                GUI.DrawTexture(new Rect(inset - w * 0.2f, 0f, w * 1.4f - inset * 2f, cover - extra + 1f), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(inset - w * 0.2f, h - cover + extra, w * 1.4f - inset * 2f, cover - extra + 1f), Texture2D.whiteTexture);
            }
            // 눈을 감을수록 남은 틈도 어두워짐
            GUI.color = new Color(0f, 0f, 0f, eyelid >= 0.99f ? 1f : Mathf.Clamp01(eyelid * 1.1f - 0.1f) * 0.85f);
            GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
            GUI.color = prev;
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
