using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.Video;

namespace DeadLetter.UI
{
    public sealed class MainMenuController : MonoBehaviour
    {
        /// <summary>(v129) 타이틀 꼬리표 위로 커서를 옮길 때 나는 종이 소리</summary>
        private const string HoverSfx = UiSfx.Flip;   // (v130) 종이 넘기는 소리 (PaperFlip)
        private const string GameSceneName = "SampleScene";
        private const string VideoFileName = "Dead_Letter_Title_1080p.mp4";
        private const string VolumePreference = "dead_letter.master_volume";
        private const string MusicVolumePreference = "dead_letter.music_volume";
        private const string SfxVolumePreference = "dead_letter.sfx_volume";
        public const string MouseSensitivityPreference = "dead_letter.mouse_sensitivity";

        private static readonly Color Ink = new Color(0.025f, 0.02f, 0.025f, 0.94f);
        private static readonly Color Paper = new Color(0.87f, 0.84f, 0.76f, 1f);
        private static readonly Color Blood = new Color(0.62f, 0.035f, 0.045f, 1f);

        private Font menuFont;
        private CanvasGroup curtain;
        private GameObject mainPanel;
        private GameObject modalLayer;
        private GameObject optionsPanel;
        private GameObject exitPanel;
        private AudioSource videoAudio;
        private VideoPlayer videoPlayer;
        private RenderTexture videoTexture;
        private bool transitionStarted;
        private float masterVolume;
        private float musicVolume;
        private float sfxVolume;
        private float mouseSensitivity;
        private bool fullscreen;
        private Resolution[] resolutions;
        private int resolutionIndex;
        private Text resolutionValue;

        // ── 타이틀 배경: 인게임 맵 스샷 + 전등 깜빡임/암전 ──
        private const string MapBackgroundPath = "DeadLetter/TitleBG/title_bg";
        private const float MapBaseBrightness = 0.85f;
        private const float MapMinLight = 0.3f;     // 암전 때 남는 밝기 (0 = 완전 검정)
        private RawImage mapImage;
        private float mapLight = 1f;
        private AudioSource buzzAudio;

        private void Awake()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            menuFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            masterVolume = PlayerPrefs.GetFloat(VolumePreference, 0.8f);
            musicVolume = PlayerPrefs.GetFloat(MusicVolumePreference, 0.65f);
            sfxVolume = PlayerPrefs.GetFloat(SfxVolumePreference, 0.75f);
            mouseSensitivity = PlayerPrefs.GetFloat(MouseSensitivityPreference, 0.5f);
            fullscreen = Screen.fullScreen;
            PrepareResolutions();
            CreateCameraAndVideo();
            CreateEventSystem();
            CreateInterface();
            PreviewAudio();
            if (mapImage != null)
            {
                CreateFlickerSounds();
                StartCoroutine(LightRoutine());
            }
        }

        // ── UI 시안 01~03 (종이 메뉴) ──
        private enum PaperPage { Main, Options, Exit }
        private PaperPage page = PaperPage.Main;
        private int selectedTag;
        private PaperSettingsForm settingsForm;
        private readonly float[] tagLift = new float[3];

        private void Update()
        {
            UpdateMapLight();
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || transitionStarted)
                return;

            if (page == PaperPage.Main)
            {
                // (v129) 꼬리표를 옮길 때 종이 소리 (MenuHover.wav)
                if (keyboard.leftArrowKey.wasPressedThisFrame || keyboard.aKey.wasPressedThisFrame) { selectedTag = (selectedTag + 2) % 3; UiSfx.Play(HoverSfx, 0.8f); }
                if (keyboard.rightArrowKey.wasPressedThisFrame || keyboard.dKey.wasPressedThisFrame) { selectedTag = (selectedTag + 1) % 3; UiSfx.Play(HoverSfx, 0.8f); }
                if (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame)
                {
                    UiSfx.Play(UiSfx.Click);
                    ChooseTag(selectedTag);
                }
            }
            else if (page == PaperPage.Exit)
            {
                if (keyboard.escapeKey.wasPressedThisFrame) { page = PaperPage.Main; UiSfx.Play(UiSfx.Flip); }
            }
            else if (page == PaperPage.Options && (settingsForm == null || !settingsForm.IsOpen))
                page = PaperPage.Main;
        }

        private void ChooseTag(int index)
        {
            selectedTag = index;
            switch (index)
            {
                case 0: StartGame(); break;
                case 1:
                    settingsForm ??= new PaperSettingsForm { PreviewAudio = (m, mu) => { if (videoAudio != null) videoAudio.volume = Mathf.Clamp01(m * mu); } };
                    settingsForm.Open();
                    page = PaperPage.Options;
                    break;
                case 2: page = PaperPage.Exit; UiSfx.Play(UiSfx.Flip); break;
            }
        }

        private void OnGUI()
        {
            PaperUI.Begin(1f);   // 타이틀 영상 위치에 맞춘 화면이라 크기는 그대로
            float S = PaperUI.S;
            GUI.depth = 0;

            // 배경 = 원래 타이틀 영상 (로고 + 빙글빙글 도는 편지). 가장자리만 살짝 어둡게
            PaperUI.Image(new Rect(0, 0, Screen.width, Screen.height), "vignette", new Color(1f, 1f, 1f, 0.6f));

            bool interactive = page == PaperPage.Main && !transitionStarted;

            // 영상 속 예전 메뉴 글씨(START / OPTIONS / EXIT) 가리기 — 영상 바탕이 검은색이라 티 안 남
            // (맵 배경이 있을 때는 영상 합성 셰이더가 그 자리를 지워 주므로 검은 상자를 안 그림)
            if (mapImage == null)
                PaperUI.Fill(PaperUI.R(120, 560, 320, 340), Color.black);

            // '수취인 불명' 도장: 처음엔 없고, 출근(게임 시작)을 누르면 '쾅' 찍힌 뒤 시작
            if (stampTime >= 0f)
            {
                float t = Mathf.Clamp01((Time.unscaledTime - stampTime) / 0.16f);
                float scale = Mathf.Lerp(2.6f, 1f, 1f - (1f - t) * (1f - t));
                Rect sr = PaperUI.R(776, 112, 284, 76);
                Matrix4x4 sm = GUI.matrix;
                float since = Time.unscaledTime - stampTime - 0.16f;
                if (since > 0f && since < 0.22f)   // 찍히는 순간 살짝 흔들림
                    GUI.matrix = Matrix4x4.Translate(new Vector3(Random.Range(-5f, 5f) * S, Random.Range(-4f, 4f) * S, 0f)) * GUI.matrix;
                GUIUtility.ScaleAroundPivot(new Vector2(scale, scale), sr.center);
                PaperUI.StampBox(sr, "수취인 불명", new Color(0.72f, 0.12f, 0.12f, 0.88f * t), 40f, -11f);
                GUI.matrix = sm;
            }

            // 꼬리표 3장
            string[] ko = { "출근", "설정", "퇴근" };
            string[] en = { "START", "OPTIONS", "EXIT" };
            float[] tx = { 140, 434, 728 };
            float[] ty = { 540, 566, 548 };
            float[] ta = { -1.5f, 1.2f, -0.4f };
            for (int i = 0; i < 3; i++)
            {
                Rect hit = PaperUI.R(tx[i], ty[i], 250, 372);
                if (interactive && PaperUI.Hover(hit) && selectedTag != i)
                {
                    selectedTag = i;
                    UiSfx.Play(HoverSfx, 0.8f);   // (v129) 마우스를 다른 꼬리표 위로 옮길 때 종이 소리
                }
                tagLift[i] = Mathf.MoveTowards(tagLift[i], i == selectedTag ? 1f : 0f, Time.unscaledDeltaTime * 6f);
                float lift = tagLift[i] * 14f;
                Rect tag = PaperUI.R(tx[i], ty[i] - lift, 250, 372);
                if (i == selectedTag)
                    PaperUI.Fill(new Rect(tag.center.x - 1f * S, tag.y - 80f * S, 2f * S, 116f * S), new Color(0.7f, 0.68f, 0.62f, 0.8f));
                Matrix4x4 m = GUI.matrix;
                GUIUtility.RotateAroundPivot(ta[i] + (i == selectedTag ? -0.8f : 0f), tag.center);
                PaperUI.Sheet(tag, "paper_gray", 0f, 12f);
                Color shade = new Color(0f, 0f, 0f, i == selectedTag ? 0f : 0.28f);
                PaperUI.Image(new Rect(tag.center.x - 14f * S, tag.y + 24f * S, 28f * S, 28f * S), "circle", new Color(0.06f, 0.05f, 0.05f, 1f));
                PaperUI.Text(new Rect(tag.x + 30f * S, tag.y + 74f * S, 200f * S, 30f * S), $"No. 0{i + 1}", PaperUI.MonoFont, 17f, PaperUI.InkSoft);
                PaperUI.Text(new Rect(tag.x + 30f * S, tag.y + 116f * S, 220f * S, 90f * S), ko[i], PaperUI.Serif, 64f, PaperUI.Ink);
                PaperUI.Text(new Rect(tag.x + 34f * S, tag.y + 204f * S, 220f * S, 36f * S), PaperUI.Spaced(en[i]), PaperUI.MonoFont, 22f, PaperUI.InkSoft);
                if (i == selectedTag)
                    PaperUI.StampBox(new Rect(tag.x + 138f * S, tag.y + 290f * S, 96f * S, 50f * S), "선택", new Color(0.72f, 0.15f, 0.14f, 0.9f), 24f, -16f, null, null, 3f);
                PaperUI.Fill(tag, shade);
                GUI.matrix = m;
                if (interactive && PaperUI.Click(hit)) ChooseTag(i);
            }

            // 키 안내
            // (v129) QA-01: 어두운 배경에서도 잘 보이게 — 뒤에 어두운 띠 + 밝은 글씨·굵은 테두리
            Color hint = new Color(0.93f, 0.9f, 0.84f, 1f);
            PaperUI.Fill(PaperUI.R(122, 980, 330, 54), new Color(0f, 0f, 0f, 0.55f));
            PaperUI.KeyHint(PaperUI.R(140, 990, 50, 34), "← →", "선택", hint);
            PaperUI.KeyHint(PaperUI.R(264, 990, 68, 34), "ENTER", "결정", hint);
            PaperUI.Frame(PaperUI.R(140, 990, 50, 34), hint, 2.2f);
            PaperUI.Frame(PaperUI.R(264, 990, 68, 34), hint, 2.2f);

            if (page == PaperPage.Options && settingsForm != null)
            {
                settingsForm.Draw();
                PaperScreens.Corner("02 - OPTIONS");
            }
            else if (page == PaperPage.Exit)
            {
                int r = PaperScreens.ExitEnvelope(false);
                if (r > 0) ExitGame();
                else if (r < 0) page = PaperPage.Main;
                PaperScreens.Corner("03 - EXIT CONFIRM");
            }
            else
                PaperScreens.Corner("01 - MAIN MENU");

            // 게임 시작 페이드 (UGUI 커튼은 OnGUI 아래에 그려지므로 여기서 한 번 더)
            if (curtain != null && curtain.alpha > 0f)
                PaperUI.Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0f, 0f, curtain.alpha));
        }

        private void OnDestroy()
        {
            if (videoPlayer != null)
            {
                videoPlayer.errorReceived -= OnVideoError;
                videoPlayer.prepareCompleted -= OnVideoPrepared;
                videoPlayer.targetTexture = null;
            }

            if (videoTexture != null)
            {
                videoTexture.Release();
                Destroy(videoTexture);
            }
        }

        private void CreateCameraAndVideo()
        {
            GameObject cameraObject = new GameObject("Main Menu Camera");
            cameraObject.transform.SetParent(transform, false);
            Camera menuCamera = cameraObject.AddComponent<Camera>();
            menuCamera.clearFlags = CameraClearFlags.SolidColor;
            menuCamera.backgroundColor = Color.black;
            menuCamera.cullingMask = 0;
            cameraObject.AddComponent<AudioListener>();

            videoAudio = cameraObject.AddComponent<AudioSource>();
            videoAudio.playOnAwake = false;
            videoAudio.loop = true;

            videoPlayer = cameraObject.AddComponent<VideoPlayer>();
            videoPlayer.playOnAwake = false;
            videoPlayer.waitForFirstFrame = true;
            videoPlayer.skipOnDrop = true;
            videoPlayer.isLooping = true;
            videoPlayer.source = VideoSource.Url;
            videoPlayer.url = Path.Combine(Application.streamingAssetsPath, VideoFileName);
            videoTexture = new RenderTexture(1920, 1080, 0, RenderTextureFormat.ARGB32)
            {
                name = "Main Menu Video"
            };
            videoTexture.Create();
            videoPlayer.renderMode = VideoRenderMode.RenderTexture;
            videoPlayer.targetTexture = videoTexture;
            videoPlayer.aspectRatio = VideoAspectRatio.FitInside;
            videoPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;
            videoPlayer.EnableAudioTrack(0, true);
            videoPlayer.SetTargetAudioSource(0, videoAudio);
            videoPlayer.errorReceived += OnVideoError;
            videoPlayer.prepareCompleted += OnVideoPrepared;
            videoPlayer.Prepare();
        }

        // ── 전등 깜빡임 / 암전 ──
        // 암전 때도 배경이 완전히 까맣게 되지 않고 MapMinLight 만큼은 보임. 소리는 게임 속 복도 깜빡임과 같은 '지지직'
        private IEnumerator LightRoutine()
        {
            yield return new WaitForSecondsRealtime(1.5f);
            while (true)
            {
                yield return new WaitForSecondsRealtime(Random.Range(3.5f, 8f));
                StartBuzz();
                if (Random.value < 0.55f)
                {
                    // 짧게 두세 번 깜빡
                    int n = Random.Range(2, 5);
                    for (int i = 0; i < n; i++)
                    {
                        SetLight(Random.Range(0.05f, 0.25f));
                        yield return new WaitForSecondsRealtime(Random.Range(0.04f, 0.11f));
                        SetLight(1f);
                        yield return new WaitForSecondsRealtime(Random.Range(0.05f, 0.16f));
                    }
                }
                else
                {
                    // 버벅이다가 꺼짐(암전) → 잠깐 뒤 다시 버벅이며 켜짐
                    for (int i = 0; i < 2; i++)
                    {
                        SetLight(0.15f);
                        yield return new WaitForSecondsRealtime(0.06f);
                        SetLight(0.8f);
                        yield return new WaitForSecondsRealtime(Random.Range(0.05f, 0.12f));
                    }
                    SetLight(0f);
                    yield return new WaitForSecondsRealtime(Random.Range(0.8f, 2.2f));
                    SetLight(0.6f);
                    yield return new WaitForSecondsRealtime(0.07f);
                    SetLight(0.02f);
                    yield return new WaitForSecondsRealtime(Random.Range(0.15f, 0.35f));
                    SetLight(1f);
                }
                yield return new WaitForSecondsRealtime(0.08f);
                StopBuzz();
            }
        }

        private void SetLight(float value)
        {
            mapLight = value;
            // 게임과 같이: 어두울 때는 소리도 조금 작게
            if (buzzAudio != null && buzzAudio.isPlaying) buzzAudio.volume = BuzzVolume * (value < 0.5f ? 0.6f : 1f);
        }

        private float BuzzVolume => 0.35f * Mathf.Clamp01(PlayerPrefs.GetFloat(SfxVolumePreference, 0.75f));

        private void StartBuzz()
        {
            if (buzzAudio == null || transitionStarted) return;
            buzzAudio.volume = BuzzVolume;
            buzzAudio.time = Random.Range(0f, 0.8f);
            buzzAudio.Play();
        }

        private void StopBuzz()
        {
            if (buzzAudio != null && buzzAudio.isPlaying) buzzAudio.Stop();
        }

        private void UpdateMapLight()
        {
            if (mapImage == null) return;
            if (transitionStarted) StopBuzz();
            // 켜져 있을 때도 형광등처럼 아주 살짝 떨림
            float hum = mapLight > 0.5f ? 1f - Mathf.PerlinNoise(Time.unscaledTime * 7f, 0.3f) * 0.06f : 1f;
            float b = MapBaseBrightness * Mathf.Lerp(MapMinLight, 1f, Mathf.Clamp01(mapLight)) * hum;
            mapImage.color = new Color(b, b, b * 1.02f, 1f);
        }

        /// <summary>게임 속 복도 깜빡임과 같은 '지지직' 소리</summary>
        private void CreateFlickerSounds()
        {
            buzzAudio = gameObject.AddComponent<AudioSource>();
            buzzAudio.playOnAwake = false;
            buzzAudio.loop = true;
            buzzAudio.spatialBlend = 0f;
            buzzAudio.clip = DeadLetter.Atmosphere.HorrorEvents.CreateLightBuzzClip();
        }

        private static void CreateEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null)
                return;

            GameObject eventSystemObject = new GameObject("EventSystem");
            eventSystemObject.AddComponent<EventSystem>();
            eventSystemObject.AddComponent<StandaloneInputModule>();
        }

        private void CreateInterface()
        {
            GameObject canvasObject = new GameObject("Main Menu Canvas");
            canvasObject.transform.SetParent(transform, false);
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            canvasObject.AddComponent<GraphicRaycaster>();

            // 맨 뒤: 인게임 맵 스샷 (화면을 꽉 채움). 없으면 예전처럼 검은 바탕
            Texture2D mapTexture = Resources.Load<Texture2D>(MapBackgroundPath);
            Shader screenShader = Shader.Find("DeadLetter/UI/TitleVideoScreen");
            if (screenShader == null) screenShader = Resources.Load<Shader>("DeadLetter/Shaders/TitleVideoScreen");
            if (mapTexture != null && screenShader != null)
            {
                GameObject mapObject = new GameObject("Map Background");
                mapObject.transform.SetParent(canvasObject.transform, false);
                mapImage = mapObject.AddComponent<RawImage>();
                mapImage.texture = mapTexture;
                mapImage.raycastTarget = false;
                mapImage.color = new Color(MapBaseBrightness, MapBaseBrightness, MapBaseBrightness, 1f);
                RectTransform mr = mapImage.rectTransform;
                mr.anchorMin = mr.anchorMax = new Vector2(0.5f, 0.5f);
                mr.sizeDelta = new Vector2(1920f, 1080f);
                AspectRatioFitter mapFit = mapObject.AddComponent<AspectRatioFitter>();
                mapFit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                mapFit.aspectRatio = mapTexture.width / (float)mapTexture.height;
            }

            GameObject contentObject = new GameObject("16:9 Menu Content");
            contentObject.transform.SetParent(canvasObject.transform, false);
            RectTransform content = contentObject.AddComponent<RectTransform>();
            Stretch(content);
            AspectRatioFitter contentRatio = contentObject.AddComponent<AspectRatioFitter>();
            contentRatio.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            contentRatio.aspectRatio = 16f / 9f;

            GameObject videoObject = new GameObject("Animated Title Video");
            videoObject.transform.SetParent(content, false);
            RawImage videoImage = videoObject.AddComponent<RawImage>();
            videoImage.texture = videoTexture;
            videoImage.color = Color.white;
            videoImage.raycastTarget = false;
            Stretch(videoImage.rectTransform);
            if (mapImage != null)
            {
                // 영상의 검은 바탕은 비치고 로고·편지만 맵 위에 겹치게, 예전 메뉴 글씨 자리는 지움
                Material screenMat = new Material(screenShader) { name = "Title Video Screen" };
                screenMat.SetVector("_HideRect", new Vector4(120f / 1920f, 1f - 900f / 1080f, 440f / 1920f, 1f - 560f / 1080f));
                videoImage.material = screenMat;
            }
            // 원래 영상(로고 + 빙글빙글 도는 편지)은 그대로 보여 주고, 영상 속 START/OPTIONS/EXIT 글씨만
            // 새 꼬리표 메뉴(OnGUI)로 덮는다

            GameObject curtainObject = new GameObject("Transition Curtain");
            curtainObject.transform.SetParent(canvasObject.transform, false);
            Image curtainImage = curtainObject.AddComponent<Image>();
            curtainImage.color = Color.black;
            Stretch(curtainImage.rectTransform);
            curtain = curtainObject.AddComponent<CanvasGroup>();
            curtain.alpha = 0f;
            curtain.blocksRaycasts = false;
        }

        private void CreateModalInterface(RectTransform content)
        {
            modalLayer = CreatePanel(content, "Modal Layer", Vector2.zero, Vector2.one);
            Image dimmer = modalLayer.AddComponent<Image>();
            dimmer.color = new Color(0f, 0f, 0f, 0.76f);

            optionsPanel = CreateFramedPanel(modalLayer.transform, "Options Window",
                new Vector2(0.19f, 0.13f), new Vector2(0.81f, 0.87f));
            CreateText(optionsPanel.transform, "Options Header", "OPTIONS", 38, FontStyle.Bold,
                new Vector2(0.055f, 0.855f), new Vector2(0.55f, 0.965f), TextAnchor.MiddleLeft, Paper);
            CreateCloseButton(optionsPanel.transform, HideOptions);
            CreateRule(optionsPanel.transform, "Header Rule", 0.84f);
            CreateRule(optionsPanel.transform, "Footer Rule", 0.17f);
            CreateRule(optionsPanel.transform, "Column Rule", 0.5f, true);

            Color muted = new Color(0.72f, 0.69f, 0.63f, 1f);
            CreateText(optionsPanel.transform, "Audio Section", "AUDIO", 17, FontStyle.Bold,
                new Vector2(0.06f, 0.75f), new Vector2(0.46f, 0.82f), TextAnchor.MiddleLeft, muted);
            CreateText(optionsPanel.transform, "Display Section", "DISPLAY / CONTROL", 17, FontStyle.Bold,
                new Vector2(0.54f, 0.75f), new Vector2(0.94f, 0.82f), TextAnchor.MiddleLeft, muted);

            CreateSettingsSlider(optionsPanel.transform, "MASTER VOLUME", 0.63f, 0.72f, masterVolume,
                value => { masterVolume = value; PreviewAudio(); });
            CreateSettingsSlider(optionsPanel.transform, "MUSIC VOLUME", 0.49f, 0.58f, musicVolume,
                value => { musicVolume = value; PreviewAudio(); });
            CreateSettingsSlider(optionsPanel.transform, "SFX VOLUME", 0.35f, 0.44f, sfxVolume,
                value => sfxVolume = value);

            CreateFullscreenControl(optionsPanel.transform);
            CreateResolutionControl(optionsPanel.transform);
            CreateMouseSensitivityControl(optionsPanel.transform);
            CreateDialogButton(optionsPanel.transform, "APPLY", new Vector2(0.32f, 0.055f), new Vector2(0.48f, 0.13f), ApplyOptions);
            CreateDialogButton(optionsPanel.transform, "BACK", new Vector2(0.56f, 0.055f), new Vector2(0.72f, 0.13f), HideOptions);

            exitPanel = CreateFramedPanel(modalLayer.transform, "Exit Window",
                new Vector2(0.29f, 0.29f), new Vector2(0.71f, 0.71f));
            CreateText(exitPanel.transform, "Exit Header", "EXIT", 38, FontStyle.Bold,
                new Vector2(0.075f, 0.76f), new Vector2(0.55f, 0.94f), TextAnchor.MiddleLeft, Paper);
            CreateCloseButton(exitPanel.transform, HideExitConfirmation);
            CreateRule(exitPanel.transform, "Header Rule", 0.74f);
            CreateText(exitPanel.transform, "Exit Question", "ARE YOU SURE YOU WANT TO EXIT?", 23, FontStyle.Bold,
                new Vector2(0.08f, 0.48f), new Vector2(0.92f, 0.64f), TextAnchor.MiddleCenter, Paper);
            CreateText(exitPanel.transform, "Exit Warning", "THE GAME WILL CLOSE.", 16, FontStyle.Normal,
                new Vector2(0.08f, 0.38f), new Vector2(0.92f, 0.49f), TextAnchor.MiddleCenter, muted);
            CreateDialogButton(exitPanel.transform, "YES", new Vector2(0.17f, 0.13f), new Vector2(0.45f, 0.27f), ExitGame);
            CreateDialogButton(exitPanel.transform, "NO", new Vector2(0.55f, 0.13f), new Vector2(0.83f, 0.27f), HideExitConfirmation, true);

            optionsPanel.SetActive(false);
            exitPanel.SetActive(false);
            modalLayer.SetActive(false);
        }

        private GameObject CreateFramedPanel(Transform parent, string name, Vector2 min, Vector2 max)
        {
            GameObject panel = CreatePanel(parent, name, min, max);
            Image background = panel.AddComponent<Image>();
            background.color = Ink;
            Outline outline = panel.AddComponent<Outline>();
            outline.effectColor = new Color(0.72f, 0.72f, 0.7f, 0.9f);
            outline.effectDistance = new Vector2(2f, -2f);

            GameObject inner = CreatePanel(panel.transform, "Inner Border", new Vector2(0.012f, 0.018f), new Vector2(0.988f, 0.982f));
            Image innerImage = inner.AddComponent<Image>();
            innerImage.color = Color.clear;
            Outline innerOutline = inner.AddComponent<Outline>();
            innerOutline.effectColor = new Color(0.28f, 0.28f, 0.28f, 0.9f);
            innerOutline.effectDistance = new Vector2(1f, -1f);
            innerImage.raycastTarget = false;
            return panel;
        }

        private void CreateCloseButton(Transform parent, UnityEngine.Events.UnityAction action)
        {
            CreateDialogButton(parent, "[X]", new Vector2(0.89f, 0.86f), new Vector2(0.96f, 0.96f), action, false, 17);
        }

        private static void CreateRule(Transform parent, string name, float position, bool vertical = false)
        {
            Image line = CreateImage(parent, name, new Color(0.34f, 0.34f, 0.33f, 0.85f));
            if (vertical)
                SetAnchors(line.rectTransform, new Vector2(position, 0.21f), new Vector2(position, 0.79f), new Vector2(-1f, 0f), new Vector2(1f, 0f));
            else
                SetAnchors(line.rectTransform, new Vector2(0.055f, position), new Vector2(0.945f, position), new Vector2(0f, -1f), new Vector2(0f, 1f));
        }

        private void CreateSettingsSlider(Transform parent, string label, float yMin, float yMax, float initialValue,
            UnityEngine.Events.UnityAction<float> changed)
        {
            CreateText(parent, label + " Label", label, 17, FontStyle.Bold,
                new Vector2(0.06f, yMin), new Vector2(0.25f, yMax), TextAnchor.MiddleLeft, Paper);

            GameObject sliderObject = new GameObject(label + " Slider");
            sliderObject.transform.SetParent(parent, false);
            Slider slider = sliderObject.AddComponent<Slider>();
            SetAnchors(sliderObject.GetComponent<RectTransform>(), new Vector2(0.25f, yMin + 0.025f), new Vector2(0.42f, yMax - 0.025f), Vector2.zero, Vector2.zero);
            Image background = CreateImage(sliderObject.transform, "Track", new Color(0.31f, 0.3f, 0.29f, 1f));
            Stretch(background.rectTransform, 0f, 0f, 10f, 10f);
            Image fill = CreateImage(sliderObject.transform, "Fill", Blood);
            Stretch(fill.rectTransform, 0f, 0f, 10f, 10f);
            Image handle = CreateImage(sliderObject.transform, "Handle", Paper);
            handle.rectTransform.sizeDelta = new Vector2(13f, 28f);
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = initialValue;

            Text valueText = CreateText(parent, label + " Value", Mathf.RoundToInt(initialValue * 100f).ToString(), 16, FontStyle.Bold,
                new Vector2(0.425f, yMin), new Vector2(0.47f, yMax), TextAnchor.MiddleRight, Paper);
            slider.onValueChanged.AddListener(value =>
            {
                valueText.text = Mathf.RoundToInt(value * 100f).ToString();
                changed(value);
            });
        }

        private void CreateFullscreenControl(Transform parent)
        {
            CreateText(parent, "Fullscreen Label", "FULLSCREEN", 17, FontStyle.Bold,
                new Vector2(0.54f, 0.63f), new Vector2(0.73f, 0.72f), TextAnchor.MiddleLeft, Paper);
            Button button = CreateDialogButton(parent, "ON", new Vector2(0.79f, 0.645f), new Vector2(0.93f, 0.705f), null);
            Text value = button.GetComponentInChildren<Text>();
            value.text = fullscreen ? "ON" : "OFF";
            button.onClick.AddListener(() =>
            {
                fullscreen = !fullscreen;
                value.text = fullscreen ? "ON" : "OFF";
            });
        }

        private void CreateResolutionControl(Transform parent)
        {
            CreateText(parent, "Resolution Label", "RESOLUTION", 17, FontStyle.Bold,
                new Vector2(0.54f, 0.49f), new Vector2(0.73f, 0.58f), TextAnchor.MiddleLeft, Paper);
            CreateDialogButton(parent, "<", new Vector2(0.76f, 0.505f), new Vector2(0.79f, 0.565f), () => ChangeResolution(-1), false, 18);
            GameObject valueBox = CreatePanel(parent, "Resolution Value", new Vector2(0.79f, 0.505f), new Vector2(0.91f, 0.565f));
            Image box = valueBox.AddComponent<Image>();
            box.color = new Color(1f, 1f, 1f, 0.035f);
            Outline outline = valueBox.AddComponent<Outline>();
            outline.effectColor = new Color(0.38f, 0.38f, 0.37f, 1f);
            outline.effectDistance = new Vector2(1f, -1f);
            resolutionValue = CreateText(valueBox.transform, "Label", GetResolutionLabel(), 16, FontStyle.Bold,
                Vector2.zero, Vector2.one, TextAnchor.MiddleCenter, Paper);
            CreateDialogButton(parent, ">", new Vector2(0.91f, 0.505f), new Vector2(0.94f, 0.565f), () => ChangeResolution(1), false, 18);
        }

        private void CreateMouseSensitivityControl(Transform parent)
        {
            CreateText(parent, "Mouse Label", "MOUSE SENSITIVITY", 17, FontStyle.Bold,
                new Vector2(0.54f, 0.34f), new Vector2(0.75f, 0.44f), TextAnchor.MiddleLeft, Paper);
            GameObject sliderObject = new GameObject("Mouse Sensitivity Slider");
            sliderObject.transform.SetParent(parent, false);
            Slider slider = sliderObject.AddComponent<Slider>();
            SetAnchors(sliderObject.GetComponent<RectTransform>(), new Vector2(0.76f, 0.365f), new Vector2(0.91f, 0.415f), Vector2.zero, Vector2.zero);
            Image track = CreateImage(sliderObject.transform, "Track", new Color(0.31f, 0.3f, 0.29f, 1f));
            Stretch(track.rectTransform, 0f, 0f, 10f, 10f);
            Image fill = CreateImage(sliderObject.transform, "Fill", Blood);
            Stretch(fill.rectTransform, 0f, 0f, 10f, 10f);
            Image handle = CreateImage(sliderObject.transform, "Handle", Paper);
            handle.rectTransform.sizeDelta = new Vector2(13f, 28f);
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.minValue = 0.1f;
            slider.maxValue = 1f;
            slider.value = mouseSensitivity;
            Text valueText = CreateText(parent, "Mouse Value", Mathf.RoundToInt(mouseSensitivity * 10f).ToString(), 16, FontStyle.Bold,
                new Vector2(0.915f, 0.34f), new Vector2(0.95f, 0.44f), TextAnchor.MiddleRight, Paper);
            slider.onValueChanged.AddListener(value =>
            {
                mouseSensitivity = value;
                valueText.text = Mathf.RoundToInt(value * 10f).ToString();
            });
        }

        private Button CreateDialogButton(Transform parent, string label, Vector2 min, Vector2 max,
            UnityEngine.Events.UnityAction action, bool selected = false, int fontSize = 19)
        {
            GameObject buttonObject = CreatePanel(parent, label + " Button", min, max);
            Image background = buttonObject.AddComponent<Image>();
            background.color = selected ? new Color(0.24f, 0.025f, 0.03f, 0.6f) : new Color(1f, 1f, 1f, 0.025f);
            Outline outline = buttonObject.AddComponent<Outline>();
            outline.effectColor = selected ? Blood : new Color(0.4f, 0.4f, 0.39f, 1f);
            outline.effectDistance = new Vector2(1f, -1f);
            Button button = buttonObject.AddComponent<Button>();
            button.targetGraphic = background;
            ColorBlock colors = button.colors;
            colors.normalColor = background.color;
            colors.highlightedColor = new Color(0.62f, 0.035f, 0.045f, 0.45f);
            colors.pressedColor = new Color(0.62f, 0.035f, 0.045f, 0.75f);
            colors.selectedColor = colors.highlightedColor;
            button.colors = colors;
            if (action != null)
                button.onClick.AddListener(action);
            CreateText(buttonObject.transform, "Label", label, fontSize, FontStyle.Bold,
                Vector2.zero, Vector2.one, TextAnchor.MiddleCenter, Paper);
            return button;
        }

        private static GameObject CreatePanel(Transform parent, string name, Vector2 min, Vector2 max)
        {
            GameObject panel = new GameObject(name);
            panel.transform.SetParent(parent, false);
            RectTransform rect = panel.AddComponent<RectTransform>();
            SetAnchors(rect, min, max, Vector2.zero, Vector2.zero);
            return panel;
        }

        private static void CreateMenuButton(Transform parent, string label, Vector2 anchorMin, Vector2 anchorMax,
            UnityEngine.Events.UnityAction action)
        {
            GameObject buttonObject = new GameObject(label);
            buttonObject.transform.SetParent(parent, false);
            Image background = buttonObject.AddComponent<Image>();
            background.color = Color.clear;
            Button button = buttonObject.AddComponent<Button>();
            ColorBlock colors = button.colors;
            colors.normalColor = Color.clear;
            colors.highlightedColor = new Color(0.62f, 0.035f, 0.045f, 0.32f);
            colors.pressedColor = new Color(0.62f, 0.035f, 0.045f, 0.58f);
            colors.selectedColor = colors.highlightedColor;
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            button.onClick.AddListener(action);
            RectTransform rect = buttonObject.GetComponent<RectTransform>();
            SetAnchors(rect, anchorMin, anchorMax, Vector2.zero, Vector2.zero);
        }

        private void CreateVolumeSlider(Transform parent)
        {
            GameObject sliderObject = new GameObject("Master Volume");
            sliderObject.transform.SetParent(parent, false);
            Slider slider = sliderObject.AddComponent<Slider>();
            RectTransform rect = sliderObject.GetComponent<RectTransform>();
            SetAnchors(rect, new Vector2(0f, 0.53f), new Vector2(1f, 0.61f), Vector2.zero, Vector2.zero);

            Image background = CreateImage(sliderObject.transform, "Background", new Color(0.32f, 0.3f, 0.28f, 1f));
            Stretch(background.rectTransform, 0f, 0f, 0f, 0f);
            GameObject fillArea = new GameObject("Fill Area");
            fillArea.transform.SetParent(sliderObject.transform, false);
            RectTransform fillAreaRect = fillArea.AddComponent<RectTransform>();
            Stretch(fillAreaRect, 0f, 0f, 0f, 0f);
            Image fill = CreateImage(fillArea.transform, "Fill", Blood);
            Stretch(fill.rectTransform);
            GameObject handleArea = new GameObject("Handle Slide Area");
            handleArea.transform.SetParent(sliderObject.transform, false);
            RectTransform handleAreaRect = handleArea.AddComponent<RectTransform>();
            Stretch(handleAreaRect, 8f, 8f, 0f, 0f);
            Image handle = CreateImage(handleArea.transform, "Handle", Paper);
            RectTransform handleRect = handle.rectTransform;
            handleRect.sizeDelta = new Vector2(16f, 34f);

            slider.fillRect = fill.rectTransform;
            slider.handleRect = handleRect;
            slider.targetGraphic = handle;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = PlayerPrefs.GetFloat(VolumePreference, 0.8f);
            slider.onValueChanged.AddListener(ApplySavedVolume);
        }

        private void CreateFullscreenToggle(Transform parent)
        {
            GameObject toggleObject = new GameObject("Fullscreen Toggle");
            toggleObject.transform.SetParent(parent, false);
            Toggle toggle = toggleObject.AddComponent<Toggle>();
            RectTransform rect = toggleObject.GetComponent<RectTransform>();
            SetAnchors(rect, new Vector2(0f, 0.34f), new Vector2(1f, 0.48f), Vector2.zero, Vector2.zero);

            Image box = CreateImage(toggleObject.transform, "Box", new Color(0.18f, 0.17f, 0.16f, 1f));
            SetAnchors(box.rectTransform, new Vector2(0f, 0.15f), new Vector2(0.1f, 0.85f), Vector2.zero, Vector2.zero);
            Image check = CreateImage(box.transform, "Checkmark", Blood);
            Stretch(check.rectTransform, 5f, 5f, 5f, 5f);
            toggle.targetGraphic = box;
            toggle.graphic = check;
            toggle.isOn = Screen.fullScreen;
            toggle.onValueChanged.AddListener(value => ApplyScreenMode(Screen.currentResolution.width, Screen.currentResolution.height, value));
            CreateText(toggleObject.transform, "Label", "FULLSCREEN", 18, FontStyle.Bold,
                new Vector2(0.15f, 0f), new Vector2(1f, 1f), TextAnchor.MiddleLeft, new Color(0.72f, 0.69f, 0.63f));
        }

        private void CreateBackButton(Transform parent)
        {
            GameObject buttonObject = new GameObject("Back");
            buttonObject.transform.SetParent(parent, false);
            Image background = buttonObject.AddComponent<Image>();
            background.color = new Color(1f, 1f, 1f, 0.05f);
            Button button = buttonObject.AddComponent<Button>();
            button.targetGraphic = background;
            button.onClick.AddListener(HideOptions);
            RectTransform rect = buttonObject.GetComponent<RectTransform>();
            SetAnchors(rect, new Vector2(0f, 0f), new Vector2(1f, 0.22f), Vector2.zero, Vector2.zero);
            CreateText(buttonObject.transform, "Label", "<  BACK", 22, FontStyle.Bold,
                new Vector2(0.05f, 0f), new Vector2(0.95f, 1f), TextAnchor.MiddleLeft, Paper);
        }

        private Text CreateText(Transform parent, string name, string value, int size, FontStyle style,
            Vector2 anchorMin, Vector2 anchorMax, TextAnchor alignment, Color color)
        {
            GameObject textObject = new GameObject(name);
            textObject.transform.SetParent(parent, false);
            Text text = textObject.AddComponent<Text>();
            text.text = value;
            text.font = menuFont;
            text.fontSize = size;
            text.fontStyle = style;
            text.alignment = alignment;
            text.color = color;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            SetAnchors(text.rectTransform, anchorMin, anchorMax, Vector2.zero, Vector2.zero);
            return text;
        }

        private static Image CreateImage(Transform parent, string name, Color color)
        {
            GameObject imageObject = new GameObject(name);
            imageObject.transform.SetParent(parent, false);
            Image image = imageObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        private static void SetAnchors(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
        {
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
        }

        private static void Stretch(RectTransform rect, float left = 0f, float right = 0f, float bottom = 0f, float top = 0f)
        {
            SetAnchors(rect, Vector2.zero, Vector2.one, new Vector2(left, bottom), new Vector2(-right, -top));
        }

        private void PrepareResolutions()
        {
            resolutions = Screen.resolutions;
            if (resolutions == null || resolutions.Length == 0)
            {
                resolutions = new[] { new Resolution() };
                resolutionIndex = 0;
                return;
            }

            resolutionIndex = resolutions.Length - 1;
            for (int i = 0; i < resolutions.Length; i++)
            {
                if (resolutions[i].width == Screen.width && resolutions[i].height == Screen.height)
                    resolutionIndex = i;
            }
        }

        private string GetResolutionLabel()
        {
            Resolution resolution = resolutions[resolutionIndex];
            int width = resolution.width > 0 ? resolution.width : Screen.width;
            int height = resolution.height > 0 ? resolution.height : Screen.height;
            return $"{width} x {height}";
        }

        private void ChangeResolution(int direction)
        {
            resolutionIndex = (resolutionIndex + direction + resolutions.Length) % resolutions.Length;
            if (resolutionValue != null)
                resolutionValue.text = GetResolutionLabel();
        }

        private void PreviewAudio()
        {
            AudioListener.volume = Mathf.Clamp01(masterVolume);
            if (videoAudio != null)
                videoAudio.volume = Mathf.Clamp01(masterVolume * musicVolume);
        }

        private void ApplyOptions()
        {
            Resolution resolution = resolutions[resolutionIndex];
            int width = resolution.width > 0 ? resolution.width : Screen.width;
            int height = resolution.height > 0 ? resolution.height : Screen.height;
            ApplyScreenMode(width, height, fullscreen);
            PlayerPrefs.SetFloat(VolumePreference, masterVolume);
            PlayerPrefs.SetFloat(MusicVolumePreference, musicVolume);
            PlayerPrefs.SetFloat(SfxVolumePreference, sfxVolume);
            PlayerPrefs.SetFloat(MouseSensitivityPreference, mouseSensitivity);
            PlayerPrefs.Save();
            PreviewAudio();
        }

        /// <summary>
        /// 창모드 오류 수정: 창모드에서 모니터 해상도 그대로 창을 만들면 창이 화면보다 커져(제목줄·작업표시줄 때문에)
        /// 아래·옆이 잘리거나 이상하게 보임 → 창모드는 모니터의 90% 안에 들어가는 크기로 줄여서 연다.
        /// </summary>
        public static void ApplyScreenMode(int width, int height, bool fullScreen)
        {
            int dw = Display.main != null && Display.main.systemWidth > 0 ? Display.main.systemWidth : Screen.currentResolution.width;
            int dh = Display.main != null && Display.main.systemHeight > 0 ? Display.main.systemHeight : Screen.currentResolution.height;
            if (fullScreen)
            {
                Screen.SetResolution(width, height, FullScreenMode.FullScreenWindow);
                return;
            }
            float k = Mathf.Min(1f, dw * 0.9f / Mathf.Max(1, width), dh * 0.85f / Mathf.Max(1, height));
            int w = Mathf.Max(640, Mathf.RoundToInt(width * k));
            int h = Mathf.Max(360, Mathf.RoundToInt(height * k));
            Screen.SetResolution(w, h, FullScreenMode.Windowed);
        }

        private void ApplySavedVolume(float value)
        {
            masterVolume = Mathf.Clamp01(value);
            PreviewAudio();
            PlayerPrefs.SetFloat(VolumePreference, masterVolume);
        }

        private void ShowOptions()
        {
            mainPanel.SetActive(false);
            modalLayer.SetActive(true);
            exitPanel.SetActive(false);
            optionsPanel.SetActive(true);
        }

        private void HideOptions()
        {
            optionsPanel.SetActive(false);
            modalLayer.SetActive(false);
            mainPanel.SetActive(true);
        }

        private void ShowExitConfirmation()
        {
            mainPanel.SetActive(false);
            modalLayer.SetActive(true);
            optionsPanel.SetActive(false);
            exitPanel.SetActive(true);
        }

        private void HideExitConfirmation()
        {
            exitPanel.SetActive(false);
            modalLayer.SetActive(false);
            mainPanel.SetActive(true);
        }

        /// <summary>도장 찍는 '쿵' 소리 (파일 없이 만듦)</summary>
        private void PlayStampThump()
        {
            const int rate = 44100;
            int n = (int)(rate * 0.35f);
            var data = new float[n];
            var rng = new System.Random(77);
            float lp = 0f, peak = 0.0001f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                lp += ((float)rng.NextDouble() * 2f - 1f - lp) * 0.18f;
                float v = Mathf.Sin(2f * Mathf.PI * (70f + 60f * Mathf.Exp(-t * 30f)) * t) * Mathf.Exp(-t * 14f) * 0.9f
                          + lp * Mathf.Exp(-t * 45f) * 1.6f;
                data[i] = v;
                peak = Mathf.Max(peak, Mathf.Abs(v));
            }
            for (int i = 0; i < n; i++) data[i] = data[i] / peak * 0.9f;
            AudioClip clip = AudioClip.Create("Stamp Thump", n, 1, rate, false);
            clip.SetData(data, 0);
            var src = gameObject.AddComponent<AudioSource>();
            src.spatialBlend = 0f;
            src.volume = PlayerPrefs.GetFloat("dead_letter.sfx_volume", 0.75f) * PlayerPrefs.GetFloat("dead_letter.master_volume", 0.8f);
            src.PlayOneShot(clip);
        }

        private void StartGame()
        {
            if (!transitionStarted)
                StartCoroutine(LoadGameAfterFade());
        }

        private float stampTime = -1f;

        private IEnumerator LoadGameAfterFade()
        {
            transitionStarted = true;
            // 도장 '쾅' → 잠깐 보여준 뒤 어두워지며 시작
            stampTime = Time.unscaledTime;
            yield return new WaitForSecondsRealtime(0.14f);
            PlayStampThump();
            yield return new WaitForSecondsRealtime(0.85f);
            curtain.blocksRaycasts = true;
            float elapsed = 0f;
            const float duration = 0.45f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                curtain.alpha = Mathf.Clamp01(elapsed / duration);
                yield return null;
            }

            // (v133) 오프닝 컷신 (StreamingAssets/Cutscenes/DeadLetter_Opening.mp4). ESC 길게 눌러 건너뛰기
            if (videoPlayer != null) videoPlayer.Pause();
            if (videoAudio != null) videoAudio.Stop();
            yield return CutscenePlayer.Play(CutscenePlayer.Opening, () => true, CutscenePlayer.OpeningSubtitles, CutscenePlayer.OpeningSubtitleStart);   // (v145) 녹음기 자막

            SceneManager.LoadScene(GameSceneName);
        }

        private static void ExitGame()
        {
            Debug.Log("Exit requested from the DEAD LETTER main menu.");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private static void OnVideoError(VideoPlayer player, string message)
        {
            Debug.LogError($"Main menu video could not be played: {message}");
        }

        private static void OnVideoPrepared(VideoPlayer player)
        {
            player.Play();
        }
    }
}
