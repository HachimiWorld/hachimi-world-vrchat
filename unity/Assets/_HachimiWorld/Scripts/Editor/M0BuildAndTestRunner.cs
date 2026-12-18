using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.Editor;
using VRC.SDK3.Editor;
using VRC.SDKBase.Editor;

namespace HachimiWorld.Editor
{
    /// <summary>
    /// Auto-fixes VRChat World Layers/Collision Matrix, saves WhiteboxTest.unity,
    /// and runs VRChat SDK local Build & Test.
    /// </summary>
    [InitializeOnLoad]
    public static class M0BuildAndTestRunner
    {
        private const string FlagPath = "Temp/trigger_m0_build_and_test.flag";
        private const string ResultPath = "Temp/m0_build_result.txt";
        private const string ScenePath = "Assets/_HachimiWorld/Scenes/WhiteboxTest.unity";

        static M0BuildAndTestRunner()
        {
            EditorApplication.delayCall += CheckAutoTrigger;
        }

        private static void CheckAutoTrigger()
        {
            if (!File.Exists(FlagPath))
            {
                return;
            }

            try
            {
                File.Delete(FlagPath);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[HachimiWorld] Could not delete trigger flag: {ex.Message}");
            }

            RunBuildAndTest();
        }

        [MenuItem("Hachimi World/M0 Auto-Fix & Build And Test")]
        public static async void RunBuildAndTest()
        {
            try
            {
                WriteResult("STARTING: Opening WhiteboxTest.unity and saving...");
                if (EditorSceneManager.GetActiveScene().path != ScenePath)
                {
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                }

                // 1. Auto-fix VRChat Layers & Collision Matrix
                if (!UpdateLayers.AreLayersSetup())
                {
                    Debug.Log("[HachimiWorld] Setting up VRChat Editor Layers...");
                    UpdateLayers.SetupEditorLayers();
                }

                if (!UpdateLayers.IsCollisionLayerMatrixSetup())
                {
                    Debug.Log("[HachimiWorld] Setting up VRChat Collision Layer Matrix...");
                    UpdateLayers.SetupCollisionLayerMatrix();
                }

                // 2. Save scene & assets cleanly
                EditorSceneManager.SaveOpenScenes();
                AssetDatabase.SaveAssets();

                // 3. Ensure VRChat SDK Control Panel is open so builder is initialized
                EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel");
                await System.Threading.Tasks.Task.Delay(1200);

                if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkWorldBuilderApi>(out var builder))
                {
                    WriteResult("ERROR: VRCSdkControlPanel.TryGetBuilder<IVRCSdkWorldBuilderApi> returned false. Ensure VRChat SDK Builder tab is initialized.");
                    Debug.LogError("[HachimiWorld] Could not obtain IVRCSdkWorldBuilderApi.");
                    return;
                }

                WriteResult("BUILDING: Invoking VRChat SDK BuildAndTest()...");
                Debug.Log("[HachimiWorld] Starting VRChat SDK Build & Test...");
                await builder.BuildAndTest();
                WriteResult("SUCCESS: BuildAndTest completed!");
                Debug.Log("[HachimiWorld] VRChat SDK Build & Test succeeded!");
            }
            catch (Exception ex)
            {
                string msg = $"FAILED: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}";
                WriteResult(msg);
                Debug.LogError($"[HachimiWorld] Build & Test failed: {ex}");
            }
        }

        private static void WriteResult(string text)
        {
            try
            {
                File.WriteAllText(ResultPath, $"[{DateTime.Now:HH:mm:ss}] {text}\n");
            }
            catch
            {
                // ignore file write issues
            }
        }
    }
}
