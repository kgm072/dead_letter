using System.Collections.Generic;
using DeadLetter.Atmosphere;
using DeadLetter.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using static DeadLetter.UI.PaperUI;

namespace DeadLetter.UI
{
    /// <summary>
    /// 시안 02 — '근무 환경 설정서'. 메인 메뉴와 게임 중 일시정지 메뉴가 같이 쓴다.
    /// 승인(APPLY)을 찍어야 적용, 반려(BACK)·CLOSE·ESC 는 바꾼 것 버리고 닫기.
    /// </summary>
    public sealed class PaperSettingsForm
    {
        public const string MasterKey = "dead_letter.master_volume";
        public const string MusicKey = "dead_letter.music_volume";
        public const string SfxKey = "dead_letter.sfx_volume";

        public bool IsOpen { get; private set; }

        private float master, music, sfx, brightness, sensitivity01;
        private bool fullscreen;
        private readonly List<Vector2Int> resolutions = new();
        private int resIndex;
        private int openedFrame;

        /// <summary>바꾸는 중인 값을 바로 들려주기 (메인 메뉴 배경 음악 등)</summary>
        public System.Action<float, float> PreviewAudio;

        public void Open()
        {
            master = PlayerPrefs.GetFloat(MasterKey, 0.8f);
            music = PlayerPrefs.GetFloat(MusicKey, 0.65f);
            sfx = PlayerPrefs.GetFloat(SfxKey, 0.75f);
            brightness = PlayerPrefs.GetFloat(HorrorAtmosphere.BrightnessPreference, 0.5f);
            sensitivity01 = PlayerPrefs.GetFloat(MainMenuController.MouseSensitivityPreference, 0.5f);
            fullscreen = Screen.fullScreenMode != FullScreenMode.Windowed;

            resolutions.Clear();
            foreach (Resolution r in Screen.resolutions)
            {
                var v = new Vector2Int(r.width, r.height);
                if (v.x >= 1024 && !resolutions.Contains(v)) resolutions.Add(v);
            }
            if (resolutions.Count == 0) resolutions.Add(new Vector2Int(Screen.currentResolution.width, Screen.currentResolution.height));
            resIndex = resolutions.Count - 1;
            for (int i = 0; i < resolutions.Count; i++)
                if (resolutions[i].x == Screen.width && resolutions[i].y == Screen.height) resIndex = i;
            IsOpen = true;
            openedFrame = Time.frameCount;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            // 미리 들려준 소리를 원래대로
            AudioListener.volume = PlayerPrefs.GetFloat(MasterKey, 0.8f);
            PreviewAudio?.Invoke(AudioListener.volume, PlayerPrefs.GetFloat(MusicKey, 0.65f));
        }

        private void Apply()
        {
            PlayerPrefs.SetFloat(MasterKey, master);
            PlayerPrefs.SetFloat(MusicKey, music);
            PlayerPrefs.SetFloat(SfxKey, sfx);
            PlayerPrefs.SetFloat(HorrorAtmosphere.BrightnessPreference, brightness);
            PlayerPrefs.SetFloat(MainMenuController.MouseSensitivityPreference, sensitivity01);
            PlayerPrefs.Save();
            AudioListener.volume = master;
            HorrorAtmosphere.SetUserBrightness01(brightness);
            FirstPersonController player = Object.FindAnyObjectByType<FirstPersonController>();
            if (player != null) player.SetSensitivity01(sensitivity01);
            Vector2Int res = resolutions[Mathf.Clamp(resIndex, 0, resolutions.Count - 1)];
            MainMenuController.ApplyScreenMode(res.x, res.y, fullscreen);
            IsOpen = false;
            PreviewAudio?.Invoke(master, music);
        }

        /// <summary>OnGUI 에서 매 프레임 호출 (PaperUI.Begin 뒤)</summary>
        public void Draw()
        {
            if (!IsOpen) return;
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame && Time.frameCount != openedFrame && Event.current.type == EventType.Repaint)
            {
                Close();
                return;
            }

            Dim(0.6f);
            Sheet(R(398, 64, 1130, 958), "paper", 0.4f);
            Sheet(R(382, 66, 1140, 958), "paper", 0f, 10f);
            Image(R(1408, 14, 40, 112), "paperclip", Color.white, 0f);

            Text(R(447, 112, 600, 30), Spaced("FORM No.7 - STAFF SETTINGS"), MonoFont, 17f, InkSoft);
            Text(R(447, 140, 800, 90), "근무 환경 설정서", Serif, 54f, Ink);
            Rect close = R(1323, 150, 136, 56);
            Frame(close, Ink, 2.5f);
            Text(close, "×  CLOSE", MonoBold, 19f, Hover(close) ? StampRed : Ink, TextAnchor.MiddleCenter);
            if (Click(close)) { Close(); return; }
            HLine(449, 222, 1012, Ink, 2f);
            HLine(449, 228, 1012, Ink, 1f);

            // 두 칸 표
            Frame(R(452, 264, 506, 456), Ink, 2.5f);
            Frame(R(955, 256, 512, 456), Ink, 2.5f);
            Text(R(490, 290, 420, 36), "I.  소리  " + Spaced("AUDIO"), SerifR, 18f, Ink);
            HLine(488, 326, 434, Ink, 1.5f);
            Text(R(990, 282, 420, 36), "II.  화면·조작  " + Spaced("DISPLAY"), SerifR, 18f, Ink);
            HLine(988, 318, 440, Ink, 1.5f);

            float nm = Row(488, 370, "전체 음량", master, Mathf.RoundToInt(master * 100).ToString());
            float nmu = Row(490, 482, "배경 음악", music, Mathf.RoundToInt(music * 100).ToString());
            sfx = Row(492, 592, "효과음", sfx, Mathf.RoundToInt(sfx * 100).ToString());
            if (!Mathf.Approximately(nm, master) || !Mathf.Approximately(nmu, music))
            {
                master = nm; music = nmu;
                AudioListener.volume = master;
                PreviewAudio?.Invoke(master, music);
            }

            // 전체 화면
            Text(R(990, 352, 200, 44), "전체 화면", Serif, 26f, Ink);
            if (CheckBox(R(1240, 354, 28, 28), fullscreen, "예")) fullscreen = true;
            if (CheckBox(R(1326, 354, 28, 28), !fullscreen, "아니오")) fullscreen = false;

            // 해상도
            Text(R(990, 422, 200, 44), "해상도", Serif, 26f, Ink);
            Rect left = R(1164, 422, 32, 40), right = R(1404, 422, 32, 40);
            Text(left, "◀", Serif, 24f, Hover(left) ? StampRed : Ink, TextAnchor.MiddleCenter);
            Text(right, "▶", Serif, 24f, Hover(right) ? StampRed : Ink, TextAnchor.MiddleCenter);
            if (Click(left)) resIndex = (resIndex - 1 + resolutions.Count) % resolutions.Count;
            if (Click(right)) resIndex = (resIndex + 1) % resolutions.Count;
            Vector2Int res = resolutions[Mathf.Clamp(resIndex, 0, resolutions.Count - 1)];
            Text(R(1200, 416, 200, 48), $"{res.x} × {res.y}", SerifR, 30f, PenBlue, TextAnchor.MiddleCenter);
            HLine(1206, 458, 188, PenBlue, 1.5f);

            brightness = Row(992, 506, "밝기", brightness, Mathf.RoundToInt(brightness * 100).ToString(), 440f);
            int sens = Mathf.RoundToInt(Mathf.Lerp(1f, 10f, sensitivity01));
            float ns = Row(994, 618, "마우스 감도", sensitivity01, sens.ToString(), 440f);
            sensitivity01 = Mathf.Round(ns * 9f) / 9f;

            // 서명·도장
            Text(R(460, 820, 140, 40), "신청인 서명", SerifR, 19f, InkSoft);
            Text(R(580, 800, 300, 70), "야간 근무자", SerifR, 38f, PenBlue, TextAnchor.MiddleLeft, -3f);
            Text(R(460, 866, 600, 30), "* 승인 도장이 없는 설정은 적용되지 않습니다.", SerifR, 15f, InkSoft);

            Rect back = R(1092, 764, 148, 148);
            Rect apply = R(1282, 744, 178, 178);
            StampRound(back, "반려", "BACK", Hover(back) ? StampRed : StampGray, 40f, 4f);
            StampRound(apply, "승인", "APPLY", new Color(StampRed.r, StampRed.g, StampRed.b, Hover(apply) ? 1f : 0.8f), 48f, -12f);
            if (Click(back)) { Close(); return; }
            if (Click(apply)) { Apply(); }
        }

        /// <summary>제목 + 오른쪽 숫자 + 눈금 슬라이더 한 줄</summary>
        private static float Row(float x, float y, string label, float value, string number, float width = 434f)
        {
            Text(R(x, y, 260, 44), label, Serif, 26f, Ink);
            Text(R(x + width - 120, y - 10, 120, 50), number, SerifR, 36f, PenBlue, TextAnchor.MiddleRight);
            return Slider(R(x, y + 46, width, 20), value);
        }
    }
}
