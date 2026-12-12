using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace DeadLetter.Atmosphere
{
    /// <summary>
    /// 게임 화면을 '텍스처 색 그대로 + 어둠'으로 바꾼다.
    /// 1) 씬의 모든 조명(Light), 안개, 기존 화면 효과(Global Volume)를 끈다.
    /// 2) 모든 물체의 재질을 DeadLetter/FlatDark 셰이더로 바꾼다 (텍스처/색만 가져옴).
    ///    → 색조는 그대로, 밝기만 어두워진다.
    /// 3) 공포 분위기: 거리 어둠, 천장 어둠, 형광등 깜빡임, 숨쉬듯 밝기 변화, 비네팅, 필름 그레인.
    ///    모두 '밝기'만 바꾸고 색은 바꾸지 않는다.
    /// 이 컴포넌트를 끄면 원래 재질/조명/효과로 돌아간다.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-500)]
    [ExecuteAlways]
    public sealed class HorrorAtmosphere : MonoBehaviour
    {
        public static HorrorAtmosphere Instance { get; private set; }

        // 이 숫자를 올리면 씬에 저장된 예전 값 대신 코드의 기본값이 다시 적용된다 (패치할 때마다 올림).
        private const int PresetVersion = 21;
        [SerializeField, HideInInspector] private int presetVersion;

        // 이 씬들에는 HorrorAtmosphere가 없어도 플레이 시 자동으로 만들어진다.
        private static readonly string[] AutoScenes = { "SampleScene" };

        [SerializeField] private Shader flatShader;
        [Tooltip("씬에 저장된 화면 효과 프로필 (자동 설정이 만든다)")]
        [SerializeField] private VolumeProfile profileAsset;
        [SerializeField] private Volume bakedVolume;

        [Header("조명 (실제 조명 + 그림자, 색은 버리고 밝기만 사용)")]
        [Tooltip("조명이 닿지 않는 곳의 밝기 (0 = 완전 검정)")]
        [SerializeField, Range(0f, 0.4f)] private float ambient = 0.03f;
        [Tooltip("모든 천장 등의 세기 배율")]
        [SerializeField, Range(0f, 3f)] private float lightScale = 1f;
        [Tooltip("빛이 비스듬한 면에도 부드럽게 닿게 하는 정도 (0 = 딱딱, 1 = 아주 부드럽게)")]
        [SerializeField, Range(0f, 1f)] private float lightWrap = 0.35f;
        [Tooltip("천장 등의 그림자 (의자·선반·캐릭터 그림자)")]
        [SerializeField] private bool lampShadows = true;
        [Tooltip("등마다 따로 지직거리는 깜빡임")]
        [SerializeField] private bool perLampFlicker = false;

        [Header("어둠")]
        [Tooltip("전체 밝기 (1 = 텍스처 그대로)")]
        [SerializeField, Range(0.1f, 1f)] private float brightness = 1f;
        [Tooltip("이 거리(m)까지는 카메라 거리 어둠이 없다")]
        [SerializeField, Min(0f)] private float nearDistance = 3f;
        [Tooltip("이 거리(m)부터는 거의 안 보인다")]
        [SerializeField, Min(0.5f)] private float farDistance = 12f;
        [Tooltip("가장 먼 곳에 곱해지는 밝기 (0 = 완전 검정)")]
        [SerializeField, Range(0f, 1f)] private float minBrightness = 0.25f;
        [SerializeField] private float floorY = 0.2f;
        [SerializeField] private float ceilingY = 3f;
        [Tooltip("천장 쪽을 얼마나 더 어둡게 할지")]
        [SerializeField, Range(0f, 0.9f)] private float ceilingDarken = 0.15f;

        [Header("형광등 깜빡임 (아직 사용 안 함 - 기본 꺼짐)")]
        [SerializeField] private bool flicker = false;
        [Tooltip("깜빡임 사이 간격 (초)")]
        [SerializeField] private Vector2 flickerInterval = new(9f, 24f);
        [Tooltip("깜빡일 때 밝기가 내려가는 정도 (0~1)")]
        [SerializeField] private Vector2 flickerDepth = new(0.15f, 0.45f);
        [Tooltip("가끔 잠깐 완전히 꺼지는 확률")]
        [SerializeField, Range(0f, 1f)] private float blackoutChance = 0.15f;

        [Header("숨쉬듯 밝기 변화")]
        [SerializeField, Range(0f, 0.15f)] private float breathingAmount = 0f;
        [SerializeField, Range(0.02f, 1f)] private float breathingSpeed = 0.13f;

        [Header("화면 효과 (색은 바꾸지 않음)")]
        [SerializeField, Range(0f, 1f)] private float vignette = 0.45f;
        [SerializeField, Range(0f, 1f)] private float vignetteSmoothness = 0.5f;
        [Tooltip("깜빡일 때 비네팅이 더 조여드는 정도")]
        [SerializeField, Range(0f, 0.4f)] private float vignettePulse = 0.15f;
        [SerializeField, Range(0f, 1f)] private float filmGrain = 0.1f;
        [Tooltip("램프/모니터가 주변으로 번지는 빛(블룸). 램프에만 생기고 텍스처 색은 바꾸지 않는다.")]
        [SerializeField, Range(0f, 3f)] private float lampBloom = 0.35f;
        [Tooltip("램프가 얼마나 밝게 빛나는지 (1 = 텍스처 색 그대로, 클수록 번짐이 강함)")]
        [SerializeField, Range(1f, 5f)] private float lampGlow = 1.25f;
        [Tooltip("화면 전체를 오래된 사진처럼 따뜻하게. 0이면 텍스처 색 그대로 (참고 이미지 느낌은 0.3~0.5)")]
        [SerializeField, Range(0f, 1f)] private float warmth = 0f;

        [Header("램프 갓/전구 모양")]
        [Tooltip("천장 램프(LightGlow 등) 표면 색. 원래 주황 발광색 대신 바랜 백열등 색을 쓴다.")]
        [SerializeField] private Color lampSurfaceColor = new(0.82f, 0.76f, 0.66f, 1f);
        [Tooltip("램프 표면이 어둠을 무시하고 빛나는 정도 (0 = 일반 물체처럼, 1 = 항상 밝음)")]
        [SerializeField, Range(0f, 1f)] private float lampSelfLight = 0.55f;

        [Header("손님 캐릭터")]
        [Tooltip("손님 캐릭터 텍스처에 곱하는 밝기 (1 = 그대로). 색조는 그대로, 어둡기만 하다.")]
        [SerializeField, Range(0.2f, 1f)] private float characterBrightness = 0.85f;

        [Header("변환 제외")]
        [Tooltip("셰이더 이름에 이 글자가 들어가면 변환하지 않는다 (UI, 글자, 파티클 등)")]
        [SerializeField] private string[] skipShaderKeywords = { "TextMeshPro", "TMP", "UI/", "Sprite", "Particle", "Skybox", "Hidden/" };

        private static readonly int EnabledId = Shader.PropertyToID("_DL_Enabled");
        private static readonly int BrightnessId = Shader.PropertyToID("_DL_Brightness");
        private static readonly int MinBrightnessId = Shader.PropertyToID("_DL_MinBrightness");
        private static readonly int NearId = Shader.PropertyToID("_DL_Near");
        private static readonly int FarId = Shader.PropertyToID("_DL_Far");
        private static readonly int FloorId = Shader.PropertyToID("_DL_FloorY");
        private static readonly int CeilingId = Shader.PropertyToID("_DL_CeilingY");
        private static readonly int CeilingDarkenId = Shader.PropertyToID("_DL_CeilingDarken");
        private static readonly int AmbientId = Shader.PropertyToID("_DL_Ambient");
        private static readonly int GlowBoostId = Shader.PropertyToID("_DL_GlowBoost");
        private static readonly int LightScaleId = Shader.PropertyToID("_DL_LightScale");
        private static readonly int WrapId = Shader.PropertyToID("_DL_Wrap");
        private static readonly int GlowFogId = Shader.PropertyToID("_DL_GlowFog");

        private struct Lamp
        {
            public Light light;
            public float baseIntensity;
            public Color originalColor;
            public LightShadows originalShadows;
            public float flickerEnd;
            public float nextFlicker;
            public float seed;
            public bool dead; // 가끔 한동안 꺼져 있는 등
        }
        private readonly Dictionary<Material, Material> converted = new();
        private readonly Dictionary<Renderer, Material[]> originalMaterials = new();
        private readonly List<Lamp> lamps = new();
        private readonly List<UniversalAdditionalCameraData> postFxEnabledCameras = new();
        private readonly List<Light> disabledLights = new();
        private readonly List<Volume> disabledVolumes = new();
        private bool originalFog;
        private Volume volume;
        private VolumeProfile profile;
        private Vignette vignetteFx;
        private Bloom bloomFx;
        private FilmGrain grainFx;
        private ColorAdjustments colorFx;

        private float nextFlickerTime;
        private float flickerEndTime;
        private float flickerSeed;
        private float flickerStrength;
        private bool blackout;
        private float nextScanTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            EnsureFor(SceneManager.GetActiveScene());
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => EnsureFor(scene);

        private static void EnsureFor(Scene scene)
        {
            if (!scene.IsValid() || System.Array.IndexOf(AutoScenes, scene.name) < 0) return;
            if (FindAnyObjectByType<HorrorAtmosphere>(FindObjectsInactive.Include) != null) return;
            GameObject go = new GameObject("Horror Atmosphere (auto)");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<HorrorAtmosphere>();
        }

        /// <summary>씬에 저장된 값이 예전 버전이면 코드 기본값으로 덮어쓴다.</summary>
        private void ApplyPresetIfOutdated()
        {
            if (presetVersion >= PresetVersion) return;
            Shader keepShader = flatShader;
            VolumeProfile keepProfile = profileAsset;
            Volume keepVolume = bakedVolume;
            GameObject temp = new GameObject("HorrorAtmosphere Defaults");
            temp.hideFlags = HideFlags.HideAndDontSave;
            temp.SetActive(false); // 비활성 상태라 OnEnable이 실행되지 않는다
            HorrorAtmosphere defaults = temp.AddComponent<HorrorAtmosphere>();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(defaults), this);
            if (Application.isPlaying) Destroy(temp); else DestroyImmediate(temp);
            if (keepShader != null) flatShader = keepShader;
            profileAsset = keepProfile;
            bakedVolume = keepVolume;
            presetVersion = PresetVersion;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (presetVersion >= PresetVersion || Application.isPlaying) return;
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this == null) return;
                ApplyPresetIfOutdated();
                UnityEditor.EditorUtility.SetDirty(this);
            };
        }
#endif

        private void OnEnable()
        {
            if (!gameObject.activeInHierarchy) return;
            if (!Application.isPlaying)
            {
                // 에디터(플레이 전)에서도 씬 화면이 게임과 같게 보이도록 전역 값만 넣는다.
                Instance = this;
                if (flatShader == null) flatShader = Shader.Find("DeadLetter/FlatDark");
                if (profileAsset != null) FetchFx(profileAsset);
                PushGlobals(1f, 0f);
                return;
            }
            ApplyPresetIfOutdated();
            Instance = this;
            if (flatShader == null)
                flatShader = Shader.Find("DeadLetter/FlatDark");

            TurnOffOldLighting();
            CreateVolume();
            ConvertAll();
            ScheduleFlicker();
            PushGlobals(1f, 0f);

            Debug.Log($"[HorrorAtmosphere] 켜짐: 셰이더 {(flatShader != null ? flatShader.name : "없음!")}, " +
                      $"천장 등 {lamps.Count}개(그림자 {(lampShadows ? "켬" : "끔")}), 끈 조명 {disabledLights.Count}개, " +
                      $"끈 볼륨 {disabledVolumes.Count}개, 변환한 재질 {converted.Count}개, " +
                      $"후처리 켠 카메라 {postFxEnabledCameras.Count}개");
            if (flatShader == null || !flatShader.isSupported)
                Debug.LogError("[HorrorAtmosphere] DeadLetter/FlatDark 셰이더를 쓸 수 없습니다. Console의 셰이더 오류를 확인하세요.");
        }

        private void OnDisable()
        {
            Shader.SetGlobalFloat(EnabledId, 0f);
            if (Application.isPlaying)
                RestoreAll();
            if (Instance == this) Instance = null;
        }

        /// <summary>새로 생성된 물체(손님 캐릭터 등)에 바로 적용한다.</summary>
        public static void ApplyTo(GameObject root, bool isCharacter = false)
        {
            if (!Application.isPlaying || Instance == null || !Instance.isActiveAndEnabled || root == null) return;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                // 캐릭터는 조명 셰이더로 바꾸지 않는다: 원래 텍스쳐(Unlit) 그대로, 밝기만 살짝 낮춤
                if (isCharacter) Instance.DarkenCharacter(r);
                else Instance.Convert(r);
            }
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private MaterialPropertyBlock characterBlock;

        private void DarkenCharacter(Renderer r)
        {
            characterBlock ??= new MaterialPropertyBlock();
            r.GetPropertyBlock(characterBlock);
            float k = characterBrightness;
            characterBlock.SetColor(BaseColorId, new Color(k, k, k, 1f));
            r.SetPropertyBlock(characterBlock);
        }

        private void Update()
        {
            if (!Application.isPlaying)
            {
                PushGlobals(1f, 0f);
                return;
            }
            float t = Time.time;
            float b = 1f;
            float pulse = 0f;

            // 숨쉬듯 아주 천천히 밝아졌다 어두워졌다
            b *= 1f - breathingAmount * (0.5f + 0.5f * Mathf.Sin(t * breathingSpeed * Mathf.PI * 2f));

            // 형광등 깜빡임
            if (flicker)
            {
                if (t >= nextFlickerTime && t > flickerEndTime)
                {
                    flickerEndTime = t + Random.Range(0.35f, 1.1f);
                    flickerSeed = Random.value * 100f;
                    flickerStrength = Random.Range(flickerDepth.x, flickerDepth.y);
                    blackout = Random.value < blackoutChance;
                    ScheduleFlicker();
                }
                if (t < flickerEndTime)
                {
                    float n = Mathf.PerlinNoise(flickerSeed, t * 28f);
                    float dip = n > 0.55f ? flickerStrength : flickerStrength * 0.25f;
                    if (blackout && n > 0.7f) dip = 0.92f;
                    b *= 1f - dip;
                    pulse = dip;
                }
            }

            PushGlobals(b, pulse);

            // 나중에 생성된 물체(상자, 소품 등)도 주기적으로 변환
            if (t >= nextScanTime)
            {
                nextScanTime = t + 1.5f;
                ConvertAll();
            }
        }

        // 다른 연출(끝없는 복도)이 잠깐 시야 거리를 확 줄일 때: 0 = 평소, 1 = FogNear~FogFar 너머는 완전히 검게
        public static float FogWeight;
        public static float FogNear = 1f, FogFar = 4.5f;

        public const string BrightnessPreference = "dead_letter.brightness";
        private static float userBrightness = -1f;
        /// <summary>설정의 '밝기' (0~1, 기본 0.5) → 화면 밝기 배율 (0.55 ~ 1.6)</summary>
        public static float UserBrightness
        {
            get
            {
                if (userBrightness < 0f) SetUserBrightness01(PlayerPrefs.GetFloat(BrightnessPreference, 0.5f));
                return userBrightness;
            }
        }
        public static void SetUserBrightness01(float v)
        {
            v = Mathf.Clamp01(v);
            userBrightness = v < 0.5f ? Mathf.Lerp(0.55f, 1f, v / 0.5f) : Mathf.Lerp(1f, 1.6f, (v - 0.5f) / 0.5f);
        }

        private void PushGlobals(float dynamicBrightness, float pulse)
        {
            float fw = Mathf.Clamp01(FogWeight);
            Shader.SetGlobalFloat(EnabledId, 1f);
            Shader.SetGlobalFloat(BrightnessId, brightness * dynamicBrightness * UserBrightness);
            Shader.SetGlobalFloat(MinBrightnessId, Mathf.Lerp(minBrightness, 0f, fw));
            Shader.SetGlobalFloat(NearId, Mathf.Lerp(nearDistance, FogNear, fw));
            Shader.SetGlobalFloat(FarId, Mathf.Lerp(farDistance, FogFar, fw));
            Shader.SetGlobalFloat(GlowFogId, fw);
            Shader.SetGlobalFloat(FloorId, floorY);
            Shader.SetGlobalFloat(CeilingId, ceilingY);
            Shader.SetGlobalFloat(CeilingDarkenId, ceilingDarken);
            Shader.SetGlobalFloat(AmbientId, ambient);
            Shader.SetGlobalFloat(LightScaleId, lightScale);
            Shader.SetGlobalFloat(WrapId, lightWrap);
            Shader.SetGlobalFloat(GlowBoostId, lampGlow);
            if (bloomFx != null) bloomFx.intensity.value = lampBloom;
            if (grainFx != null) grainFx.intensity.value = filmGrain;
            if (colorFx != null)
            {
                colorFx.colorFilter.value = Color.Lerp(Color.white, new Color(1f, 0.9f, 0.72f), warmth);
                colorFx.saturation.value = -25f * warmth;
            }
            PushLamps(pulse);

            if (vignetteFx != null)
                vignetteFx.intensity.value = Mathf.Clamp01(vignette + vignettePulse * pulse);
        }

        /// <summary>등마다 깜빡임: 실제 조명의 세기를 바꾼다 (그림자도 같이 깜빡인다).</summary>
        // 다른 연출(HorrorEvents 의 전등 깜빡임 등)이 잠깐 곱하는 밝기
        private static readonly Dictionary<Light, float> ExternalMultipliers = new();
        private const float CorridorLightMultiplier = 0.5f;   // (v153) 복도 기본 밝기 더 낮춤 (친구 수정 0.7 → 0.5)

        /// <summary>등 하나의 밝기를 잠깐 바꾼다 (1 이면 원래대로).</summary>
        public static void SetLightMultiplier(Light light, float multiplier)
        {
            if (light == null) return;
            if (multiplier >= 0.999f) ExternalMultipliers.Remove(light);
            else ExternalMultipliers[light] = Mathf.Max(0f, multiplier);
        }

        public static bool ControlsLight(Light light)
        {
            if (Instance == null || !Instance.isActiveAndEnabled || light == null) return false;
            foreach (Lamp l in Instance.lamps) if (l.light == light) return true;
            return false;
        }

        private void PushLamps(float globalDip)
        {
            float t = Time.time;
            for (int i = 0; i < lamps.Count; i++)
            {
                Lamp lamp = lamps[i];
                if (lamp.light == null) continue;
                float k = 1f;
                if (perLampFlicker && Application.isPlaying)
                {
                    if (t >= lamp.nextFlicker && t > lamp.flickerEnd)
                    {
                        lamp.dead = Random.value < 0.12f;              // 가끔 몇 초간 완전히 꺼짐
                        lamp.flickerEnd = t + (lamp.dead ? Random.Range(1.5f, 4f) : Random.Range(0.2f, 0.8f));
                        lamp.nextFlicker = lamp.flickerEnd + Random.Range(4f, 18f);
                        lamp.seed = Random.value * 100f;
                    }
                    if (t < lamp.flickerEnd)
                    {
                        float noise = Mathf.PerlinNoise(lamp.seed, t * 35f);
                        k = lamp.dead ? (noise > 0.85f ? 0.6f : 0.03f) : (noise > 0.5f ? 0.25f : 0.9f);
                    }
                    lamps[i] = lamp;
                }
                if (ExternalMultipliers.TryGetValue(lamp.light, out float external)) k *= external;
                string lightName = lamp.light.name;
                if (lightName == "Hall Amber Light" || lightName.Contains("Corridor Light"))
                    k *= CorridorLightMultiplier;
                lamp.light.intensity = lamp.baseIntensity * k;
                lamp.light.shadows = lampShadows && !lamp.light.name.Contains("Room Fill") ? LightShadows.Soft : LightShadows.None;
            }
        }

        private void ScheduleFlicker()
        {
            nextFlickerTime = Time.time + Random.Range(flickerInterval.x, Mathf.Max(flickerInterval.x, flickerInterval.y));
        }

        // ---------- 기존 조명/효과 끄기 ----------

        private void TurnOffOldLighting()
        {
            lamps.Clear();
            foreach (Light l in FindObjectsByType<Light>(FindObjectsInactive.Include))
            {
                if (!l.enabled) continue;
                if (l.type == LightType.Point || l.type == LightType.Spot)
                {
                    // 천장 등은 그대로 켜 두고 그림자만 켠다. 색은 흰색으로(셰이더도 색은 무시함).
                    lamps.Add(new Lamp
                    {
                        light = l,
                        baseIntensity = l.intensity,
                        originalColor = l.color,
                        originalShadows = l.shadows,
                        seed = Random.value * 100f,
                        nextFlicker = Time.time + Random.Range(3f, 15f)
                    });
                    l.color = Color.white;
                    // 방 보조광(Room Fill)은 그림자 없이 구석을 살짝 밝히는 용도
                    l.shadows = lampShadows && !l.name.Contains("Room Fill") ? LightShadows.Soft : LightShadows.None;
                    l.shadowStrength = 1f;
                    l.shadowBias = 0.03f;
                    l.shadowNormalBias = 0.3f;
                    continue;
                }
                // 해/방향광 등 나머지는 끈다
                l.enabled = false;
                disabledLights.Add(l);
            }

            // 화면 효과(비네팅, 그레인)가 보이도록 카메라의 후처리를 켠다
            foreach (Camera cam in FindObjectsByType<Camera>(FindObjectsInactive.Include))
            {
                if (cam.TryGetComponent(out UniversalAdditionalCameraData data) && !data.renderPostProcessing)
                {
                    data.renderPostProcessing = true;
                    postFxEnabledCameras.Add(data);
                }
            }

            foreach (Volume v in FindObjectsByType<Volume>(FindObjectsInactive.Include))
            {
                if (v == volume || v == bakedVolume || !v.enabled) continue;
                v.enabled = false;
                disabledVolumes.Add(v);
            }

            originalFog = RenderSettings.fog;
            RenderSettings.fog = false;
        }

        private void FetchFx(VolumeProfile p)
        {
            p.TryGet(out vignetteFx);
            p.TryGet(out bloomFx);
            p.TryGet(out colorFx);
            p.TryGet(out grainFx);
        }

        private void CreateVolume()
        {
            if (bakedVolume != null && profileAsset != null)
            {
                volume = bakedVolume;
                volume.enabled = true;
                FetchFx(profileAsset);
                return;
            }
            if (volume != null) { volume.enabled = true; return; }

            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "Horror Atmosphere (runtime)";
            FillProfile(profile);

            GameObject go = new GameObject("Horror Atmosphere Volume");
            go.transform.SetParent(transform, false);
            volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 100f;
            volume.sharedProfile = profile;
        }

        /// <summary>화면 효과(톤매핑 끔, 비네팅, 램프 블룸, 색 보정, 필름 그레인)를 프로필에 넣는다.</summary>
        public void FillProfile(VolumeProfile target)
        {
            VolumeProfile profile = target;

            Tonemapping tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.None); // 색을 바꾸는 톤매핑 끄기

            vignetteFx = profile.Add<Vignette>(true);
            vignetteFx.color.Override(Color.black);
            vignetteFx.intensity.Override(vignette);
            vignetteFx.smoothness.Override(vignetteSmoothness);
            vignetteFx.rounded.Override(false);

            // 블룸: 1보다 밝은(HDR) 픽셀만 번진다 → 텍스처는 1 이하라 영향 없고, 램프만 빛이 번진다
            bloomFx = profile.Add<Bloom>(true);
            bloomFx.threshold.Override(1.05f);
            bloomFx.intensity.Override(lampBloom);
            bloomFx.scatter.Override(0.7f);
            bloomFx.tint.Override(Color.white);
            bloomFx.highQualityFiltering.Override(true);

            colorFx = profile.Add<ColorAdjustments>(true);
            colorFx.colorFilter.Override(Color.white);
            colorFx.saturation.Override(0f);
            colorFx.postExposure.Override(0f);
            colorFx.contrast.Override(0f);
            colorFx.hueShift.Override(0f);

            FilmGrain grain = grainFx = profile.Add<FilmGrain>(true);
            grain.type.Override(FilmGrainLookup.Medium3);
            grain.intensity.Override(filmGrain);
            grain.response.Override(0.75f);
        }

        public void SetBakedVolume(VolumeProfile asset, Volume v)
        {
            profileAsset = asset;
            bakedVolume = v;
        }

        public Shader FlatShader
        {
            get
            {
                if (flatShader == null) flatShader = Shader.Find("DeadLetter/FlatDark");
                return flatShader;
            }
            set => flatShader = value;
        }

        // ---------- 재질 변환 ----------

        private void ConvertAll()
        {
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                Convert(r);
        }

        private void Convert(Renderer r)
        {
            if (r == null || flatShader == null) return;
            if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer || r is SpriteRenderer) return;
            if (r is SkinnedMeshRenderer) return; // 캐릭터(스킨 메시)는 원래 텍스쳐 그대로
            if (originalMaterials.ContainsKey(r)) return;

            Material[] src = r.sharedMaterials;
            if (src == null || src.Length == 0) return;

            Material[] dst = new Material[src.Length];
            bool changed = false;
            for (int i = 0; i < src.Length; i++)
            {
                dst[i] = ConvertMaterial(src[i]);
                changed |= dst[i] != src[i];
            }
            if (!changed) return;

            originalMaterials[r] = src;
            r.sharedMaterials = dst;
        }

        /// <summary>손님 캐릭터 재질이 바뀐 경우 등, 다시 변환해야 할 때</summary>
        public void Forget(Renderer r)
        {
            if (r != null) originalMaterials.Remove(r);
        }

        private Material ConvertMaterial(Material src)
        {
            if (src == null) return null;
            if (src.shader == flatShader) return src;
            if (converted.TryGetValue(src, out Material cached)) return cached;
            Material result = BuildFlat(src);
            converted[src] = result;
            return result;
        }

        /// <summary>
        /// 원래 재질에서 텍스처/색만 가져와 FlatDark 재질을 새로 만든다.
        /// 변환하지 않는 재질(UI, 반투명 등)이면 원래 재질을 그대로 돌려준다.
        /// </summary>
        public Material BuildFlat(Material src)
        {
            if (src == null) return null;
            if (FlatShader == null || src.shader == flatShader) return src;

            string shaderName = src.shader != null ? src.shader.name : string.Empty;
            foreach (string k in skipShaderKeywords)
            {
                if (!string.IsNullOrEmpty(k) && shaderName.Contains(k))
                {
                    return src;

                }
            }

            bool transparent = src.renderQueue >= 3000 ||
                               (src.HasProperty("_Surface") && src.GetFloat("_Surface") > 0.5f);
            if (transparent)
            {
                return src; // 반투명 재질은 그대로 둔다

            }

            Material m = new Material(flatShader) { name = src.name + " (Flat)" };

            string texProp = FirstTextureProperty(src, "_BaseMap", "_MainTex", "_BASE_COLOR_MAP", "_base_color_map", "_Albedo");
            if (texProp != null)
            {
                m.SetTexture("_BaseMap", src.GetTexture(texProp));
                m.SetTextureScale("_BaseMap", src.GetTextureScale(texProp));
                m.SetTextureOffset("_BaseMap", src.GetTextureOffset(texProp));
            }

            Color col = Color.white;
            if (src.HasProperty("_BaseColor")) col = src.GetColor("_BaseColor");
            else if (src.HasProperty("_Color")) col = src.GetColor("_Color");

            float self = 0f;
            bool lampLike = src.name.Contains("Glow") || src.name.Contains("Lamp") || src.name.Contains("Light");
            bool screenLike = src.name.Contains("Screen") || src.name.Contains("Monitor");
            bool emissive = src.HasProperty("_EmissionColor") && (src.IsKeywordEnabled("_EMISSION") || lampLike || screenLike);
            if (emissive)
            {
                Color e = src.GetColor("_EmissionColor");
                float eMax = Mathf.Max(e.r, Mathf.Max(e.g, e.b));
                bool hasTex = texProp != null && src.GetTexture(texProp) != null;
                if (eMax > 0.01f && !hasTex)
                {
                    if (lampLike && !screenLike)
                    {
                        // 램프: 형광 주황 대신 바랜 백열등 색, 은은하게
                        col = lampSurfaceColor;
                        self = lampSelfLight;
                    }
                    else
                    {
                        // 모니터 등: 원래 색조는 유지하되 어둡게
                        Color eNorm = e / Mathf.Max(1f, eMax);
                        col = new Color(Mathf.Max(col.r, eNorm.r), Mathf.Max(col.g, eNorm.g), Mathf.Max(col.b, eNorm.b), col.a) * 0.8f;
                        self = 0.4f;
                    }
                }
            }
            m.SetColor("_BaseColor", col);
            m.SetFloat("_SelfBrightness", self);

            if (src.HasProperty("_AlphaClip") && src.GetFloat("_AlphaClip") > 0.5f && src.HasProperty("_Cutoff"))
                m.SetFloat("_Cutoff", src.GetFloat("_Cutoff"));
            if (src.HasProperty("_Cull"))
                m.SetFloat("_Cull", src.GetFloat("_Cull"));

            return m;
        }

        private static string FirstTextureProperty(Material m, params string[] names)
        {
            foreach (string n in names)
                if (m.HasProperty(n) && m.GetTexture(n) != null)
                    return n;
            foreach (string n in names)
                if (m.HasProperty(n))
                    return n;
            return null;
        }

        // ---------- 되돌리기 ----------

        private void RestoreAll()
        {
            foreach (var pair in originalMaterials)
                if (pair.Key != null)
                    pair.Key.sharedMaterials = pair.Value;
            originalMaterials.Clear();

            foreach (Light l in disabledLights)
                if (l != null) l.enabled = true;
            disabledLights.Clear();

            foreach (Lamp lamp in lamps)
            {
                if (lamp.light == null) continue;
                lamp.light.intensity = lamp.baseIntensity;
                lamp.light.color = lamp.originalColor;
                lamp.light.shadows = lamp.originalShadows;
            }
            lamps.Clear();

            foreach (Volume v in disabledVolumes)
                if (v != null) v.enabled = true;
            disabledVolumes.Clear();

            RenderSettings.fog = originalFog;
            if (volume != null) volume.enabled = false;

            foreach (UniversalAdditionalCameraData data in postFxEnabledCameras)
                if (data != null) data.renderPostProcessing = false;
            postFxEnabledCameras.Clear();
        }

        private void OnDestroy()
        {
            foreach (var pair in converted)
                if (pair.Value != null && pair.Value != pair.Key)
                    Destroy(pair.Value);
            converted.Clear();
            if (profile != null) Destroy(profile);
        }
    }
}
