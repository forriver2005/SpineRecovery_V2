#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SpineRecovery.Editor
{
    public sealed class CoachAvatarBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform == BuildTarget.Android) CheckModels();
        }

        public static void CheckModels()
        {
            foreach (string path in CoachAvatarPicker.ModelPaths)
            {
                var model = Resources.Load<GameObject>(path);
                // A previous headless import can leave a failed VRM in the asset cache.
                if (!Usable(model) && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    AssetDatabase.ImportAsset("Assets/Resources/" + path + ".vrm",
                        ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                    model = Resources.Load<GameObject>(path);
                }
                if (!Usable(model))
                    throw new BuildFailedException($"Cannot load coach {path}. Check the VRM and rebuild without -nographics.");
                Debug.Log("[CoachAvatarBuildCheck] Ready: " + path);
            }
        }

        private static bool Usable(GameObject model) =>
            model && model.TryGetComponent<Animator>(out var animator) && animator.isHuman &&
            model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(renderer => renderer.sharedMesh);
    }

    public static class BuildAndroidApk
    {
        public static void PerformBuild()
        {
            const string modelAsset = "Assets/StreamingAssets/fiveimu-runtime-v7.tgz";
            if (!File.Exists(modelAsset))
                throw new FileNotFoundException("Run git lfs pull to download the five-IMU runtime.", modelAsset);
            using (var archive = File.OpenRead(modelAsset))
            {
                if (archive.ReadByte() != 0x1f || archive.ReadByte() != 0x8b)
                    throw new InvalidDataException("The five-IMU runtime is not a gzip archive. Run git lfs pull.");
            }

            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            // Install acceptance builds alongside the patient app without sharing its private data.
            bool acceptance = Environment.GetEnvironmentVariable("SPINE_ACCEPTANCE_BUILD") == "1";
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android,
                acceptance ? "com.metaspine.acceptance" : "com.metaspine.mobile");
            if (acceptance) PlayerSettings.productName = "MetaSpine Acceptance";
            string output = Environment.GetEnvironmentVariable("SPINE_APK_OUTPUT");
            if (string.IsNullOrWhiteSpace(output))
                output = Path.Combine("Builds", "SpineRecovery_SlimeVR_LogExport.apk");

            string fullOutput = Path.GetFullPath(output);
            string directory = Path.GetDirectoryName(fullOutput);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            string[] scenes = EditorBuildSettings.scenes
                .Where(scene => scene.enabled)
                .Select(scene => scene.path)
                .ToArray();
            if (scenes.Length == 0)
                throw new Exception("No enabled scenes are configured in EditorBuildSettings.");

            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = fullOutput,
                target = BuildTarget.Android,
                options = BuildOptions.Development | BuildOptions.AllowDebugging,
            };

            if (string.Equals(Environment.GetEnvironmentVariable("SPINE_GRADLE_EXPORT"), "1", StringComparison.OrdinalIgnoreCase))
            {
                EditorUserBuildSettings.exportAsGoogleAndroidProject = true;
                options.options = BuildOptions.Development;
                Debug.Log("[BuildAndroidApk] Exporting Gradle project " + fullOutput);
            }

            if (Environment.GetEnvironmentVariable("SPINE_CLEAN_BUILD") == "1")
                options.options |= BuildOptions.CleanBuildCache;

            Debug.Log("[BuildAndroidApk] Building " + fullOutput);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
                throw new Exception("Android build failed: " + report.summary.result + "; errors=" + report.summary.totalErrors);

            Debug.Log("[BuildAndroidApk] Build succeeded: " + fullOutput + " (" + report.summary.totalSize + " bytes)");
        }
    }

    // Unity 6's Android Gradle Plugin requires duplicate Java metadata to be
    // excluded explicitly.  The embedded SlimeVR/Netty dependencies contain
    // the same META-INF files in several jars, so patch the generated launcher
    // project immediately before Gradle runs.
    public sealed class AndroidGradleMetadataFix : IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 0;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string gradleRoot = Directory.GetParent(path).FullName;
            string launcher = Path.Combine(gradleRoot, "launcher", "build.gradle");
            Patch(launcher);
            Patch(Path.Combine(path, "build.gradle"));
        }

        private static void Patch(string file)
        {
            if (!File.Exists(file)) return;
            string text = File.ReadAllText(file);
            if (text.Contains("META-INF/INDEX.LIST")) return;
            const string marker = "    packaging {\n";
            const string legacyMarker = "    packagingOptions {\n";
            string block =
                "    packagingOptions {\n" +
                "        resources {\n" +
                "            excludes += ['META-INF/INDEX.LIST', 'META-INF/io.netty.versions.properties', 'META-INF/DEPENDENCIES', 'META-INF/LICENSE', 'META-INF/LICENSE.txt', 'META-INF/NOTICE', 'META-INF/NOTICE.txt']\n" +
                "        }\n";
            if (text.Contains(marker))
                text = text.Replace(marker, "    packaging {\n        resources {\n            excludes += ['META-INF/INDEX.LIST', 'META-INF/io.netty.versions.properties', 'META-INF/DEPENDENCIES', 'META-INF/LICENSE', 'META-INF/LICENSE.txt', 'META-INF/NOTICE', 'META-INF/NOTICE.txt']\n        }\n");
            else if (text.Contains(legacyMarker))
                text = text.Replace(legacyMarker, block);
            else
                return;
            File.WriteAllText(file, text);
            Debug.Log("[BuildAndroidApk] Patched duplicate Java resource exclusions in " + file);
        }
    }
}
#endif
