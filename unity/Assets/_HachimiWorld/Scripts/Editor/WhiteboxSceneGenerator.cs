using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDKBase;

namespace HachimiWorld.Editor
{
    /// <summary>
    /// Generates the M0 ProBuilder whitebox scene for Hachimi Vinyl Lounge
    /// (Assets/_HachimiWorld/Scenes/WhiteboxTest.unity) with Quest-compatible
    /// brand materials, 14m x 10m lounge + semi-open sleeping loft + hidden
    /// corner Easter egg room, VRCWorld spawn, ProTV 3, AudioLink, and M0 Cover Test.
    /// </summary>
    public static class WhiteboxSceneGenerator
    {
        private const string ScenePath = "Assets/_HachimiWorld/Scenes/WhiteboxTest.unity";
        private const string MaterialsDir = "Assets/_HachimiWorld/Materials";
        private const string VrcWorldPrefabPath = "Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCWorld.prefab";
        private const string ProTvSimplePrefabPath = "Packages/dev.architech.protv/Simple (ProTV).prefab";
        private const string AudioLinkPrefabPath = "Packages/com.llealloo.audiolink/Runtime/AudioLink.prefab";

        private static readonly StaticEditorFlags RoomStaticFlags =
            StaticEditorFlags.ContributeGI |
            StaticEditorFlags.OccluderStatic |
            StaticEditorFlags.OccludeeStatic |
            StaticEditorFlags.ReflectionProbeStatic |
            StaticEditorFlags.BatchingStatic;

        [MenuItem("Hachimi World/Generate M0 Whitebox Scene")]
        public static void GenerateFromMenu()
        {
            GenerateScene();
            Debug.Log("[HachimiWorld] M0 WhiteboxTest.unity generated successfully.");
        }

        public static void GenerateFromCli()
        {
            GenerateScene();
            AssetDatabase.SaveAssets();
            Debug.Log("[HachimiWorld] CLI generation of WhiteboxTest.unity finished.");
        }

        public static void GenerateScene()
        {
            EnsureDirectory(Path.GetDirectoryName(ScenePath));
            EnsureDirectory(MaterialsDir);

            // 1. Create Quest-friendly Hachimi brand materials
            Material matCream = CreateOrUpdateMaterial("Mat_CreamWall", "#EBE9E7", 0.0f, 0.15f);
            Material matWalnut = CreateOrUpdateMaterial("Mat_DarkWalnut", "#2B2A25", 0.05f, 0.28f);
            Material matOrange = CreateOrUpdateMaterial("Mat_HachimiOrange", "#FF7022", 0.0f, 0.45f, "#FF7022", 1.1f);
            Material matGreen = CreateOrUpdateMaterial("Mat_MungGreen", "#94C33E", 0.0f, 0.35f, "#94C33E", 0.6f);
            Material matSofa = CreateOrUpdateMaterial("Mat_SofaWarm", "#5E544B", 0.0f, 0.1f);
            Material matWindow = CreateOrUpdateMaterial("Mat_NightWindow", "#161B24", 0.2f, 0.75f);
            Material matVinyl = CreateOrUpdateMaterial("Mat_VinylDisc", "#161616", 0.25f, 0.65f);
            Material matCoverTest = CreateOrUpdateMaterial("Mat_M0CoverTest", "#FFFFFF", 0.0f, 0.2f);
            Material matSecret = CreateOrUpdateMaterial("Mat_SecretWall", "#24211E", 0.0f, 0.15f);

            // 2. Create fresh scene
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Late-Night Lounge default ambient lighting (Quest-friendly)
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = HexColor("#3E3630");
            RenderSettings.ambientEquatorColor = HexColor("#2B2A25");
            RenderSettings.ambientGroundColor = HexColor("#191714");
            RenderSettings.fog = false;

            // Root organization hierarchy
            GameObject architectureRoot = new GameObject("01_Architecture");
            GameObject zonesRoot = new GameObject("02_Zones");
            GameObject systemsRoot = new GameObject("03_Systems");
            GameObject lightingRoot = new GameObject("04_Lighting");

            // 3. Architecture shell: 14m (X: -7..+7) x 10m (Z: -5..+5) x 5.5m (Y: 0..5.5)
            CreatePbBox("Floor", architectureRoot.transform, new Vector3(0f, -0.1f, 0f), new Vector3(14f, 0.2f, 10f), matWalnut, true);
            CreatePbBox("Ceiling", architectureRoot.transform, new Vector3(0f, 5.6f, 0f), new Vector3(14f, 0.2f, 10f), matCream, true);

            // North Wall (Z = +5.0) - Vinyl Wall & Now Playing
            CreatePbBox("Wall_North", architectureRoot.transform, new Vector3(0f, 2.75f, 5.1f), new Vector3(14.4f, 5.5f, 0.2f), matCream, true);
            // South Wall (Z = -5.0) - Spawn Welcome & Contributors Wall
            CreatePbBox("Wall_South", architectureRoot.transform, new Vector3(0f, 2.75f, -5.1f), new Vector3(14.4f, 5.5f, 0.2f), matCream, true);
            // East Wall (X = +7.0) - Bar & Loft Back
            CreatePbBox("Wall_East", architectureRoot.transform, new Vector3(7.1f, 2.75f, 0f), new Vector3(0.2f, 5.5f, 10.2f), matCream, true);

            // West Wall (X = -7.0) with large floor-to-ceiling window frame
            GameObject westWall = new GameObject("Wall_West_Window");
            westWall.transform.SetParent(architectureRoot.transform);
            CreatePbBox("West_Pillar_South", westWall.transform, new Vector3(-7.1f, 2.75f, -3.75f), new Vector3(0.2f, 5.5f, 2.5f), matCream, true);
            CreatePbBox("West_Pillar_North", westWall.transform, new Vector3(-7.1f, 2.75f, 3.75f), new Vector3(0.2f, 5.5f, 2.5f), matCream, true);
            CreatePbBox("West_Header", westWall.transform, new Vector3(-7.1f, 4.9f, 0f), new Vector3(0.2f, 1.2f, 5.0f), matCream, true);
            CreatePbBox("West_Sill", westWall.transform, new Vector3(-7.1f, 0.35f, 0f), new Vector3(0.2f, 0.7f, 5.0f), matWalnut, true);
            CreatePbBox("West_NightGlass", westWall.transform, new Vector3(-7.15f, 2.5f, 0f), new Vector3(0.05f, 3.6f, 5.0f), matWindow, true);
            // Window mullions
            CreatePbBox("West_Mullion_Center", westWall.transform, new Vector3(-7.05f, 2.5f, 0f), new Vector3(0.1f, 3.6f, 0.12f), matWalnut, true);

            // Wainscoting / dark walnut baseboard accent around room
            CreatePbBox("Trim_North_Walnut", architectureRoot.transform, new Vector3(0f, 0.45f, 4.95f), new Vector3(13.9f, 0.9f, 0.1f), matWalnut, true);
            CreatePbBox("Trim_East_Walnut", architectureRoot.transform, new Vector3(6.95f, 0.45f, 0f), new Vector3(0.1f, 0.9f, 9.9f), matWalnut, true);
            CreatePbBox("Trim_South_Walnut", architectureRoot.transform, new Vector3(0f, 0.45f, -4.95f), new Vector3(13.9f, 0.9f, 0.1f), matWalnut, true);

            // 4. Semi-Open Sleeping Loft (South-East quadrant: X in [1.5, 6.9], Z in [-4.9, -1.2], top at Y = 2.8m)
            GameObject loftRoot = new GameObject("Zone_SleepingLoft");
            loftRoot.transform.SetParent(zonesRoot.transform);
            CreatePbBox("Loft_Deck", loftRoot.transform, new Vector3(4.2f, 2.7f, -3.05f), new Vector3(5.4f, 0.2f, 3.7f), matWalnut, true);
            CreatePbBox("Loft_SupportColumn", loftRoot.transform, new Vector3(1.6f, 1.35f, -1.3f), new Vector3(0.2f, 2.7f, 0.2f), matWalnut, true);
            // Loft safety railing (leave 1.3m entrance opening near stairs at X in [1.5, 2.8])
            CreatePbBox("Loft_Railing_North", loftRoot.transform, new Vector3(4.85f, 3.3f, -1.25f), new Vector3(4.1f, 0.95f, 0.1f), matWalnut, true);
            CreatePbBox("Loft_Railing_TopAccent", loftRoot.transform, new Vector3(4.85f, 3.8f, -1.25f), new Vector3(4.1f, 0.06f, 0.14f), matOrange, true);
            // Cozy beanbag cushions up on the loft
            CreatePbBox("Loft_Beanbag_A", loftRoot.transform, new Vector3(5.4f, 3.05f, -3.6f), new Vector3(1.4f, 0.5f, 1.2f), matSofa, true);
            CreatePbBox("Loft_Beanbag_B", loftRoot.transform, new Vector3(3.4f, 3.05f, -3.8f), new Vector3(1.2f, 0.45f, 1.1f), matSofa, true);
            CreateWorldSign("Sign_Loft", loftRoot.transform, new Vector3(6.85f, 4.1f, -3.0f), new Vector3(0f, 90f, 0f),
                "二楼阁楼猫窝 · Sleeping Loft\n(Quiet Chill Zone)", 2.6f, 0.9f, HexColor("#EBE9E7"), HexColor("#2B2A25"));

            // Walkable Wooden Stairs from main floor up to Loft opening (X ~ 2.1, Z from +1.1 to -1.2)
            GameObject stairsRoot = new GameObject("Stairs_To_Loft");
            stairsRoot.transform.SetParent(loftRoot.transform);
            int stepCount = 10;
            float stairStartZ = 1.0f;
            float stairEndZ = -1.2f;
            float stairWidth = 1.15f;
            float stairX = 2.1f;
            for (int i = 0; i < stepCount; i++)
            {
                float t = (i + 0.5f) / stepCount;
                float stepY = (i + 1) * (2.8f / stepCount);
                float stepZ = Mathf.Lerp(stairStartZ, stairEndZ, t);
                float stepDepth = Mathf.Abs(stairEndZ - stairStartZ) / stepCount + 0.04f;
                GameObject step = CreatePbBox($"Step_{i + 1:00}", stairsRoot.transform,
                    new Vector3(stairX, stepY - 0.07f, stepZ),
                    new Vector3(stairWidth, 0.14f, stepDepth), matWalnut, true);
                // Disable per-step box collider and use one smooth walkable ramp collider
                Collider stepCol = step.GetComponent<Collider>();
                if (stepCol != null) Object.DestroyImmediate(stepCol);
            }
            // Smooth invisible ramp collider for effortless VRChat avatar traversal
            GameObject rampColliderObj = new GameObject("Stairs_WalkableRampCollider");
            rampColliderObj.transform.SetParent(stairsRoot.transform);
            Vector3 rampStart = new Vector3(stairX, 0f, stairStartZ);
            Vector3 rampEnd = new Vector3(stairX, 2.8f, stairEndZ);
            Vector3 rampMid = (rampStart + rampEnd) * 0.5f;
            rampColliderObj.transform.position = rampMid + new Vector3(0f, -0.05f, 0f);
            float rampLength = Vector3.Distance(rampStart, rampEnd);
            float rampAngle = Mathf.Atan2(2.8f, Mathf.Abs(stairEndZ - stairStartZ)) * Mathf.Rad2Deg;
            rampColliderObj.transform.rotation = Quaternion.Euler(-rampAngle, 0f, 0f);
            BoxCollider rampCol = rampColliderObj.AddComponent<BoxCollider>();
            rampCol.size = new Vector3(stairWidth, 0.15f, rampLength + 0.25f);

            // 5. Hidden Corner Easter Egg Room ("哦马基立，页面没路多") beneath the Loft
            GameObject secretRoot = new GameObject("Zone_HiddenEasterEggRoom");
            secretRoot.transform.SetParent(zonesRoot.transform);
            // Partition wall under loft leaving a subtle 0.9m secret entrance gap at Z in [-2.3, -1.4]
            CreatePbBox("Secret_Partition_Front", secretRoot.transform, new Vector3(3.9f, 1.35f, -3.6f), new Vector3(0.18f, 2.7f, 2.6f), matSecret, true);
            CreatePbBox("Secret_Partition_DoorHint", secretRoot.transform, new Vector3(3.9f, 2.35f, -1.85f), new Vector3(0.18f, 0.7f, 1.0f), matSecret, true);
            CreatePbBox("Secret_AccentBar", secretRoot.transform, new Vector3(6.8f, 1.9f, -3.5f), new Vector3(0.08f, 0.12f, 2.2f), matOrange, true);
            CreateWorldSign("Sign_EasterEgg404", secretRoot.transform, new Vector3(6.82f, 1.45f, -3.5f), new Vector3(0f, 90f, 0f),
                "404 · 哦马基立，页面没路多\n(Hidden Easter Egg Room)", 2.4f, 0.85f, HexColor("#FF7022"), HexColor("#1A1916"));

            // 6. Entrance / Spawn Zone (South-West, around (-4.5, 0, -3.5))
            GameObject entranceRoot = new GameObject("Zone_EntranceSpawn");
            entranceRoot.transform.SetParent(zonesRoot.transform);
            CreateWorldSign("Sign_WelcomeBanner", entranceRoot.transform, new Vector3(-3.8f, 2.5f, -4.92f), new Vector3(0f, 180f, 0f),
                "基米黑胶唱片行 · Hachimi Vinyl Lounge\nhachimi.world  |  M0 Whitebox Test", 4.2f, 1.15f, HexColor("#FF7022"), HexColor("#2B2A25"));
            CreateWorldSign("Sign_UntrustedUrlHint", entranceRoot.transform, new Vector3(-3.8f, 1.35f, -4.92f), new Vector3(0f, 180f, 0f),
                "重要提示：请在 VRChat 设置中开启\n[Allow Untrusted URLs]\n以正常加载 hachimi.world 实时歌单与封面", 3.8f, 0.95f, HexColor("#94C33E"), HexColor("#2B2A25"));
            // Contributors Wall placeholder
            CreatePbBox("ContributorsWall_Frame", entranceRoot.transform, new Vector3(-0.3f, 1.9f, -4.92f), new Vector3(2.4f, 1.8f, 0.08f), matWalnut, true);
            CreateWorldSign("Sign_Contributors", entranceRoot.transform, new Vector3(-0.3f, 1.9f, -4.86f), new Vector3(0f, 180f, 0f),
                "开源贡献者 & 神人荣誉墙\n(Contributors Wall Placeholder)", 2.2f, 1.4f, HexColor("#EBE9E7"), HexColor("#2B2A25"));

            // 7. Vinyl Top 20 Wall (North Wall: 4 rows x 5 columns)
            GameObject vinylWallRoot = new GameObject("Zone_VinylTop20Wall");
            vinylWallRoot.transform.SetParent(zonesRoot.transform);
            CreatePbBox("VinylRack_Backing", vinylWallRoot.transform, new Vector3(-2.6f, 2.25f, 4.9f), new Vector3(5.6f, 3.3f, 0.12f), matWalnut, true);
            CreateWorldSign("Sign_VinylWallHeader", vinylWallRoot.transform, new Vector3(-2.6f, 4.15f, 4.92f), Vector3.zero,
                "本周热榜黑胶墙 · Weekly Top 20 Vinyl Wall", 4.6f, 0.65f, HexColor("#FF7022"), HexColor("#2B2A25"));

            int slot = 0;
            for (int row = 0; row < 4; row++)
            {
                for (int col = 0; col < 5; col++)
                {
                    float x = -4.6f + col * 1.0f;
                    float y = 3.35f - row * 0.75f;
                    bool isTop3 = slot < 3;
                    CreatePbBox($"VinylSlot_{slot:00}_Frame", vinylWallRoot.transform,
                        new Vector3(x, y, 4.80f),
                        new Vector3(0.62f, 0.62f, 0.05f),
                        isTop3 ? matOrange : matCream, true);
                    CreatePbBox($"VinylSlot_{slot:00}_Disc", vinylWallRoot.transform,
                        new Vector3(x + 0.14f, y, 4.77f),
                        new Vector3(0.42f, 0.42f, 0.02f),
                        matVinyl, true);
                    slot++;
                }
            }

            // 8. Bar Counter & Turntable Control Zone (East-North side)
            GameObject barRoot = new GameObject("Zone_BarAndTurntable");
            barRoot.transform.SetParent(zonesRoot.transform);
            CreatePbBox("Bar_Counter_Main", barRoot.transform, new Vector3(4.3f, 0.55f, 2.1f), new Vector3(0.85f, 1.1f, 3.6f), matWalnut, true);
            CreatePbBox("Bar_Counter_Return", barRoot.transform, new Vector3(5.6f, 0.55f, 0.45f), new Vector3(2.4f, 1.1f, 0.8f), matWalnut, true);
            CreatePbBox("Bar_NeonTrim", barRoot.transform, new Vector3(3.85f, 0.98f, 2.1f), new Vector3(0.06f, 0.06f, 3.55f), matOrange, true);
            // Turntable blockout on counter
            CreatePbBox("Turntable_Base", barRoot.transform, new Vector3(4.3f, 1.18f, 2.4f), new Vector3(0.55f, 0.14f, 0.45f), matWalnut, true);
            CreatePbBox("Turntable_Platter", barRoot.transform, new Vector3(4.26f, 1.28f, 2.4f), new Vector3(0.36f, 0.04f, 0.36f), matVinyl, true);
            CreatePbBox("Turntable_StatusLed", barRoot.transform, new Vector3(4.5f, 1.26f, 2.22f), new Vector3(0.05f, 0.03f, 0.05f), matOrange, true);
            // VR Soundboard Launchpad 3x3 blockout
            CreatePbBox("Soundboard_Base", barRoot.transform, new Vector3(4.3f, 1.15f, 1.2f), new Vector3(0.45f, 0.08f, 0.45f), matWalnut, true);
            for (int r = 0; r < 3; r++)
            {
                for (int c = 0; c < 3; c++)
                {
                    CreatePbBox($"Soundboard_Pad_{r}_{c}", barRoot.transform,
                        new Vector3(4.18f + c * 0.12f, 1.21f, 1.08f + r * 0.12f),
                        new Vector3(0.09f, 0.04f, 0.09f),
                        ((r + c) % 2 == 0) ? matOrange : matGreen, true);
                }
            }

            // 9. Window Lounge, Sofa, Mirror & Vintage FM Radio Zone (West side)
            GameObject loungeRoot = new GameObject("Zone_WindowLounge");
            loungeRoot.transform.SetParent(zonesRoot.transform);
            // L-shaped sofa
            CreatePbBox("Sofa_Base_Main", loungeRoot.transform, new Vector3(-5.2f, 0.28f, 1.0f), new Vector3(1.0f, 0.56f, 3.2f), matSofa, true);
            CreatePbBox("Sofa_Back_Main", loungeRoot.transform, new Vector3(-5.65f, 0.72f, 1.0f), new Vector3(0.22f, 0.75f, 3.2f), matSofa, true);
            CreatePbBox("Sofa_Base_Return", loungeRoot.transform, new Vector3(-4.1f, 0.28f, -0.15f), new Vector3(1.6f, 0.56f, 0.95f), matSofa, true);
            // Coffee table + Vintage FM Radio placeholder (#1603 reserved)
            CreatePbBox("CoffeeTable", loungeRoot.transform, new Vector3(-3.6f, 0.24f, 1.55f), new Vector3(1.2f, 0.48f, 1.5f), matWalnut, true);
            CreatePbBox("VintageRadio_Body", loungeRoot.transform, new Vector3(-3.55f, 0.62f, 1.55f), new Vector3(0.42f, 0.26f, 0.24f), matWalnut, true);
            CreatePbBox("VintageRadio_Dial", loungeRoot.transform, new Vector3(-3.33f, 0.65f, 1.55f), new Vector3(0.02f, 0.08f, 0.18f), matGreen, true);
            // Mirror Frame Placeholder (mirror surface disabled by default per Quest rule)
            CreatePbBox("Mirror_Frame_Placeholder", loungeRoot.transform, new Vector3(-6.92f, 1.75f, 3.75f), new Vector3(0.08f, 2.2f, 1.8f), matWalnut, true);
            CreateWorldSign("Sign_MirrorPlaceholder", loungeRoot.transform, new Vector3(-6.86f, 1.75f, 3.75f), new Vector3(0f, -90f, 0f),
                "镜子预留位 (Mirror Off by Default)\nQuest Friendly", 1.5f, 0.7f, HexColor("#EBE9E7"), HexColor("#2B2A25"));

            // 10. Systems: VRCWorld Spawn, ProTV 3, AudioLink, M0 JPEG Cover Test
            SetupVrcWorld(systemsRoot.transform);
            SetupProTv(systemsRoot.transform);
            SetupAudioLink(systemsRoot.transform);
            SetupM0CoverTest(systemsRoot.transform, matWalnut, matCoverTest);

            // 11. Quest-Friendly Lighting (1 soft directional + baked tungsten point lights + probes)
            SetupLighting(lightingRoot.transform);

            // 12. Preview Camera for Editor / Non-VR overview
            GameObject camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            camObj.transform.position = new Vector3(-5.2f, 2.2f, -3.8f);
            camObj.transform.LookAt(new Vector3(1.5f, 1.8f, 2.5f));
            Camera cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = HexColor("#191714");
            camObj.AddComponent<AudioListener>();

            // 13. Save scene and register in Build Settings
            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterSceneInBuildSettings(ScenePath);
            AssetDatabase.Refresh();
        }

        private static void SetupVrcWorld(Transform parent)
        {
            GameObject spawnPoint = new GameObject("SpawnPoint_Entrance");
            spawnPoint.transform.SetParent(parent);
            spawnPoint.transform.position = new Vector3(-4.5f, 0.08f, -3.5f);
            spawnPoint.transform.rotation = Quaternion.Euler(0f, 38f, 0f);

            GameObject vrcWorldPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(VrcWorldPrefabPath);
            GameObject vrcWorldObj;
            if (vrcWorldPrefab != null)
            {
                vrcWorldObj = (GameObject)PrefabUtility.InstantiatePrefab(vrcWorldPrefab);
                vrcWorldObj.transform.SetParent(parent);
            }
            else
            {
                vrcWorldObj = new GameObject("VRCWorld");
                vrcWorldObj.transform.SetParent(parent);
                vrcWorldObj.AddComponent<VRCSceneDescriptor>();
            }

            vrcWorldObj.transform.position = spawnPoint.transform.position;
            vrcWorldObj.transform.rotation = spawnPoint.transform.rotation;

            VRC_SceneDescriptor descriptor = vrcWorldObj.GetComponent<VRC_SceneDescriptor>();
            if (descriptor != null)
            {
                descriptor.spawns = new Transform[] { spawnPoint.transform };
                descriptor.RespawnHeightY = -10f;
                EditorUtility.SetDirty(descriptor);
            }
        }

        private static void SetupProTv(Transform parent)
        {
            GameObject proTvPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProTvSimplePrefabPath);
            if (proTvPrefab != null)
            {
                GameObject proTv = (GameObject)PrefabUtility.InstantiatePrefab(proTvPrefab);
                proTv.name = "M0_ProTV3_Simple";
                proTv.transform.SetParent(parent);
                // Mount on North-East wall above Bar facing South (-Z) into the lounge
                proTv.transform.position = new Vector3(3.6f, 2.55f, 4.65f);
                proTv.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                proTv.transform.localScale = Vector3.one * 0.65f;
            }
            else
            {
                Debug.LogWarning($"[HachimiWorld] ProTV prefab not found at {ProTvSimplePrefabPath}");
            }
        }

        private static void SetupAudioLink(Transform parent)
        {
            GameObject audioLinkPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AudioLinkPrefabPath);
            if (audioLinkPrefab != null)
            {
                GameObject audioLink = (GameObject)PrefabUtility.InstantiatePrefab(audioLinkPrefab);
                audioLink.name = "AudioLink";
                audioLink.transform.SetParent(parent);
                audioLink.transform.position = new Vector3(4.3f, 0.2f, 4.2f);
            }
            else
            {
                Debug.LogWarning($"[HachimiWorld] AudioLink prefab not found at {AudioLinkPrefabPath}");
            }
        }

        private static void SetupM0CoverTest(Transform parent, Material frameMat, Material coverMat)
        {
            GameObject root = new GameObject("M0_CoverImageTest_Board");
            root.transform.SetParent(parent);
            root.transform.position = new Vector3(1.1f, 2.2f, 4.82f);

            // Backing frame
            CreatePbBox("CoverFrame", root.transform, Vector3.zero, new Vector3(1.35f, 1.35f, 0.08f), frameMat, true);

            // Interactive Quad receiving the downloaded JPEG cover
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "M0_CoverQuad_ClickToReload";
            quad.transform.SetParent(root.transform);
            quad.transform.localPosition = new Vector3(0f, 0f, -0.055f);
            quad.transform.localRotation = Quaternion.identity;
            quad.transform.localScale = new Vector3(1.2f, 1.2f, 1f);

            MeshRenderer quadRenderer = quad.GetComponent<MeshRenderer>();
            quadRenderer.sharedMaterial = coverMat;

            // Status label underneath the cover
            Text statusText = CreateWorldSign(
                "CoverStatusText",
                root.transform,
                new Vector3(0f, -0.95f, -0.05f),
                Vector3.zero,
                "M0 JPEG Cover Test\n(Click cover to reload)",
                1.65f,
                0.55f,
                HexColor("#EBE9E7"),
                HexColor("#2B2A25")
            );

            // Ensure UdonSharpProgramAsset exists & is compiled before attaching M0CoverImageTest
            EnsureUdonSharpProgramAsset(
                "Assets/_HachimiWorld/Scripts/M0CoverImageTest.cs",
                "Assets/_HachimiWorld/Scripts/M0CoverImageTest.asset"
            );

            // Attach UdonSharpBehaviour M0CoverImageTest
            M0CoverImageTest coverTest = quad.AddUdonSharpComponent<M0CoverImageTest>();
            if (coverTest != null)
            {
                SerializedObject so = new SerializedObject(coverTest);
                so.FindProperty("targetRenderer").objectReferenceValue = quadRenderer;
                so.FindProperty("statusText").objectReferenceValue = statusText;
                so.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(coverTest);
                EditorUtility.SetDirty(coverTest);
            }
        }

        private static void EnsureUdonSharpProgramAsset(string scriptPath, string assetPath)
        {
            MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
            if (script == null)
            {
                Debug.LogWarning($"[HachimiWorld] Could not find script at {scriptPath}");
                return;
            }

            UdonSharpProgramAsset programAsset = AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(assetPath);
            if (programAsset == null)
            {
                programAsset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
                programAsset.sourceCsScript = script;
                AssetDatabase.CreateAsset(programAsset, assetPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            else if (programAsset.sourceCsScript != script)
            {
                programAsset.sourceCsScript = script;
                EditorUtility.SetDirty(programAsset);
                AssetDatabase.SaveAssets();
            }

            // Reset internal lookup caches in case this runs multiple times in one Editor session
            MethodInfo resetCaches = typeof(UdonSharpEditorUtility).GetMethod(
                "ResetCaches",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public
            );
            resetCaches?.Invoke(null, null);

            UdonSharpProgramAsset.CompileAllCsPrograms(true);
        }

        private static void SetupLighting(Transform parent)
        {
            // 1 soft warm directional light (Quest budget: 0-1 realtime lights; Baked/Mixed preferred)
            GameObject dirObj = new GameObject("Light_Directional_MoonFill");
            dirObj.transform.SetParent(parent);
            dirObj.transform.rotation = Quaternion.Euler(42f, -35f, 0f);
            Light dirLight = dirObj.AddComponent<Light>();
            dirLight.type = LightType.Directional;
            dirLight.color = HexColor("#FFDDC2");
            dirLight.intensity = 0.35f;
            dirLight.shadows = LightShadows.None;
            dirLight.lightmapBakeType = LightmapBakeType.Mixed;

            // Warm tungsten pendant point lights (Baked for Quest 72fps budget)
            CreatePointLight("Light_VinylWall_Warm", parent, new Vector3(-2.6f, 4.2f, 3.2f), HexColor("#FFBC82"), 2.2f, 9f, LightmapBakeType.Baked);
            CreatePointLight("Light_Bar_WarmOrange", parent, new Vector3(4.3f, 3.6f, 2.2f), HexColor("#FFA25B"), 2.4f, 8.5f, LightmapBakeType.Baked);
            CreatePointLight("Light_Lounge_Soft", parent, new Vector3(-3.8f, 3.8f, 1.0f), HexColor("#FFE0B8"), 1.8f, 9f, LightmapBakeType.Baked);
            CreatePointLight("Light_Loft_Cozy", parent, new Vector3(4.5f, 4.8f, -3.2f), HexColor("#FFD3A8"), 1.5f, 6.5f, LightmapBakeType.Baked);
            CreatePointLight("Light_SecretRoom_Orange", parent, new Vector3(5.5f, 2.2f, -3.5f), HexColor("#FF7022"), 1.4f, 4.5f, LightmapBakeType.Baked);

            // Light Probe Group for dynamic avatars & pickups
            GameObject probeObj = new GameObject("LightProbeGroup_MainLounge");
            probeObj.transform.SetParent(parent);
            LightProbeGroup lpg = probeObj.AddComponent<LightProbeGroup>();
            var probes = new List<Vector3>();
            float[] xs = { -5.5f, -2.0f, 1.5f, 5.5f };
            float[] ys = { 0.8f, 2.2f, 4.0f };
            float[] zs = { -3.8f, -0.5f, 3.5f };
            foreach (float x in xs)
                foreach (float y in ys)
                    foreach (float z in zs)
                        probes.Add(new Vector3(x, y, z));
            lpg.probePositions = probes.ToArray();

            // Reflection Probe
            GameObject reflObj = new GameObject("ReflectionProbe_Center");
            reflObj.transform.SetParent(parent);
            reflObj.transform.position = new Vector3(0f, 2.4f, 0f);
            ReflectionProbe rp = reflObj.AddComponent<ReflectionProbe>();
            rp.mode = ReflectionProbeMode.Baked;
            rp.size = new Vector3(14.5f, 6f, 10.5f);
            rp.boxProjection = true;
        }

        private static void CreatePointLight(string name, Transform parent, Vector3 pos, Color color, float intensity, float range, LightmapBakeType bakeType)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent);
            obj.transform.position = pos;
            Light l = obj.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            l.lightmapBakeType = bakeType;
        }

        private static GameObject CreatePbBox(string name, Transform parent, Vector3 centerPos, Vector3 size, Material mat, bool isStatic)
        {
            ProBuilderMesh pb = ShapeGenerator.GenerateCube(PivotLocation.Center, size);
            GameObject go = pb.gameObject;
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = centerPos;

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null)
            {
                mr.sharedMaterial = mat;
            }

            pb.ToMesh();
            pb.Refresh();

            // Replace MeshCollider with lightweight BoxCollider for Quest performance
            MeshCollider mc = go.GetComponent<MeshCollider>();
            if (mc != null) Object.DestroyImmediate(mc);
            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.size = size;

            if (isStatic)
            {
                GameObjectUtility.SetStaticEditorFlags(go, RoomStaticFlags);
            }

            return go;
        }

        private static Text CreateWorldSign(string name, Transform parent, Vector3 localPos, Vector3 localEuler,
            string label, float widthMeters, float heightMeters, Color textColor, Color bgColor)
        {
            GameObject canvasObj = new GameObject(name);
            canvasObj.transform.SetParent(parent, false);
            canvasObj.transform.localPosition = localPos;
            canvasObj.transform.localEulerAngles = localEuler;

            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;

            RectTransform rect = canvasObj.GetComponent<RectTransform>();
            float pxPerMeter = 200f;
            rect.sizeDelta = new Vector2(widthMeters * pxPerMeter, heightMeters * pxPerMeter);
            rect.localScale = Vector3.one / pxPerMeter;

            GameObject bgObj = new GameObject("Background");
            bgObj.transform.SetParent(canvasObj.transform, false);
            Image bgImg = bgObj.AddComponent<Image>();
            bgImg.color = bgColor;
            RectTransform bgRect = bgObj.GetComponent<RectTransform>();
            bgRect.anchorMin = Vector2.zero;
            bgRect.anchorMax = Vector2.one;
            bgRect.offsetMin = Vector2.zero;
            bgRect.offsetMax = Vector2.zero;

            GameObject txtObj = new GameObject("Label");
            txtObj.transform.SetParent(canvasObj.transform, false);
            Text txt = txtObj.AddComponent<Text>();
            txt.text = label;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = textColor;
            txt.fontSize = 30;
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 14;
            txt.resizeTextMaxSize = 36;
            Font builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (builtinFont == null) builtinFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            txt.font = builtinFont;

            RectTransform txtRect = txtObj.GetComponent<RectTransform>();
            txtRect.anchorMin = Vector2.zero;
            txtRect.anchorMax = Vector2.one;
            txtRect.offsetMin = new Vector2(18f, 12f);
            txtRect.offsetMax = new Vector2(-18f, -12f);

            return txt;
        }

        private static Material CreateOrUpdateMaterial(string matName, string albedoHex, float metallic, float smoothness,
            string emissionHex = null, float emissionIntensity = 0f)
        {
            string path = $"{MaterialsDir}/{matName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);

            Shader shader = Shader.Find("VRChat/Mobile/Standard Lite");
            if (shader == null) shader = Shader.Find("Standard");

            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            mat.SetColor("_Color", HexColor(albedoHex));
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Glossiness", smoothness);

            if (!string.IsNullOrEmpty(emissionHex) && emissionIntensity > 0f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", HexColor(emissionHex) * emissionIntensity);
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", Color.black);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void RegisterSceneInBuildSettings(string scenePath)
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            foreach (var s in scenes)
            {
                if (s.path == scenePath)
                {
                    s.enabled = true;
                    EditorBuildSettings.scenes = scenes.ToArray();
                    return;
                }
            }
            scenes.Insert(0, new EditorBuildSettingsScene(scenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        private static void EnsureDirectory(string assetRelativePath)
        {
            if (string.IsNullOrEmpty(assetRelativePath)) return;
            string fullPath = Path.GetFullPath(assetRelativePath);
            if (!Directory.Exists(fullPath))
            {
                Directory.CreateDirectory(fullPath);
            }
        }

        private static Color HexColor(string hex)
        {
            return ColorUtility.TryParseHtmlString(hex, out Color c) ? c : Color.magenta;
        }
    }
}
