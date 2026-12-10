using DeadLetter.Mail;
using DeadLetter.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace DeadLetter.UI
{
    /// <summary>
    /// UI 시안 04 — 게임 중 ESC → 클립보드 'TIME CARD' 일시정지 메뉴.
    ///  근무 재개 / 설정(근무 환경 설정서) / 타이틀로(확인서 → 메인 메뉴) / 게임 종료(확인서 → 프로그램 종료)
    ///  - 열리면 시간·소리가 멈추고 커서가 보임
    ///  - 계속하기 / ESC 로 닫으면 시간·소리·조작이 그대로 돌아옴
    ///  - 설정: 전체 음량, 마우스 감도, 전체화면/창모드
    ///  - 게임 종료
    /// </summary>
    public sealed class InGamePauseMenu : MonoBehaviour
    {
        private const string VolumeKey = "dead_letter.master_volume";

        private static InGamePauseMenu instance;
        public static bool IsOpen => instance != null && instance.open;

        private bool open;
        private FirstPersonController controller;
        private float savedTimeScale = 1f;
        private bool savedAudioPause;
        private CursorLockMode savedLock;
        private bool savedVisible;
        private float volume, sensitivity;
        private int confirm;            // 0 = 없음, 1 = 타이틀로 확인, 2 = 게임 종료 확인
        private PaperSettingsForm settings;
        private string pausedAt = "";
        private int openedFrame, closedFrame = -10;
        private GUIStyle title, label, button, small;

        /// <summary>다른 창이 ESC 를 쓰고 있지 않은지</summary>
        public static bool CanOpenNow()
        {
            if (IsOpen) return false;
            if (instance != null && Time.frameCount <= instance.closedFrame + 1) return false;   // 방금 ESC 로 닫음
            if (Day2ClassificationSlip.AnyOpen || Day2PackedBox.AnyPanelOpen) return false;
            return true;
        }

        public static void Open(FirstPersonController owner)
        {
            if (instance == null)
            {
                var go = new GameObject("In-Game Pause Menu");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<InGamePauseMenu>();
            }
            instance.Show(owner);
        }

        private void Show(FirstPersonController owner)
        {
            controller = owner;
            open = true;
            confirm = 0;
            pausedAt = $"{ShiftClock.Text}, {(string.IsNullOrEmpty(PlaceName.Current) ? "근무지" : PlaceName.Current)}에서 멈춤";
            openedFrame = Time.frameCount;
            savedTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
            savedAudioPause = AudioListener.pause;
            savedLock = Cursor.lockState;
            savedVisible = Cursor.visible;
            volume = PlayerPrefs.GetFloat(VolumeKey, AudioListener.volume);
            sensitivity = PlayerPrefs.GetFloat(MainMenuController.MouseSensitivityPreference, 0.5f);
            Time.timeScale = 0f;
            AudioListener.pause = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            UiSfx.Play(UiSfx.Flip);   // 클립보드 종이 넘기는 소리
        }

        private void Close()
        {
            if (!open) return;
            open = false;
            UiSfx.Play(UiSfx.Flip);
            closedFrame = Time.frameCount;
            Time.timeScale = savedTimeScale;
            AudioListener.pause = savedAudioPause;
            PlayerPrefs.Save();
            if (controller != null) controller.ResumeFromPause();
            else { Cursor.lockState = savedLock; Cursor.visible = savedVisible; }
        }

        private void Update()
        {
            if (!open) return;
            Keyboard kb = Keyboard.current;
            bool settingsOpen = settings != null && settings.IsOpen;
            if (kb != null && kb.escapeKey.wasPressedThisFrame && Time.frameCount != openedFrame && !settingsOpen)
            {
                if (confirm != 0) { confirm = 0; UiSfx.Play(UiSfx.Flip); }
                else Close();
            }
            // 혹시 다른 스크립트가 커서를 다시 잠그면 풀어 둠
            if (open && Cursor.lockState != CursorLockMode.None) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        }

        private void OnDisable()
        {
            if (open) Close();
        }

        private void OnGUI()
        {
            if (!open) return;
            GUI.depth = -1000;
            PaperUI.Begin();
            float S = PaperUI.S;

            if (settings != null && settings.IsOpen)
            {
                settings.Draw();
                return;
            }

            PaperUI.Dim(0.62f);

            if (confirm != 0)
            {
                bool quitApp = confirm == 2;
                int r = PaperScreens.ExitEnvelope(true, quitApp);
                if (r > 0) { if (quitApp) QuitGame(); else GoToMainMenu(); }
                else if (r < 0) confirm = 0;
                return;
            }

            // 클립보드
            Rect board = PaperUI.R(640, 36, 640, 1004);
            Matrix4x4 m = GUI.matrix;   // 기울이지 않고 반듯하게
            // (v145) 나뭇결 제거 (작업 도구 판과 같은 무늬 없는 어두운 갈색 판)
            PaperUI.Fill(new Rect(board.x + 8f * S, board.y + 18f * S, board.width, board.height), new Color(0f, 0f, 0f, 0.35f));
            PaperUI.Fill(board, new Color(0.17f, 0.13f, 0.1f, 1f));
            PaperUI.Frame(board, new Color(0.32f, 0.26f, 0.2f, 1f), 2f);
            Rect paper = new(board.x + 34f * S, board.y + 78f * S, board.width - 68f * S, board.height - 112f * S);
            PaperUI.Image(paper, "paper", Color.white);
            // 공책 줄
            for (float ly = 140f; ly < paper.height / S - 20f; ly += 44f)
                PaperUI.Fill(new Rect(paper.x, paper.y + ly * S, paper.width, 1.2f * S), new Color(0.45f, 0.45f, 0.7f, 0.25f));
            PaperUI.Image(new Rect(board.center.x - 110f * S, board.y - 10f * S, 220f * S, 74f * S), "board_clip", Color.white);

            float x = paper.x, y0 = paper.y;
            Rect L(float lx, float ly, float w, float h) => new(x + lx * S, y0 + ly * S, w * S, h * S);
            int day = 1, delivered = 0;
            LetterTaskState state = FindAnyObjectByType<LetterTaskState>();
            if (state != null) { day = state.CurrentDay; delivered = state.CompletedRequests; }

            PaperUI.Text(L(40, 30, 300, 24), PaperUI.Spaced("TIME CARD"), PaperUI.MonoFont, 15f, PaperUI.InkSoft);
            PaperUI.Text(L(380, 44, 150, 24), PaperUI.Spaced($"DAY {day}"), PaperUI.MonoFont, 15f, PaperUI.InkSoft, TextAnchor.MiddleRight);
            PaperUI.Text(L(36, 64, 520, 76), "근무 일시중지", PaperUI.Serif, 50f, PaperUI.Ink);
            PaperUI.Text(L(38, 140, 520, 44), pausedAt, PaperUI.SerifR, 26f, PaperUI.PenBlue);
            PaperUI.Fill(L(36, 198, 496, 3), PaperUI.Ink);

            string[] ko = { "근무 재개", "설정", "타이틀로", "게임 종료" };
            string[] en = { "", "OPTIONS", "MAIN MENU", "QUIT GAME" };
            int clicked = -1;
            for (int i = 0; i < 4; i++)
            {
                float ry = 216f + i * 88f;
                Rect row = L(30, ry, 506, 80);
                bool hover = PaperUI.Hover(row);
                if (hover) PaperUI.Fill(row, new Color(0.5f, 0.42f, 0.3f, 0.12f));
                PaperUI.Text(L(36, ry + 6, 360, 64), ko[i], i == 0 ? PaperUI.Serif : PaperUI.SerifR, 32f, hover ? PaperUI.StampRed : PaperUI.Ink);
                if (i == 0)
                    PaperUI.StampBox(L(374, ry + 10, 124, 48), "RESUME", PaperUI.StampRed, 22f, -4f, null, PaperUI.MonoBold, 3f);
                else
                    PaperUI.Text(L(300, ry + 10, 196, 64), PaperUI.Spaced(en[i]), PaperUI.MonoFont, 15f, PaperUI.InkSoft, TextAnchor.MiddleRight);
                PaperUI.Fill(L(36, ry + 82, 496, 2.5f), PaperUI.Ink);
                if (PaperUI.Click(row)) clicked = i;
            }

            // 오늘 배달 (正 표시)
            PaperUI.Text(L(40, 792, 200, 40), "오늘 배달", PaperUI.Serif, 22f, PaperUI.Ink);
            DrawTally(L(300, 784, 230, 52), delivered, S);
            PaperUI.Text(L(40, 836, 400, 24), PaperUI.Spaced("ESC - RETURN TO SHIFT"), PaperUI.MonoFont, 13f, PaperUI.InkSoft);
            GUI.matrix = m;
            PaperScreens.Corner("04 - PAUSE");

            switch (clicked)
            {
                case 0: Close(); break;
                case 1:
                    settings ??= new PaperSettingsForm();
                    settings.Open();
                    break;
                case 2: confirm = 1; UiSfx.Play(UiSfx.Flip); break;
                case 3: confirm = 2; UiSfx.Play(UiSfx.Flip); break;
            }
        }

        /// <summary>正 자를 획으로 그어서 센다 (5개마다 한 글자)</summary>
        private static void DrawTally(Rect area, int count, float S)
        {
            Color pen = PaperUI.PenBlue;
            if (count <= 0) { PaperUI.Text(area, "-", PaperUI.SerifR, 34f, pen, TextAnchor.MiddleRight); return; }
            int groups = Mathf.CeilToInt(count / 5f);
            float gw = 46f * S, gap = 18f * S, t = 3.4f * S;
            float x = area.xMax - groups * gw - (groups - 1) * gap;
            for (int g = 0; g < groups; g++, x += gw + gap)
            {
                int strokes = Mathf.Min(5, count - g * 5);
                float top = area.y + 6f * S, h = area.height - 12f * S;
                if (strokes >= 1) PaperUI.Fill(new Rect(x, top, gw, t), pen);                                  // ㅡ 위
                if (strokes >= 2) PaperUI.Fill(new Rect(x + gw * 0.5f - t * 0.5f, top, t, h), pen);           // ㅣ 가운데
                if (strokes >= 3) PaperUI.Fill(new Rect(x + gw * 0.5f, top + h * 0.48f, gw * 0.4f, t), pen);  // 가운데 오른쪽 짧은 획
                if (strokes >= 4) PaperUI.Fill(new Rect(x + gw * 0.12f, top + h * 0.42f, t, h * 0.58f), pen); // 왼쪽 아래 세로
                if (strokes >= 5) PaperUI.Fill(new Rect(x - 2f * S, top + h - t, gw + 4f * S, t), pen);       // 아래 가로
            }
        }

        private void QuitGame()
        {
            Close();
            Time.timeScale = 1f;
            AudioListener.pause = false;
            PlayerPrefs.Save();
            Debug.Log("Exit requested from the DEAD LETTER pause menu.");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void GoToMainMenu()
        {
            Close();
            Time.timeScale = 1f;
            AudioListener.pause = false;
            SceneManager.LoadScene("MainMenu");
        }
    }
}
