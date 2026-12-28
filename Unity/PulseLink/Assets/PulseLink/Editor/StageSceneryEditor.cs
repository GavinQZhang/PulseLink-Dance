using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PulseLink.UnityEditor
{
    public static class StageSceneryEditor
    {
        [MenuItem("PulseLink/打开静态舞台预制体")]
        static void OpenStageScenery()
        {
            const string path = "Assets/PulseLink/Resources/Stage/StageScenery.prefab";
            if (PrefabStageUtility.OpenPrefab(path) == null) return;

            // Frame the playable area rather than the entire 64-unit floor.
            var view = EditorWindow.GetWindow<SceneView>();
            view.orthographic = false;
            view.LookAtDirect(Vector3.zero, Quaternion.LookRotation(new Vector3(0, -16.5f, 5.7f)), 11f);
            view.Focus();
        }
    }
}
