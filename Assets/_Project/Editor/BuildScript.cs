using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace BusGame.Editor
{
    /// <summary>
    /// Automates signed Android ARM64 APK builds (API 24+, IL2CPP, ASTC) to Builds/BusGame.apk.
    /// Can be invoked from Unity menu or via CLI: -executeMethod BusGame.Editor.BuildScript.BuildAndroid
    /// </summary>
    public static class BuildScript
    {
        public const string OutputApkPath = "Builds/BusGame.apk";
        private const string DefaultKeystorePath = "Builds/busgame_release.keystore";
        private const string DefaultAlias = "busgame";
        private const string DefaultPass = "busgame1234";

        [MenuItem("BusGame/Build Android APK (Signed)")]
        public static void BuildAndroid()
        {
            SceneSetupTool.SetupProjectSceneAndUrp();
            ConfigureAndroidPlayerSettings();
            ConfigureSigningKeystore();

            string outDir = Path.GetDirectoryName(OutputApkPath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
                Directory.CreateDirectory(outDir);

            string[] scenes = { SceneSetupTool.MainScenePath };
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = OutputApkPath,
                target = BuildTarget.Android,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[BuildScript] Android APK build succeeded ({summary.totalSize / (1024f * 1024f):F2} MB): {Path.GetFullPath(OutputApkPath)}");
            }
            else
            {
                Debug.LogError($"[BuildScript] Android APK build failed: {summary.result} ({summary.totalErrors} errors)");
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        private static void ConfigureAndroidPlayerSettings()
        {
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            EditorUserBuildSettings.buildAppBundle = false; // Build .apk directly
            EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;

            PlayerSettings.companyName = "BusGameStudio";
            PlayerSettings.productName = "CityBusOpenWorld";
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.busgamestudio.citybusopenworld");

            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel24;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;

            // Force Legacy Input Manager (activeInputHandler = 0) so UnityEngine.Input never throws
            // InvalidOperationException on Android IL2CPP builds.
            var psAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (psAssets != null && psAssets.Length > 0)
            {
                var so = new SerializedObject(psAssets[0]);
                var prop = so.FindProperty("activeInputHandler");
                if (prop != null)
                {
                    prop.intValue = 0;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }

        private static void ConfigureSigningKeystore()
        {
            string ksPath = Environment.GetEnvironmentVariable("BUSGAME_KEYSTORE_PATH");
            string ksPass = Environment.GetEnvironmentVariable("BUSGAME_KEYSTORE_PASS");
            string aliasName = Environment.GetEnvironmentVariable("BUSGAME_KEYALIAS_NAME");
            string aliasPass = Environment.GetEnvironmentVariable("BUSGAME_KEYALIAS_PASS");

            if (string.IsNullOrEmpty(ksPath))
            {
                ksPath = Path.GetFullPath(DefaultKeystorePath);
                ksPass = DefaultPass;
                aliasName = DefaultAlias;
                aliasPass = DefaultPass;

                if (!File.Exists(ksPath))
                {
                    GenerateKeystore(ksPath, aliasName, ksPass);
                }
            }

            if (File.Exists(ksPath))
            {
                PlayerSettings.Android.useCustomKeystore = true;
                PlayerSettings.Android.keystoreName = ksPath;
                PlayerSettings.Android.keystorePass = ksPass;
                PlayerSettings.Android.keyaliasName = aliasName;
                PlayerSettings.Android.keyaliasPass = aliasPass;
            }
            else
            {
                Debug.LogWarning("[BuildScript] Keystore not found; falling back to Unity default debug signing.");
                PlayerSettings.Android.useCustomKeystore = false;
            }
        }

        private static void GenerateKeystore(string ksPath, string alias, string pass)
        {
            try
            {
                string dir = Path.GetDirectoryName(ksPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                string keytool = FindKeytoolExecutable();
                string args = $"-genkey -v -keystore \"{ksPath}\" -alias {alias} -keyalg RSA -keysize 2048 -validity 10000 -storepass {pass} -keypass {pass} -dname \"CN=BusGameStudio, OU=Mobile, O=BusGame, L=City, ST=State, C=US\"";

                var psi = new ProcessStartInfo
                {
                    FileName = keytool,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (Process proc = Process.Start(psi))
                {
                    proc?.WaitForExit(15000);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BuildScript] Could not auto-generate keystore via keytool: {ex.Message}");
            }
        }

        private static string FindKeytoolExecutable()
        {
            string exeName = Application.platform == RuntimePlatform.WindowsEditor ? "keytool.exe" : "keytool";

            string unityJdkKeytool = Path.Combine(
                EditorApplication.applicationContentsPath,
                "PlaybackEngines", "AndroidPlayer", "OpenJDK", "bin", exeName);
            if (File.Exists(unityJdkKeytool)) return unityJdkKeytool;

            string javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
            if (!string.IsNullOrEmpty(javaHome))
            {
                string candidate = Path.Combine(javaHome, "bin", exeName);
                if (File.Exists(candidate)) return candidate;
            }
            return exeName;
        }
    }
}
