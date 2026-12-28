using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PulseLink.Core;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PulseLink.UnityEditor
{
    public static class MigrationBuild
    {
        const string ScenePath = "Assets/Scenes/PulseLink.unity";
        static string ProjectRoot { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..")); } }

        [MenuItem("PulseLink/Prepare Unity project")]
        public static void Prepare()
        {
            PlayerSettings.companyName = "PulseLink"; PlayerSettings.productName = "PulseLink";
            PlayerSettings.bundleVersion = "1.2.0-unity";
            PlayerSettings.defaultScreenWidth = 1500; PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true; PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.runInBackground = true;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Standalone, ApiCompatibilityLevel.NET_Standard);
            foreach (string path in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/PulseLink/Resources/Songs" }).Select(AssetDatabase.GUIDToAssetPath))
            {
                var importer = (AudioImporter)AssetImporter.GetAtPath(path);
                AudioImporterSampleSettings settings = importer.defaultSampleSettings;
                settings.loadType = AudioClipLoadType.DecompressOnLoad; settings.compressionFormat = AudioCompressionFormat.PCM;
                settings.preloadAudioData = true; importer.defaultSampleSettings = settings; importer.SaveAndReimport();
            }
            if (!File.Exists(ScenePath))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PixelFontPreparation.Ensure();
            AssetDatabase.SaveAssets();
            Directory.CreateDirectory(Path.Combine(ProjectRoot, "Verification"));
            File.WriteAllText(Path.Combine(ProjectRoot, "Verification", "editor-prepare.json"), JsonUtility.ToJson(new EditorStatus { created = DateTimeOffset.Now.ToString("o"), unityVersion = Application.unityVersion, passed = true, detail = "Real Unity Editor imported scripts and prepared the playable scene." }, true));
        }

        [MenuItem("PulseLink/Verify core")]
        public static void PrepareAndVerify()
        {
            Prepare();
            VerificationReport report = Task.Run(() => CoreVerification.RunAsync()).GetAwaiter().GetResult();
            File.WriteAllText(Path.Combine(ProjectRoot, "Verification", "unity-core-tests.json"), JsonUtility.ToJson(report, true));
            if (report.failed != 0) throw new InvalidOperationException("Unity core regression failed: " + report.failed);
        }

        [MenuItem("PulseLink/Build Windows player")]
        public static void BuildWindows()
        {
            Prepare();
            BuildWindowsPlayer();
        }

        public static void VerifyAndBuildWindows()
        {
            PrepareAndVerify();
            BuildWindowsPlayer();
        }

        static void BuildWindowsPlayer()
        {
            string output = Path.Combine(ProjectRoot, "Builds", "Windows", "PulseLink.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { ScenePath }, locationPathName = output, target = BuildTarget.StandaloneWindows64, options = BuildOptions.None });
            var status = new BuildStatus { created = DateTimeOffset.Now.ToString("o"), unityVersion = Application.unityVersion, passed = report.summary.result == BuildResult.Succeeded,
                errors = report.summary.totalErrors, warnings = report.summary.totalWarnings, sizeBytes = report.summary.totalSize, output = output };
            File.WriteAllText(Path.Combine(ProjectRoot, "Verification", "unity-build.json"), JsonUtility.ToJson(status, true));
            if (!status.passed) throw new InvalidOperationException("Unity Windows build failed: " + report.summary.result);
        }
        [Serializable] sealed class EditorStatus { public string created, unityVersion, detail; public bool passed; }
        [Serializable] sealed class BuildStatus { public string created, unityVersion, output; public bool passed; public int errors, warnings; public ulong sizeBytes; }
    }

    public sealed class MigrationTextureImporter : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/PulseLink/Resources/Visuals/", StringComparison.Ordinal)) return;
            var importer = (TextureImporter)assetImporter; importer.textureType = TextureImporterType.Default;
            importer.mipmapEnabled = false; importer.alphaIsTransparency = true; importer.maxTextureSize = 2048;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
