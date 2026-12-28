using System;
using System.IO;
using PulseLink.UnityRuntime;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PulseLink.UnityEditor
{
    public static class DanceBuild
    {
        public static void Build()
        {
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);new GameObject("PulseLink · Dance").AddComponent<DanceGame>();
            EditorSceneManager.SaveScene(scene,"Assets/Scenes/PulseLinkDance.unity");
            PlayerSettings.companyName="PulseLink";PlayerSettings.productName="PulseLink · 人物跟跳";PlayerSettings.bundleVersion="2.0.0-dance-preview";
            PlayerSettings.defaultScreenWidth=1500;PlayerSettings.defaultScreenHeight=900;PlayerSettings.resizableWindow=true;
            PlayerSettings.fullScreenMode=FullScreenMode.Windowed;PlayerSettings.runInBackground=true;PlayerSettings.forceSingleInstance=false;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone,ScriptingImplementation.Mono2x);
            QualitySettings.antiAliasing=4;Directory.CreateDirectory("Builds/Windows");
            var result=BuildPipeline.BuildPlayer(new[]{"Assets/Scenes/PulseLinkDance.unity"},"Builds/Windows/PulseLink Dance.exe",BuildTarget.StandaloneWindows64,BuildOptions.None);
            if(result.summary.result!=BuildResult.Succeeded)throw new Exception("Dance build failed: "+result.summary.result);
            Directory.CreateDirectory("Evidence");File.WriteAllText("Evidence/build.json","{\"status\":\"passed\",\"bytes\":"+result.summary.totalSize+"}");
        }
    }
}
