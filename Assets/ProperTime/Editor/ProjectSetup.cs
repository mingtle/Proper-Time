using System.IO;
using ProperTime.Demo;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProperTime.Editor
{
    public static class ProjectSetup
    {
        public const string DemoScenePath = "Assets/Scenes/SolarSystemDemo.unity";
        private const string MaterialFolder = "Assets/ProperTime/Materials";

        /// <summary>메뉴: ProperTime ▸ Create Demo Scene. 배치모드에서도 -executeMethod로 호출 가능.</summary>
        [MenuItem("Proper Time/Create Demo Scene")]
        public static void CreateDemoScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var demo = new GameObject("SolarSystemDemo").AddComponent<SolarSystemDemo>();
            AssetDatabase.DeleteAsset($"{MaterialFolder}/Planet.mat"); // 이전 버전(URP Lit) 정리
            demo.shipMaterial = EnsureMaterial("Ship", "Universal Render Pipeline/Lit", m => m.SetFloat("_Smoothness", 0.4f));
            // 바위·나무를 GPU 인스턴싱으로 그린다: 인스턴싱을 쓰는 머티리얼 에셋이 있어야 빌드에 해당 셰이더 변형이 포함된다
            demo.shipMaterial.enableInstancing = true;
            EditorUtility.SetDirty(demo.shipMaterial);
            demo.starMaterial = EnsureMaterial("Star", "Universal Render Pipeline/Unlit", null);
            demo.planetMaterial = EnsureMaterial("PlanetSurface", "ProperTime/PlanetSurface", null);
            demo.atmosphereMaterial = EnsureMaterial("Atmosphere", "ProperTime/Atmosphere", null);
            demo.starfieldMaterial = EnsureMaterial("Starfield", "ProperTime/Starfield", null);
            demo.mapPointMaterial = EnsureMaterial("MapPoint", "ProperTime/MapPoint", null);
            demo.plumeMaterial = EnsureMaterial("Plume", "ProperTime/Additive", null);
            demo.ghostMaterial = EnsureMaterial("Ghost", "ProperTime/Ghost", null);
            demo.cloudMaterial = EnsureMaterial("Clouds", "ProperTime/Clouds", null);
            EditorSceneManager.SaveScene(scene, DemoScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(DemoScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log($"[ProperTime] Demo scene saved: {DemoScenePath}");
        }

        /// <summary>메뉴: ProperTime ▸ Build Windows Demo. 결과물: Builds/Windows/ProperTime.exe</summary>
        [MenuItem("Proper Time/Build Windows Demo")]
        public static void BuildWindowsDemo()
        {
            CreateDemoScene();
            PlayerSettings.productName = "Proper Time"; // 창 제목·저장 폴더 이름
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true;

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { DemoScenePath },
                locationPathName = "Builds/Windows/ProperTime.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            var s = report.summary;
            // 스팀 개발용 앱 ID (480). 스팀에서 실행할 때는 필요 없지만, exe를 직접 실행해도 스팀에 연결되게 한다
            if (s.result == BuildResult.Succeeded && File.Exists("steam_appid.txt"))
                File.Copy("steam_appid.txt", Path.Combine(Path.GetDirectoryName(s.outputPath), "steam_appid.txt"), true);
            Debug.Log($"[ProperTime] Build {s.result}: {s.outputPath} ({s.totalSize / (1024 * 1024)} MB, {s.totalErrors} errors)");
            if (Application.isBatchMode && s.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }

        private static Material EnsureMaterial(string name, string shaderName, System.Action<Material> setup)
        {
            if (!AssetDatabase.IsValidFolder(MaterialFolder))
                AssetDatabase.CreateFolder("Assets/ProperTime", "Materials");
            string path = $"{MaterialFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find(shaderName));
                setup?.Invoke(mat);
                AssetDatabase.CreateAsset(mat, path);
            }
            return mat;
        }
    }
}
