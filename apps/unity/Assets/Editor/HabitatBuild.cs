using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AnimalTwin.Editor
{
    public static class HabitatBuild
    {
        const string MainScene = "Assets/Scenes/Habitat.unity";
        [MenuItem("栖野/准备客户端工程")]
        public static void Prepare()
        {
            if (!File.Exists(MainScene))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                new GameObject("Habitat client").AddComponent<WorldClient>();
                EditorSceneManager.SaveScene(scene, MainScene);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(MainScene, true) };
            PlayerSettings.productName = "栖野 · 宠物世界";
            PlayerSettings.companyName = "栖野工作室";
            PlayerSettings.defaultScreenWidth = 1366;
            PlayerSettings.defaultScreenHeight = 768;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            // WorldApi independently enforces HTTPS for all non-loopback server origins.
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            AssetDatabase.SaveAssets();
        }
        [MenuItem("栖野/构建 Windows 客户端")]
        public static void Windows() => BuildWindows("Builds/Windows", false);
        public static void Review() => BuildWindows("Builds/Review", true);
        static void BuildWindows(string dir, bool review)
        {
            Prepare();
            Directory.CreateDirectory(dir);
            var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { MainScene },
                target = BuildTarget.StandaloneWindows64, locationPathName = dir + "/PetHabitat.exe",
                extraScriptingDefines = review ? new[] { "HABITAT_REVIEW" } : System.Array.Empty<string>(),
                options = BuildOptions.None });
            if (result.summary.result != BuildResult.Succeeded) throw new Exception("Windows build: " + result.summary.result);
            Debug.Log("HABITAT_BUILD_OK " + result.summary.totalSize + " bytes");
        }
    }
}
