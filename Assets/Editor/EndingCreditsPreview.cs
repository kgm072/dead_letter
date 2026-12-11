using DeadLetter.Endings;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.Editor
{
    internal static class EndingCreditsPreview
    {
        [MenuItem("Tools/DEAD LETTER/Endings/Preview Credits Page 01")]
        private static void First() => Show(0);

        [MenuItem("Tools/DEAD LETTER/Endings/Preview Credits Page 02")]
        private static void Second() => Show(1);

        [MenuItem("Tools/DEAD LETTER/Endings/Close Credits Preview")]
        private static void Close()
        {
            EndingFlowController flow = Object.FindAnyObjectByType<EndingFlowController>();
            if (flow != null) flow.CloseCreditsPreview();
        }

        [MenuItem("Tools/DEAD LETTER/Endings/Preview Credits Page 01", true)]
        [MenuItem("Tools/DEAD LETTER/Endings/Preview Credits Page 02", true)]
        private static bool Validate() => EditorApplication.isPlaying;

        private static void Show(int index)
        {
            EndingFlowController flow = SceneManager.GetActiveScene().name == "SampleScene"
                ? Object.FindAnyObjectByType<EndingFlowController>() : null;
            if (flow != null)
            {
                if (!flow.PreviewCreditsPage(index))
                    Debug.LogWarning("[Ending credits] Wait until the current ending finishes before previewing credits.");
                return;
            }
            // Editor preview only: bypass the opening film when Play Mode started from MainMenu.
            if (SceneManager.GetActiveScene().name != "SampleScene") SceneManager.LoadScene("SampleScene");
            EditorApplication.update += WaitForFlow;

            void WaitForFlow()
            {
                if (!EditorApplication.isPlaying)
                {
                    EditorApplication.update -= WaitForFlow;
                    return;
                }
                EndingFlowController ready = Object.FindAnyObjectByType<EndingFlowController>();
                if (ready == null) return;
                EditorApplication.update -= WaitForFlow;
                if (!ready.PreviewCreditsPage(index))
                    Debug.LogWarning("[Ending credits] Preview could not start in SampleScene.");
            }
        }
    }
}
