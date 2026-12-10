using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// 패치를 덮어쓰고 유니티를 켜면 메뉴를 누르지 않아도 자동으로 설정을 적용한다.
    /// - 공포 분위기 셰이더를 빌드에 항상 포함 (Always Included Shaders)
    /// - SSAO(구석·접촉 그림자)를 '색은 그대로, 밝기만' 방식(After Opaque)으로 설정
    /// - 손님 캐릭터 설정(Setup Customers)을 패치 버전마다 한 번 자동 실행
    /// - 복도 2.5배 연장 (한 번만, 실행 전 씬 백업)
    /// - 공포 분위기를 씬에 저장 (재질/조명/화면 효과, 실행 전 씬 백업)
    /// 공포 분위기 자체는 HorrorAtmosphere가 플레이할 때 자동으로 만들어지고 최신 기본값을 쓴다.
    /// </summary>
    [InitializeOnLoad]
    public static class DeadLetterAutoSetup
    {
        // 패치할 때마다 올린다. 프로젝트에 저장된 번호보다 크면 자동 설정을 한 번 실행한다.
        private const int SetupVersion = 69;   // v135: 컨베이어 입출구 다시
        private const string VersionFile = "Assets/Editor/DeadLetterAutoSetup.version.txt";
        private const string ShaderName = "DeadLetter/FlatDark";
        private static readonly string[] RendererDataPaths =
            { "Assets/Settings/PC_Renderer.asset", "Assets/Settings/Mobile_Renderer.asset" };

        private const string GameScenePath = "Assets/Scenes/SampleScene.unity";
        private static bool running;
        private static bool resumePlay;

        static DeadLetterAutoSetup()
        {
            EditorApplication.delayCall += RunIfNeeded;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        /// <summary>
        /// 아직 적용 안 된 상태에서 Play 를 누르면: 플레이를 잠깐 멈추고 적용한 뒤 자동으로 다시 플레이한다.
        /// </summary>
        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.ExitingEditMode || running || !NeedsSetup()) return;
            EditorApplication.isPlaying = false;
            resumePlay = true;
            EditorApplication.delayCall += RunIfNeeded;
        }

        /// <summary>버전이 낮거나, 게임 씬 파일에 적용 표시가 없으면 true (예: 친구가 예전 씬을 받아온 경우)</summary>
        private const string AttemptKey = "DeadLetterAutoSetup.AttemptedVersion";

        /// <summary>자동 적용이 안 됐을 때 메뉴에서 직접 실행</summary>
        [MenuItem("Tools/DEAD LETTER/수정본 지금 적용하기")]
        public static void ForceRun()
        {
            SessionState.SetInt(AttemptKey, 0);
            WriteVersion(0);
            RunIfNeeded();
        }

        private static bool NeedsSetup()
        {
            // 이번 유니티 실행 중에 이미 한 번 시도했으면 다시 하지 않는다 (무한 반복 방지)
            if (SessionState.GetInt(AttemptKey, 0) >= SetupVersion) return false;
            if (ReadVersion() < SetupVersion) return true;
            try
            {
                if (!File.Exists(GameScenePath)) return false;
                string text = File.ReadAllText(GameScenePath);
                return !text.Contains(CorridorExtender.MarkerName) || !text.Contains(HorrorAtmosphereSetup.AppliedMarker)
                       || !text.Contains(CorridorExtender.UserCorridorMarker)
                       || !text.Contains(CorridorExtender.ExtraMarkerName)
                       || !text.Contains(LightingAndBoundsSetup.Marker)
                       || !text.Contains(CounterGlassAndCleanupSetup.Marker)
                       || !text.Contains(LayoutAndDeskSetup.Marker)
                       || !text.Contains(WorkshopFitSetup.Marker)
                       || !text.Contains(WorkshopFit2Setup.Marker)
                       || !text.Contains(BoxPlacementFixSetup.Marker)
                       || !text.Contains(InteractableFitSetup.Marker)
                       || !text.Contains(InvisibleBoxPurgeSetup.Marker)
                       || !text.Contains(BoxMonitorGlassSetup.Marker)
                       || !text.Contains(MonitorKeyboardFixSetup.Marker)
                       || !text.Contains(CounterFinalFixSetup.Marker)
                       || !text.Contains(GlassShelfAlignSetup.Marker)
                       || !text.Contains(ConveyorBoxRemoveSetup.Marker)
                       || !text.Contains(KeyboardForceSetup.Marker)
                       || !text.Contains(CounterRedoSetup.Marker)
                       || !text.Contains(ConveyorClearSetup.Marker)
                       || !text.Contains(Day23ObjectSetup.Marker)
                       || !text.Contains(MapFixV85Setup.Marker)
                       || !text.Contains(MapFixV85Setup.EmbedMarker)
                       || !text.Contains(MapFixV85Setup.DimMarker)
                       || !text.Contains(MapFixV85Setup.RevertMarker)
                       || !text.Contains(MapFixV85Setup.DoorwayMarker)
                       || !text.Contains(MapFixV85Setup.LowObstacleMarker)
                       || !text.Contains(MapFixV85Setup.PantryFloorMarker)
                       || !text.Contains(MapFixV85Setup.V99Marker)
                       || !text.Contains(MapFixV85Setup.V101Marker)
                       || !text.Contains(MapFixV85Setup.LintelMarker)
                       || !text.Contains(MapFixV85Setup.HiddenPropsMarker)
                       || !HorrorEventsSetup.IsInstalled(text);
            }
            catch { return false; }
        }

        private static void RunIfNeeded()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                if (!EditorApplication.isPlaying) EditorApplication.delayCall += RunIfNeeded;
                return;
            }

            Step("셰이더 포함", () => EnsureShaderIncluded());
            Step("SSAO", () => ConfigureSsao());

            if (!NeedsSetup()) { ResumePlay(); return; }

            // 저장 안 된 씬이 열려 있으면 먼저 저장한다 (묻지 않음). 이름 없는 새 씬이면 다음에 다시 시도.
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                if (!s.isDirty) continue;
                if (string.IsNullOrEmpty(s.path))
                {
                    Debug.Log("[DeadLetterAutoSetup] 저장되지 않은 새 씬이 열려 있어 자동 설정을 미뤘습니다. 씬을 저장하거나 닫으면 바로 적용됩니다.");
                    EditorSceneManager.sceneSaved -= OnSceneSaved;
                    EditorSceneManager.sceneSaved += OnSceneSaved;
                    EditorSceneManager.sceneClosed -= OnSceneClosed;
                    EditorSceneManager.sceneClosed += OnSceneClosed;
                    resumePlay = false;
                    return;
                }
                EditorSceneManager.SaveScene(s);
            }

            running = true;
            SessionState.SetInt(AttemptKey, SetupVersion);
            string previous = SceneManager.GetActiveScene().path;
            bool ok = true;
            try
            {
                Step("한글 파일 이름 복구", () => Debug.Log("[DeadLetterAutoSetup] " + Day23ObjectSetup.FixEncodedNames()));
                Step("손님 캐릭터", () => ok = CustomerCharacterSetup.Run(false));
                Step("복도/맵", () => Debug.Log("[DeadLetterAutoSetup] 복도 연장: " + CorridorExtender.Run(false)));
                Step("사용자 복도 메시", () => Debug.Log("[DeadLetterAutoSetup] 사용자 복도: " + CorridorExtender.RunUserCorridor()));
                Step("복도 추가 연장", () => Debug.Log("[DeadLetterAutoSetup] 복도 추가 연장: " + CorridorExtender.RunExtra()));
                Step("공포 분위기", () => Debug.Log("[DeadLetterAutoSetup] 공포 분위기: " + HorrorAtmosphereSetup.Bake(false)));
                Step("2·3일차 오브젝트", () => Debug.Log("[DeadLetterAutoSetup] " + Day23ObjectSetup.Run(false)));
                Step("공포 요소", () => Debug.Log("[DeadLetterAutoSetup] " + HorrorEventsSetup.Run(false)));
                Step("조명 품질/출입문 막기", () => Debug.Log("[DeadLetterAutoSetup] " + LightingAndBoundsSetup.Run()));
                Step("우편함 텍스쳐", () => Debug.Log("[DeadLetterAutoSetup] " + MailboxTextureSetup.Run()));
                Step("창구 유리벽/투명 블록 정리", () => Debug.Log("[DeadLetterAutoSetup] " + CounterGlassAndCleanupSetup.Run()));
                Step("책상 크기/작업실 배치/우편함", () => Debug.Log("[DeadLetterAutoSetup] " + LayoutAndDeskSetup.Run()));
                Step("작업실 벽 맞추기/유리벽", () => Debug.Log("[DeadLetterAutoSetup] " + WorkshopFitSetup.Run()));
                Step("컨베이어 ㅁ자/작업대 구석/우편함/창고 박스", () => Debug.Log("[DeadLetterAutoSetup] " + WorkshopFit2Setup.Run()));
                Step("컨베이어 위 상자/창고 박스 위치", () => Debug.Log("[DeadLetterAutoSetup] " + BoxPlacementFixSetup.Run()));
                Step("2·3일차 상호작용 오브젝트 크기/뜬 것", () => Debug.Log("[DeadLetterAutoSetup] " + InteractableFitSetup.Run()));
                Step("보이지 않는 상자 정리", () => Debug.Log("[DeadLetterAutoSetup] " + InvisibleBoxPurgeSetup.Run()));
                Step("상자 겹침/창구 모니터 크기/유리벽", () => Debug.Log("[DeadLetterAutoSetup] " + BoxMonitorGlassSetup.Run()));
                Step("창구 키보드 크기/모니터 상호작용 범위", () => Debug.Log("[DeadLetterAutoSetup] " + MonitorKeyboardFixSetup.Run()));
                Step("창구 모니터·키보드/상호작용 범위/유리벽 최종", () => Debug.Log("[DeadLetterAutoSetup] " + CounterFinalFixSetup.Run()));
                Step("유리벽 새로/창고 선반 박스/작업실 상자 각도", () => Debug.Log("[DeadLetterAutoSetup] " + GlassShelfAlignSetup.Run()));
                Step("컨베이어 위 상자 삭제/예전 유리 정리", () => Debug.Log("[DeadLetterAutoSetup] " + ConveyorBoxRemoveSetup.Run()));
                Step("창구 키보드 줄이기", () => Debug.Log("[DeadLetterAutoSetup] " + KeyboardForceSetup.Run()));
                Step("창구·상자 수정 다시 실행(결과 창 표시)", () => Debug.Log("[DeadLetterAutoSetup] " + CounterRedoSetup.Run()));
                Step("컨베이어 위 상자 지우기(결과 창 표시)", () => Debug.Log("[DeadLetterAutoSetup] " + ConveyorClearSetup.Run()));
                Step("복도 천장 등/탕비실 선반 (결과 창 표시)", () => Debug.Log("[DeadLetterAutoSetup] " + MapFixV85Setup.Run()));
                Step("복도 천장 등 천장에 살짝 묻기", () => Debug.Log("[DeadLetterAutoSetup] " + MapFixV85Setup.RunLampEmbed()));
                Step("복도 조명 밝기 낮추기", () => Debug.Log("[DeadLetterAutoSetup] " + MapFixV85Setup.RunCorridorDim()));
                // v91 의 임시 맵 바닥 정리는 문을 못 지나가게 만들어서 자동 실행에서 빼고 되돌림
                Step("임시 맵 바닥 원래대로 (결과 창 표시)", () => Debug.Log("[DeadLetterAutoSetup] " + MapFixV85Setup.RunRevertOldFloors()));
                Step("문 통로 걸림 없애기 (결과 창 표시)", () => Debug.Log("[DeadLetterAutoSetup] " + MapFixV85Setup.RunClearDoorways()));
                Step("문 앞 낮은 턱 없애기 (결과 창 표시)", () => Debug.Log("[DeadLetterAutoSetup] " + MapFixV85Setup.RunClearLowObstacles()));
                Step("탕비실 바닥 높이 맞추기 (결과 창 표시)", () => Debug.Log("[DeadLetterAutoSetup] " + MapFixV85Setup.RunAlignPantryFloor()));
                Step("문 근처 충돌 되돌리기/탕비실 바닥 보이는 것만 올리기 (결과 창 표시)", () => Debug.Log("[DeadLetterAutoSetup] " + MapFixV85Setup.RunV99()));
                Step("탕비실 가구 판정 정확히 원래대로 (결과 창 표시)", () => Debug.Log("[DeadLetterAutoSetup] " + MapFixV85Setup.RunV101()));
                Step("문 윗틀 높이 (결과 창 표시)", () => Debug.Log("[DeadLetterAutoSetup] " + MapFixV85Setup.RunRaiseLintels()));
                Step("비밀의 방 임시 소품 끄기", () => Debug.Log("[DeadLetterAutoSetup] " + MapFixV85Setup.RunHideHiddenProps()));
                // (v137) 컨베이어 입출구는 이제 게임 실행 중에 직접 만듦 (DeadLetterRuntimeFixes)

                if (ok)
                {
                    WriteVersion(SetupVersion);
                    Debug.Log($"[DeadLetterAutoSetup] 모든 수정본을 자동으로 적용했습니다 (버전 {SetupVersion}).");
                }
                else
                {
                    Debug.LogWarning("[DeadLetterAutoSetup] 손님 캐릭터 자동 설정에 실패했습니다. 다음에 유니티를 열 때 다시 시도합니다.");
                }

                // 원래 보던 씬으로 돌아가기 (플레이를 이어서 할 때는 원래 씬에서 시작)
                if (!string.IsNullOrEmpty(previous) && SceneManager.GetActiveScene().path != previous && File.Exists(previous))
                    EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
            }
            finally
            {
                running = false;
            }
            ResumePlay();
        }

        private static void ResumePlay()
        {
            if (!resumePlay) return;
            resumePlay = false;
            EditorApplication.delayCall += () => EditorApplication.isPlaying = true;
        }

        private static void OnSceneSaved(Scene s)
        {
            EditorSceneManager.sceneSaved -= OnSceneSaved;
            EditorApplication.delayCall += RunIfNeeded;
        }

        private static void OnSceneClosed(Scene s)
        {
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            EditorApplication.delayCall += RunIfNeeded;
        }

        // 한 단계가 실패해도 나머지는 계속 진행
        private static void Step(string label, System.Action action)
        {
            try { action(); }
            catch (System.Exception e) { Debug.LogError($"[DeadLetterAutoSetup] '{label}' 단계 오류: {e}"); }
        }

        private static int ReadVersion()
        {
            try
            {
                return File.Exists(VersionFile) && int.TryParse(File.ReadAllText(VersionFile).Trim(), out int v) ? v : 0;
            }
            catch { return 0; }
        }

        private static void WriteVersion(int v)
        {
            File.WriteAllText(VersionFile, v.ToString());
            AssetDatabase.ImportAsset(VersionFile);
        }

        private static void EnsureShaderIncluded()
        {
            Shader shader = Shader.Find(ShaderName);
            if (shader == null) return;

            Object graphicsSettings = AssetDatabase.LoadAssetAtPath<Object>("ProjectSettings/GraphicsSettings.asset");
            if (graphicsSettings == null) return;
            var so = new SerializedObject(graphicsSettings);
            SerializedProperty list = so.FindProperty("m_AlwaysIncludedShaders");
            if (list == null) return;
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                    return;
            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            Debug.Log("[DeadLetterAutoSetup] 공포 분위기 셰이더를 빌드에 항상 포함하도록 설정했습니다.");
        }

        /// <summary>
        /// SSAO를 켜고 'After Opaque'로 설정: 화면을 다 그린 뒤 구석/물체가 맞닿는 곳만 어둡게 곱한다(색조 그대로).
        /// </summary>
        public static void ConfigureSsao()
        {
            bool changed = false;
            foreach (string path in RendererDataPaths)
            {
                var data = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(path);
                if (data == null) continue;
                foreach (ScriptableRendererFeature feature in data.rendererFeatures)
                {
                    if (feature == null || !feature.GetType().Name.Contains("ScreenSpaceAmbientOcclusion")) continue;
                    var so = new SerializedObject(feature);
                    changed |= Set(so, "m_Settings.AfterOpaque", true);
                    changed |= Set(so, "m_Settings.Source", 1);          // Depth Normals
                    changed |= Set(so, "m_Settings.Intensity", 0.6f);
                    changed |= Set(so, "m_Settings.Radius", 0.35f);
                    changed |= Set(so, "m_Settings.Falloff", 25f);
                    so.ApplyModifiedPropertiesWithoutUndo();
                    if (!feature.isActive) { feature.SetActive(true); changed = true; }
                    EditorUtility.SetDirty(feature);
                    EditorUtility.SetDirty(data);
                }
            }
            if (changed) AssetDatabase.SaveAssets();
        }

        private static bool Set(SerializedObject so, string path, object value)
        {
            SerializedProperty p = so.FindProperty(path);
            if (p == null) return false;
            switch (value)
            {
                case bool b when p.propertyType == SerializedPropertyType.Boolean:
                    if (p.boolValue == b) return false; p.boolValue = b; return true;
                case int i when p.propertyType == SerializedPropertyType.Enum:
                    if (p.enumValueIndex == i) return false; p.enumValueIndex = i; return true;
                case int i when p.propertyType == SerializedPropertyType.Integer:
                    if (p.intValue == i) return false; p.intValue = i; return true;
                case float f when p.propertyType == SerializedPropertyType.Float:
                    if (Mathf.Approximately(p.floatValue, f)) return false; p.floatValue = f; return true;
            }
            return false;
        }
    }
}
