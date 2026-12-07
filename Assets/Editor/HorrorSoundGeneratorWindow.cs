using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace DeadLetter.EditorTools
{
    public sealed class HorrorSoundGeneratorWindow : EditorWindow
    {
        private const string OutputFolder = "Assets/Audio/Horror/Generated";
        private HorrorSoundSettings settings;
        private HorrorSoundType selectedType;
        private AudioClip previewClip;
        private float[] samples;
        private string message = "설정을 조정한 뒤 효과음을 생성하세요.";
        private Vector2 scroll;

        [MenuItem("Tools/DEAD LETTER/Horror Sound Generator")]
        private static void Open()
        {
            var window = GetWindow<HorrorSoundGeneratorWindow>("Horror Sound Generator");
            window.minSize = new Vector2(390f, 480f);
            window.Show();
        }

        private void OnEnable()
        {
            settings = HorrorSoundSynthesis.Preset(HorrorSoundType.DoorKnock);
            selectedType = settings.type;
        }

        private void OnDisable()
        {
            StopPreview();
            if (previewClip != null) DestroyImmediate(previewClip);
            previewClip = null;
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("DEAD LETTER · 공포 효과음 제작", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("오래된 우체국의 낮고 부드러운 소리를 만듭니다. 기존 오디오와 게임 로직은 변경하지 않습니다.", MessageType.Info);
            EditorGUILayout.Space(5f);

            HorrorSoundType type = (HorrorSoundType)EditorGUILayout.EnumPopup("효과음 종류", selectedType);
            if (type != selectedType)
            {
                selectedType = type;
                settings = HorrorSoundSynthesis.Preset(type);
                DiscardGenerated();
            }
            if (GUILayout.Button("선택한 효과음 기본값으로 초기화"))
            {
                settings = HorrorSoundSynthesis.Preset(selectedType);
                DiscardGenerated();
            }

            EditorGUI.BeginChangeCheck();
            settings.duration = EditorGUILayout.Slider("재생 길이 (1회, 초)", settings.duration, 0.1f, 15f);
            settings.volume = EditorGUILayout.Slider("음량", settings.volume, 0f, 1f);
            settings.frequency = Mathf.Clamp(EditorGUILayout.FloatField("기본 주파수 (Hz)", settings.frequency), 20f, 4000f);
            settings.pitch = EditorGUILayout.Slider("Pitch", settings.pitch, 0.5f, 2f);
            settings.repeats = EditorGUILayout.IntSlider("반복 횟수", settings.repeats, 1, 12);
            settings.repeatGap = EditorGUILayout.Slider("반복 간격 (초)", settings.repeatGap, 0f, 2f);
            settings.noise = EditorGUILayout.Slider("노이즈 강도", settings.noise, 0f, 1f);
            settings.seed = EditorGUILayout.IntField("랜덤 Seed", settings.seed);
            if (EditorGUI.EndChangeCheck()) DiscardGenerated();

            float total = HorrorSoundSynthesis.TotalSeconds(settings);
            EditorGUILayout.LabelField($"전체 길이: {total:0.00}초 · 44,100Hz · Mono");
            bool tooLong = total > HorrorSoundSynthesis.MaximumSeconds;
            if (tooLong) EditorGUILayout.HelpBox("전체 길이는 120초를 넘을 수 없습니다. 길이, 반복 횟수 또는 간격을 줄이세요.", MessageType.Warning);

            EditorGUILayout.Space(8f);
            using (new EditorGUI.DisabledScope(tooLong))
                if (GUILayout.Button("효과음 생성", GUILayout.Height(32f))) Generate();
            using (new EditorGUI.DisabledScope(previewClip == null))
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("미리 듣기")) PlayPreview();
                if (GUILayout.Button("재생 중지"))
                {
                    StopPreview();
                    message = "미리 듣기 중지됨";
                }
                EditorGUILayout.EndHorizontal();
                if (GUILayout.Button("WAV 파일 저장", GUILayout.Height(28f))) SaveWav();
            }

            EditorGUILayout.Space(6f);
            EditorGUILayout.HelpBox(message, MessageType.None);
            EditorGUILayout.LabelField("저장 폴더", OutputFolder, EditorStyles.miniLabel);
            EditorGUILayout.EndScrollView();
        }

        private void Generate()
        {
            try
            {
                DiscardGenerated();
                settings.type = selectedType;
                settings = HorrorSoundSynthesis.Validate(settings);
                samples = HorrorSoundSynthesis.Render(settings);
                previewClip = HorrorSoundSynthesis.CreateClip(settings, samples);
                message = $"생성됨: {selectedType} · {previewClip.length:0.00}초 · Seed {settings.seed}";
            }
            catch (Exception exception)
            {
                DiscardGenerated();
                message = "생성 실패: " + exception.Message;
                Debug.LogException(exception);
            }
        }

        private void DiscardGenerated()
        {
            StopPreview();
            if (previewClip != null) DestroyImmediate(previewClip);
            previewClip = null;
            samples = null;
        }

        private void PlayPreview()
        {
            try
            {
                StopPreview();
                MethodInfo method = AudioUtilMethod("PlayPreviewClip", "PlayClip");
                if (method == null) throw new MissingMethodException("Unity Editor의 오디오 미리 듣기 함수를 찾을 수 없습니다.");
                ParameterInfo[] parameters = method.GetParameters();
                object[] args = parameters.Length == 3
                    ? new object[] { previewClip, 0, false }
                    : parameters.Length == 2 ? new object[] { previewClip, 0 } : new object[] { previewClip };
                method.Invoke(null, args);
                message = "미리 듣는 중: " + selectedType;
            }
            catch (Exception exception)
            {
                message = "미리 듣기 실패: " + (exception.InnerException?.Message ?? exception.Message);
                Debug.LogException(exception);
            }
        }

        private static void StopPreview()
        {
            try { AudioUtilMethod("StopAllPreviewClips", "StopAllClips")?.Invoke(null, null); }
            catch (Exception exception) { Debug.LogWarning("[Horror Sound Generator] 미리 듣기 정지 실패: " + exception.Message); }
        }

        private static MethodInfo AudioUtilMethod(params string[] names)
        {
            Type audioUtil = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
            if (audioUtil == null) return null;
            foreach (string name in names)
            {
                foreach (MethodInfo method in audioUtil.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (method.Name != name) continue;
                    ParameterInfo[] p = method.GetParameters();
                    if (name.StartsWith("Stop") && p.Length == 0) return method;
                    if (name.StartsWith("Play") && p.Length >= 1 && p.Length <= 3 && p[0].ParameterType == typeof(AudioClip))
                        return method;
                }
            }
            return null;
        }

        private void SaveWav()
        {
            if (samples == null) return;
            try
            {
                EnsureOutputFolder();
                string baseName = $"{selectedType}_{DateTime.Now:yyyyMMdd_HHmmss}_{settings.seed}";
                string path = AssetDatabase.GenerateUniqueAssetPath($"{OutputFolder}/{baseName}.wav");
                // CreateNew also protects a file that appears between choosing the name and writing it.
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                    HorrorSoundSynthesis.WritePcm16Wav(stream, samples);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                AudioClip imported = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (imported == null || imported.channels != 1 || imported.frequency != HorrorSoundSynthesis.SampleRate)
                    throw new InvalidOperationException("WAV 저장 후 AudioClip 임포트 확인에 실패했습니다: " + path);
                EditorGUIUtility.PingObject(imported);
                message = "저장 및 임포트 완료: " + path;
                Debug.Log("[Horror Sound Generator] " + message);
            }
            catch (Exception exception)
            {
                message = "WAV 저장 실패: " + exception.Message;
                Debug.LogException(exception);
            }
        }

        private static void EnsureOutputFolder()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Audio")) AssetDatabase.CreateFolder("Assets", "Audio");
            if (!AssetDatabase.IsValidFolder("Assets/Audio/Horror")) AssetDatabase.CreateFolder("Assets/Audio", "Horror");
            if (!AssetDatabase.IsValidFolder(OutputFolder)) AssetDatabase.CreateFolder("Assets/Audio/Horror", "Generated");
        }
    }
}
