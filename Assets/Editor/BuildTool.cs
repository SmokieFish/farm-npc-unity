// 一键生成 Windows 可执行文件。
// 编辑器菜单：Tools → 生成 Windows 可执行文件
// 命令行：Unity.exe -batchmode -quit -projectPath <工程目录> -executeMethod BuildTool.Build
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class BuildTool
{
    const string ScenePath = "Assets/Scenes/Main.unity";

    [MenuItem("Tools/生成 Windows 可执行文件")]
    public static void Build()
    {
        // 游戏世界由代码生成，场景只需要一个空壳
        if (!File.Exists(ScenePath))
        {
            Directory.CreateDirectory("Assets/Scenes");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, ScenePath);
        }
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

        PlayerSettings.companyName = "FarmNpc";
        PlayerSettings.productName = "FarmNpc";
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.resizableWindow = true;
        PlayerSettings.runInBackground = true;

        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = "Build/FarmNpc.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None,
        });

        if (report.summary.result == BuildResult.Succeeded)
            Debug.Log("构建成功：Build/FarmNpc.exe，" + (report.summary.totalSize / 1048576) + " MB");
        else
        {
            Debug.LogError("构建失败：" + report.summary.result + "，错误 " + report.summary.totalErrors + " 个");
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }
    }
}
