using System.Collections.Generic;
using System.Linq;
using DeadLetter.Interaction;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.EditorTools
{
    /// <summary>
    /// v77 — 컨베이어 벨트 위(또는 그 위 공중)의 장식 상자를 씬에서 삭제(끔).
    /// 업무용 박스(창고 빈 박스·포장 박스)·물품·단말·우편함 등은 그대로.
    /// 끝나면 지운 목록을 창으로 보여 줌. 메뉴 Tools > DEAD LETTER > 컨베이어 위 상자 지우기 로 다시 실행 가능.
    /// </summary>
    public static class ConveyorClearSetup
    {
        public const string Marker = "Conveyor Clear (v77)";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        public static string Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (scene.isDirty) return "취소됨";
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            if (scene.GetRootGameObjects().Any(g => g.name == Marker)) return "이미 적용되어 있습니다.";
            string r = Clear(false);
            var marker = new GameObject(Marker) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return r;
        }

        [MenuItem("Tools/DEAD LETTER/컨베이어 위 상자 지우기")]
        public static void RunFromMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            Clear(true);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static string Clear(bool showDialog)
        {
            List<Renderer> boxes = SceneNameUtil.FindBoxesOverConveyor(out Bounds cb, out string cname);
            var names = new List<string>();
            foreach (Renderer r in boxes)
            {
                if (r == null || !r.gameObject.activeInHierarchy) continue;
                names.Add(r.name);
                Undo.RecordObject(r.gameObject, "Conveyor Clear");
                r.gameObject.SetActive(false);
            }
            string msg = string.IsNullOrEmpty(cname)
                ? "컨베이어 모델을 찾지 못했습니다."
                : $"컨베이어 '{cname}' 위 상자 {names.Count}개 삭제" + (names.Count > 0 ? ":\n- " + string.Join("\n- ", names.Take(20)) : "");
            Debug.Log("[ConveyorClear] " + msg + $"\n컨베이어 범위 {cb.min} ~ {cb.max}");
            if (showDialog) EditorUtility.DisplayDialog("DEAD LETTER — 컨베이어 위 상자", msg, "확인");
            return msg.Replace("\n", " ");
        }
    }
}
