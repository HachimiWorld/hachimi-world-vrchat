using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ArchiTech.ProTV;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.Core;
using VRC.Editor;
using VRC.SDK3.Components;
using VRC.SDK3.Editor;
using VRC.SDK3.Video.Components;
using VRC.SDK3.Video.Components.AVPro;
using VRC.SDK3.Video.Components.Base;
using VRC.SDKBase;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.Api;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace HachimiWorld.Editor
{
    /// <summary>
    /// Builds the full polished Hachimi Vinyl Lounge scene (Assets/_HachimiWorld/Scenes/MainLounge.unity)
    /// combining Poly Haven CC0 1K PBR textures & furniture, custom Blender 5.3 hero models,
    /// Nano Banana panoramic skylines & risograph poster art, 20 interactive vinyl pickups + turntable,
    /// 3 atmosphere presets, baked GPU lightmaps, and Quest-safe VRChat/Mobile/Standard Lite shaders.
    /// </summary>
    [InitializeOnLoad]
    public static class MainLoungeSceneGenerator
    {
        private const string ScenePath = "Assets/_HachimiWorld/Scenes/MainLounge.unity";
        private const string MatDir = "Assets/_HachimiWorld/Materials/MainLounge";
        private const string FlagPath = "Temp/trigger_mainlounge_build.flag";
        private const string ResultPath = "Temp/mainlounge_build_result.txt";

        private const string VrcWorldPrefabPath = "Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCWorld.prefab";
        private const string ProTvSimplePrefabPath = "Packages/dev.architech.protv/Simple (ProTV).prefab";
        private const string AudioLinkPrefabPath = "Packages/com.llealloo.audiolink/Runtime/AudioLink.prefab";

        // Production /vrc/* gateway constants
        private const string API_BASE = "https://api.hachimi.world";
        private const string COVER_BASE = "https://storage.hachimi.world";
        private const string WORLD_ID = "vinyl_lounge";
        // Optional local Blueprint ID (read from .local/world_id.txt or HACHIMI_VRC_WORLD_ID; empty for fresh forks)
        private static string ResolveWorldBlueprintId()
        {
            string envId = Environment.GetEnvironmentVariable("HACHIMI_VRC_WORLD_ID");
            if (!string.IsNullOrWhiteSpace(envId)) return envId.Trim();
            try
            {
                string localFile = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".local", "world_id.txt"));
                if (File.Exists(localFile))
                {
                    string id = File.ReadAllText(localFile).Trim();
                    if (!string.IsNullOrWhiteSpace(id)) return id;
                }
            }
            catch { }
            return "";
        }
        private static string WorldBlueprintId => ResolveWorldBlueprintId();
        private const bool IncludeMediaTestBench1639 = false; // Set true to re-enable #1639 diagnostic board (e.g. for Quest #1647)

        private static readonly StaticEditorFlags RoomStaticFlags =
            StaticEditorFlags.ContributeGI |
            StaticEditorFlags.OccluderStatic |
            StaticEditorFlags.OccludeeStatic |
            StaticEditorFlags.ReflectionProbeStatic |
            StaticEditorFlags.BatchingStatic;

        private static readonly (string title, string artist, string origin)[] MockTracks = new[]
        {
            ("Midnight Vinyl Nocturne", "Hachimi Lounge", "Lo-Fi Jazz"),
            ("Rain on the Window", "Midnight Session", "Ambient Lo-Fi"),
            ("Warm Walnut Blues", "Late Trio", "Acoustic Blues"),
            ("City Lights 02:00", "Night Bus", "City Pop"),
            ("Quiet Street Quartet", "Shibuya Jazz", "Late-Night Jazz"),
            ("Slow Pour Espresso", "Corner Bar", "Chillhop"),
            ("Amber Lamp Waltz", "Soft Keys", "Waltz"),
            ("Hachimi Vinyl Theme", "Hachimi World", "Instrumental"),
            ("Drizzle Over Minato", "Rain Tape", "Ambient"),
            ("Countertop Groove", "Slow Roast", "Neo-Soul"),
            ("Warm Brass Groove", "Side B Collective", "Funk"),
            ("Loft Afternoon", "Quiet Piano", "Piano"),
            ("Late FM 88.8", "Night Radio", "Broadcast"),
            ("33 RPM Prelude", "Analog Room", "Strings"),
            ("Velvet Swing", "Midnight Club", "Swing"),
            ("Tonearm Whisper", "Tonearm Quartet", "Bossa Nova"),
            ("Iced Coffee Break", "Regulars", "Jazz Hop"),
            ("Sunbeam Window", "Sunbeam Club", "Acoustic"),
            ("Soft Tape Echo", "Tape Machine", "Synth Chill"),
            ("Last Track Before Closing", "Hachimi Lounge", "Ballad"),
        };

        private static double _lastPollTime;
        private static bool _isRunning;

        static MainLoungeSceneGenerator()
        {
            EditorApplication.delayCall += CheckAutoTrigger;
            EditorApplication.update += PollAutoTrigger;
        }

        private static void PollAutoTrigger()
        {
            if (_isRunning) return;
            if (EditorApplication.timeSinceStartup - _lastPollTime < 1.5) return;
            _lastPollTime = EditorApplication.timeSinceStartup;
            CheckAutoTrigger();
        }

        private static void CheckAutoTrigger()
        {
            if (_isRunning || !File.Exists(FlagPath)) return;
            _isRunning = true;
            string mode = "generate_bake_test";
            try
            {
                mode = File.ReadAllText(FlagPath).Trim();
                File.Delete(FlagPath);
            }
            catch { }

            RunFullPipeline(mode);
        }

        private static void PurgeAllCandelabrasPatch()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            string[] targets = { "Bistro_TableCandles", "BackBar_Candles", "WindowSill_BrassCandles", "Secret_AltarCandles" };
            int removed = 0;
            foreach (string tName in targets)
            {
                GameObject go = GameObject.Find(tName);
                if (go != null)
                {
                    Object.DestroyImmediate(go);
                    removed++;
                }
            }
            // Also catch any stray object using brass_candleholders
            foreach (GameObject allGo in Object.FindObjectsOfType<GameObject>(true))
            {
                if (allGo != null && allGo.name.ToLowerInvariant().Contains("candle"))
                {
                    if (!allGo.name.StartsWith("Baked_"))
                    {
                        Object.DestroyImmediate(allGo);
                        removed++;
                    }
                }
            }

            // Re-balance BackBar_StudioTapeReel cleanly on the now-uncluttered back bar shelf!
            GameObject reel = GameObject.Find("BackBar_StudioTapeReel");
            if (reel != null)
            {
                reel.transform.position = new Vector3(6.62f, 1.18f, 1.46f);
                EditorUtility.SetDirty(reel);
            }

            // Prune destroyed candle renderers from HachimiAmbientLife cleanly
            HachimiAmbientLife ambient = Object.FindObjectOfType<HachimiAmbientLife>(true);
            if (ambient != null)
            {
                SerializedObject so = new SerializedObject(ambient);
                SerializedProperty rProp = so.FindProperty("candleFlameRenderers");
                SerializedProperty iProp = so.FindProperty("candleFlameMatIndices");
                if (rProp != null && iProp != null)
                {
                    var validR = new List<UnityEngine.Object>();
                    var validI = new List<int>();
                    for (int k = 0; k < rProp.arraySize; k++)
                    {
                        UnityEngine.Object rObj = rProp.GetArrayElementAtIndex(k).objectReferenceValue;
                        if (rObj != null)
                        {
                            validR.Add(rObj);
                            validI.Add(k < iProp.arraySize ? iProp.GetArrayElementAtIndex(k).intValue : 0);
                        }
                    }
                    rProp.arraySize = validR.Count;
                    iProp.arraySize = validI.Count;
                    for (int k = 0; k < validR.Count; k++)
                    {
                        rProp.GetArrayElementAtIndex(k).objectReferenceValue = validR[k];
                        iProp.GetArrayElementAtIndex(k).intValue = validI[k];
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                    UdonSharpEditorUtility.CopyProxyToUdon(ambient);
                    EditorUtility.SetDirty(ambient);
                }
            }

            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();

            var gate = SceneGeometryAuditor.RunFullSceneAudit(true);
            string artDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".gemini", "antigravity", "brain", "01b2a9b3-07bd-436c-83b7-eab632e63b97");
            CaptureReviewShot(Path.Combine(artDir, "v1_wave2_bar_bottles_ship.png"), new Vector3(4.55f, 1.52f, 1.98f), new Vector3(6.62f, 1.32f, 1.98f), 50f);
            WriteResult($"SUCCESS: Purged {removed} candelabra object(s)! gatePassed={gate.Passed} Props={gate.PropsAudited} Clips={gate.Clips} Floats={gate.Floats} Overhangs={gate.Overhangs} Sunks={gate.Sunks} BadTilts={gate.BadTilts}");
        }

        private static GameObject SpawnSketchfabAsset(string fbxAssetPath, string objName, Transform parent,
            Vector3 pos, Quaternion rot, Vector3 scale, bool addCollider, bool isStatic)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxAssetPath);
            if (prefab == null)
            {
                Debug.LogWarning($"[HachimiWorld] Missing Sketchfab FBX: {fbxAssetPath}");
                return null;
            }
            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.name = objName;
            inst.transform.SetParent(parent, false);
            inst.transform.position = pos;
            inst.transform.rotation = rot;
            inst.transform.localScale = scale;
            if (isStatic)
            {
                foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
                {
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, RoomStaticFlags);
                }
            }
            if (addCollider) AddTightLocalBoxCollider(inst, 0.015f);
            return inst;
        }

        private static void ExtractSketchfabMaterialsAndTextures(string fbxAssetPath, string folderPath)
        {
            ModelImporter mi = AssetImporter.GetAtPath(fbxAssetPath) as ModelImporter;
            if (mi == null) return;
            string texDir = $"{folderPath}/textures";
            string matDir = $"{folderPath}/materials";
            EnsureDir(texDir);
            EnsureDir(matDir);

            mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
            mi.ExtractTextures(texDir);
            mi.SaveAndReimport();

            // Extract embedded materials so we can safely tune glass/emission/roughness in Unity!
            UnityEngine.Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(fbxAssetPath);
            bool remapped = false;
            foreach (UnityEngine.Object sub in subAssets)
            {
                if (sub is Material mat)
                {
                    string safeName = string.Join("_", mat.name.Split(Path.GetInvalidFileNameChars())).Trim();
                    if (string.IsNullOrEmpty(safeName)) safeName = "SF_Mat";
                    string dstMat = $"{matDir}/{safeName}.mat";
                    Material existing = AssetDatabase.LoadAssetAtPath<Material>(dstMat);
                    if (existing == null)
                    {
                        Material copy = new Material(mat);
                        AssetDatabase.CreateAsset(copy, dstMat);
                        existing = copy;
                    }
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(mat), existing);
                    remapped = true;
                }
            }
            if (remapped) mi.SaveAndReimport();

            // Clamp extracted textures to max 1024px for Quest budget
            if (Directory.Exists(Path.GetFullPath(texDir)))
            {
                foreach (string f in Directory.GetFiles(Path.GetFullPath(texDir)))
                {
                    string fn = Path.GetFileName(f).ToLowerInvariant();
                    if (!fn.EndsWith(".png") && !fn.EndsWith(".jpg")) continue;
                    string rel = $"{texDir}/{Path.GetFileName(f)}";
                    TextureImporter ti = AssetImporter.GetAtPath(rel) as TextureImporter;
                    if (ti != null && ti.maxTextureSize > 1024)
                    {
                        ti.maxTextureSize = 1024;
                        ti.SaveAndReimport();
                    }
                }
            }
        }

        private static void ApplyV1SketchfabWave2Patch()
        {
            string sfRoot = "Assets/_HachimiWorld/Models/Sketchfab";
            string spkFbx = $"{sfRoot}/hifi_stack/SF_HiFiSpeaker_Single.fbx";
            string whiskyFbx = $"{sfRoot}/whisky_set/SF_whisky_set.fbx";
            string bottlesFbx = $"{sfRoot}/bar_bottles/SF_bar_bottles.fbx";
            string lampFbx = $"{sfRoot}/floor_lamp/SF_floor_lamp.fbx";
            string shipFbx = $"{sfRoot}/ship_bottle/SF_ship_bottle.fbx";

            ExtractSketchfabMaterialsAndTextures(spkFbx, $"{sfRoot}/hifi_stack");
            ExtractSketchfabMaterialsAndTextures(whiskyFbx, $"{sfRoot}/whisky_set");
            ExtractSketchfabMaterialsAndTextures(bottlesFbx, $"{sfRoot}/bar_bottles");
            ExtractSketchfabMaterialsAndTextures(lampFbx, $"{sfRoot}/floor_lamp");
            ExtractSketchfabMaterialsAndTextures(shipFbx, $"{sfRoot}/ship_bottle");

            // 1. Make floor lamp drum shade (Material.003) glow warm cream like Poll33 & warm up walnut wood stem!
            Material lampShade = AssetDatabase.LoadAssetAtPath<Material>($"{sfRoot}/floor_lamp/materials/Material.003.mat");
            if (lampShade != null)
            {
                lampShade.SetColor("_Color", HexColor("#FFF0D2"));
                lampShade.SetFloat("_Glossiness", 0.15f);
                lampShade.EnableKeyword("_EMISSION");
                lampShade.SetColor("_EmissionColor", new Color(1.0f, 0.84f, 0.56f, 1.0f) * 1.10f);
                EditorUtility.SetDirty(lampShade);
            }
            foreach (string woodMatName in new[] { "Material.001.mat", "Material.002.mat" })
            {
                Material wm = AssetDatabase.LoadAssetAtPath<Material>($"{sfRoot}/floor_lamp/materials/{woodMatName}");
                if (wm != null)
                {
                    wm.SetColor("_Color", HexColor("#5C3824"));
                    wm.SetFloat("_Glossiness", 0.42f);
                    EditorUtility.SetDirty(wm);
                }
            }

            // 2. Enable Standard Transparent + Glossy Glass on whisky_set (Why1.mat) and bar_bottles clear glass (Material.003.mat)!
            foreach (string tMatPath in new[] { $"{sfRoot}/whisky_set/materials/Why1.mat", $"{sfRoot}/bar_bottles/materials/Material.003.mat" })
            {
                Material tm = AssetDatabase.LoadAssetAtPath<Material>(tMatPath);
                if (tm == null) continue;
                if (tm.mainTexture != null)
                {
                    string tp = AssetDatabase.GetAssetPath(tm.mainTexture);
                    TextureImporter ti = AssetImporter.GetAtPath(tp) as TextureImporter;
                    if (ti != null && !ti.alphaIsTransparency)
                    {
                        ti.alphaIsTransparency = true;
                        ti.SaveAndReimport();
                    }
                }
                tm.SetFloat("_Mode", 3f);
                tm.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                tm.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                tm.SetInt("_ZWrite", 0);
                tm.DisableKeyword("_ALPHATEST_ON");
                tm.DisableKeyword("_ALPHABLEND_ON");
                tm.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                tm.renderQueue = 3000;
                tm.SetFloat("_Glossiness", 0.92f);
                if (tMatPath.Contains("bar_bottles"))
                {
                    tm.SetColor("_Color", new Color(0.95f, 0.72f, 0.36f, 0.48f));
                }
                else
                {
                    tm.SetColor("_Color", new Color(1.0f, 0.96f, 0.88f, 0.78f));
                }
                EditorUtility.SetDirty(tm);
            }

            // Also ensure ship_bottle glass looks crystal clear
            Shader whiskyShader = Shader.Find("HachimiWorld/WhiskyGlass");
            string shipMatDir = $"{sfRoot}/ship_bottle/materials";
            if (whiskyShader != null && Directory.Exists(Path.GetFullPath(shipMatDir)))
            {
                foreach (string mf in Directory.GetFiles(Path.GetFullPath(shipMatDir), "*.mat"))
                {
                    string rel = $"{shipMatDir}/{Path.GetFileName(mf)}";
                    Material m = AssetDatabase.LoadAssetAtPath<Material>(rel);
                    if (m == null) continue;
                    string mn = m.name.ToLowerInvariant();
                    if ((mn.Contains("glass") || mn.Contains("bottle")) && m.mainTexture == null)
                    {
                        m.shader = whiskyShader;
                        m.SetColor("_BaseColor", new Color(0.86f, 0.92f, 0.96f, 0.16f));
                        m.SetColor("_RimColor", new Color(1.0f, 0.95f, 0.85f, 1.0f));
                        m.SetFloat("_FresnelPower", 2.8f);
                        m.SetFloat("_RimStrength", 1.40f);
                        m.SetFloat("_GlowStrength", 0.08f);
                        EditorUtility.SetDirty(m);
                    }
                }
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            // 3. Upgrade ALL 4 Hi-Fi speakers (using GameObject.Find across full hierarchy!) to Glowbox 3D's wood-grain 3-way speaker!
            GameObject vinylRoot = GameObject.Find("03_VinylWall_And_Turntable");
            var speakerSpecs = new (string name, Vector3 pos, float rotY)[]
            {
                ("HiFiSpeaker_NorthLeft",  new Vector3(-5.58f, 0.000f,  4.46f), 165f),
                ("HiFiSpeaker_NorthRight", new Vector3( 0.85f, 0.000f,  4.35f), 205f),
                ("HiFiSpeaker_BarSouth",   new Vector3( 5.95f, 0.004f, -0.45f), -55f),
                ("HiFiSpeaker_SouthWest",  new Vector3(-6.25f, 0.004f, -4.45f),  42f),
            };
            foreach (var sp in speakerSpecs)
            {
                GameObject oldSpk = GameObject.Find(sp.name);
                Transform spParent = oldSpk != null ? oldSpk.transform.parent : (vinylRoot != null ? vinylRoot.transform : null);
                if (oldSpk != null) Object.DestroyImmediate(oldSpk);
                if (spParent != null)
                {
                    SpawnSketchfabAsset(spkFbx, sp.name, spParent,
                        sp.pos, Quaternion.Euler(0f, sp.rotY, 0f), Vector3.one * 0.82f, true, true);
                }
            }

            // 2. Upgrade Floor Lamp beside Sofa & Christmas Tree to Poll33-style Mid-Century Walnut Drum Lamp!
            GameObject loungeRoot = GameObject.Find("04_WindowLounge_And_Mirror");
            if (loungeRoot != null)
            {
                Transform oldLamp = loungeRoot.transform.Find("Lounge_BrassArcFloorLamp");
                if (oldLamp != null) Object.DestroyImmediate(oldLamp.gameObject);
                SpawnSketchfabAsset(lampFbx, "Lounge_BrassArcFloorLamp", loungeRoot.transform,
                    new Vector3(-5.88f, 0.000f, 2.22f), Quaternion.Euler(0f, 35f, 0f), Vector3.one * 1.02f, true, true);
            }

            // 3. Upgrade Back Bar Shelf with Crystal Whisky Bottle & 3 Ice Glasses, Cork Bar Bottles, and Ship-in-a-Bottle!
            GameObject decorRoot = GameObject.Find("02_Decor_And_Furniture");
            if (decorRoot != null)
            {
                Transform oldL = decorRoot.transform.Find("BackBar_WineBottles_L");
                if (oldL != null) Object.DestroyImmediate(oldL.gameObject);
                SpawnSketchfabAsset(whiskyFbx, "BackBar_WineBottles_L", decorRoot.transform,
                    new Vector3(6.62f, 1.180f, 0.78f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 0.90f, false, true);

                Transform oldR = decorRoot.transform.Find("BackBar_WineBottles_R");
                if (oldR != null) Object.DestroyImmediate(oldR.gameObject);
                SpawnSketchfabAsset(bottlesFbx, "BackBar_WineBottles_R", decorRoot.transform,
                    new Vector3(6.62f, 1.180f, 3.22f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 0.95f, false, true);

                Transform oldKit = decorRoot.transform.Find("BackBar_VinylCareKit");
                if (oldKit != null) Object.DestroyImmediate(oldKit.gameObject);
                SpawnSketchfabAsset(shipFbx, "BackBar_VinylCareKit", decorRoot.transform,
                    new Vector3(6.62f, 1.180f, 2.68f), Quaternion.Euler(0f, 0f, 0f), Vector3.one * 0.90f, false, true);
            }

            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();

            // 4. Hard Geometry Gate + 3 Close-Up Visual Verification Shots!
            var gate = SceneGeometryAuditor.RunFullSceneAudit(true);
            string artDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".gemini", "antigravity", "brain", "01b2a9b3-07bd-436c-83b7-eab632e63b97");
            CaptureReviewShot(Path.Combine(artDir, "v1_wave2_speakers_xmas.png"), new Vector3(-3.35f, 1.45f, 2.75f), new Vector3(-5.45f, 1.05f, 3.85f), 46f);
            CaptureReviewShot(Path.Combine(artDir, "v1_wave2_bar_bottles_ship.png"), new Vector3(4.55f, 1.52f, 1.98f), new Vector3(6.62f, 1.32f, 1.98f), 50f);
            CaptureReviewShot(Path.Combine(artDir, "v1_wave2_lounge_lamp.png"), new Vector3(-2.35f, 1.42f, 0.35f), new Vector3(-5.65f, 1.08f, 2.25f), 50f);

            if (!gate.Passed)
            {
                WriteResult($"GATE_FAIL_SUMMARY: Props={gate.PropsAudited} Clips={gate.Clips} Floats={gate.Floats} Overhangs={gate.Overhangs} Sunks={gate.Sunks} BadTilts={gate.BadTilts}");
                foreach (string fl in gate.FailureLines) WriteResult("  FAIL: " + fl.Trim());
                WriteResult("FAILED: Sketchfab Wave 2 geometry gate reported issues — see failure lines above.");
                return;
            }
            WriteResult($"SUCCESS: Sketchfab Wave 2 applied & HARD_GEOMETRY_GATE_PASS! Props={gate.PropsAudited} Clips=0 Floats=0 Overhangs=0 Sunks=0 BadTilts=0 Tris={gate.TotalSceneTriangles}");
        }

        private static void ApplyV1RealismUpgradePatch()
        {
            // 1. Configure importers for new v1 upgrade textures & CC0 normal maps
            string firRgbaPath = "Assets/_HachimiWorld/Textures/PBR/v1_upgrade/Tex_PolyHaven_FirTwigs_RGBA.png";
            string firNormPath = "Assets/_HachimiWorld/Textures/PBR/v1_upgrade/Tex_PolyHaven_FirTwigs_Normal.jpg";
            string barkDiffPath = "Assets/_HachimiWorld/Textures/PBR/v1_upgrade/Tex_PolyHaven_FirBark_Diff.jpg";
            string barkNormPath = "Assets/_HachimiWorld/Textures/PBR/v1_upgrade/Tex_PolyHaven_FirBark_Normal.jpg";
            string plaidPath = "Assets/_HachimiWorld/Textures/PBR/v1_upgrade/Tex_SofaBlanket_Plaid.jpg";

            TextureImporter firTi = AssetImporter.GetAtPath(firRgbaPath) as TextureImporter;
            if (firTi != null)
            {
                firTi.alphaIsTransparency = true;
                firTi.mipmapEnabled = true;
                firTi.maxTextureSize = 1024;
                firTi.SaveAndReimport();
            }
            foreach (string np in new[] { firNormPath, barkNormPath })
            {
                TextureImporter nti = AssetImporter.GetAtPath(np) as TextureImporter;
                if (nti != null && nti.textureType != TextureImporterType.NormalMap)
                {
                    nti.textureType = TextureImporterType.NormalMap;
                    nti.maxTextureSize = 1024;
                    nti.SaveAndReimport();
                }
            }
            string[] newCc0Ids = { "modern_arm_chair_01", "ClassicNightstand_01", "television_02", "chess_set", "Camera_01", "concrete_cat_statue", "horse_statue_01" };
            foreach (string cid in newCc0Ids)
            {
                string texFolder = $"Assets/_HachimiWorld/Models/CC0/{cid}/textures";
                if (!Directory.Exists(Path.GetFullPath(texFolder))) continue;
                foreach (string f in Directory.GetFiles(Path.GetFullPath(texFolder)))
                {
                    string fn = Path.GetFileName(f).ToLowerInvariant();
                    if (!fn.EndsWith(".jpg") && !fn.EndsWith(".png")) continue;
                    string rel = $"{texFolder}/{Path.GetFileName(f)}";
                    TextureImporter cti = AssetImporter.GetAtPath(rel) as TextureImporter;
                    if (cti != null)
                    {
                        bool dirty = false;
                        if (fn.Contains("_nor_") && cti.textureType != TextureImporterType.NormalMap)
                        {
                            cti.textureType = TextureImporterType.NormalMap;
                            dirty = true;
                        }
                        if (cti.maxTextureSize > 1024)
                        {
                            cti.maxTextureSize = 1024;
                            dirty = true;
                        }
                        if (dirty) cti.SaveAndReimport();
                    }
                }
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            // 2. Upgrade Christmas Tree materials to real Poly Haven scanned fir twigs (RGBA alpha cutout + normal) & fir bark!
            Material pineMat = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_Christmas_PineBoughCutout.mat");
            Texture2D firRgbaTex = AssetDatabase.LoadAssetAtPath<Texture2D>(firRgbaPath);
            Texture2D firNormTex = AssetDatabase.LoadAssetAtPath<Texture2D>(firNormPath);
            if (pineMat != null && firRgbaTex != null)
            {
                pineMat.mainTexture = firRgbaTex;
                pineMat.SetColor("_Color", Color.white);
                pineMat.SetFloat("_Cutoff", 0.34f);
                if (firNormTex != null && pineMat.HasProperty("_BumpMap"))
                {
                    pineMat.SetTexture("_BumpMap", firNormTex);
                    pineMat.EnableKeyword("_NORMALMAP");
                    if (pineMat.HasProperty("_BumpScale")) pineMat.SetFloat("_BumpScale", 0.85f);
                }
                EditorUtility.SetDirty(pineMat);
            }
            Material firBarkMat = CreatePbrMat("Mat_Christmas_FirBark", barkDiffPath, barkNormPath, null, "#D4C6B8", 0.0f, 0.14f, new Vector2(2f, 4f));
            GameObject xmasObj = GameObject.Find("Lounge_ChristmasTree");
            if (xmasObj != null)
            {
                Transform boughsTf = xmasObj.transform.Find("Tree_PineBoughs");
                if (boughsTf != null && pineMat != null)
                {
                    Renderer br = boughsTf.GetComponent<Renderer>();
                    if (br != null) br.sharedMaterial = pineMat;
                }
                Transform trunkTf = xmasObj.transform.Find("Tree_Trunk");
                if (trunkTf != null && firBarkMat != null)
                {
                    Renderer tr = trunkTf.GetComponent<Renderer>();
                    if (tr != null) tr.sharedMaterial = firBarkMat;
                }
            }

            // 3. Apply woven tartan plaid wool material to Blender Cloth-simulated Sofa Blankets!
            Material plaidMat = CreatePbrMat("Mat_SofaBlanket_Plaid", plaidPath, null, null, "#FFFFFF", 0.0f, 0.08f, new Vector2(1.4f, 1.4f));
            foreach (string bName in new[] { "Lounge_SofaThrowBlanket", "Loft_SofaThrowBlanket" })
            {
                GameObject bo = GameObject.Find(bName);
                if (bo != null)
                {
                    foreach (Renderer r in bo.GetComponentsInChildren<Renderer>(true))
                    {
                        r.sharedMaterial = plaidMat;
                        EditorUtility.SetDirty(r);
                    }
                }
            }

            // 4. Upgrade Whisky Glass & Amber Liquid to custom Quest-safe HachimiWorld/WhiskyGlass Fresnel shader!
            Shader whiskyShader = Shader.Find("HachimiWorld/WhiskyGlass");
            if (whiskyShader != null)
            {
                Material whiskyAmberMat = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_WhiskeyAmber.mat");
                if (whiskyAmberMat != null)
                {
                    whiskyAmberMat.shader = whiskyShader;
                    whiskyAmberMat.SetColor("_BaseColor", new Color(0.86f, 0.43f, 0.07f, 0.62f));
                    whiskyAmberMat.SetColor("_RimColor", new Color(1.0f, 0.90f, 0.72f, 1.0f));
                    whiskyAmberMat.SetFloat("_FresnelPower", 2.6f);
                    whiskyAmberMat.SetFloat("_RimStrength", 1.35f);
                    whiskyAmberMat.SetFloat("_GlowStrength", 0.36f);
                    EditorUtility.SetDirty(whiskyAmberMat);
                }
                Material clearGlassMat = CreateOrLoadShaderMat("Mat_WhiskyGlass_Crystal", whiskyShader);
                clearGlassMat.SetColor("_BaseColor", new Color(0.86f, 0.90f, 0.94f, 0.18f));
                clearGlassMat.SetColor("_RimColor", new Color(1.0f, 0.96f, 0.88f, 1.0f));
                clearGlassMat.SetFloat("_FresnelPower", 2.9f);
                clearGlassMat.SetFloat("_RimStrength", 1.45f);
                clearGlassMat.SetFloat("_GlowStrength", 0.08f);
                EditorUtility.SetDirty(clearGlassMat);

                foreach (string wName in new[] { "BarDrink_Whiskey_00", "BarDrink_Whiskey_01" })
                {
                    GameObject wo = GameObject.Find(wName);
                    if (wo == null) continue;
                    foreach (Renderer r in wo.GetComponentsInChildren<Renderer>(true))
                    {
                        string rn = r.gameObject.name.ToLowerInvariant();
                        if (rn.Contains("glass") || rn.Contains("tumbler") || rn.Contains("cup"))
                        {
                            r.sharedMaterial = clearGlassMat;
                            EditorUtility.SetDirty(r);
                        }
                    }
                }
            }

            // 5. Cinema Floor Sheen + Cold-Blue Snowy Window Moonlight Gobo Pool (Poll33 contrast, 0 realtime lights!)
            Material floorMat = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_PBR_ParquetFloor.mat");
            if (floorMat != null)
            {
                if (floorMat.HasProperty("_Glossiness")) floorMat.SetFloat("_Glossiness", 0.64f);
                EditorUtility.SetDirty(floorMat);
            }
            GameObject lightingRoot = GameObject.Find("07_Lighting_And_Effects");
            if (lightingRoot != null)
            {
                Transform oldGobo = lightingRoot.transform.Find("Lighting_WestWindowMoonlightGobo");
                if (oldGobo != null) Object.DestroyImmediate(oldGobo.gameObject);
                Shader goboShader = Shader.Find("HachimiWorld/MoonlightWindowGobo");
                if (goboShader != null)
                {
                    Material goboMat = CreateOrLoadShaderMat("Mat_WestWindow_MoonlightGobo", goboShader);
                    goboMat.SetColor("_Color", new Color(0.38f, 0.66f, 1.0f, 0.28f));
                    goboMat.SetFloat("_PaneCols", 3f);
                    goboMat.SetFloat("_PaneRows", 2f);
                    goboMat.SetFloat("_MullionWidth", 0.06f);
                    goboMat.SetFloat("_Feather", 0.20f);
                    EditorUtility.SetDirty(goboMat);

                    GameObject gobo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    gobo.name = "Lighting_WestWindowMoonlightGobo";
                    gobo.transform.SetParent(lightingRoot.transform, false);
                    gobo.transform.position = new Vector3(-5.15f, 0.028f, -1.25f);
                    gobo.transform.rotation = Quaternion.Euler(90f, 90f, 0f);
                    gobo.transform.localScale = new Vector3(4.20f, 3.10f, 1f);
                    Object.DestroyImmediate(gobo.GetComponent<Collider>());
                    MeshRenderer gmr = gobo.GetComponent<MeshRenderer>();
                    gmr.sharedMaterial = goboMat;
                    gmr.shadowCastingMode = ShadowCastingMode.Off;
                    gmr.receiveShadows = false;
                }
            }

            // 6. Upgrade Lounge ArmChair & Loft Nightstand + Add 4 New Poly Haven Scanned Hero Storytelling Props!
            GameObject loungeRoot = GameObject.Find("04_WindowLounge_And_Mirror");
            GameObject loftRoot = GameObject.Find("05_SleepingLoft_Sanctuary");
            if (loungeRoot != null)
            {
                // Replace Lounge_CC0_ArmChair with Poly Haven modern_arm_chair_01 (Mid-Century slatted wood armchair!)
                Transform oldArm = loungeRoot.transform.Find("Lounge_CC0_ArmChair");
                if (oldArm != null) Object.DestroyImmediate(oldArm.gameObject);
                SpawnCC0Auto("modern_arm_chair_01", "Lounge_CC0_ArmChair", loungeRoot.transform,
                    new Vector3(-3.35f, 0.024f, -0.95f), Quaternion.Euler(0f, 18f, 0f), Vector3.one * 0.88f, true, true);

                // Cleanly place 4 new Poly Haven real scanned storytelling props on wide-open West_SillBench bays (Y=0.420m)!
                foreach (string n in new[] { "WindowSill_VintageCamera", "WindowSill_CatStatue", "WindowSill_HorseStatue", "WindowSill_VintageCRT_TV" })
                {
                    Transform prev = loungeRoot.transform.Find(n);
                    if (prev != null) Object.DestroyImmediate(prev.gameObject);
                }
                SpawnCC0Auto("Camera_01", "WindowSill_VintageCamera", loungeRoot.transform,
                    new Vector3(-6.78f, 0.420f, -1.36f), Quaternion.Euler(0f, 72f, 0f), Vector3.one * 0.95f, true, false);
                SpawnCC0Auto("concrete_cat_statue", "WindowSill_CatStatue", loungeRoot.transform,
                    new Vector3(-6.78f, 0.420f, 0.46f), Quaternion.Euler(0f, 102f, 0f), Vector3.one * 0.88f, true, false);
                SpawnCC0Auto("horse_statue_01", "WindowSill_HorseStatue", loungeRoot.transform,
                    new Vector3(-6.78f, 0.420f, 2.74f), Quaternion.Euler(0f, 110f, 0f), Vector3.one * 1.05f, true, false);
                SpawnCC0Auto("television_02", "WindowSill_VintageCRT_TV", loungeRoot.transform,
                    new Vector3(-6.88f, 0.420f, -2.56f), Quaternion.Euler(0f, 96f, 0f), Vector3.one * 0.82f, true, true);
            }
            if (loftRoot != null)
            {
                // Replace Hero_LoftNightstand with Poly Haven ClassicNightstand_01 (exact 0.567m tabletop height so lamp & succulent stay dead-flush!)
                Transform oldNight = loftRoot.transform.Find("Loft_SideTable");
                if (oldNight != null) Object.DestroyImmediate(oldNight.gameObject);
                GameObject newNight = SpawnCC0Auto("ClassicNightstand_01", "Loft_SideTable", loftRoot.transform,
                    new Vector3(6.35f, 2.858f, -3.95f), Quaternion.Euler(0f, -90f, 0f), new Vector3(0.90f, 0.81f, 0.90f), true, false);
                if (newNight != null) AddTightLocalBoxCollider(newNight, 0.01f);
            }

            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();

            // 7. Run Zero-Whitelist Hard Geometry Gate + Capture 4 High-Res Visual Verification Shots!
            var gate = SceneGeometryAuditor.RunFullSceneAudit(true);
            string artDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".gemini", "antigravity", "brain", "01b2a9b3-07bd-436c-83b7-eab632e63b97");
            CaptureReviewShot(Path.Combine(artDir, "v1_upgrade_xmas_closeup.png"), new Vector3(-3.35f, 1.45f, 3.05f), new Vector3(-5.25f, 1.15f, 3.95f), 42f);
            CaptureReviewShot(Path.Combine(artDir, "v1_upgrade_sofa_blanket.png"), new Vector3(-3.05f, 1.35f, -0.45f), new Vector3(-5.15f, 0.55f, 0.85f), 44f);
            CaptureReviewShot(Path.Combine(artDir, "v1_upgrade_lounge_wide.png"), new Vector3(0.45f, 1.75f, 1.85f), new Vector3(-5.10f, 0.95f, -0.35f), 56f);
            CaptureReviewShot(Path.Combine(artDir, "v1_upgrade_sill_props.png"), new Vector3(-4.55f, 1.18f, -1.25f), new Vector3(-6.80f, 0.62f, -1.25f), 48f);

            if (!gate.Passed)
            {
                WriteResult($"GATE_FAIL_SUMMARY: Props={gate.PropsAudited} Clips={gate.Clips} Floats={gate.Floats} Overhangs={gate.Overhangs} Sunks={gate.Sunks} BadTilts={gate.BadTilts}");
                foreach (string fl in gate.FailureLines) WriteResult("  FAIL: " + fl.Trim());
                WriteResult("FAILED: V1 realism upgrade geometry gate reported issues — see failure lines above.");
                return;
            }
            WriteResult($"SUCCESS: V1 Realism Upgrade applied & HARD_GEOMETRY_GATE_PASS! Props={gate.PropsAudited} Clips=0 Floats=0 Overhangs=0 Sunks=0 BadTilts=0 Tris={gate.TotalSceneTriangles}");
        }

        private static Material CreateOrLoadShaderMat(string matName, Shader shader)
        {
            string p = $"{MatDir}/{matName}.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, p);
            }
            else
            {
                m.shader = shader;
            }
            return m;
        }

        [MenuItem("Hachimi World/Build MainLounge (Generate + Bake + Build & Test)")]
        public static void RunFromMenu()
        {
            RunFullPipeline("generate_bake_test");
        }

        [MenuItem("Hachimi World/Rewire Scene VRCUrls to Current API_BASE & COVER_BASE")]
        public static void RewireAllSceneVrcUrlsMenu()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            RewireAllSceneVrcUrls();
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();
            Debug.Log($"[HachimiWorld] Rewired all scene VRCUrls to API_BASE={API_BASE}, COVER_BASE={COVER_BASE}");
        }

        public static void RewireAllSceneVrcUrlsBatch()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            RewireAllSceneVrcUrls();
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();
            Debug.Log($"[HachimiWorld] Batch rewired all scene VRCUrls to API_BASE={API_BASE}, COVER_BASE={COVER_BASE}");
        }

        private static void RewireAllSceneVrcUrls()
        {
            string[] channelKeys = { "hot", "recommend", "recent" };
            const int SlotsPerChannel = 80;
            const int RandomSlotCount = 8;

            foreach (PlayerBridge pb in Object.FindObjectsOfType<PlayerBridge>(true))
            {
                SerializedObject so = new SerializedObject(pb);
                SerializedProperty chAudioArr = so.FindProperty("channelAudioUrls");
                SerializedProperty chCoverArr = so.FindProperty("channelCoverUrls");
                chAudioArr.arraySize = channelKeys.Length * SlotsPerChannel;
                chCoverArr.arraySize = channelKeys.Length * SlotsPerChannel;
                for (int c = 0; c < channelKeys.Length; c++)
                {
                    string chKey = channelKeys[c];
                    for (int s = 0; s < SlotsPerChannel; s++)
                    {
                        int flatIdx = c * SlotsPerChannel + s;
                        SetVrcUrl(chAudioArr.GetArrayElementAtIndex(flatIdx), $"{API_BASE}/vrc/channel/audio?world={WORLD_ID}&channel={chKey}&slot={s}");
                        SetVrcUrl(chCoverArr.GetArrayElementAtIndex(flatIdx), $"{COVER_BASE}/vrc/{WORLD_ID}/channel/{chKey}/slot-{s}.jpg");
                    }
                }
                SerializedProperty rndNextArr = so.FindProperty("randomNextUrls");
                SerializedProperty rndAudioArr = so.FindProperty("randomAudioUrls");
                SerializedProperty rndCoverArr = so.FindProperty("randomCoverUrls");
                rndNextArr.arraySize = RandomSlotCount;
                rndAudioArr.arraySize = RandomSlotCount;
                rndCoverArr.arraySize = RandomSlotCount;
                for (int r = 0; r < RandomSlotCount; r++)
                {
                    SetVrcUrl(rndNextArr.GetArrayElementAtIndex(r), $"{API_BASE}/vrc/random/next?world={WORLD_ID}&slot={r}");
                    SetVrcUrl(rndAudioArr.GetArrayElementAtIndex(r), $"{API_BASE}/vrc/random/audio?world={WORLD_ID}&slot={r}");
                    SetVrcUrl(rndCoverArr.GetArrayElementAtIndex(r), $"{COVER_BASE}/vrc/{WORLD_ID}/random/slot-{r}.jpg");
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(pb);
                EditorUtility.SetDirty(pb);
            }

            foreach (ChartManager cm in Object.FindObjectsOfType<ChartManager>(true))
            {
                SerializedObject so = new SerializedObject(cm);
                SetVrcUrl(so.FindProperty("contributorsUrl"), $"{API_BASE}/vrc/contributors?world={WORLD_ID}");
                SerializedProperty chListArr = so.FindProperty("channelListUrls");
                SerializedProperty chRefreshArr = so.FindProperty("channelRefreshUrls");
                SerializedProperty chCoverArr = so.FindProperty("channelCoverUrls");
                chListArr.arraySize = channelKeys.Length;
                chRefreshArr.arraySize = channelKeys.Length;
                chCoverArr.arraySize = channelKeys.Length * SlotsPerChannel;
                for (int c = 0; c < channelKeys.Length; c++)
                {
                    string chKey = channelKeys[c];
                    SetVrcUrl(chListArr.GetArrayElementAtIndex(c), $"{API_BASE}/vrc/channel/list?world={WORLD_ID}&channel={chKey}");
                    SetVrcUrl(chRefreshArr.GetArrayElementAtIndex(c), $"{API_BASE}/vrc/channel/refresh?world={WORLD_ID}&channel={chKey}");
                    for (int s = 0; s < SlotsPerChannel; s++)
                    {
                        int flatIdx = c * SlotsPerChannel + s;
                        SetVrcUrl(chCoverArr.GetArrayElementAtIndex(flatIdx), $"{COVER_BASE}/vrc/{WORLD_ID}/channel/{chKey}/slot-{s}.jpg");
                    }
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(cm);
                EditorUtility.SetDirty(cm);
            }

            foreach (MediaTestBench bench in Object.FindObjectsOfType<MediaTestBench>(true))
            {
                SerializedObject so = new SerializedObject(bench);
                SetVrcUrl(so.FindProperty("channelListUrl"), $"{API_BASE}/vrc/channel/list?world={WORLD_ID}&channel=hot");
                SetVrcUrl(so.FindProperty("contributorsUrl"), $"{API_BASE}/vrc/contributors?world={WORLD_ID}");
                SetVrcUrl(so.FindProperty("coverJpgUrl"), $"{COVER_BASE}/vrc/{WORLD_ID}/channel/hot/slot-0.jpg");
                SetVrcUrl(so.FindProperty("channelAudioUrl"), $"{API_BASE}/vrc/channel/audio?world={WORLD_ID}&channel=hot&slot=0");
                SetVrcUrl(so.FindProperty("randomNextUrl"), $"{API_BASE}/vrc/random/next?world={WORLD_ID}&slot=0");
                SetVrcUrl(so.FindProperty("randomAudioUrl"), $"{API_BASE}/vrc/random/audio?world={WORLD_ID}&slot=0");
                so.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(bench);
                EditorUtility.SetDirty(bench);
            }

            foreach (M0CoverImageTest m0 in Object.FindObjectsOfType<M0CoverImageTest>(true))
            {
                SerializedObject so = new SerializedObject(m0);
                SetVrcUrl(so.FindProperty("coverUrl"), $"{COVER_BASE}/vrc/{WORLD_ID}/channel/hot/slot-0.jpg");
                so.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(m0);
                EditorUtility.SetDirty(m0);
            }
        }

        [MenuItem("Hachimi World/Generate MainLounge Scene Only")]
        public static void GenerateOnlyFromMenu()
        {
            RunFullPipeline("generate_only");
        }

        private static async void RunFullPipeline(string mode)
        {
            try
            {
                WriteResult($"STARTING MainLounge pipeline ({mode})...");
                if (mode == "update_thumbnail")
                {
                    EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel");
                    await System.Threading.Tasks.Task.Delay(1500);
                    for (int loginWait = 0; loginWait < 25 && !APIUser.IsLoggedIn; loginWait++)
                    {
                        if (VRCSdkControlPanel.window != null) VRCSdkControlPanel.window.Repaint();
                        await System.Threading.Tasks.Task.Delay(1000);
                    }
                    if (!APIUser.IsLoggedIn)
                    {
                        WriteResult("FAILED: Not logged in to VRChat SDK for update_thumbnail.");
                        return;
                    }
                    string cid = ResolveWorldBlueprintId();
                    if (string.IsNullOrEmpty(cid))
                    {
                        WriteResult("FAILED: No local world ID configured in .local/world_id.txt.");
                        return;
                    }
                    string thumbPath = Path.GetFullPath("Assets/_HachimiWorld/Textures/Art/WorldThumbnail_HachimiLounge.png");
                    if (!File.Exists(thumbPath))
                    {
                        WriteResult($"FAILED: Thumbnail file missing at {thumbPath}");
                        return;
                    }
                    VRCWorld existing = await VRCApi.GetWorld(cid, true);
                    WriteResult($"FOUND_WORLD: ID={existing.ID} Name={existing.Name} Release={existing.ReleaseStatus}");
                    await VRCApi.UpdateWorldImage(existing.ID, existing, thumbPath);
                    WriteResult($"SUCCESS: Live world thumbnail updated! WorldID={existing.ID} Thumb={Path.GetFileName(thumbPath)} ({new FileInfo(thumbPath).Length} bytes)");
                    return;
                }
                if (mode == "patch_guestlog")
                {
                    ApplyGuestLogBoardPatchBatch();
                    WriteResult("SUCCESS: GuestLog board patched and verified!");
                    return;
                }
                if (mode == "audit_only")
                {
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                    CaptureAuditScreenshots();
                    WriteResult("SUCCESS: Audit only done!");
                    return;
                }
                if (mode == "purge_candelabras")
                {
                    PurgeAllCandelabrasPatch();
                    return;
                }
                if (mode == "patch_v1_sketchfab_wave2")
                {
                    ApplyV1SketchfabWave2Patch();
                    return;
                }
                if (mode == "patch_v1_realism_upgrade")
                {
                    ApplyV1RealismUpgradePatch();
                    return;
                }
                if (mode == "patch_transition_strip" || mode == "patch_transition_strip_and_build")
                {
                    UdonSharpEditorUtility.ResetAssemblyCaches();
                    UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
                    AssetDatabase.SaveAssets();
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

                    GameObject npRoot = GameObject.Find("NowPlaying_DisplayWall");
                    PlayerBridge pb = Object.FindObjectOfType<PlayerBridge>(true);
                    if (npRoot == null || pb == null)
                    {
                        WriteResult($"FAILED: Missing NowPlaying_DisplayWall ({npRoot != null}) or PlayerBridge ({pb != null}).");
                        return;
                    }

                    Transform oldStrip = npRoot.transform.Find("NowPlaying_TransitionStrip");
                    if (oldStrip != null) Object.DestroyImmediate(oldStrip.gameObject);

                    Text stripText = CreateNowPlayingTransitionStrip(npRoot.transform, out GameObject stripRoot);
                    SerializedObject so = new SerializedObject(pb);
                    so.FindProperty("transitionBannerRoot").objectReferenceValue = stripRoot;
                    so.FindProperty("transitionBannerText").objectReferenceValue = stripText;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    UdonSharpEditorUtility.CopyProxyToUdon(pb);
                    EditorUtility.SetDirty(pb);

                    // Capture a close-up visual preview of State 3 ("跳过加载中 -> 待切队列") before hiding for runtime
                    stripRoot.SetActive(true);
                    stripText.text = "<color=#B8A997>↻ 跳过《沙基玛传奇》加载中</color>  <color=#FF7022>→</color>  <color=#FF9F5A>待切队列：</color><color=#FAF5EC>《退后》</color>";
                    string previewOut = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        ".gemini", "antigravity", "brain", "01b2a9b3-07bd-436c-83b7-eab632e63b97",
                        "nowplaying_transition_strip_preview.png");
                    CaptureReviewShot(previewOut, new Vector3(4.25f, 2.38f, 2.15f), new Vector3(6.82f, 2.38f, 2.15f), 40f);

                    stripRoot.SetActive(false);
                    stripText.text = "";
                    EditorSceneManager.SaveOpenScenes();
                    AssetDatabase.SaveAssets();

                    var gate = SceneGeometryAuditor.RunFullSceneAudit(true);
                    WriteResult($"TRANSITION_STRIP_PATCHED: preview={previewOut} gatePassed={gate.Passed} Clips={gate.Clips} Floats={gate.Floats} Overhangs={gate.Overhangs} Sunks={gate.Sunks} BadTilts={gate.BadTilts}");
                    if (mode == "patch_transition_strip")
                    {
                        WriteResult("SUCCESS: NowPlaying_TransitionStrip patched, audited, and preview captured!");
                        return;
                    }
                    mode = "build_only";
                }
                if (mode == "compile_udon_only")
                {
                    UdonSharpEditorUtility.ResetAssemblyCaches();
                    UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
                    AssetDatabase.SaveAssets();
                    var guids = AssetDatabase.FindAssets("t:UdonSharpProgramAsset", new[] { "Assets/_HachimiWorld/Scripts" });
                    int errCount = 0;
                    foreach (string g in guids)
                    {
                        var pa = AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(AssetDatabase.GUIDToAssetPath(g));
                        if (pa != null)
                        {
                            string asmErr = new SerializedObject(pa).FindProperty("assemblyError")?.stringValue;
                            if (!string.IsNullOrEmpty(asmErr))
                            {
                                errCount++;
                                Debug.LogError($"[HachimiWorld] UdonSharp assemblyError in {pa.name}: {asmErr}");
                            }
                        }
                    }
                    if (errCount > 0)
                    {
                        WriteResult($"FAILED: UdonSharp compile finished with {errCount} assembly error(s).");
                    }
                    else
                    {
                        WriteResult($"SUCCESS: UdonSharp CompileSync finished cleanly ({guids.Length} scripts, 0 errors)!");
                    }
                    return;
                }
                if (mode == "rewrite_urls")
                {
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                    RewireAllSceneVrcUrls();
                    EditorSceneManager.SaveOpenScenes();
                    AssetDatabase.SaveAssets();
                    WriteResult($"SUCCESS: Rewired all scene VRCUrls to API_BASE={API_BASE} COVER_BASE={COVER_BASE}");
                    return;
                }
                if (mode != "build_only" && mode != "upload_private")
                {
                    ConfigureImporters();
                    EnsureAllUdonSharpProgramAssets();
                    GenerateMainLoungeScene();
                    WriteResult("SCENE_GENERATED: MainLounge.unity saved cleanly.");
                }
                else
                {
                    EnsureAllUdonSharpProgramAssets();
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                }

                if (mode.Contains("bake"))
                {
                    WriteResult("BAKING: Cleaning stale ReflectionProbe EXRs & running GPU/CPU Progressive Lightmap bake...");
                    string lightingDir = "Assets/_HachimiWorld/Scenes/MainLounge";
                    if (Directory.Exists(Path.GetFullPath(lightingDir)))
                    {
                        foreach (string oldProbe in Directory.GetFiles(Path.GetFullPath(lightingDir), "ReflectionProbe-*.exr"))
                        {
                            string rel = $"{lightingDir}/{Path.GetFileName(oldProbe)}";
                            AssetDatabase.DeleteAsset(rel);
                        }
                    }
                    ConfigureQuestLightmapSettings();
                    bool bakeOk = Lightmapping.Bake();
                    WriteResult($"BAKE_DONE: success={bakeOk}");
                    EditorSceneManager.SaveOpenScenes();
                    AssetDatabase.SaveAssets();
                }

                if (mode.Contains("audit"))
                {
                    WriteResult("AUDITING: Capturing 6 multi-angle screenshots...");
                    CaptureAuditScreenshots();
                    WriteResult("AUDIT_DONE: 6 screenshots saved.");
                }

                if (mode.Contains("test") || mode == "build_only" || mode == "upload_private")
                {
                    // HARD PRE-UPLOAD GEOMETRY GATE: Refuse to upload if ANY clip, float, overhang, deep sink, or bad tilt exists!
                    if (mode == "upload_private")
                    {
                        var gate = SceneGeometryAuditor.RunFullSceneAudit(true);
                        if (!gate.Passed)
                        {
                            WriteResult($"FAILED: HARD_GEOMETRY_GATE_BLOCKED | Props={gate.PropsAudited} Clips={gate.Clips} Floats={gate.Floats} Overhangs={gate.Overhangs} Sunks={gate.Sunks} BadTilts={gate.BadTilts} | See {gate.ReportPath}");
                            foreach (string fl in gate.FailureLines)
                            {
                                WriteResult($"  GATE_FAIL: {fl.Trim()}");
                            }
                            return;
                        }
                        WriteResult($"HARD_GEOMETRY_GATE_PASS: Props={gate.PropsAudited} Clips=0 Floats=0 Overhangs=0 Sunks=0 BadTilts=0 Tris={gate.TotalSceneTriangles}");
                    }

                    if (!UpdateLayers.AreLayersSetup()) UpdateLayers.SetupEditorLayers();
                    if (!UpdateLayers.IsCollisionLayerMatrixSetup()) UpdateLayers.SetupCollisionLayerMatrix();
                    EditorSceneManager.SaveOpenScenes();
                    AssetDatabase.SaveAssets();

                    EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel");
                    await System.Threading.Tasks.Task.Delay(2500);
                    IVRCSdkWorldBuilderApi builder = null;
                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        if (VRCSdkControlPanel.window == null)
                        {
                            EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel");
                        }
                        else
                        {
                            VRCSdkControlPanel.window.Focus();
                            VRCSdkControlPanel.window.Repaint();
                        }
                        await System.Threading.Tasks.Task.Delay(1000);
                        if (VRCSdkControlPanel.window != null &&
                            VRCSdkControlPanel.TryGetBuilder<IVRCSdkWorldBuilderApi>(out builder) && builder != null)
                        {
                            break;
                        }
                    }

                    if (builder != null && mode == "upload_private")
                    {
                        // Give VRChat SDK cached auto-login up to 15s on cold start before requiring manual sign-in
                        for (int loginWait = 0; loginWait < 15 && !APIUser.IsLoggedIn; loginWait++)
                        {
                            await System.Threading.Tasks.Task.Delay(1000);
                        }
                        if (!APIUser.IsLoggedIn)
                        {
                            WriteResult("FAILED: Not logged in to VRChat SDK! Please sign in on the VRChat SDK Control Panel.");
                            return;
                        }

                        // Inspect configured local world ID on the logged-in user's account so we update cleanly
                        string configuredId = ResolveWorldBlueprintId();
                        string[] candidateIds = string.IsNullOrEmpty(configuredId)
                            ? Array.Empty<string>()
                            : new[] { configuredId };
                        string chosenId = "";
                        foreach (string cid in candidateIds)
                        {
                            try
                            {
                                VRCWorld existing = await VRCApi.GetWorld(cid, true);
                                bool isMine = existing.AuthorId == APIUser.CurrentUser?.id;
                                WriteResult($"FOUND_WORLD: ID={existing.ID} Name={existing.Name} Mine={isMine} Release={existing.ReleaseStatus}");
                                if (isMine && string.IsNullOrEmpty(chosenId))
                                {
                                    chosenId = existing.ID;
                                }
                            }
                            catch (Exception exCheck)
                            {
                                WriteResult($"CHECK_WORLD_MISS: {cid} ({exCheck.Message})");
                            }
                        }

                        PipelineManager pm = Object.FindObjectOfType<PipelineManager>();
                        if (pm != null)
                        {
                            pm.blueprintId = chosenId; // Empty string triggers clean VRCApi.CreateNewWorld; existing ID triggers clean UpdateWorldBundle!
                            EditorUtility.SetDirty(pm);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(pm);
                            EditorSceneManager.SaveOpenScenes();
                        }

                        string thumbPath = Path.GetFullPath("Assets/_HachimiWorld/Textures/Art/WorldThumbnail_HachimiLounge.png");
                        if (!File.Exists(thumbPath)) thumbPath = null;

                        VRCWorld vrcWorld = new VRCWorld
                        {
                            ID = chosenId,
                            Name = "基米黑胶唱片行 · Hachimi Vinyl Lounge",
                            Description = "基米天堂（hachimi.world）黑胶听歌房。支持多频道黑胶点歌、全站随机播放、链接点歌、多氛围灯光与落地窗镜。请在 VRChat 设置中开启 Allow Untrusted URLs 以正常播放音乐。",
                            Capacity = 24,
                            RecommendedCapacity = 16,
                            ReleaseStatus = "private",
                            Tags = new List<string>
                            {
                                "author_tag_vinyl",
                                "author_tag_lounge",
                                "author_tag_music",
                                "author_tag_hachimi",
                                "ai_assets",
                                "ai_code"
                            },
                            AiDisclosure = "Posters, skyboxes, and scene-generation scripts assisted by AI."
                        };

                        if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android &&
                            EditorUserBuildSettings.androidBuildSubtarget != MobileTextureSubtarget.ASTC)
                        {
                            EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
                        }

                        WriteResult($"UPLOADING_VRC: Starting World BuildAndUpload (Platform={EditorUserBuildSettings.activeBuildTarget}, ID={(string.IsNullOrEmpty(chosenId) ? "<NEW>" : chosenId)}, User={APIUser.CurrentUser?.displayName})...");
                        VRC_SdkBuilder.ActiveBuildType = VRC_SdkBuilder.BuildType.Publish;
                        try
                        {
                            await builder.BuildAndUpload(vrcWorld, thumbPath, System.Threading.CancellationToken.None);
                        }
                        finally
                        {
                            VRC_SdkBuilder.ActiveBuildType = VRC_SdkBuilder.BuildType.None;
                        }

                        string finalId = !string.IsNullOrEmpty(chosenId) ? chosenId : (pm != null ? pm.blueprintId : "");
                        // Update thumbnail image only on PC build (already up to date for Android companion upload)
                        if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64 &&
                            !string.IsNullOrEmpty(chosenId) && !string.IsNullOrEmpty(thumbPath) && File.Exists(thumbPath))
                        {
                            try
                            {
                                await VRCApi.UpdateWorldImage(chosenId, vrcWorld, thumbPath);
                                WriteResult($"THUMBNAIL_UPDATED: {chosenId}");
                            }
                            catch (Exception texEx)
                            {
                                WriteResult($"THUMBNAIL_WARN: {texEx.Message}");
                            }
                        }

                        // Detach blueprintId from saved scene after upload so official wrld_ ID never leaks into public git commits
                        if (pm != null && !string.IsNullOrEmpty(pm.blueprintId))
                        {
                            pm.blueprintId = "";
                            EditorUtility.SetDirty(pm);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(pm);
                        }
                        EditorSceneManager.SaveOpenScenes();
                        string lastPath = EditorPrefs.GetString("lastVRCPath", "");
                        string sizeInfo = File.Exists(lastPath) ? $"{new FileInfo(lastPath).Length / (1024f * 1024f):F1}MB" : "unknown";
                        WriteResult($"SUCCESS: Private World uploaded! WorldID={finalId} BundleSize={sizeInfo} Name={vrcWorld.Name}");
                    }
                    else if (builder != null)
                    {
                        // Wait for VRChat SDK Control Panel auto-login & Builder tab scene scan so _scenes is populated!
                        for (int loginWait = 0; loginWait < 20 && !APIUser.IsLoggedIn; loginWait++)
                        {
                            if (VRCSdkControlPanel.window != null) VRCSdkControlPanel.window.Repaint();
                            await System.Threading.Tasks.Task.Delay(1000);
                        }
                        if (VRCSdkControlPanel.window != null)
                        {
                            VRCSdkControlPanel.window.Focus();
                            VRCSdkControlPanel.window.Repaint();
                        }
                        // Ensure SDK WorldBuilder discovers MainLounge.unity's VRCSceneDescriptor cleanly via documented IsValidBuilder()!
                        if (builder is VRCSdkControlPanelWorldBuilder worldBuilder)
                        {
                            worldBuilder.IsValidBuilder(out string validMsg);
                            WriteResult($"BUILDER_VALID_CHECK: msg={validMsg ?? "OK"}");
                        }
                        await System.Threading.Tasks.Task.Delay(2000);
                        WriteResult($"BUILDING_VRC: Invoking VRChat SDK BuildAndTest() (loggedIn={APIUser.IsLoggedIn})...");
                        await builder.BuildAndTest();
                        string lastPath = EditorPrefs.GetString("lastVRCPath", "");
                        string sizeInfo = File.Exists(lastPath) ? $"{new FileInfo(lastPath).Length / (1024f * 1024f):F2}MB ({new FileInfo(lastPath).Length} bytes)" : "unknown";
                        WriteResult($"VRCW_LOCAL_BUILD: path={lastPath} size={sizeInfo}");
                        WriteResult("SUCCESS: MainLounge generated, baked, and BuildAndTest launched!");
                    }
                    else
                    {
                        WriteResult("DONE_NO_BUILDER: MainLounge baked & saved, open VRChat SDK Control Panel to Build & Test.");
                    }
                }
                else
                {
                    WriteResult("SUCCESS: MainLounge generated!");
                }
            }
            catch (Exception ex)
            {
                WriteResult($"FAILED: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                Debug.LogError($"[HachimiWorld] MainLounge pipeline failed: {ex}");
            }
            finally
            {
                _isRunning = false;
            }
        }

        private static void ConfigureImporters()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 1. Configure Textures (Quest-friendly 1024 max, Crunch + Android ASTC_6x6, NormalMap flags)
            string[] texGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/_HachimiWorld" });
            foreach (string guid in texGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if (ti == null) continue;

                bool changed = false;
                bool isNormal = path.IndexOf("_normal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                path.IndexOf("_nor_gl", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isCookie = path.IndexOf("Cookie", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isVfx = path.IndexOf("/VFX/", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isBrandAlpha = path.IndexOf("/Brand/", StringComparison.OrdinalIgnoreCase) >= 0;

                if (isCookie)
                {
                    if (ti.textureType != TextureImporterType.Cookie)
                    {
                        ti.textureType = TextureImporterType.Cookie;
                        changed = true;
                    }
                    if (ti.textureShape != TextureImporterShape.Texture2D)
                    {
                        ti.textureShape = TextureImporterShape.Texture2D;
                        changed = true;
                    }
                    if (ti.alphaSource != TextureImporterAlphaSource.FromInput)
                    {
                        ti.alphaSource = TextureImporterAlphaSource.FromInput;
                        changed = true;
                    }
                    if (!ti.borderMipmap)
                    {
                        ti.borderMipmap = true;
                        changed = true;
                    }
                    if (ti.wrapMode != TextureWrapMode.Clamp)
                    {
                        ti.wrapMode = TextureWrapMode.Clamp;
                        changed = true;
                    }
                }
                else if (isNormal && ti.textureType != TextureImporterType.NormalMap)
                {
                    ti.textureType = TextureImporterType.NormalMap;
                    changed = true;
                }
                if (!isCookie && (isVfx || isBrandAlpha))
                {
                    if (!ti.alphaIsTransparency) { ti.alphaIsTransparency = true; changed = true; }
                    if (ti.wrapMode != TextureWrapMode.Clamp) { ti.wrapMode = TextureWrapMode.Clamp; changed = true; }
                }

                // Sprint 7 S7.2 Smart PC + Quest Texture Budget:
                // Hero art/skyboxes/parquet stay crisp 1024-4096px; Large furniture 1024px Crunch;
                // Small CC0 tabletop props 512px Crunch Q=70 (and 256px for tiny prop normal/ARM maps -> ~12-16 MB bundle + ~120 MB VRAM saved!).
                bool isNightSkybox = path.IndexOf("Skybox_Night_360", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isHeroTex = path.Contains("/Skyboxes/") || path.Contains("/Art/") || path.Contains("/Brand/") ||
                                 path.Contains("/Exterior/") || path.Contains("herringbone_parquet") || path.Contains("terrazzo_tiles");
                bool isLargeFurniture = path.Contains("Sofa_01") || path.Contains("sofa_02") || path.Contains("ArmChair_01") ||
                                        path.Contains("mid_century_lounge_chair") || path.Contains("modern_wooden_cabinet") ||
                                        path.Contains("wooden_display_shelves_01") || path.Contains("round_wooden_table_01") ||
                                        path.Contains("CoffeeTable_01") || path.Contains("coffee_table_round_01") ||
                                        path.Contains("standing_chalkboard_01");
                bool isSmallCc0Prop = path.Contains("/Models/CC0/") && !isLargeFurniture;
                bool isAuxMap = isNormal ||
                                path.IndexOf("_arm_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                path.IndexOf("_rough", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                path.IndexOf("_ao", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                path.IndexOf("_metal", StringComparison.OrdinalIgnoreCase) >= 0;
                int targetSize;
                if (isNightSkybox) targetSize = 4096;
                else if (isHeroTex) targetSize = 2048;
                else if (isCookie || path.Contains("/Textures/PBR/") || isLargeFurniture) targetSize = 1024;
                else if (isSmallCc0Prop && isAuxMap) targetSize = 256;
                else targetSize = 512;

                if (ti.maxTextureSize != targetSize)
                {
                    ti.maxTextureSize = targetSize;
                    changed = true;
                }
                bool wantCrunch = !isNormal && !isVfx && !isCookie && !isNightSkybox;
                int wantQuality = isHeroTex ? 88 : (targetSize >= 1024 ? 78 : 70);
                if (ti.crunchedCompression != wantCrunch)
                {
                    ti.crunchedCompression = wantCrunch;
                    changed = true;
                }
                if (ti.compressionQuality != wantQuality)
                {
                    ti.compressionQuality = wantQuality;
                    changed = true;
                }
                TextureImporterPlatformSettings standalone = ti.GetPlatformTextureSettings("Standalone");
                if (standalone.overridden)
                {
                    standalone.overridden = false;
                    ti.SetPlatformTextureSettings(standalone);
                    changed = true;
                }
                bool isSoftParticleSmall =
                    path.IndexOf("Tex_SnowflakeSoft", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("Tex_BokehGlow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("VFX_SoftBokeh", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("VFX_CoffeeSteam_Wisp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("VFX_SunnyFloorPool", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("VFX_RainStreak_Soft", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isNoMipHQ = isNightSkybox ||
                    path.IndexOf("VFX_Sunbeam_Soft", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isSoftParticleSmall)
                {
                    if (ti.mipmapEnabled) { ti.mipmapEnabled = false; changed = true; }
                    if (ti.filterMode != FilterMode.Bilinear) { ti.filterMode = FilterMode.Bilinear; changed = true; }
                    if (ti.textureCompression != TextureImporterCompression.Uncompressed)
                    {
                        ti.textureCompression = TextureImporterCompression.Uncompressed;
                        changed = true;
                    }
                }
                else if (isNoMipHQ)
                {
                    if (ti.mipmapEnabled) { ti.mipmapEnabled = false; changed = true; }
                    if (ti.filterMode != FilterMode.Bilinear) { ti.filterMode = FilterMode.Bilinear; changed = true; }
                    if (ti.textureCompression != TextureImporterCompression.CompressedHQ)
                    {
                        ti.textureCompression = TextureImporterCompression.CompressedHQ;
                        changed = true;
                    }
                }
                else
                {
                    TextureImporterCompression wantComp = isCookie ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Compressed;
                    if (ti.textureCompression != wantComp)
                    {
                        ti.textureCompression = wantComp;
                        changed = true;
                    }
                    if (ti.mipmapEnabled && ti.mipmapFilter != TextureImporterMipFilter.KaiserFilter)
                    {
                        ti.mipmapFilter = TextureImporterMipFilter.KaiserFilter;
                        changed = true;
                    }
                }

                TextureImporterPlatformSettings android = ti.GetPlatformTextureSettings("Android");
                int androidSize = isNightSkybox ? 2048 : Mathf.Min(targetSize, 1024);
                if (!android.overridden || android.maxTextureSize != androidSize || android.format != TextureImporterFormat.ASTC_6x6)
                {
                    android.overridden = true;
                    android.maxTextureSize = androidSize;
                    android.format = TextureImporterFormat.ASTC_6x6;
                    ti.SetPlatformTextureSettings(android);
                    changed = true;
                }

                if (changed) ti.SaveAndReimport();
            }

            // 2. Configure FBX models with Lightmap UV2 generation
            string[] modelGuids = AssetDatabase.FindAssets("t:Model", new[] { "Assets/_HachimiWorld/Models" });
            foreach (string guid in modelGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                ModelImporter mi = AssetImporter.GetAtPath(path) as ModelImporter;
                if (mi == null) continue;

                bool changed = false;
                if (!mi.generateSecondaryUV)
                {
                    mi.generateSecondaryUV = true;
                    changed = true;
                }
                if (mi.importCameras) { mi.importCameras = false; changed = true; }
                if (mi.importLights) { mi.importLights = false; changed = true; }
                if (changed) mi.SaveAndReimport();
            }

            // 3. Configure Audio clips (Quest-friendly Vorbis 0.62, Streaming for Ambient loops, DecompressOnLoad for SFX)
            string[] audioGuids = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/_HachimiWorld/Audio" });
            foreach (string guid in audioGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                AudioImporter ai = AssetImporter.GetAtPath(path) as AudioImporter;
                if (ai == null) continue;

                bool isAmbient = path.Contains("/Ambient/");
                AudioImporterSampleSettings settings = ai.defaultSampleSettings;
                settings.compressionFormat = AudioCompressionFormat.Vorbis;
                settings.quality = 0.62f;
                settings.loadType = isAmbient ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;

                bool changed = false;
                if (!ai.forceToMono) { ai.forceToMono = true; changed = true; }
                if (ai.defaultSampleSettings.compressionFormat != settings.compressionFormat ||
                    ai.defaultSampleSettings.loadType != settings.loadType ||
                    Mathf.Abs(ai.defaultSampleSettings.quality - settings.quality) > 0.02f)
                {
                    ai.defaultSampleSettings = settings;
                    changed = true;
                }
                if (changed) ai.SaveAndReimport();
            }
        }

        private static void EnsureAllUdonSharpProgramAssets()
        {
            string[] scripts =
            {
                "Assets/_HachimiWorld/Scripts/EnvironmentController.cs",
                "Assets/_HachimiWorld/Scripts/SimpleInteractButton.cs",
                "Assets/_HachimiWorld/Scripts/VinylRecordItem.cs",
                "Assets/_HachimiWorld/Scripts/TurntableController.cs",
                "Assets/_HachimiWorld/Scripts/M0CoverImageTest.cs",
                "Assets/_HachimiWorld/Scripts/ChartManager.cs",
                "Assets/_HachimiWorld/Scripts/PlayerBridge.cs",
                "Assets/_HachimiWorld/Scripts/MediaTestBench.cs",
                "Assets/_HachimiWorld/Scripts/SoundboardPad.cs",
                "Assets/_HachimiWorld/Scripts/VRCSeatInteract.cs",
                "Assets/_HachimiWorld/Scripts/LoftAudioZone.cs",
                "Assets/_HachimiWorld/Scripts/MamboPatLamp.cs",
                "Assets/_HachimiWorld/Scripts/HiFiSpectrumVisualizer.cs",
                "Assets/_HachimiWorld/Scripts/VintageRadioTuner.cs",
                "Assets/_HachimiWorld/Scripts/FreeUrlInputPanel.cs",
                "Assets/_HachimiWorld/Scripts/HachimiLoungePen.cs",
                "Assets/_HachimiWorld/Scripts/HachimiPenEraser.cs",
                "Assets/_HachimiWorld/Scripts/HachimiInteractiveProp.cs",
                "Assets/_HachimiWorld/Scripts/Secret404EasterEgg.cs",
                "Assets/_HachimiWorld/Scripts/AudioLinkAmbientPulse.cs",
                "Assets/_HachimiWorld/Scripts/LoungeLiveClock.cs",
                "Assets/_HachimiWorld/Scripts/WebsitePortalPanel.cs",
                "Assets/_HachimiWorld/Scripts/HachimiShowcasePhone.cs",
                "Assets/_HachimiWorld/Scripts/Secret404PrivacyZone.cs",
                "Assets/_HachimiWorld/Scripts/HachimiDrinkGlass.cs",
                "Assets/_HachimiWorld/Scripts/HachimiFortuneShaker.cs",
                "Assets/_HachimiWorld/Scripts/HachimiGlowstick.cs",
                "Assets/_HachimiWorld/Scripts/TokyoShootingStarController.cs",
                "Assets/_HachimiWorld/Scripts/Secret404CassettePlayer.cs",
                "Assets/_HachimiWorld/Scripts/HachimiSnowglobe.cs",
                "Assets/_HachimiWorld/Scripts/HachimiChristmasTree.cs",
                "Assets/_HachimiWorld/Scripts/HachimiVuMeter.cs",
                "Assets/_HachimiWorld/Scripts/HachimiStarProjector.cs",
                "Assets/_HachimiWorld/Scripts/HachimiAmbientLife.cs",
                "Assets/_HachimiWorld/Scripts/HachimiCoffeeSteam.cs",
                "Assets/_HachimiWorld/Scripts/HachimiToggleLamp.cs",
                "Assets/_HachimiWorld/Scripts/HachimiBarCallButton.cs",
                "Assets/_HachimiWorld/Scripts/TurntableDustCover.cs",
                "Assets/_HachimiWorld/Scripts/LoftMoodDimmer.cs",
                "Assets/_HachimiWorld/Scripts/HachimiDoorChime.cs",
                "Assets/_HachimiWorld/Scripts/HachimiMetronome.cs",
                "Assets/_HachimiWorld/Scripts/HachimiGuestCounter.cs",
                "Assets/_HachimiWorld/Scripts/HachimiTabletopHearth.cs",
                "Assets/_HachimiWorld/Scripts/HachimiIncenseBurner.cs",
                "Assets/_HachimiWorld/Scripts/HachimiTelescope.cs",
                "Assets/_HachimiWorld/Scripts/HachimiServiceBell.cs",
                "Assets/_HachimiWorld/Scripts/HachimiHourglass.cs",
                "Assets/_HachimiWorld/Scripts/HachimiVinylBrush.cs",
                "Assets/_HachimiWorld/Scripts/BarStepPlatform.cs",
                "Assets/_HachimiWorld/Scripts/HachimiPlayerToast.cs",
            };

            bool createdAny = false;
            foreach (string scriptPath in scripts)
            {
                string assetPath = Path.ChangeExtension(scriptPath, ".asset");
                MonoScript ms = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
                if (ms == null) continue;

                UdonSharpProgramAsset pa = AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(assetPath);
                if (pa == null)
                {
                    pa = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
                    pa.sourceCsScript = ms;
                    AssetDatabase.CreateAsset(pa, assetPath);
                    createdAny = true;
                }
                else if (pa.sourceCsScript != ms)
                {
                    pa.sourceCsScript = ms;
                    EditorUtility.SetDirty(pa);
                    createdAny = true;
                }
            }

            if (createdAny)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }

            MethodInfo resetCaches = typeof(UdonSharpEditorUtility).GetMethod(
                "ResetCaches", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            resetCaches?.Invoke(null, null);
            UdonSharpEditorUtility.ResetAssemblyCaches();
            Type upgraderType = typeof(UdonSharpEditorUtility).Assembly.GetType("UdonSharpEditor.UdonSharpUpgrader");
            MethodInfo upgradeMethod = upgraderType?.GetMethod("UpgradeScripts", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null);
            upgradeMethod?.Invoke(null, null);
            UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
            AssetDatabase.SaveAssets();
        }

        public static void GenerateMainLoungeScene()
        {
            EnsureDir(Path.GetDirectoryName(ScenePath));
            EnsureDir(MatDir);

            // =========================================================================
            // 1. BUILD AAA PC FULL STANDARD PBR MATERIAL LIBRARY (2K MAPS + SPECULAR SHEEN)
            // =========================================================================
            var mats = new Dictionary<string, Material>();

            // 2K Warm Lacquered Oak Herringbone Parquet (Sprint 10 calibrated satin oak 0.52 catches moonlight & pendant pools cleanly!)
            mats["Floor"] = CreatePbrMat("Mat_PBR_ParquetFloor",
                "Assets/_HachimiWorld/Textures/PBR/herringbone_parquet/herringbone_parquet_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/herringbone_parquet/herringbone_parquet_normal.jpg",
                "Assets/_HachimiWorld/Textures/PBR/herringbone_parquet/herringbone_parquet_ao.jpg",
                "#D2BC9E", 0.05f, 0.52f, new Vector2(6.8f, 4.8f));
            mats["Floor"].SetFloat("_BumpScale", 1.15f);
            EditorUtility.SetDirty(mats["Floor"]);

            // 2K Dark Charcoal Speckled Terrazzo Stone Apron (Sprint 10 calibrated honed stone 0.30: refined stone glint, rich matte charcoal!)
            mats["Terrazzo"] = CreatePbrMat("Mat_PBR_TerrazzoFloor",
                "Assets/_HachimiWorld/Textures/PBR/terrazzo_tiles/terrazzo_tiles_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/terrazzo_tiles/terrazzo_tiles_normal.jpg",
                "Assets/_HachimiWorld/Textures/PBR/terrazzo_tiles/terrazzo_tiles_ao.jpg",
                "#3E3B37", 0.02f, 0.30f, new Vector2(0.55f, 0.55f));
            mats["Terrazzo"].SetFloat("_BumpScale", 1.25f);
            EditorUtility.SetDirty(mats["Terrazzo"]);

            mats["WallCream"] = CreatePbrMat("Mat_PBR_CreamPlaster",
                "Assets/_HachimiWorld/Textures/PBR/painted_plaster_wall/painted_plaster_wall_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/painted_plaster_wall/painted_plaster_wall_normal.jpg",
                "Assets/_HachimiWorld/Textures/PBR/painted_plaster_wall/painted_plaster_wall_ao.jpg",
                "#EAE4DC", 0.0f, 0.14f, new Vector2(3.5f, 2.0f));

            mats["Ceiling"] = CreatePbrMat("Mat_PBR_CeilingPlaster",
                "Assets/_HachimiWorld/Textures/PBR/painted_plaster_wall/painted_plaster_wall_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/painted_plaster_wall/painted_plaster_wall_normal.jpg",
                null, "#DDD6CC", 0.0f, 0.12f, new Vector2(4.0f, 3.0f));

            // Sprint 10 S10.3: Satin American Walnut (_GlossyReflections=1, smoothness=0.40) catches soft warm pendant highlights!
            mats["Walnut"] = CreatePbrMat("Mat_PBR_WalnutWood",
                "Assets/_HachimiWorld/Textures/PBR/american_walnut_veneer/american_walnut_veneer_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/american_walnut_veneer/american_walnut_veneer_normal.jpg",
                "Assets/_HachimiWorld/Textures/PBR/american_walnut_veneer/american_walnut_veneer_ao.jpg",
                "#8C725C", 0.05f, 0.40f, new Vector2(2.0f, 2.0f));

            // Warm Espresso Walnut Trim (shows real wood grain on ceiling beams & wainscoting instead of pitch-black!)
            mats["DarkWood"] = CreatePbrMat("Mat_PBR_DarkTrim",
                "Assets/_HachimiWorld/Textures/PBR/dark_wood/dark_wood_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/dark_wood/dark_wood_normal.jpg",
                "Assets/_HachimiWorld/Textures/PBR/dark_wood/dark_wood_ao.jpg",
                "#756456", 0.06f, 0.34f, new Vector2(2.5f, 2.5f));

            // Bespoke 2K Oatmeal-Cream & Charcoal-Indigo Mid-Century Woven Wool Rug (NO harsh red!)
            mats["Rug"] = CreatePbrMat("Mat_PBR_WovenRug",
                "Assets/_HachimiWorld/Textures/Art/Rug_HachimiLounge_2K.jpg",
                "Assets/_HachimiWorld/Textures/PBR/fabric_pattern_05/fabric_pattern_05_normal.jpg",
                null, "#ECE5DA", 0.0f, 0.08f, Vector2.one);

            // Refined Warm Slate-Walnut Woven Runner Rug along North Vinyl Wall
            mats["RunnerRug"] = CreatePbrMat("Mat_PBR_VintageRunnerRug",
                "Assets/_HachimiWorld/Textures/PBR/floral_jacquard/floral_jacquard_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/floral_jacquard/floral_jacquard_normal.jpg",
                "Assets/_HachimiWorld/Textures/PBR/floral_jacquard/floral_jacquard_ao.jpg",
                "#78695E", 0.0f, 0.10f, new Vector2(4.2f, 1.4f));

            mats["Beanbag"] = CreatePbrMat("Mat_PBR_BeanbagFabric",
                "Assets/_HachimiWorld/Textures/PBR/poly_wool_herringbone/poly_wool_herringbone_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/poly_wool_herringbone/poly_wool_herringbone_normal.jpg",
                null, "#B38A68", 0.0f, 0.08f, new Vector2(2.0f, 2.0f));

            mats["BeanbagGreen"] = CreatePbrMat("Mat_PBR_BeanbagGreen",
                "Assets/_HachimiWorld/Textures/PBR/poly_wool_herringbone/poly_wool_herringbone_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/poly_wool_herringbone/poly_wool_herringbone_normal.jpg",
                null, "#89AF47", 0.0f, 0.10f, new Vector2(2.0f, 2.0f));

            mats["Brass"] = CreatePbrMat("Mat_PBR_BrushedBrass",
                "Assets/_HachimiWorld/Textures/PBR/brushed_metal/brushed_metal_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/brushed_metal/brushed_metal_normal.jpg",
                null, "#E6C278", 0.90f, 0.76f, new Vector2(2f, 2f));
            mats["Brass"].SetFloat("_BumpScale", 0.25f);
            EditorUtility.SetDirty(mats["Brass"]);

            // Sleek Smooth Satin Matte-Black Architectural Steel (ZERO diamond plate!)
            mats["Steel"] = CreateColorMat("Mat_PBR_BlackSteel", "#1E1F23", 0.58f, 0.44f);

            mats["Aluminum"] = CreatePbrMat("Mat_PBR_BrushedAluminum",
                "Assets/_HachimiWorld/Textures/PBR/brushed_metal/brushed_metal_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/brushed_metal/brushed_metal_normal.jpg",
                null, "#E4E2DC", 0.90f, 0.84f, new Vector2(2f, 2f));
            mats["Aluminum"].SetFloat("_BumpScale", 0.20f);

            mats["OrangeGlow"] = CreateColorMat("Mat_HachimiOrangeGlow", "#FF7022", 0.0f, 0.40f, "#FF7022", 1.85f);
            mats["GreenGlow"] = CreateColorMat("Mat_MungGreenGlow", "#94C33E", 0.0f, 0.35f, "#94C33E", 1.35f);
            // Boutique Satin High-Contrast Button Materials (zero ACES Filmic neon banana-yellow washout!)
            mats["BtnOrange"] = CreateColorMat("Mat_Btn_HachimiOrange", "#D95514", 0.0f, 0.34f, "#C94810", 0.24f);
            mats["BtnGreen"] = CreateColorMat("Mat_Btn_MungGreen", "#5B8C24", 0.0f, 0.34f, "#4E7C1E", 0.18f);
            mats["CognacLeather"] = CreateColorMat("Mat_CognacLeather", "#4A2616", 0.02f, 0.48f);
            mats["PenGlowOrange"] = CreateColorMat("Mat_PenGlow_Orange", "#FF5500", 0.0f, 0.25f, "#FF4E00", 1.05f);
            mats["PenGlowCream"] = CreateColorMat("Mat_PenGlow_Cream", "#FAF5EC", 0.0f, 0.25f, "#FFF3DC", 0.85f);
            mats["PenGlowGreen"] = CreateColorMat("Mat_PenGlow_Green", "#44C424", 0.0f, 0.25f, "#48CC26", 1.05f);
            mats["PenGlowBlue"] = CreateColorMat("Mat_PenGlow_Blue", "#1E78FF", 0.0f, 0.25f, "#227BFF", 1.25f);
            mats["MungFabric"] = CreatePbrMat("Mat_MungBeanFabric",
                "Assets/_HachimiWorld/Textures/PBR/poly_wool_herringbone/poly_wool_herringbone_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/poly_wool_herringbone/poly_wool_herringbone_normal.jpg",
                null, "#82AD3B", 0.0f, 0.12f, new Vector2(2.0f, 2.0f));
            mats["WarmBulb"] = CreateColorMat("Mat_WarmBulbGlow", "#FFF5E0", 0.0f, 0.15f, "#FFC278", 3.2f);
            mats["WarmAmberLed"] = CreateColorMat("Mat_WarmAmberLed", "#FFD288", 0.0f, 0.32f, "#FFA432", 1.38f);
            mats["VinylBlack"] = CreateColorMat("Mat_VinylBlack", "#121212", 0.25f, 0.78f);
            mats["Felt"] = CreateColorMat("Mat_AcousticFelt", "#1D1C1A", 0.0f, 0.06f);
            mats["PlantDark"] = CreateColorMat("Mat_PlantDark", "#4E7A2B", 0.0f, 0.38f);
            mats["PlantBright"] = CreateColorMat("Mat_PlantBright", "#88BA3B", 0.0f, 0.42f);
            mats["XmasPine"] = CreateColorMat("Mat_Christmas_NordicPine", "#1E4725", 0.0f, 0.22f);
            mats["XmasPineDeep"] = CreateColorMat("Mat_Christmas_DeepSpruce", "#14321A", 0.0f, 0.20f);
            mats["PineBoughCard"] = CreatePineCutoutMat("Mat_Christmas_PineBoughCutout", "Assets/_HachimiWorld/Textures/Art/Tex_PineBough_Alpha.png");
            mats["VinylMicroGroove"] = CreateVinylGrooveMat("Mat_VinylLP_MicroGroove",
                "Assets/_HachimiWorld/Textures/Art/Tex_VinylMicroGroove_Albedo.png",
                "Assets/_HachimiWorld/Textures/Art/Tex_VinylMicroGroove_Normal.png");
            mats["XmasVelvet"] = CreateColorMat("Mat_Christmas_VelvetCrimson", "#921B1E", 0.18f, 0.48f);
            mats["XmasFairyLights"] = CreateColorMat("Mat_Christmas_FairyLights", "#FFE29C", 0.0f, 0.35f, "#FFC85E", 3.8f);
            mats["VuAmberBacklight"] = CreateColorMat("Mat_HiFi_VuAmberBacklight", "#E2A24C", 0.0f, 0.55f, "#D98A32", 0.85f);
            mats["VacuumTubeGlow"] = CreateColorMat("Mat_HiFi_VacuumTubeGlow", "#E68A3E", 0.0f, 0.88f, "#E86F1C", 1.30f);
            mats["TubeFilamentGlow"] = CreateColorMat("Mat_HiFi_TubeFilamentGlow", "#FF6618", 0.0f, 0.30f, "#FF5E14", 2.85f);
            mats["VuMeterDial"] = CreateEmissiveTexMat("Mat_HiFi_VuMeterDial",
                "Assets/_HachimiWorld/Textures/Art/Tex_VuMeterDial.png", "#FFF4E0", 0.88f, 0.28f);
            mats["RadioDialGlass"] = CreateEmissiveTexMat("Mat_Radio_DialGlass",
                "Assets/_HachimiWorld/Textures/Art/Tex_RadioDialGlass.png", "#FFF0D6", 0.96f, 0.25f);
            mats["SpeakerTweed"] = CreatePbrMat("Mat_Radio_SpeakerTweed",
                "Assets/_HachimiWorld/Textures/Art/Tex_SpeakerTweed.png",
                "Assets/_HachimiWorld/Textures/Art/Tex_SpeakerTweed_Normal.png",
                null, "#E8DEC8", 0.0f, 0.14f, new Vector2(2.2f, 1.0f));
            mats["MamboCatFace"] = CreateEmissiveTexMat("Mat_Mambo_CatFaceSilicone",
                "Assets/_HachimiWorld/Textures/Art/Tex_MamboCatFace.png", "#FFF4E0", 0.64f, 0.34f);
            mats["LatteArt"] = CreatePbrMat("Mat_Drink_LatteArt",
                "Assets/_HachimiWorld/Textures/Art/Tex_LatteArt.png", null, null, "#FFFFFF", 0.0f, 0.38f, Vector2.one);
            mats["HoneyLabel"] = CreatePbrMat("Mat_HoneyJar_Label",
                "Assets/_HachimiWorld/Textures/Art/Tex_HoneyLabel.png", null, null, "#FFFFFF", 0.0f, 0.20f, Vector2.one);
            mats["ChampagneRibbon"] = CreateColorMat("Mat_Christmas_ChampagneRibbon", "#E6CCA0", 0.38f, 0.72f);
            mats["VelvetBurgundy"] = CreateColorMat("Mat_Christmas_VelvetBurgundy", "#78141E", 0.06f, 0.24f);
            mats["PineCone"] = CreateColorMat("Mat_Christmas_PineCone", "#5A3A24", 0.0f, 0.18f);
            mats["TreeSkirtWoven"] = CreateColorMat("Mat_Christmas_TreeSkirtWoven", "#DDD0BC", 0.0f, 0.10f);
            mats["AmberLampGlass"] = CreateColorMat("Mat_Loft_AmberLampGlass", "#E69232", 0.04f, 0.90f, "#E88B28", 0.52f);
            mats["AmberLampGlass"].SetFloat("_Mode", 3f);
            mats["AmberLampGlass"].SetColor("_Color", new Color(0.92f, 0.58f, 0.20f, 0.74f));
            mats["AmberLampGlass"].SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mats["AmberLampGlass"].SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mats["AmberLampGlass"].SetInt("_ZWrite", 0);
            mats["AmberLampGlass"].EnableKeyword("_ALPHABLEND_ON");
            mats["AmberLampGlass"].renderQueue = 3000;
            EditorUtility.SetDirty(mats["AmberLampGlass"]);
            mats["BokehGlow"] = CreateAdditiveTexMat("Mat_VFX_BokehGlow",
                "Assets/_HachimiWorld/Textures/VFX/Tex_BokehGlow.png", new Color(0.48f, 0.42f, 0.28f, 0.40f));
            mats["ConstellationDome"] = CreateAdditiveTexMat("Mat_Loft_ConstellationDome",
                "Assets/_HachimiWorld/Textures/VFX/Tex_ConstellationDome.png", new Color(1.0f, 0.92f, 0.72f, 0.68f));
            mats["AmpFaceplate"] = CreateColorMat("Mat_HiFi_AnodizedFaceplate", "#1C1B1A", 0.68f, 0.66f);
            mats["StarProjectorDome"] = CreateColorMat("Mat_Loft_StarDomeSapphire", "#16223C", 0.32f, 0.86f);
            mats["StarProjectorCore"] = CreateColorMat("Mat_Loft_StarCoreGlow", "#FFE6A8", 0.0f, 0.50f, "#FFD578", 1.6f);
            mats["GoldenVinyl24K"] = CreateColorMat("Mat_GoldenVinyl24K", "#F2C656", 0.85f, 0.82f, "#E5A830", 0.48f);
            mats["Honey"] = CreateColorMat("Mat_GoldenHoney", "#E29E1C", 0.05f, 0.96f, "#C97E10", 0.36f);
            mats["Honey"].SetFloat("_Mode", 3f);
            mats["Honey"].SetColor("_Color", new Color(0.89f, 0.62f, 0.11f, 0.86f));
            mats["Honey"].SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mats["Honey"].SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mats["Honey"].SetInt("_ZWrite", 0);
            mats["Honey"].DisableKeyword("_ALPHATEST_ON");
            mats["Honey"].EnableKeyword("_ALPHABLEND_ON");
            mats["Honey"].DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mats["Honey"].renderQueue = 2992;
            EditorUtility.SetDirty(mats["Honey"]);
            mats["DarkGunmetal"] = CreateColorMat("Mat_DarkGunmetal", "#3D3C3A", 0.62f, 0.54f);
            mats["PillowCream"] = CreatePbrMat("Mat_Pillow_WarmCream",
                "Assets/_HachimiWorld/Textures/PBR/poly_wool_herringbone/poly_wool_herringbone_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/fabric_pattern_05/fabric_pattern_05_normal.jpg",
                null, "#DFD2BE", 0.0f, 0.06f, new Vector2(2f, 2f));
            ApplyPlushMatteFabric(mats["PillowCream"], 0.06f);
            mats["PillowTerracotta"] = CreatePbrMat("Mat_Pillow_Terracotta",
                "Assets/_HachimiWorld/Textures/PBR/poly_wool_herringbone/poly_wool_herringbone_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/fabric_pattern_05/fabric_pattern_05_normal.jpg",
                null, "#C46838", 0.0f, 0.06f, new Vector2(2f, 2f));
            ApplyPlushMatteFabric(mats["PillowTerracotta"], 0.06f);
            mats["PillowOlive"] = CreatePbrMat("Mat_Pillow_Olive",
                "Assets/_HachimiWorld/Textures/PBR/poly_wool_herringbone/poly_wool_herringbone_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/fabric_pattern_05/fabric_pattern_05_normal.jpg",
                null, "#6F8852", 0.0f, 0.06f, new Vector2(2f, 2f));
            ApplyPlushMatteFabric(mats["PillowOlive"], 0.06f);
            // Ultra-clear optical cut-crystal glass (razor-sharp glossy specular highlights with zero milky haze over whiskey/honey/tubes!)
            mats["CrystalGlass"] = CreateColorMat("Mat_CrystalGlass", "#FFFFFF", 0.18f, 0.98f);
            mats["CrystalGlass"].SetFloat("_Mode", 3f);
            mats["CrystalGlass"].SetColor("_Color", new Color(0.86f, 0.93f, 1.0f, 0.10f));
            mats["CrystalGlass"].SetInt("_SrcBlend", (int)BlendMode.One);
            mats["CrystalGlass"].SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mats["CrystalGlass"].SetInt("_ZWrite", 0);
            mats["CrystalGlass"].DisableKeyword("_ALPHATEST_ON");
            mats["CrystalGlass"].DisableKeyword("_ALPHABLEND_ON");
            mats["CrystalGlass"].EnableKeyword("_ALPHAPREMULTIPLY_ON");
            mats["CrystalGlass"].renderQueue = 3000;
            EditorUtility.SetDirty(mats["CrystalGlass"]);

            mats["CrystalIce"] = CreateColorMat("Mat_CrystalIce", "#F2F9FF", 0.08f, 0.97f);
            mats["CrystalIce"].SetFloat("_Mode", 3f);
            mats["CrystalIce"].SetColor("_Color", new Color(0.94f, 0.98f, 1.0f, 0.36f));
            mats["CrystalIce"].SetInt("_SrcBlend", (int)BlendMode.One);
            mats["CrystalIce"].SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mats["CrystalIce"].SetInt("_ZWrite", 0);
            mats["CrystalIce"].DisableKeyword("_ALPHATEST_ON");
            mats["CrystalIce"].DisableKeyword("_ALPHABLEND_ON");
            mats["CrystalIce"].EnableKeyword("_ALPHAPREMULTIPLY_ON");
            mats["CrystalIce"].renderQueue = 2995;
            EditorUtility.SetDirty(mats["CrystalIce"]);
            mats["MamboGlow"] = CreateColorMat("Mat_MamboGlow", "#FFF4E6", 0.0f, 0.36f, "#FFCE92", 1.15f);
            mats["WhiskeyAmber"] = CreateColorMat("Mat_WhiskeyAmber", "#D67410", 0.08f, 0.96f, "#B85808", 0.48f);
            mats["WhiskeyAmber"].SetFloat("_Mode", 3f);
            mats["WhiskeyAmber"].SetColor("_Color", new Color(0.84f, 0.45f, 0.06f, 0.88f));
            mats["WhiskeyAmber"].SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mats["WhiskeyAmber"].SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mats["WhiskeyAmber"].SetInt("_ZWrite", 0);
            mats["WhiskeyAmber"].EnableKeyword("_ALPHABLEND_ON");
            mats["WhiskeyAmber"].renderQueue = 2992;
            EditorUtility.SetDirty(mats["WhiskeyAmber"]);
            mats["Ceramic"] = CreateColorMat("Mat_CeramicCream", "#EBE9E7", 0.0f, 0.65f);
            mats["Drape"] = CreateColorMat("Mat_WindowDrape", "#DDD6CC", 0.0f, 0.06f);
            ApplyPlushMatteFabric(mats["Drape"], 0.06f);
            mats["NowPlayingCover"] = CreatePbrMat("Mat_NowPlayingCover",
                "Assets/_HachimiWorld/Textures/MockCovers/MockCover_00.png", null, null, "#FFFFFF", 0.0f, 0.25f, Vector2.one);
            mats["M0CoverTest"] = CreateColorMat("Mat_MainLounge_M0CoverTest", "#FFFFFF", 0.0f, 0.20f);

            // Real 360° Panoramic Skybox Materials (luminous exposure calibrated for ACES Filmic!)
            mats["SkyboxNight"] = CreatePanoramicSkyboxMat("Mat_Skybox_Night360", "Assets/_HachimiWorld/Textures/Skyboxes/Skybox_Night_360.png", 1.55f, 35f);
            mats["SkyboxRainy"] = CreatePanoramicSkyboxMat("Mat_Skybox_Rainy360", "Assets/_HachimiWorld/Textures/Skyboxes/Skybox_RainyDusk_360.png", 1.65f, 35f);
            mats["SkyboxAfternoon"] = CreatePanoramicSkyboxMat("Mat_Skybox_Afternoon360", "Assets/_HachimiWorld/Textures/Skyboxes/Skybox_SunnyAfternoon_360.png", 1.10f, 35f);
            mats["PosterLounge"] = CreatePbrMat("Mat_Poster_HachimiLounge",
                "Assets/_HachimiWorld/Textures/Art/Poster_HachimiVinylLounge.jpg", null, null, "#FFFFFF", 0.0f, 0.22f, Vector2.one);
            mats["PosterMidnight"] = CreatePbrMat("Mat_Poster_MidnightSpin",
                "Assets/_HachimiWorld/Textures/Art/Poster_MidnightSpin.jpg", null, null, "#FFFFFF", 0.0f, 0.22f, Vector2.one);
            mats["PosterRainy"] = CreatePbrMat("Mat_Poster_RainyVinyl",
                "Assets/_HachimiWorld/Textures/Art/Poster_RainyVinyl.jpg", null, null, "#FFFFFF", 0.0f, 0.22f, Vector2.one);
            mats["Poster404"] = CreatePbrMat("Mat_Poster_Secret404",
                "Assets/_HachimiWorld/Textures/Art/Poster_Secret404.jpg", null, null, "#FFFFFF", 0.0f, 0.22f, Vector2.one);
            mats["PosterLoft"] = CreatePbrMat("Mat_Poster_LoftNocturne",
                "Assets/_HachimiWorld/Textures/Art/Poster_LoftNocturne.jpg", null, null, "#FFFFFF", 0.0f, 0.22f, Vector2.one);
            mats["ChalkboardWelcome"] = CreatePbrMat("Mat_Chalkboard_Welcome",
                "Assets/_HachimiWorld/Textures/Art/Chalkboard_HachimiWelcome.png", null, null, "#FFFFFF", 0.0f, 0.10f, Vector2.one);
            mats["WebsiteQr"] = CreateUnlitTexMat("Mat_QR_HachimiWorld",
                "Assets/_HachimiWorld/Textures/Brand/QR_HachimiWorld_Website.png");
            mats["CurtainLinen"] = CreatePbrMat("Mat_PBR_CurtainLinen",
                "Assets/_HachimiWorld/Textures/PBR/poly_wool_herringbone/poly_wool_herringbone_albedo.jpg",
                "Assets/_HachimiWorld/Textures/PBR/fabric_pattern_05/fabric_pattern_05_normal.jpg",
                null, "#DDD4C6", 0.0f, 0.06f, new Vector2(4f, 6f));
            ApplyPlushMatteFabric(mats["CurtainLinen"], 0.06f);
            mats["DarkMarble"] = CreateColorMat("Mat_DarkMarble", "#252423", 0.12f, 0.85f);
            mats["OrangeSleeve"] = CreateColorMat("Mat_Sleeve_Orange", "#E06824", 0.0f, 0.35f);
            mats["GreenSleeve"] = CreateColorMat("Mat_Sleeve_Green", "#78A438", 0.0f, 0.35f);
            mats["CreamSleeve"] = CreateColorMat("Mat_Sleeve_Cream", "#E5DDD0", 0.0f, 0.35f);

            // Official Hachimi World 3D Channel-Letter Signage + Official hachimi.blend Icon Materials + Slipmat + Window Decal
            mats["Logo3DShell"] = CreateColorMat("Mat_Logo3D_Shell", "#22201D", 0.72f, 0.45f);
            mats["Logo3DFace"] = CreateColorMat("Mat_Logo3D_FaceGlow", "#FFF5E4", 0.0f, 0.25f, "#FFE4B8", 1.35f);
            mats["Logo3DOrangeHalo"] = CreateColorMat("Mat_Logo3D_OrangeHalo", "#FF7022", 0.0f, 0.25f, "#FF7022", 2.15f);
            mats["Logo3DHoneyWood"] = CreateColorMat("Mat_Logo3D_HoneyWood", "#B57F47", 0.05f, 0.36f, "#C98D4F", 0.16f);
            mats["Logo3DHoneyRing"] = CreateColorMat("Mat_Logo3D_HoneyRing", "#EAB048", 0.05f, 0.38f, "#F2B84B", 0.28f);
            mats["Logo3DBlueHalo"] = CreateColorMat("Mat_Logo3D_BlueHalo", "#2E7BFF", 0.0f, 0.26f, "#2E7BFF", 1.45f);
            // Signature Hachimi Angel Halo Chandelier materials (warm honey diffuser + unmistakable vibrant sky-blue outer rim + brushed brass!)
            mats["HaloBrassHardware"] = CreateColorMat("Mat_Halo_BrassHardware", "#C8A462", 0.88f, 0.74f);
            mats["HaloWarmDiffuser"] = CreateColorMat("Mat_Halo_WarmDiffuser", "#FFF2D8", 0.0f, 0.30f, "#FFE6B8", 1.85f);
            mats["HaloSkyAccent"] = CreateColorMat("Mat_Halo_SkyAccent", "#2FA8FF", 0.0f, 0.24f, "#2FA8FF", 1.05f);

            // Curated Indie Vinyl-Shop Storytelling Prop PBR Materials (Headphones, NAB Tape Reel, Vinyl Care Kit, Pour-Over Coffee, Cassettes!)
            mats["PropDarkLeather"] = CreateColorMat("Mat_Prop_DarkLeather", "#231915", 0.02f, 0.22f);
            mats["PropDarkLeather"].SetFloat("_GlossyReflections", 0f);
            mats["PropDarkLeather"].EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            EditorUtility.SetDirty(mats["PropDarkLeather"]);
            mats["PropMagneticTape"] = CreateColorMat("Mat_Prop_MagneticTape", "#281D17", 0.16f, 0.76f);
            mats["PropVelvetPad"] = CreateColorMat("Mat_Prop_VelvetPad", "#1B1918", 0.0f, 0.05f);
            ApplyPlushMatteFabric(mats["PropVelvetPad"], 0.05f);
            mats["PropAmberGlass"] = CreateColorMat("Mat_Prop_AmberGlass", "#9E4E12", 0.08f, 0.88f);
            mats["PropClearGlass"] = CreateTransparentMat("Mat_Prop_ClearGlass", new Color(0.24f, 0.19f, 0.16f, 0.44f));
            mats["PropClearGlass"].SetFloat("_Glossiness", 0.94f);
            mats["PropClearGlass"].SetFloat("_Metallic", 0.08f);
            EditorUtility.SetDirty(mats["PropClearGlass"]);
            mats["PropCoffeeLiquid"] = CreateColorMat("Mat_Prop_CoffeeLiquid", "#2B1509", 0.02f, 0.88f);
            mats["PropMatteCharcoal"] = CreateColorMat("Mat_Prop_MatteCharcoal", "#2B2A28", 0.04f, 0.38f);
            mats["PropCreamLabel"] = CreateColorMat("Mat_Prop_CreamLabel", "#F2EAD8", 0.0f, 0.30f);
            mats["PropHachimiOrange"] = CreateColorMat("Mat_Prop_HachimiOrange", "#E8641C", 0.02f, 0.52f);
            mats["PropMungGreen"] = CreateColorMat("Mat_Prop_MungGreen", "#7CA834", 0.02f, 0.50f);
            mats["PropAmberTea"] = CreateColorMat("Mat_Prop_AmberTea", "#7D3E12", 0.02f, 0.86f);
            mats["PropCakeCream"] = CreateColorMat("Mat_Prop_CakeCream", "#F7EBD2", 0.0f, 0.34f);
            mats["PropCaramelCrust"] = CreateColorMat("Mat_Prop_CaramelCrust", "#8B4214", 0.02f, 0.58f);
            mats["PropAmberHoney"] = CreateColorMat("Mat_Prop_AmberHoney", "#D47A16", 0.05f, 0.90f);
            mats["PropStrawberryRed"] = CreateColorMat("Mat_Prop_StrawberryRed", "#C82428", 0.02f, 0.78f);
            mats["PropMintLeaf"] = CreateColorMat("Mat_Prop_MintLeaf", "#3E7A2C", 0.0f, 0.42f);
            mats["PropHoneyCookie"] = CreateColorMat("Mat_Prop_HoneyCookie", "#C9893C", 0.0f, 0.38f);
            mats["DoorBacklitGlass"] = CreateColorMat("Mat_Door_BacklitFrostedGlass", "#FCE3BA", 0.06f, 0.82f, "#FFC46E", 0.72f);
            mats["NeonOpenOrange"] = CreateColorMat("Mat_Neon_OpenOrange", "#FF9B48", 0.0f, 0.25f, "#FF6E1E", 2.55f);
            mats["HearthFlameCore"] = CreateColorMat("Mat_Hearth_FlameCore", "#FF8C24", 0.0f, 0.20f, "#FF640A", 2.95f);
            mats["ObsidianVelvet"] = CreateColorMat("Mat_Award_ObsidianVelvet", "#101116", 0.02f, 0.14f);
            mats["PlatinumVinyl"] = CreateColorMat("Mat_Award_PlatinumVinyl", "#E4E8EE", 0.95f, 0.88f);
            mats["PlatinumVinyl"].SetFloat("_GlossyReflections", 1f);
            mats["VinylLabelCrimson"] = CreateColorMat("Mat_Award_VinylLabelCrimson", "#A8261C", 0.10f, 0.58f);
            mats["VinylSlotHalo"] = CreateColorMat("Mat_VinylSlotHalo", "#261E18", 0.35f, 0.55f, "#180C06", 0.02f);
            mats["VinylSlotHalo"].EnableKeyword("_EMISSION");
            mats["VinylSlotHalo"].globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            mats["VinylSlotHalo"].enableInstancing = true;
            EditorUtility.SetDirty(mats["VinylSlotHalo"]);
            mats["CeladonCeramic"] = CreateColorMat("Mat_Ceramic_Celadon", "#4B5A54", 0.06f, 0.72f);
            mats["CeladonCeramic"].SetFloat("_GlossyReflections", 1f);
            mats["IncenseEmber"] = CreateColorMat("Mat_Incense_Ember", "#FF5A14", 0.0f, 0.25f, "#FF4E08", 2.6f);
            mats["GoldenSand"] = CreateColorMat("Mat_Hourglass_GoldenSand", "#E2B75B", 0.14f, 0.34f);
            mats["BrandTurntableSlipmat"] = CreatePbrMat("Mat_Brand_TurntableSlipmat",
                "Assets/_HachimiWorld/Textures/Brand/Brand_Turntable_Slipmat.png", null, null, "#FFFFFF", 0.08f, 0.72f, Vector2.one);
            // Alpha Cutout mode clips the square quad into a razor-sharp circular spinning vinyl LP with spindle hole!
            mats["BrandTurntableSlipmat"].SetFloat("_Mode", 1f);
            mats["BrandTurntableSlipmat"].SetFloat("_Cutoff", 0.5f);
            mats["BrandTurntableSlipmat"].SetInt("_SrcBlend", (int)BlendMode.One);
            mats["BrandTurntableSlipmat"].SetInt("_DstBlend", (int)BlendMode.Zero);
            mats["BrandTurntableSlipmat"].SetInt("_ZWrite", 1);
            mats["BrandTurntableSlipmat"].EnableKeyword("_ALPHATEST_ON");
            mats["BrandTurntableSlipmat"].DisableKeyword("_ALPHABLEND_ON");
            mats["BrandTurntableSlipmat"].DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mats["BrandTurntableSlipmat"].renderQueue = 2450;
            EditorUtility.SetDirty(mats["BrandTurntableSlipmat"]);
            mats["BrandWindowDecal"] = CreateTransparentTexMat("Mat_Brand_WindowDecal",
                "Assets/_HachimiWorld/Textures/Brand/Brand_Window_Decal.png", new Color(1f, 1f, 1f, 0.85f));
            mats["BrandWindowDecal"].renderQueue = 3020; // Crisp frosted logo on interior glass face in front of RainyWindowGlass!

            // Exterior 3D Tokyo Architectural Skyline (2K Curtain-Wall Glass Facades + Crisp Night Window Glow + Japanese Neon Signs + Lattice Tokyo Tower!)
            mats["TokyoFacadeDay"] = CreatePbrMat("Mat_TokyoFacade_Day",
                "Assets/_HachimiWorld/Textures/Exterior/TokyoFacade_Albedo_2K.jpg", null, null, "#D4DFEE", 0.18f, 0.52f, Vector2.one);
            mats["TokyoFacadeNightGlow"] = CreateAdditiveTexMat("Mat_TokyoFacade_NightGlow",
                "Assets/_HachimiWorld/Textures/Exterior/TokyoFacade_Emissive_2K.jpg", new Color(1.45f, 1.32f, 1.15f, 1.0f));
            mats["TokyoNeonSigns"] = CreatePbrMat("Mat_TokyoNeonSigns",
                "Assets/_HachimiWorld/Textures/Exterior/TokyoNeonSigns_Atlas.jpg", null, null, "#FFFFFF", 0.0f, 0.35f, Vector2.one);
            Texture2D neonTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/Exterior/TokyoNeonSigns_Atlas.jpg");
            if (neonTex != null)
            {
                mats["TokyoNeonSigns"].EnableKeyword("_EMISSION");
                mats["TokyoNeonSigns"].SetTexture("_EmissionMap", neonTex);
                mats["TokyoNeonSigns"].SetColor("_EmissionColor", Color.white * 2.15f);
                EditorUtility.SetDirty(mats["TokyoNeonSigns"]);
            }
            mats["CityBeaconGlow"] = CreateColorMat("Mat_CityBeacon_Glow", "#FF5430", 0.0f, 0.20f, "#FF3A1C", 2.2f);
            mats["CityBldgDark"] = CreateColorMat("Mat_CityBldg_Dark", "#252D3F", 0.05f, 0.22f);
            mats["CityBldgMid"] = CreateColorMat("Mat_CityBldg_Mid", "#303A4F", 0.05f, 0.24f);
            mats["CityBldgWarm"] = CreateColorMat("Mat_CityBldg_Warm", "#383F52", 0.05f, 0.22f);
            mats["CityGround"] = CreateColorMat("Mat_CityGround", "#141926", 0.02f, 0.15f);
            mats["CityWinWarm"] = CreateColorMat("Mat_CityWin_Warm", "#FFE4B0", 0.0f, 0.2f, "#FFB85C", 2.4f);
            mats["CityWinOrange"] = CreateColorMat("Mat_CityWin_Orange", "#FF5A30", 0.0f, 0.2f, "#FF4520", 2.8f);
            mats["CityWinCool"] = CreateColorMat("Mat_CityWin_Cool", "#C2DFFF", 0.0f, 0.2f, "#8AC4FF", 1.65f);
            mats["CityWinGreen"] = CreateColorMat("Mat_CityWin_Green", "#94C33E", 0.0f, 0.2f, "#94C33E", 2.0f);

            // AAA PC Custom HLSL Atmospheric Shaders (VR-Stereo-Safe Pure Alpha Rainy Glass + Delicate Fresnel Sunbeams!)
            mats["ClearWindowGlass"] = CreateCustomShaderMat("Mat_Window_ClearGlass", "HachimiWorld/ClearWindowGlass");
            mats["RainyWindowGlass"] = CreateCustomShaderMat("Mat_Window_RainyGlass", "HachimiWorld/RainyWindowGlass");
            mats["RainyWindowGlass"].SetFloat("_RainAmount", 0.52f);
            mats["RainyWindowGlass"].SetFloat("_DropScale", 3.85f);
            mats["RainyWindowGlass"].SetColor("_GlassTint", new Color(0.05f, 0.10f, 0.18f, 0.045f));
            mats["RainyWindowGlass"].SetColor("_FresnelColor", new Color(0.74f, 0.84f, 0.96f, 1.0f));
            mats["RainyWindowGlass"].SetFloat("_FresnelPower", 3.8f);
            mats["RainyWindowGlass"].SetFloat("_FresnelStrength", 0.12f);
            mats["RainyWindowGlass"].SetFloat("_DropHighlight", 0.56f);
            mats["RainyWindowGlass"].SetFloat("_DropContrast", 0.14f);
            mats["RainyWindowGlass"].SetFloat("_MistAlpha", 0.022f);
            mats["RainyWindowGlass"].SetFloat("_Speed", 0.20f);
            EditorUtility.SetDirty(mats["RainyWindowGlass"]);
            mats["SunBeam"] = CreateVolumetricSunbeamMat("Mat_Sunny_LightShaft",
                "Assets/_HachimiWorld/Textures/VFX/VFX_Sunbeam_Soft.png", new Color(1.0f, 0.90f, 0.68f, 0.14f));
            mats["DustMote"] = CreateAdditiveTexMat("Mat_Sunny_DustMote",
                "Assets/_HachimiWorld/Textures/VFX/VFX_SoftBokeh.png", new Color(0.48f, 0.43f, 0.32f, 0.36f));
            mats["RainDrop"] = CreateAdditiveTexMat("Mat_RainParticle",
                "Assets/_HachimiWorld/Textures/VFX/VFX_RainStreak_Soft.png", new Color(0.38f, 0.44f, 0.50f, 0.24f));

            // CC0 Poly Haven Furniture Materials (real 1K PBR textures mapped to Quest-native Standard Lite)
            Material matSofa = CreatePbrMat("Mat_CC0_Sofa",
                "Assets/_HachimiWorld/Models/CC0/Sofa_01/textures/Sofa_01_diff_1k.jpg",
                "Assets/_HachimiWorld/Models/CC0/Sofa_01/textures/Sofa_01_nor_gl_1k.jpg", null, "#E5DDD4", 0.0f, 0.08f, Vector2.one);
            ApplyPlushMatteFabric(matSofa, 0.08f);
            Material matArmchair = CreatePbrMat("Mat_CC0_ArmChair",
                "Assets/_HachimiWorld/Models/CC0/ArmChair_01/textures/Armchair_01_diff_1k.jpg",
                "Assets/_HachimiWorld/Models/CC0/ArmChair_01/textures/Armchair_01_nor_gl_1k.jpg", null, "#E5DDD4", 0.0f, 0.08f, Vector2.one);
            ApplyPlushMatteFabric(matArmchair, 0.08f);
            Material matBarStool = CreatePbrMat("Mat_CC0_BarChair",
                "Assets/_HachimiWorld/Models/CC0/bar_chair_round_01/textures/bar_chair_round_01_diff_1k.jpg",
                "Assets/_HachimiWorld/Models/CC0/bar_chair_round_01/textures/bar_chair_round_01_nor_gl_1k.jpg", null, "#DDD5CB", 0.15f, 0.42f, Vector2.one);
            Material matCoffeeTable = CreatePbrMat("Mat_CC0_CoffeeTable",
                "Assets/_HachimiWorld/Models/CC0/coffee_table_round_01/textures/coffee_table_round_01_diff_1k.jpg",
                "Assets/_HachimiWorld/Models/CC0/coffee_table_round_01/textures/coffee_table_round_01_nor_gl_1k.jpg", null, "#CBBAA8", 0.06f, 0.45f, Vector2.one);
            Material matDeskLamp = CreatePbrMat("Mat_CC0_DeskLamp",
                "Assets/_HachimiWorld/Models/CC0/desk_lamp_arm_01/textures/desk_lamp_arm_01_diff_1k.jpg",
                "Assets/_HachimiWorld/Models/CC0/desk_lamp_arm_01/textures/desk_lamp_arm_01_nor_gl_1k.jpg", null, "#E0D4C2", 0.65f, 0.55f, Vector2.one);

            // =========================================================================
            // 2. CREATE SCENE & LATE-NIGHT LOUNGE AMBIENT
            // =========================================================================
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.skybox = mats["SkyboxNight"];
            RenderSettings.ambientMode = AmbientMode.Trilight;
            // Nano Banana matched Warm-Stone Charcoal Shadow Floor (luminous warm plaster + golden parquet, crisp under-loft shadows!)
            RenderSettings.ambientSkyColor = HexColor("#48413A");
            RenderSettings.ambientEquatorColor = HexColor("#38322C");
            RenderSettings.ambientGroundColor = HexColor("#221F1C");
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.08f, 0.11f, 0.19f);
            RenderSettings.fogStartDistance = 22f;
            RenderSettings.fogEndDistance = 120f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;

            GameObject archRoot = new GameObject("01_Architecture");
            GameObject decorRoot = new GameObject("02_Decor_And_Furniture");
            GameObject vinylRoot = new GameObject("03_VinylWall_And_Bar");
            GameObject loungeRoot = new GameObject("04_WindowLounge_And_Mirror");
            GameObject loftRoot = new GameObject("05_SleepingLoft_And_Secret404");
            GameObject systemsRoot = new GameObject("06_VRChat_Systems");
            GameObject lightingRoot = new GameObject("07_Lighting_And_Atmosphere");

            // =========================================================================
            // 3. ARCHITECTURAL SHELL (14m x 10m x 5.5m) + MULTI-ZONE FLOOR + WINDOW BAY
            // =========================================================================
            CreatePbBox("Floor_Parquet", archRoot.transform, new Vector3(0f, -0.1f, 0f), new Vector3(14f, 0.2f, 10f), mats["Floor"], true);
            // Architectural Flush Terrazzo Stone Inlays (top Y=0.004m, bottom embedded -0.002m -> ZERO floor Z-fighting & ZERO 14mm sunk props!)
            CreatePbBox("Floor_Terrazzo_BarApron", archRoot.transform, new Vector3(4.80f, 0.001f, 2.00f), new Vector3(4.32f, 0.006f, 5.88f), mats["Terrazzo"], true, false);
            CreatePbBox("FloorBrass_BarWest", archRoot.transform, new Vector3(2.615f, 0.002f, 2.00f), new Vector3(0.044f, 0.006f, 5.96f), mats["Brass"], true, false);
            CreatePbBox("FloorBrass_BarSouth", archRoot.transform, new Vector3(4.81f, 0.002f, -0.962f), new Vector3(4.34f, 0.006f, 0.044f), mats["Brass"], true, false);
            // Entrance Threshold Terrazzo Welcome Zone + Brass Frame (clean non-overlapping butt joints!)
            CreatePbBox("Floor_Terrazzo_Entrance", archRoot.transform, new Vector3(-3.85f, 0.001f, -4.05f), new Vector3(4.30f, 0.006f, 1.80f), mats["Terrazzo"], true, false);
            CreatePbBox("FloorBrass_EntNorth", archRoot.transform, new Vector3(-3.85f, 0.002f, -3.128f), new Vector3(4.36f, 0.006f, 0.044f), mats["Brass"], true, false);
            CreatePbBox("FloorBrass_EntEast", archRoot.transform, new Vector3(-1.678f, 0.002f, -4.072f), new Vector3(0.044f, 0.006f, 1.84f), mats["Brass"], true, false);
            // Warm Bespoke Woven Runner Rug cleanly along the North Vinyl Wall Browsing Aisle (zero dark floor artifact or Z-fighting!)
            CreatePbBox("Floor_VinylRunnerTrim", archRoot.transform, new Vector3(-2.50f, 0.007f, 3.60f), new Vector3(4.85f, 0.010f, 1.22f), mats["Walnut"], true, false);
            CreatePbBox("Floor_VinylRunnerRug", archRoot.transform, new Vector3(-2.50f, 0.017f, 3.60f), new Vector3(4.75f, 0.010f, 1.12f), mats["Rug"], true, false);

            CreatePbBox("Ceiling_Main", archRoot.transform, new Vector3(0f, 5.6f, 0f), new Vector3(14f, 0.2f, 10f), mats["Ceiling"], true);

            // Perimeter walls (clean non-overlapping butt joints at all corners!)
            CreatePbBox("Wall_North", archRoot.transform, new Vector3(0f, 2.75f, 5.1f), new Vector3(14.4f, 5.5f, 0.2f), mats["WallCream"], true);
            CreatePbBox("Wall_South", archRoot.transform, new Vector3(0f, 2.75f, -5.1f), new Vector3(14.4f, 5.5f, 0.2f), mats["WallCream"], true);
            CreatePbBox("Wall_East", archRoot.transform, new Vector3(7.1f, 2.75f, 0f), new Vector3(0.2f, 5.5f, 9.98f), mats["WallCream"], true);

            // Dark walnut wainscoting & brushed brass chair rail trim (clean non-overlapping corners, clear of West Mirror frame!)
            CreatePbBox("Wainscot_North", archRoot.transform, new Vector3(0.06f, 0.485f, 4.96f), new Vector3(13.78f, 0.95f, 0.08f), mats["DarkWood"], true);
            CreatePbBox("Wainscot_South", archRoot.transform, new Vector3(0.06f, 0.485f, -4.96f), new Vector3(13.78f, 0.95f, 0.08f), mats["DarkWood"], true);
            CreatePbBox("Wainscot_East", archRoot.transform, new Vector3(6.96f, 0.485f, 0f), new Vector3(0.08f, 0.95f, 9.80f), mats["DarkWood"], true);
            CreatePbBox("BrassRail_North", archRoot.transform, new Vector3(0.06f, 0.978f, 4.94f), new Vector3(13.78f, 0.034f, 0.05f), mats["Brass"], true);
            CreatePbBox("BrassRail_South", archRoot.transform, new Vector3(0.06f, 0.978f, -4.94f), new Vector3(13.78f, 0.034f, 0.05f), mats["Brass"], true);
            CreatePbBox("BrassRail_East", archRoot.transform, new Vector3(6.94f, 0.978f, 0f), new Vector3(0.05f, 0.034f, 9.80f), mats["Brass"], true);

            // Sprint 1 Architectural Millwork: Continuous walnut baseboard plinth + brushed-brass inlay bead + framed brass wall moldings!
            GameObject millworkRoot = new GameObject("Arch_BoutiqueMillwork");
            millworkRoot.transform.SetParent(archRoot.transform, false);
            // Continuous Baseboard Shoe Trim (bottom Y=0.000m, 14mm proud of wainscot face, clean non-overlapping corners)
            CreatePbBox("Baseboard_North", millworkRoot.transform, new Vector3(0.05f, 0.052f, 4.913f), new Vector3(13.72f, 0.104f, 0.014f), mats["DarkWood"], true, false);
            CreatePbBox("Baseboard_South", millworkRoot.transform, new Vector3(0.05f, 0.052f, -4.913f), new Vector3(13.72f, 0.104f, 0.014f), mats["DarkWood"], true, false);
            CreatePbBox("Baseboard_East", millworkRoot.transform, new Vector3(6.913f, 0.052f, 0f), new Vector3(0.014f, 0.104f, 9.78f), mats["DarkWood"], true, false);
            CreatePbBox("BaseboardBead_North", millworkRoot.transform, new Vector3(0.05f, 0.110f, 4.913f), new Vector3(13.72f, 0.010f, 0.016f), mats["Brass"], true, false);
            CreatePbBox("BaseboardBead_South", millworkRoot.transform, new Vector3(0.05f, 0.110f, -4.913f), new Vector3(13.72f, 0.010f, 0.016f), mats["Brass"], true, false);
            CreatePbBox("BaseboardBead_East", millworkRoot.transform, new Vector3(6.913f, 0.110f, 0f), new Vector3(0.016f, 0.010f, 9.78f), mats["Brass"], true, false);

            // Wainscot Lower Panel Brass Inset Frames (flush on open walnut wainscot bays, Y=0.22..0.84m)
            CreateWallMoldingFrame("WainscotPanel_North_01", millworkRoot.transform, new Vector3(1.55f, 0.53f, 4.916f), 1.24f, 0.60f, 0, mats["Brass"], 0.016f, 0.008f);
            CreateWallMoldingFrame("WainscotPanel_North_02", millworkRoot.transform, new Vector3(3.35f, 0.53f, 4.916f), 1.32f, 0.60f, 0, mats["Brass"], 0.016f, 0.008f);
            CreateWallMoldingFrame("WainscotPanel_North_03", millworkRoot.transform, new Vector3(5.18f, 0.53f, 4.916f), 1.12f, 0.60f, 0, mats["Brass"], 0.016f, 0.008f);
            // WainscotPanel_South_01 intentionally omitted in Sprint 8 (replaced cleanly by Hero_BoutiqueEntryDoor at X=-5.420!)
            CreateWallMoldingFrame("WainscotPanel_South_02", millworkRoot.transform, new Vector3(-3.45f, 0.53f, -4.916f), 1.32f, 0.60f, 1, mats["Brass"], 0.016f, 0.008f);
            CreateWallMoldingFrame("WainscotPanel_South_03", millworkRoot.transform, new Vector3(1.28f, 0.53f, -4.916f), 1.22f, 0.60f, 1, mats["Brass"], 0.016f, 0.008f);

            // Upper Plaster Wall Framed Recessed Brass Molding Bays (verified 100% clear of all posters, shelves, sconces, plaques & wreaths!)
            CreateWallMoldingFrame("WallMolding_North_Gallery", millworkRoot.transform, new Vector3(1.55f, 2.55f, 4.994f), 1.42f, 2.02f, 0, mats["Brass"], 0.020f, 0.010f);
            CreateWallMoldingFrame("WallMolding_North_LedgeBay", millworkRoot.transform, new Vector3(4.35f, 2.66f, 4.994f), 2.44f, 2.02f, 0, mats["Brass"], 0.020f, 0.010f);
            CreateWallMoldingFrame("WallMolding_South_PosterBay", millworkRoot.transform, new Vector3(-1.52f, 2.24f, -4.994f), 1.28f, 1.88f, 1, mats["Brass"], 0.020f, 0.010f);
            CreateWallMoldingFrame("WallMolding_South_ContribBay", millworkRoot.transform, new Vector3(0.36f, 2.24f, -4.994f), 2.36f, 2.02f, 1, mats["Brass"], 0.020f, 0.010f);
            CreateWallMoldingFrame("WallMolding_Loft_SouthBay", millworkRoot.transform, new Vector3(4.75f, 4.18f, -4.994f), 1.38f, 1.72f, 1, mats["Brass"], 0.020f, 0.010f);
            CreateWallMoldingFrame("WallMolding_Loft_EastBay", millworkRoot.transform, new Vector3(6.994f, 4.12f, -3.05f), 1.22f, 1.54f, 2, mats["Brass"], 0.020f, 0.010f);

            // Exposed Ceiling Structural Walnut Beams + Recessed Cove Orange Accent
            for (int b = 0; b < 5; b++)
            {
                float bx = -5.2f + b * 2.6f;
                CreatePbBox($"CeilingBeam_{b:00}", archRoot.transform, new Vector3(bx, 5.32f, 0f), new Vector3(0.24f, 0.36f, 9.95f), mats["DarkWood"], true);
            }
            // Sprint 14 S14.1: Brushed-Brass & Matte-Steel Structural Beam End-Cap Joinery Brackets (10 total, 7.0cm cleanly below CoveLight_North!)
            SetupBeamJoineryBrackets(archRoot.transform, mats);
            // Subtle recessed warm-ivory ceiling cove accent (replaces harsh gaming-orange neon bar!)
            GameObject nightAccentGroup = new GameObject("Atmosphere_NightAccents");
            nightAccentGroup.transform.SetParent(lightingRoot.transform);
            CreatePbBox("CoveLight_North", nightAccentGroup.transform, new Vector3(0f, 5.46f, 4.94f), new Vector3(13.2f, 0.022f, 0.024f), mats["WarmBulb"], true, false);
            CreatePbBox("CoveLight_East", nightAccentGroup.transform, new Vector3(6.94f, 5.46f, 0f), new Vector3(0.024f, 0.022f, 9.2f), mats["WarmBulb"], true, false);

            // Wide Open West Floor-to-Ceiling Architectural Steel Window (7.2m wide x 4.2m tall!) + TRUE 3D Exterior Balcony & City Skyline!
            GameObject westWindow = new GameObject("WestWindow_And_3DExterior");
            westWindow.transform.SetParent(archRoot.transform);
            // Narrower flanking pillars for wide open panoramic view (clean butt joints stopping inside Wall_North/South!)
            CreatePbBox("West_Pillar_South", westWindow.transform, new Vector3(-7.1f, 2.75f, -4.19f), new Vector3(0.24f, 5.5f, 1.58f), mats["WallCream"], true);
            CreatePbBox("West_Pillar_North", westWindow.transform, new Vector3(-7.1f, 2.75f, 4.19f), new Vector3(0.24f, 5.5f, 1.58f), mats["WallCream"], true);
            CreatePbBox("West_Header", westWindow.transform, new Vector3(-7.1f, 5.05f, 0f), new Vector3(0.24f, 0.9f, 6.8f), mats["WallCream"], true);
            CreatePbBox("West_SillBench", westWindow.transform, new Vector3(-6.90f, 0.21f, 0f), new Vector3(0.55f, 0.42f, 6.8f), mats["Walnut"], true);
            // Sprint 1: Refined Walnut & Brushed-Brass Bullnose Lip along West_SillBench + Recessed Toe Kick!
            CreatePbBox("WestSill_WalnutBullnose", westWindow.transform, new Vector3(-6.612f, 0.404f, 0f), new Vector3(0.032f, 0.034f, 6.80f), mats["DarkWood"], true, false);
            CreatePbBox("WestSill_BrassBullnose", westWindow.transform, new Vector3(-6.594f, 0.404f, 0f), new Vector3(0.008f, 0.016f, 6.80f), mats["Brass"], true, false);
            CreatePbBox("WestSill_ToeKickTrim", westWindow.transform, new Vector3(-6.620f, 0.034f, 0f), new Vector3(0.016f, 0.068f, 6.78f), mats["DarkWood"], true, false);
            // Sleek thin black-steel multi-pane window mullions (transom H1 recessed 17mm thinner than V1-V3 -> ZERO crossbar Z-fighting!)
            CreatePbBox("Mullion_V1", westWindow.transform, new Vector3(-7.05f, 2.52f, -1.70f), new Vector3(0.055f, 4.2f, 0.055f), mats["Steel"], true, false);
            CreatePbBox("Mullion_V2", westWindow.transform, new Vector3(-7.05f, 2.52f,  0.00f), new Vector3(0.055f, 4.2f, 0.055f), mats["Steel"], true, false);
            CreatePbBox("Mullion_V3", westWindow.transform, new Vector3(-7.05f, 2.52f,  1.70f), new Vector3(0.055f, 4.2f, 0.055f), mats["Steel"], true, false);
            CreatePbBox("Mullion_H1", westWindow.transform, new Vector3(-7.05f, 3.45f,  0.00f), new Vector3(0.038f, 0.052f, 6.8f), mats["Steel"], true, false);
            // Invisible glass boundary collider so avatars can walk right up to the window without falling outside
            GameObject glassColObj = new GameObject("Window_GlassCollider");
            glassColObj.transform.SetParent(westWindow.transform);
            glassColObj.transform.position = new Vector3(-7.08f, 2.5f, 0f);
            BoxCollider glassCol = glassColObj.AddComponent<BoxCollider>();
            glassCol.size = new Vector3(0.08f, 4.4f, 6.8f);
            // Real Sculpted Blender Pleated Linen Floor-to-Ceiling Curtains + Brushed-Brass Curtain Rod & Rings!
            SpawnHero("Hero_PleatedCurtains", "WestWindow_PleatedCurtains", westWindow.transform,
                new Vector3(-6.98f, 0.0f, 0.0f), Quaternion.Euler(0f, -90f, 0f), Vector3.one, mats, true);

            // TRUE 3D Exterior Balcony Terrace right outside the glass (unpack prefab so night bulbs move cleanly into nightAccentGroup!)
            List<Renderer> balconyDeckRends = new List<Renderer>();
            List<int> balconyDeckMatIdx = new List<int>();
            List<Renderer> s6CandleFlames = new List<Renderer>();
            List<int> s6CandleMatIdx = new List<int>();
            List<Renderer> s6FairyRends = new List<Renderer>();
            List<int> s6FairyMatIdx = new List<int>();

            GameObject balconyObj = SpawnExterior("Exterior_Balcony", "Exterior_BalconyTerrace", westWindow.transform,
                new Vector3(-7.12f, 0.0f, 0.0f), Quaternion.identity, Vector3.one, mats, true);
            if (balconyObj != null)
            {
                if (PrefabUtility.IsPartOfPrefabInstance(balconyObj))
                    PrefabUtility.UnpackPrefabInstance(balconyObj, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                foreach (Transform bt in balconyObj.GetComponentsInChildren<Transform>(true))
                {
                    if (bt.name.Contains("Balcony_StringBulbs") || bt.name.Contains("TerBulb"))
                    {
                        bt.SetParent(nightAccentGroup.transform, true);
                        break;
                    }
                }
                // Sprint 6 S6.3: Collect Exterior_BalconyTerrace wood deck plank slot for Rainy Night wet-gloss MPB sheen!
                foreach (Renderer br in balconyObj.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] bms = br.sharedMaterials;
                    if (bms == null) continue;
                    for (int mi = 0; mi < bms.Length; mi++)
                    {
                        Material bm = bms[mi];
                        if (bm == null) continue;
                        string bmn = bm.name ?? "";
                        if (bmn.IndexOf("Walnut", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            bmn.IndexOf("Wood", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            GameObjectUtility.SetStaticEditorFlags(br.gameObject, 0);
                            balconyDeckRends.Add(br);
                            balconyDeckMatIdx.Add(mi);
                        }
                    }
                }
            }
            // Sprint 2 Concept #1: Charcoal Slate Square Planters w/ Sculpted Fairy-Lit Japanese Pines & Brushed-Brass Hurricane Deck Lanterns!
            Vector3[] planterPositions = { new Vector3(-8.55f, 0.0f, 2.75f), new Vector3(-8.55f, 0.0f, -2.75f) };
            float[] planterYaws = { 28f, -142f };
            string[] planterNames = { "Balcony_Planter_North", "Balcony_Planter_South" };
            for (int pi = 0; pi < 2; pi++)
            {
                GameObject pGo = SpawnHero("Hero_TerracePlanter", planterNames[pi], westWindow.transform,
                    planterPositions[pi], Quaternion.Euler(0f, planterYaws[pi], 0f), Vector3.one, mats, true);
                if (pGo != null)
                {
                    if (PrefabUtility.IsPartOfPrefabInstance(pGo))
                        PrefabUtility.UnpackPrefabInstance(pGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    foreach (Transform pt in pGo.GetComponentsInChildren<Transform>(true))
                    {
                        if (pt.name.Contains("FairyBulbs"))
                        {
                            pt.name = $"{planterNames[pi]}_FairyBulbs";
                            pt.SetParent(nightAccentGroup.transform, true);
                            GameObjectUtility.SetStaticEditorFlags(pt.gameObject, 0);
                            Renderer fr = pt.GetComponent<Renderer>();
                            if (fr != null) { s6FairyRends.Add(fr); s6FairyMatIdx.Add(0); }
                            break;
                        }
                    }
                }
            }
            Vector3[] lanternPositions = { new Vector3(-8.12f, 0.0f, 1.32f), new Vector3(-8.12f, 0.0f, -1.32f) };
            string[] lanternNames = { "Balcony_Lantern_North", "Balcony_Lantern_South" };
            for (int li = 0; li < 2; li++)
            {
                GameObject lGo = SpawnHero("Hero_HurricaneLantern", lanternNames[li], westWindow.transform,
                    lanternPositions[li], Quaternion.Euler(0f, li == 0 ? 18f : -22f, 0f), Vector3.one, mats, true);
                if (lGo != null)
                {
                    if (PrefabUtility.IsPartOfPrefabInstance(lGo))
                        PrefabUtility.UnpackPrefabInstance(lGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    foreach (Transform lt in lGo.GetComponentsInChildren<Transform>(true))
                    {
                        if (lt.name.Contains("Flame"))
                        {
                            lt.name = $"{lanternNames[li]}_Flame";
                            lt.SetParent(nightAccentGroup.transform, true);
                            GameObjectUtility.SetStaticEditorFlags(lt.gameObject, 0);
                            Renderer lr = lt.GetComponent<Renderer>();
                            if (lr != null) { s6CandleFlames.Add(lr); s6CandleMatIdx.Add(0); }
                            break;
                        }
                    }
                }
            }

            // Real Architectural Window Glass Panels (Clear Fresnel Glass vs Live Animated GrabPass Refractive Rainy Glass!)
            GameObject clearGlassObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            clearGlassObj.name = "Window_ClearGlass";
            clearGlassObj.transform.SetParent(westWindow.transform, false);
            clearGlassObj.transform.position = new Vector3(-7.05f, 2.52f, 0f);
            clearGlassObj.transform.rotation = Quaternion.Euler(0f, -90f, 0f);
            clearGlassObj.transform.localScale = new Vector3(6.80f, 4.18f, 1f);
            Object.DestroyImmediate(clearGlassObj.GetComponent<Collider>());
            clearGlassObj.GetComponent<MeshRenderer>().sharedMaterial = mats["ClearWindowGlass"];
            clearGlassObj.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;

            GameObject rainyGlassObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            rainyGlassObj.name = "Window_RainyGlass";
            rainyGlassObj.transform.SetParent(westWindow.transform, false);
            rainyGlassObj.transform.position = new Vector3(-7.04f, 2.52f, 0f);
            rainyGlassObj.transform.rotation = Quaternion.Euler(0f, -90f, 0f);
            rainyGlassObj.transform.localScale = new Vector3(6.80f, 4.18f, 1f);
            Object.DestroyImmediate(rainyGlassObj.GetComponent<Collider>());
            rainyGlassObj.GetComponent<MeshRenderer>().sharedMaterial = mats["RainyWindowGlass"];
            rainyGlassObj.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            rainyGlassObj.SetActive(false);

            // TRUE 3D 64-Tower Modern Metropolitan City Skyline arcing across the open West 360° Skybox!
            GameObject citySkyline = SpawnExterior("Exterior_CitySkyline3D", "Exterior_CitySkyline3D", westWindow.transform,
                new Vector3(-7.2f, 0.0f, 0.0f), Quaternion.identity, Vector3.one, mats, false);
            if (citySkyline != null)
            {
                if (PrefabUtility.IsPartOfPrefabInstance(citySkyline))
                    PrefabUtility.UnpackPrefabInstance(citySkyline, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                // Disable shadow casting on distant exterior skyline so Sunny Afternoon real directional sun streams freely through window mullions!
                foreach (MeshRenderer mr in citySkyline.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                }
            }
            GameObject cityLightsGroup = citySkyline != null && citySkyline.transform.Find("City_GlowingWindows") != null
                ? citySkyline.transform.Find("City_GlowingWindows").gameObject
                : null;
            // Sprint 2: Spawn 8 subtle slow-pulsing rooftop aviation beacons atop the highest modern skyline peaks (hidden in Sunny via cityLightsGroup!)
            List<Renderer> cityBeaconRenderers = new List<Renderer>();
            if (citySkyline != null && cityLightsGroup != null)
            {
                Transform bldgTf = citySkyline.transform.Find("City_Buildings");
                MeshFilter bldgMf = bldgTf != null ? bldgTf.GetComponent<MeshFilter>() : null;
                if (bldgMf != null && bldgMf.sharedMesh != null)
                {
                    Vector3[] verts = bldgMf.sharedMesh.vertices;
                    List<Vector3> worldPeaks = new List<Vector3>();
                    foreach (Vector3 lv in verts)
                    {
                        Vector3 wv = bldgTf.TransformPoint(lv);
                        if (wv.y >= 16.0f && wv.x < -18.0f) worldPeaks.Add(wv);
                    }
                    worldPeaks.Sort((a, b) => b.y.CompareTo(a.y));
                    List<Vector3> chosenPeaks = new List<Vector3>();
                    foreach (Vector3 p in worldPeaks)
                    {
                        bool farEnough = true;
                        foreach (Vector3 c in chosenPeaks)
                        {
                            float dx = p.x - c.x, dz = p.z - c.z;
                            if (dx * dx + dz * dz < 196.0f) { farEnough = false; break; }
                        }
                        if (farEnough)
                        {
                            chosenPeaks.Add(p);
                            if (chosenPeaks.Count >= 8) break;
                        }
                    }
                    GameObject beaconsRoot = new GameObject("City_RooftopBeacons");
                    beaconsRoot.transform.SetParent(cityLightsGroup.transform, false);
                    for (int bi = 0; bi < chosenPeaks.Count; bi++)
                    {
                        GameObject bDot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                        bDot.name = $"City_Beacon_{bi:00}";
                        bDot.transform.SetParent(beaconsRoot.transform, false);
                        bDot.transform.position = chosenPeaks[bi] + new Vector3(0f, 0.55f, 0f);
                        bDot.transform.localScale = Vector3.one * 0.58f;
                        Object.DestroyImmediate(bDot.GetComponent<Collider>());
                        MeshRenderer bmr = bDot.GetComponent<MeshRenderer>();
                        bmr.sharedMaterial = mats["CityBeaconGlow"];
                        bmr.shadowCastingMode = ShadowCastingMode.Off;
                        bmr.receiveShadows = false;
                        cityBeaconRenderers.Add(bmr);
                    }
                }
                // Sprint 9 S9.1: Pure GPU Living City Traffic Light Trails (2 viaduct ribbons under cityLightsGroup -> OFF in Sunny!)
                SetupCityTrafficTrails(cityLightsGroup.transform);
                // Sprint 14 S14.3: Pure GPU High-Altitude Night Cloud Wisps (1 draw call, VR SPI safe, under cityLightsGroup -> OFF in Sunny!)
                SetupNightCloudWisps(cityLightsGroup.transform);
            }

            // Ultra-Subtle Distant Exterior Rainfall beyond the balcony (Hero effect is the live refractive RainyWindowGlass shader!)
            GameObject rainyFxGroup = new GameObject("Atmosphere_Rainy3DParticles");
            rainyFxGroup.transform.SetParent(lightingRoot.transform);
            rainyFxGroup.transform.position = Vector3.zero;

            GameObject rainEmitterObj = new GameObject("Rain_ExteriorFineStreaks");
            rainEmitterObj.transform.SetParent(rainyFxGroup.transform, false);
            rainEmitterObj.transform.position = new Vector3(-9.8f, 5.8f, 0f);
            rainEmitterObj.transform.rotation = Quaternion.identity;
            ParticleSystem rainPs = rainEmitterObj.AddComponent<ParticleSystem>();
            var main = rainPs.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.15f, 1.65f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.009f, 0.015f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.76f, 0.86f, 0.98f, 0.18f),
                new Color(0.88f, 0.94f, 1.0f, 0.32f));
            main.maxParticles = 140;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = rainPs.emission;
            emission.rateOverTime = 55f;
            var shape = rainPs.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(3.6f, 0.4f, 10.0f);
            var vel = rainPs.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0.08f, 0.20f);
            vel.y = new ParticleSystem.MinMaxCurve(-5.6f, -4.2f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.12f, 0.12f);
            var colLife = rainPs.colorOverLifetime;
            colLife.enabled = true;
            Gradient rainGrad = new Gradient();
            rainGrad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.20f), new GradientAlphaKey(1f, 0.80f), new GradientAlphaKey(0f, 1f) }
            );
            colLife.color = rainGrad;
            var psr = rainEmitterObj.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Stretch;
            psr.cameraVelocityScale = 0f;
            psr.velocityScale = 0.024f;
            psr.lengthScale = 0.55f;
            psr.sharedMaterial = mats["RainDrop"];
            rainyFxGroup.SetActive(false);

            // Fresnel View-Angle-Fading Volumetric Afternoon Sunbeams + Drifting Golden Dust Motes!
            GameObject sunnyBeamsGroup = new GameObject("Atmosphere_SunnyLightShafts");
            sunnyBeamsGroup.transform.SetParent(lightingRoot.transform);
            float[] beamZs = { -1.95f, 0.05f, 2.05f };
            float[] beamYaws = { -8f, 4f, 10f };
            float[] beamWidths = { 2.45f, 2.75f, 2.40f };
            for (int sb = 0; sb < beamZs.Length; sb++)
            {
                GameObject beam = GameObject.CreatePrimitive(PrimitiveType.Quad);
                beam.name = $"SunBeam_Soft_{sb:00}";
                beam.transform.SetParent(sunnyBeamsGroup.transform, false);
                beam.transform.position = new Vector3(-5.05f, 2.22f, beamZs[sb]);
                beam.transform.rotation = Quaternion.Euler(0f, beamYaws[sb], 44f);
                beam.transform.localScale = new Vector3(beamWidths[sb], 5.10f, 1f);
                Object.DestroyImmediate(beam.GetComponent<Collider>());
                beam.GetComponent<MeshRenderer>().sharedMaterial = mats["SunBeam"];
                beam.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            }

            // Sprint 6 S6.1: Ultra-soft diagonal Sunny Afternoon golden window sun-pools on Lounge Rug & Parquet (+3.5mm -> 0 Z-fighting!)
            GameObject sunPoolsGroup = new GameObject("Sunny_FloorSunPools");
            sunPoolsGroup.transform.SetParent(sunnyBeamsGroup.transform, false);
            Material matFloorSunPool = CreateAdditiveTexMat("Mat_Sunny_FloorPool",
                "Assets/_HachimiWorld/Textures/VFX/VFX_SunnyFloorPool.png", new Color(0.95f, 0.78f, 0.48f, 0.16f));
            Vector3[] poolPos =
            {
                new Vector3(-3.65f, 0.0275f, -1.65f),
                new Vector3(-3.45f, 0.0275f,  0.35f),
                new Vector3(-3.55f, 0.0275f,  2.25f)
            };
            Vector3[] poolScale =
            {
                new Vector3(3.40f, 2.15f, 1f),
                new Vector3(3.65f, 2.30f, 1f),
                new Vector3(3.20f, 1.95f, 1f)
            };
            for (int sp = 0; sp < poolPos.Length; sp++)
            {
                GameObject pool = GameObject.CreatePrimitive(PrimitiveType.Quad);
                pool.name = $"Sunny_FloorSunPool_{sp:00}";
                pool.transform.SetParent(sunPoolsGroup.transform, false);
                pool.transform.position = poolPos[sp];
                pool.transform.rotation = Quaternion.Euler(90f, 12f, 0f);
                pool.transform.localScale = poolScale[sp];
                Object.DestroyImmediate(pool.GetComponent<Collider>());
                MeshRenderer pmr = pool.GetComponent<MeshRenderer>();
                pmr.sharedMaterial = matFloorSunPool;
                pmr.shadowCastingMode = ShadowCastingMode.Off;
                pmr.receiveShadows = false;
            }

            // Gentle sunlit floating dust motes drifting inside the lounge sunbeam volume
            GameObject dustObj = new GameObject("Sunny_FloatingDustMotes");
            dustObj.transform.SetParent(sunnyBeamsGroup.transform, false);
            dustObj.transform.position = new Vector3(-4.2f, 1.95f, 0f);
            ParticleSystem dustPs = dustObj.AddComponent<ParticleSystem>();
            var dMain = dustPs.main;
            dMain.loop = true;
            dMain.prewarm = true;
            dMain.startLifetime = new ParticleSystem.MinMaxCurve(4.5f, 8.0f);
            dMain.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.07f);
            dMain.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.058f);
            dMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.90f, 0.65f, 0.52f),
                new Color(1.0f, 0.96f, 0.82f, 0.85f));
            dMain.maxParticles = 140;
            dMain.simulationSpace = ParticleSystemSimulationSpace.World;
            var dEmit = dustPs.emission;
            dEmit.rateOverTime = 26f;
            var dShape = dustPs.shape;
            dShape.shapeType = ParticleSystemShapeType.Box;
            dShape.scale = new Vector3(4.2f, 2.8f, 5.8f);
            var dCol = dustPs.colorOverLifetime;
            dCol.enabled = true;
            Gradient dustGrad = new Gradient();
            dustGrad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.28f), new GradientAlphaKey(1f, 0.72f), new GradientAlphaKey(0f, 1f) }
            );
            dCol.color = dustGrad;
            var dRend = dustObj.GetComponent<ParticleSystemRenderer>();
            dRend.renderMode = ParticleSystemRenderMode.Billboard;
            dRend.sharedMaterial = mats["DustMote"];
            sunnyBeamsGroup.SetActive(false);

            // Acoustic Wood Slat Feature Walls behind North Vinyl Wall & East Back Bar (slats face into room!)
            for (int i = 0; i < 3; i++)
            {
                SpawnHero("Hero_AcousticSlatPanel", $"AcousticPanel_North_{i:00}", archRoot.transform,
                    new Vector3(-4.5f + i * 2.02f, 0.96f, 4.94f), Quaternion.Euler(0f, 180f, 0f), Vector3.one, mats, true);
            }
            for (int i = 0; i < 2; i++)
            {
                SpawnHero("Hero_AcousticSlatPanel", $"AcousticPanel_EastBar_{i:00}", archRoot.transform,
                    new Vector3(6.94f, 0.96f, 1.3f + i * 2.02f), Quaternion.Euler(0f, -90f, 0f), Vector3.one, mats, true);
            }

            // =========================================================================
            // 4. NORTH WALL: TOP 20 INTERACTIVE VINYL GALLERY + LP CRATE BENCH + TRACK LIGHTS
            // =========================================================================
            // Mid-century walnut LP crate browsing bench filled with real illustrated album sleeves below the wall!
            GameObject crateBenchObj = SpawnHero("Hero_VinylCrateBench", "VinylWall_CrateBench", vinylRoot.transform,
                new Vector3(-2.50f, 0.0f, 4.55f), Quaternion.Euler(0f, 180f, 0f), Vector3.one * 1.05f, mats, true);
            AddTightLocalBoxCollider(crateBenchObj, 0.02f);
            // Illustrated LP front display covers resting cleanly in front of each non-overlapping crate column (ZERO intersection!)
            float[] crateColWorldX = { -4.225f, -3.775f, -3.225f, -2.775f, -2.225f, -1.775f, -1.225f, -0.775f };
            for (int cb = 0; cb < crateColWorldX.Length; cb++)
            {
                GameObject lpCard = GameObject.CreatePrimitive(PrimitiveType.Quad);
                lpCard.name = $"CrateBench_ArtSleeve_{cb:00}";
                lpCard.transform.SetParent(vinylRoot.transform, false);
                // Sits cleanly 3.5cm in front of the foremost inner LP stack (sy=-0.105 -> world Z ~4.44) at Z=4.385!
                lpCard.transform.position = new Vector3(crateColWorldX[cb], 0.56f, 4.385f);
                lpCard.transform.rotation = Quaternion.Euler(-11f, 0f, 0f);
                lpCard.transform.localScale = new Vector3(0.32f, 0.32f, 1f);
                Object.DestroyImmediate(lpCard.GetComponent<Collider>());
                lpCard.GetComponent<MeshRenderer>().sharedMaterial = CreatePbrMat($"Mat_CrateArt_{cb:00}",
                    $"Assets/_HachimiWorld/Textures/MockCovers/MockCover_{(cb * 2 + 1) % 20:00}.png", null, null, "#FFFFFF", 0.0f, 0.30f, Vector2.one);
                GameObjectUtility.SetStaticEditorFlags(lpCard, RoomStaticFlags);
            }
            // (CrateBench collider is now tightly auto-fitted on VinylWall_CrateBench via AddTightLocalBoxCollider!)

            // Overhead ceiling-anchored brushed-brass gallery track spotlights (canopies flush at Ceiling_Main Y=5.50m, uniform scale 1!)
            SpawnHero("Hero_TrackSpotlight", "VinylWall_TrackLights", decorRoot.transform,
                new Vector3(-2.50f, 5.50f, 3.68f), Quaternion.Euler(0f, 180f, 0f), Vector3.one, mats, true);

            // Wooden gallery ledges for 4 rows (5.36m width -> cleanly clear of HiFiSpeaker_NorthLeft!)
            for (int row = 0; row < 4; row++)
            {
                float ly = 3.30f - row * 0.76f;
                CreatePbBox($"VinylLedge_Row_{row:00}", vinylRoot.transform, new Vector3(-2.5f, ly, 4.78f), new Vector3(5.36f, 0.045f, 0.20f), mats["Walnut"], true);
            }
            // Refined Boutique Tokyo Record-Shop Gallery Header Banner (split Left title / Right understated sync telemetry!)
            CreatePbBox("VinylWall_HeaderPanel", vinylRoot.transform, new Vector3(-2.50f, 4.32f, 4.865f), new Vector3(5.58f, 0.56f, 0.024f), mats["DarkWood"], true, false);
            CreatePbBox("VinylWall_HeaderBrassRule", vinylRoot.transform, new Vector3(-2.50f, 4.032f, 4.855f), new Vector3(5.58f, 0.016f, 0.030f), mats["Brass"], true, false);
            CreateEditorialText("Sign_VinylWallEyebrow", vinylRoot.transform, new Vector3(-3.82f, 4.48f, 4.835f), Vector3.zero,
                "HACHIMI VINYL GALLERY   ·   WEEKLY CHART", 2.75f, 0.12f, HexColor("#D9B26F"), Color.clear,
                TextAnchor.MiddleLeft, 18, 22, FontStyle.Normal, 380f);
            Text vinylWallHeaderText = CreateEditorialText("Sign_VinylWallHeader", vinylRoot.transform, new Vector3(-3.82f, 4.24f, 4.835f), Vector3.zero,
                "基米热榜黑胶墙   <color=#FF8A3D>本周热榜 TOP 20</color>", 2.75f, 0.24f, HexColor("#FAF5EC"), Color.clear,
                TextAnchor.MiddleLeft, 24, 42, FontStyle.Bold, 380f);
            Text chartStatusText = CreateEditorialText("Sign_VinylWallStatus", vinylRoot.transform, new Vector3(-1.14f, 4.45f, 4.835f), Vector3.zero,
                "正在同步本周热榜...", 2.42f, 0.14f, HexColor("#C3D4B0"), Color.clear,
                TextAnchor.MiddleRight, 18, 25, FontStyle.Normal, 380f);
            CreateEditorialText("Sign_VinylWallHint", vinylRoot.transform, new Vector3(-1.14f, 4.21f, 4.835f), Vector3.zero,
                "点击封面下方播放键点播，或拿起黑胶放置于吧台唱机", 2.42f, 0.14f, HexColor("#C4B9A8"), Color.clear,
                TextAnchor.MiddleRight, 18, 25, FontStyle.Normal, 380f);

            // 20 Grabbable Hero_VinylRecord Pickups with live shelf nameplates, ▶ quick-play, in-hand pickup cards & S15.1 active-slot LED halos!
            var vinylItems = new List<VinylRecordItem>();
            var vinylSlotHalos = new Renderer[20];
            int slot = 0;
            for (int row = 0; row < 4; row++)
            {
                for (int col = 0; col < 5; col++)
                {
                    float vx = -4.6f + col * 1.05f;
                    float vy = 3.325f - row * 0.76f;
                    float ly = 3.30f - row * 0.76f;
                    bool isTop3 = slot < 3;

                    // Sprint 15 S15.1: Slim GPU-instanced LED rim bar (+6mm proud of VinylLedge_Row front face 4.68 -> 4.674, non-static for MPB!)
                    GameObject haloBar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    haloBar.name = $"VinylSlotHalo_{slot:00}";
                    haloBar.transform.SetParent(vinylRoot.transform, false);
                    haloBar.transform.position = new Vector3(vx, ly, 4.674f);
                    haloBar.transform.localScale = new Vector3(0.58f, 0.015f, 0.012f);
                    Object.DestroyImmediate(haloBar.GetComponent<Collider>());
                    GameObjectUtility.SetStaticEditorFlags(haloBar, 0);
                    MeshRenderer haloMr = haloBar.GetComponent<MeshRenderer>();
                    haloMr.sharedMaterial = mats["VinylSlotHalo"];
                    haloMr.shadowCastingMode = ShadowCastingMode.Off;
                    haloMr.receiveShadows = false;
                    vinylSlotHalos[slot] = haloMr;

                    // Top 3 brushed-gold accent frame + beveled brass crown rank plaque (bottom sits cleanly ABOVE ledge top 3.323m!)
                    if (isTop3)
                    {
                        CreatePbBox($"Top3Frame_{slot:00}", vinylRoot.transform,
                            new Vector3(vx + 0.04f, vy + 0.265f, 4.85f),
                            new Vector3(0.66f, 0.50f, 0.022f), mats["Brass"], true, false);
                        CreatePbBox($"Top3BadgeFrame_{slot:00}", vinylRoot.transform,
                            new Vector3(vx, vy + 0.590f, 4.835f),
                            new Vector3(0.34f, 0.145f, 0.028f), mats["Brass"], true, false);
                        CreateWorldSign($"Top3Badge_{slot:00}", vinylRoot.transform,
                            new Vector3(vx, vy + 0.590f, 4.812f), Vector3.zero,
                            $"★ NO.{slot + 1}", 0.30f, 0.115f, HexColor("#FFE5A8"), HexColor("#1B1916"));
                    }

                    GameObject vObj = SpawnHero("Hero_VinylRecord", $"VinylRecord_{slot:00}", vinylRoot.transform,
                        new Vector3(vx, vy, 4.78f), Quaternion.Euler(0f, 180f, 0f), Vector3.one * 0.94f, mats, false);

                    // Assign unique mock cover material to Vinyl_CoverFront
                    string coverTexPath = $"Assets/_HachimiWorld/Textures/MockCovers/MockCover_{slot:00}.png";
                    Texture2D coverTex = AssetDatabase.LoadAssetAtPath<Texture2D>(coverTexPath);
                    Material coverMat = CreatePbrMat($"Mat_MockCover_{slot:00}", coverTexPath, null, null, "#FFFFFF", 0.0f, 0.28f, Vector2.one);
                    Transform frontFace = vObj.transform.Find("Vinyl_CoverFront");
                    MeshRenderer coverFrontMr = null;
                    if (frontFace != null)
                    {
                        coverFrontMr = frontFace.GetComponent<MeshRenderer>();
                        if (coverFrontMr != null) coverFrontMr.sharedMaterial = coverMat;
                    }

                    // Physics + VRCPickup + VRCObjectSync + VinylRecordItem
                    BoxCollider bc = vObj.AddComponent<BoxCollider>();
                    bc.center = new Vector3(0.04f, 0.24f, 0f);
                    bc.size = new Vector3(0.62f, 0.48f, 0.06f);
                    Rigidbody rb = vObj.AddComponent<Rigidbody>();
                    rb.useGravity = false;
                    rb.isKinematic = true;
                    VRCPickup pickup = vObj.AddComponent<VRCPickup>();
                    pickup.AutoHold = VRC_Pickup.AutoHoldMode.AutoDetect;
                    vObj.AddComponent<VRCObjectSync>();

                    // In-hand floating info card (appears above the vinyl while picked up!)
                    GameObject pickupCardObj = new GameObject($"PickupCard_{slot:00}");
                    pickupCardObj.transform.SetParent(vObj.transform, false);
                    pickupCardObj.transform.localPosition = new Vector3(0.02f, 0.62f, 0.04f);
                    pickupCardObj.transform.localEulerAngles = new Vector3(0f, 180f, 0f);
                    Text pickupCardTxt = CreateWorldSign($"PickupCardText_{slot:00}", pickupCardObj.transform,
                        Vector3.zero, Vector3.zero,
                        $"No.{slot + 1:00}", 0.72f, 0.26f, HexColor("#EBE9E7"), new Color(0.10f, 0.09f, 0.08f, 0.92f));
                    pickupCardTxt.resizeTextMinSize = 10;
                    pickupCardTxt.resizeTextMaxSize = 20;
                    pickupCardObj.SetActive(false);

                    // Crisp LEFT-ALIGNED boutique Shelf Nameplate directly under each vinyl on the walnut ledge!
                    float plateY = vy - 0.115f;
                    Text shelfTitle = CreateEditorialText($"ShelfTitle_{slot:00}", vinylRoot.transform,
                        new Vector3(vx - 0.07f, plateY + 0.044f, 4.675f), Vector3.zero,
                        $"#{slot + 1:00} 加载中...", 0.78f, 0.090f,
                        isTop3 ? HexColor("#FFD08A") : HexColor("#F5EFE6"), new Color(0.10f, 0.09f, 0.08f, 0.94f),
                        TextAnchor.MiddleLeft, 12, 26, FontStyle.Bold, 520f);

                    Text shelfArtist = CreateEditorialText($"ShelfArtist_{slot:00}", vinylRoot.transform,
                        new Vector3(vx - 0.07f, plateY - 0.042f, 4.675f), Vector3.zero,
                        "Hachimi Artist", 0.78f, 0.080f,
                        HexColor("#C8D6B4"), new Color(0.08f, 0.075f, 0.07f, 0.92f),
                        TextAnchor.MiddleLeft, 13, 25, FontStyle.Normal, 520f);

                    VinylRecordItem item = vObj.AddUdonSharpComponent<VinylRecordItem>();
                    var track = MockTracks[slot % MockTracks.Length];
                    SerializedObject soItem = new SerializedObject(item);
                    soItem.FindProperty("slotIndex").intValue = slot;
                    soItem.FindProperty("trackTitle").stringValue = track.title;
                    soItem.FindProperty("artistName").stringValue = track.artist;
                    soItem.FindProperty("originTitle").stringValue = track.origin;
                    soItem.FindProperty("coverTexture").objectReferenceValue = coverTex;
                    soItem.FindProperty("placeholderCoverTexture").objectReferenceValue = coverTex;
                    soItem.FindProperty("coverRenderer").objectReferenceValue = coverFrontMr;
                    soItem.FindProperty("shelfTitleText").objectReferenceValue = shelfTitle;
                    soItem.FindProperty("shelfArtistText").objectReferenceValue = shelfArtist;
                    soItem.FindProperty("pickupInfoCard").objectReferenceValue = pickupCardObj;
                    soItem.FindProperty("pickupCardText").objectReferenceValue = pickupCardTxt;
                    soItem.ApplyModifiedPropertiesWithoutUndo();
                    UdonSharpEditorUtility.CopyProxyToUdon(item);

                    // Mini Satin Orange / Brass ▶ Quick-Play button cleanly clear in front of the walnut ledge lip (zero overlap!)
                    CreateInteractButton($"Btn_QuickPlay_{slot:00}", vinylRoot.transform,
                        new Vector3(vx + 0.40f, plateY - 0.008f, 4.655f), Vector3.zero,
                        new Vector3(0.14f, 0.14f, 0.028f), isTop3 ? mats["BtnOrange"] : mats["Brass"],
                        "▶", item, "QuickPlayThisVinyl");

                    vinylItems.Add(item);
                    slot++;
                }
            }

            // 4-Tower Audiophile Tokyo Hi-Fi Floorstanding Speaker Array (cleanly clear of vinyl ledges & Christmas tree, flush on terrazzo!)
            AddTightLocalBoxCollider(SpawnHero("Hero_HiFiSpeaker", "HiFiSpeaker_NorthLeft", vinylRoot.transform,
                new Vector3(-5.58f, 0f, 4.46f), Quaternion.Euler(0f, 165f, 0f), Vector3.one * 1.12f, mats, true), 0.02f);
            AddTightLocalBoxCollider(SpawnHero("Hero_HiFiSpeaker", "HiFiSpeaker_NorthRight", vinylRoot.transform,
                new Vector3(0.85f, 0f, 4.35f), Quaternion.Euler(0f, 205f, 0f), Vector3.one * 1.12f, mats, true), 0.02f);
            AddTightLocalBoxCollider(SpawnHero("Hero_HiFiSpeaker", "HiFiSpeaker_BarSouth", vinylRoot.transform,
                new Vector3(5.95f, 0.004f, -0.45f), Quaternion.Euler(0f, -55f, 0f), Vector3.one * 1.10f, mats, true), 0.02f);
            AddTightLocalBoxCollider(SpawnHero("Hero_HiFiSpeaker", "HiFiSpeaker_SouthWest", vinylRoot.transform,
                new Vector3(-6.25f, 0.004f, -4.45f), Quaternion.Euler(0f, 42f, 0f), Vector3.one * 1.10f, mats, true), 0.02f);

            // CENTRAL MID-HALL HERO: Vintage Walnut Vinyl Record Browsing Island (tight local-bounds collider!)
            GameObject islandObj = SpawnHero("Hero_VinylBrowsingIsland", "CenterHall_VinylBrowsingIsland", vinylRoot.transform,
                new Vector3(0.35f, 0f, 1.95f), Quaternion.Euler(0f, -14f, 0f), Vector3.one * 1.0f, mats, true);
            AddTightLocalBoxCollider(islandObj, 0.02f);
            // Physically Bolted Walnut & Brushed-Brass "★ STAFF PICKS · 店长私藏黑胶区" Sign Holder anchored via dual brass posts onto Island_DivCenter (Y=0.896m)!
            GameObject staffSignHolder = new GameObject("Island_StaffPicksSignHolder");
            staffSignHolder.transform.SetParent(islandObj.transform, false);
            staffSignHolder.transform.localPosition = new Vector3(0f, 0.896f, 0f);
            staffSignHolder.transform.localRotation = Quaternion.identity;
            CreatePbBox("StaffSign_BasePlateL", staffSignHolder.transform, new Vector3(-0.32f, 0.006f, 0f), new Vector3(0.055f, 0.012f, 0.036f), mats["Brass"], true, false);
            CreatePbBox("StaffSign_BasePlateR", staffSignHolder.transform, new Vector3( 0.32f, 0.006f, 0f), new Vector3(0.055f, 0.012f, 0.036f), mats["Brass"], true, false);
            CreatePbBox("StaffSign_PostL",      staffSignHolder.transform, new Vector3(-0.32f, 0.052f, 0f), new Vector3(0.018f, 0.080f, 0.018f), mats["Brass"], true, false);
            CreatePbBox("StaffSign_PostR",      staffSignHolder.transform, new Vector3( 0.32f, 0.052f, 0f), new Vector3(0.018f, 0.080f, 0.018f), mats["Brass"], true, false);
            CreatePbBox("StaffSign_BrassTrimBot", staffSignHolder.transform, new Vector3(0f, 0.097f, 0f), new Vector3(0.97f, 0.010f, 0.032f), mats["Brass"], true, false);
            CreatePbBox("StaffSign_WalnutFrame", staffSignHolder.transform, new Vector3(0f, 0.185f, 0f), new Vector3(0.96f, 0.166f, 0.028f), mats["DarkWood"], true, false);
            CreatePbBox("StaffSign_BrassTrimTop", staffSignHolder.transform, new Vector3(0f, 0.273f, 0f), new Vector3(0.97f, 0.010f, 0.032f), mats["Brass"], true, false);
            // Front & back crisp readable labels flush on the walnut plaque faces (0 deg weird pitch/roll!)
            CreateWorldSign("Island_StaffPicksSign", staffSignHolder.transform,
                new Vector3(0f, 0.185f, -0.018f), Vector3.zero,
                "★ STAFF PICKS · 店长私藏黑胶区", 0.90f, 0.135f, HexColor("#FFE5A8"), HexColor("#1B1916"));
            CreateWorldSign("Island_StaffPicksSign_Back", staffSignHolder.transform,
                new Vector3(0f, 0.185f, 0.018f), new Vector3(0f, 180f, 0f),
                "★ STAFF PICKS · 店长私藏黑胶区", 0.90f, 0.135f, HexColor("#FFE5A8"), HexColor("#1B1916"));
            float[] islandBinX = { -0.57f, -0.19f, 0.19f, 0.57f };
            for (int ic = 0; ic < islandBinX.Length; ic++)
            {
                GameObject islArt = GameObject.CreatePrimitive(PrimitiveType.Quad);
                islArt.name = $"Island_ArtSleeve_{ic:00}";
                islArt.transform.SetParent(islandObj.transform, false);
                // Sits cleanly in front of the foremost inner sleeve (localZ = -0.338) with >=10mm clearance & ZERO slicing!
                islArt.transform.localPosition = new Vector3(islandBinX[ic], 0.85f, -0.338f);
                islArt.transform.localRotation = Quaternion.Euler(-12f, 0f, 0f);
                islArt.transform.localScale = new Vector3(0.295f, 0.295f, 1f);
                Object.DestroyImmediate(islArt.GetComponent<Collider>());
                islArt.GetComponent<MeshRenderer>().sharedMaterial = CreatePbrMat($"Mat_IslandArt_{ic:00}",
                    $"Assets/_HachimiWorld/Textures/MockCovers/MockCover_{(ic * 4 + 2) % 20:00}.png", null, null, "#FFFFFF", 0.0f, 0.30f, Vector2.one);
                GameObjectUtility.SetStaticEditorFlags(islArt, RoomStaticFlags);
            }

            // INTIMATE 2-SEAT CAFÉ BISTRO CORNER in Center-South Hall (Round Wooden Table + 2 Seated Armchairs + Candle & Cake!)
            SpawnCC0Auto("round_wooden_table_01", "Bistro_RoundTable", decorRoot.transform,
                new Vector3(-0.30f, 0f, -2.05f), Quaternion.identity, Vector3.one * 0.68f, true, true);
            SpawnCC0("ArmChair_01", "Bistro_Chair_W", decorRoot.transform,
                new Vector3(-1.18f, 0f, -2.18f), Quaternion.Euler(0f, 82f, 0f), Vector3.one * 0.86f, matArmchair, true);
            CreateVrcSeat("Seat_Bistro_W", decorRoot.transform,
                new Vector3(-1.15f, 0.38f, -2.18f), 82f, new Vector3(-0.95f, 0.05f, -1.35f), new Vector3(0.42f, 0.06f, 0.40f));
            SpawnCC0("ArmChair_01", "Bistro_Chair_E", decorRoot.transform,
                new Vector3(0.58f, 0f, -1.92f), Quaternion.Euler(0f, -98f, 0f), Vector3.one * 0.86f, matArmchair, true);
            CreateVrcSeat("Seat_Bistro_E", decorRoot.transform,
                new Vector3(0.55f, 0.38f, -1.92f), -98f, new Vector3(0.35f, 0.05f, -1.15f), new Vector3(0.42f, 0.06f, 0.40f));
            // Bistro Tabletop Props (Y = 0.685m): 4 balanced café quadrants — Interactive Steaming V60 Pour-Over, Plated Basque Cheesecake w/ Brass Fork, Brass Candles & Latte!
            GameObject bistroCoffee = SpawnHero("Hero_PourOverCoffee", "Bistro_PourOverCoffee", decorRoot.transform,
                new Vector3(-0.50f, 0.685f, -1.78f), Quaternion.Euler(0f, 24f, 0f), Vector3.one * 0.90f, mats, false);
            SetupCoffeeSteam(bistroCoffee, mats);
            GameObject bistroCandles = SpawnCC0Auto("brass_candleholders", "Bistro_TableCandles", decorRoot.transform,
                new Vector3(-0.12f, 0.685f, -2.31f), Quaternion.Euler(0f, 10f, 0f), Vector3.one * 0.36f, false, false);
            CollectEmissiveSlots(bistroCandles, "flame", s6CandleFlames, s6CandleMatIdx);
            SpawnHero("Hero_HoneyCheesecakePlate", "Bistro_CheesecakePlate", decorRoot.transform,
                new Vector3(-0.04f, 0.685f, -1.84f), Quaternion.Euler(0f, -35f, 0f), Vector3.one * 1.05f, mats, true);

            // =========================================================================
            // 5. EAST ZONE: FLUTED WALNUT BAR COUNTER, TURNTABLE, PROTV 3, SOUNDBOARD
            // =========================================================================
            GameObject barCounter = SpawnHero("Hero_BarCounter", "BarCounter_Hero", vinylRoot.transform,
                new Vector3(4.35f, 0f, 2.15f), Quaternion.Euler(0f, 180f, 0f), Vector3.one, mats, true);
            AddTightLocalBoxCollider(barCounter, 0.01f);

            // Architectural Jazz-Bar Brass Footrail + Under-Counter Grazing LED Strip + Local Petite Avatar Step Platform!
            BuildBarPetiteStepPlatform(vinylRoot.transform, mats);
            CreatePbBox("Bar_BrassFootrail", vinylRoot.transform, new Vector3(3.84f, 0.20f, 2.15f), new Vector3(0.042f, 0.042f, 3.68f), mats["Brass"], true, false);
            for (int bf = 0; bf < 4; bf++)
            {
                float bfz = 0.55f + bf * 1.06f;
                CreatePbBox($"Bar_FootBracket_{bf:00}", vinylRoot.transform, new Vector3(3.84f, 0.10f, bfz), new Vector3(0.032f, 0.20f, 0.032f), mats["Brass"], true, false);
            }
            GameObject barLedUnderLip = CreatePbBox("Bar_UnderLipLedStrip", nightAccentGroup.transform, new Vector3(3.92f, 1.015f, 2.15f), new Vector3(0.022f, 0.020f, 3.68f), mats["OrangeGlow"], false, false);
            // #1708 Surprise 1 & 3: Interactive Grabbable Sip-able/Clink-able Drinks + Concert Kingblade Glowsticks!
            // Brushed-walnut & brass Hachimi drink coasters seated flush on bar counter (Y = 1.075m) right beneath both cocktail glasses!
            Vector3[] barCoasterPos = { new Vector3(4.02f, 1.075f, 3.04f), new Vector3(4.02f, 1.075f, 3.26f) };
            for (int bc = 0; bc < barCoasterPos.Length; bc++)
            {
                GameObject cRim = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                cRim.name = $"BarCoaster_BrassRim_{bc:00}";
                cRim.transform.SetParent(decorRoot.transform, false);
                cRim.transform.position = barCoasterPos[bc] + new Vector3(0f, 0.004f, 0f);
                cRim.transform.localScale = new Vector3(0.112f, 0.004f, 0.112f);
                cRim.GetComponent<MeshRenderer>().sharedMaterial = mats["Brass"];
                Object.DestroyImmediate(cRim.GetComponent<Collider>());
                GameObjectUtility.SetStaticEditorFlags(cRim, RoomStaticFlags);

                GameObject cCore = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                cCore.name = $"BarCoaster_WalnutCore_{bc:00}";
                cCore.transform.SetParent(decorRoot.transform, false);
                cCore.transform.position = barCoasterPos[bc] + new Vector3(0f, 0.0055f, 0f);
                cCore.transform.localScale = new Vector3(0.100f, 0.004f, 0.100f);
                cCore.GetComponent<MeshRenderer>().sharedMaterial = mats["Walnut"];
                Object.DestroyImmediate(cCore.GetComponent<Collider>());
                GameObjectUtility.SetStaticEditorFlags(cCore, RoomStaticFlags);
            }
            SetupInteractiveDrink("Hero_DrinkWhiskey", "BarDrink_Whiskey_00", decorRoot.transform,
                new Vector3(4.02f, 1.084f, 3.04f), Quaternion.Euler(0f, 65f, 0f), mats);
            SetupInteractiveDrink("Hero_DrinkWhiskey", "BarDrink_Whiskey_01", decorRoot.transform,
                new Vector3(4.02f, 1.084f, 3.26f), Quaternion.Euler(0f, 110f, 0f), mats);
            // Sprint 17 S17.3: Dark-walnut & brushed-brass latte coaster + sculpted miniature brass espresso spoon dead-flush on Bistro_RoundTable (Y=0.685m)!
            SpawnHero("Hero_BistroCoasterSpoon", "Bistro_LatteCoasterSpoon", decorRoot.transform,
                new Vector3(-0.560f, 0.6850f, -2.180f), Quaternion.Euler(0f, 210f, 0f), Vector3.one, mats, true);
            SetupInteractiveDrink("Hero_DrinkLatte", "BistroDrink_Latte_00", decorRoot.transform,
                new Vector3(-0.56f, 0.6915f, -2.18f), Quaternion.Euler(0f, 28f, 0f), mats);
            // Sprint 11 S11.1: Live Dynamic "NOW SPINNING" 12" Vinyl Sleeve Easel (strictly flat 0° walnut base, -14° leaning 20x20cm live-mirrored album cover!)
            GameObject nsEasel = new GameObject("Bar_NowSpinningEasel");
            nsEasel.transform.SetParent(decorRoot.transform, false);
            nsEasel.transform.position = new Vector3(4.010f, 1.075f, 2.770f);
            nsEasel.transform.rotation = Quaternion.identity;
            CreatePbBox("Easel_WalnutBase", nsEasel.transform, new Vector3(0f, 0.010f, 0f), new Vector3(0.072f, 0.020f, 0.210f), mats["Walnut"], true, false);
            CreatePbBox("Easel_BrassFrontLip", nsEasel.transform, new Vector3(-0.032f, 0.024f, 0f), new Vector3(0.010f, 0.016f, 0.212f), mats["Brass"], true, false);
            Text easelBadgeTxt = CreateEditorialText("Easel_NameplateText", nsEasel.transform,
                new Vector3(-0.038f, 0.010f, 0f), new Vector3(0f, 90f, 0f),
                "♪ NOW SPINNING · 正在播放", 0.195f, 0.018f, HexColor("#FFE5AA"), new Color(0.10f, 0.09f, 0.08f, 0.92f),
                TextAnchor.MiddleCenter, 8, 12, FontStyle.Bold, 1000f);
            if (easelBadgeTxt != null) easelBadgeTxt.horizontalOverflow = HorizontalWrapMode.Overflow;

            GameObject easelPivot = new GameObject("Easel_SleevePivot");
            easelPivot.transform.SetParent(nsEasel.transform, false);
            easelPivot.transform.localPosition = new Vector3(0.010f, 0.019f, 0f);
            easelPivot.transform.localRotation = Quaternion.Euler(0f, 0f, -14f);
            CreatePbBox("Easel_SleeveBoard", easelPivot.transform, new Vector3(0f, 0.103f, 0f), new Vector3(0.012f, 0.206f, 0.206f), mats["DarkWood"], true, false);
            CreatePbBox("Easel_BrassBackTrim", easelPivot.transform, new Vector3(0.005f, 0.103f, 0f), new Vector3(0.004f, 0.210f, 0.210f), mats["Brass"], true, false);

            Material matEaselCover = CreatePbrMat("Mat_NowPlayingEaselCover",
                "Assets/_HachimiWorld/Textures/MockCovers/MockCover_01.png", null, null, "#FFFFFF", 0.0f, 0.36f, Vector2.one);
            GameObject easelCoverQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            easelCoverQuad.name = "NowSpinningEasel_Cover";
            easelCoverQuad.transform.SetParent(easelPivot.transform, false);
            easelCoverQuad.transform.localPosition = new Vector3(-0.009f, 0.103f, 0f);
            easelCoverQuad.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            easelCoverQuad.transform.localScale = new Vector3(0.194f, 0.194f, 1f);
            Object.DestroyImmediate(easelCoverQuad.GetComponent<Collider>());
            GameObjectUtility.SetStaticEditorFlags(easelCoverQuad, 0);
            MeshRenderer easelCoverRenderer = easelCoverQuad.GetComponent<MeshRenderer>();
            easelCoverRenderer.sharedMaterial = matEaselCover;
            easelCoverRenderer.shadowCastingMode = ShadowCastingMode.Off;
            SetupConcertGlowsticks(decorRoot.transform, new Vector3(4.58f, 1.075f, 2.74f), mats);
            // Sprint 3 S3.4: Flat-base walnut & brass "♪ 打Call" synced reaction button seated cleanly on Bar Counter (clear of drinks & kiosk!)
            SetupBarCallButton(decorRoot.transform, new Vector3(4.04f, 1.075f, 3.46f), mats);

            // Dress the North-East cream wall cleanly (Featured Backlit Walnut LP Ledge + 3 Real Illustrated Album Covers + Vase + Bespoke Brass Sconce!)
            CreatePbBox("NorthEast_FeaturedLedge", decorRoot.transform, new Vector3(4.35f, 2.12f, 4.86f), new Vector3(2.15f, 0.055f, 0.22f), mats["Walnut"], true, false);
            GameObject northEastLedgeLed = CreatePbBox("NorthEast_LedgeLed", nightAccentGroup.transform, new Vector3(4.35f, 2.08f, 4.90f), new Vector3(2.00f, 0.020f, 0.025f), mats["OrangeGlow"], false, false);
            int[] featSlots = { 3, 7, 11 };
            for (int fs = 0; fs < 3; fs++)
            {
                float sx = 3.62f + fs * 0.50f;
                GameObject sleeveRoot = new GameObject($"NorthEast_DisplayLP_{fs:00}");
                sleeveRoot.transform.SetParent(decorRoot.transform, false);
                sleeveRoot.transform.position = new Vector3(sx, 2.34f, 4.94f);
                sleeveRoot.transform.rotation = Quaternion.Euler(-8f, 0f, 0f);
                CreatePbBox("Back", sleeveRoot.transform, Vector3.zero, new Vector3(0.39f, 0.39f, 0.016f), mats["DarkWood"], true, false);
                GameObject faceQ = GameObject.CreatePrimitive(PrimitiveType.Quad);
                faceQ.name = "Cover";
                faceQ.transform.SetParent(sleeveRoot.transform, false);
                faceQ.transform.localPosition = new Vector3(0f, 0f, -0.011f);
                faceQ.transform.localScale = new Vector3(0.38f, 0.38f, 1f);
                Object.DestroyImmediate(faceQ.GetComponent<Collider>());
                faceQ.GetComponent<MeshRenderer>().sharedMaterial = CreatePbrMat($"Mat_NE_FeatCover_{fs:00}",
                    $"Assets/_HachimiWorld/Textures/MockCovers/MockCover_{featSlots[fs]:00}.png", null, null, "#FFFFFF", 0.0f, 0.25f, Vector2.one);
                GameObjectUtility.SetStaticEditorFlags(faceQ, RoomStaticFlags);
            }
            SpawnCC0Auto("ceramic_vase_03", "NorthEast_LedgeVase", decorRoot.transform,
                new Vector3(5.12f, 2.15f, 4.84f), Quaternion.identity, Vector3.one * 0.85f, true, false);
            SpawnHero("Hero_WallSconce", "WallSconce_NorthEast", decorRoot.transform,
                new Vector3(4.35f, 3.05f, 5.00f), Quaternion.Euler(0f, 180f, 0f), Vector3.one, mats, true);

            // 3 Bespoke Watertight Mid-Century Tokyo Jazz-Bar Stools (#1700) seated flush on Terrazzo inlay (Y = 0.004m)!
            for (int i = 0; i < 3; i++)
            {
                float sz = 0.95f + i * 1.15f;
                GameObject stool = SpawnHero("Hero_BarStool", $"BarStool_{i:00}", decorRoot.transform,
                    new Vector3(3.38f, 0.004f, sz), Quaternion.Euler(0f, 90f + (i - 1) * 4f, 0f), Vector3.one, mats, true);
                AddSeatableFurnitureColliders(stool, 0.62f, true);
                // Sprint 7 S7.3: Seat_BarStool_00 exits cleanly North-East of Stairs_WalkableRampCollider (ZERO stair-ramp overlap!)
                Vector3 stoolExit = (i == 0) ? new Vector3(2.96f, 0.05f, 1.48f) : new Vector3(2.68f, 0.05f, sz);
                CreateVrcSeat($"Seat_BarStool_{i:00}", decorRoot.transform,
                    new Vector3(3.38f, 0.734f, sz), 90f, stoolExit, new Vector3(0.28f, 0.06f, 0.28f));
            }

            // Keep the fluted walnut bar front clean & unobstructed behind the bar stools
            // (Hero 3D 「基米天堂」 channel letters shine cleanly on South Entrance Wall + Loft Mezzanine Balcony!)

            // Hero Vintage Turntable on the Bar Counter (Y = 1.075m; Layer 2 Ignore Raycast so drop trigger never blocks pickups/buttons!)
            GameObject turntable = SpawnHero("Hero_Turntable", "Hero_Turntable", vinylRoot.transform,
                new Vector3(4.30f, 1.075f, 2.35f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 1.25f, mats, false);
            turntable.layer = 2;
            // Sprint 3 S3.5: Hinged Smoked-Acrylic Turntable Dust Cover (defaults OPEN 62 deg, front-lip click toggle, clear of drop zone!)
            SetupTurntableDustCover(vinylRoot.transform, new Vector3(4.535f, 1.179f, 2.350f), mats);
            BoxCollider ttTrigger = turntable.AddComponent<BoxCollider>();
            ttTrigger.isTrigger = true;
            ttTrigger.center = new Vector3(0f, 0.22f, 0f);
            ttTrigger.size = new Vector3(0.70f, 0.42f, 0.60f);

            // Official Hachimi World Rotating Vinyl Slipmat on the Turntable Platter + Animated 12-inch Spinning Vinyl LP with Live Cover Center Label (#1724)!
            Transform platterTf = turntable.transform.Find("Turntable_Platter");
            Transform vinylDiscPivotTf = null;
            MeshRenderer vinylDiscLabelMr = null;
            if (platterTf != null)
            {
                // Platter metal top is at platterTf.y + 0.0156m (1.2106m); slipmat cleanly +1.9mm above, LP cleanly +3.0mm above slipmat (ZERO Z-fighting!)
                GameObject slipmat = GameObject.CreatePrimitive(PrimitiveType.Quad);
                slipmat.name = "Turntable_HachimiSlipmat";
                slipmat.transform.position = platterTf.position + new Vector3(0f, 0.0175f, 0f);
                slipmat.transform.rotation = Quaternion.Euler(90f, 180f, 0f);
                slipmat.transform.localScale = new Vector3(0.372f, 0.372f, 1f);
                slipmat.transform.SetParent(platterTf, true);
                Object.DestroyImmediate(slipmat.GetComponent<Collider>());
                slipmat.GetComponent<MeshRenderer>().sharedMaterial = mats["BrandTurntableSlipmat"];

                // Clean upright pivot aligned to world Y-up right on top of the slipmat (0.0205m above platter origin)
                GameObject discPivot = new GameObject("Turntable_SpinningVinylPivot");
                discPivot.transform.position = platterTf.position + new Vector3(0f, 0.0205f, 0f);
                discPivot.transform.rotation = Quaternion.identity;
                discPivot.transform.SetParent(turntable.transform, true);
                discPivot.transform.localScale = Vector3.one;
                vinylDiscPivotTf = discPivot.transform;

                GameObject lpObj = SpawnHero("Hero_SpinningVinylLP", "Turntable_SpinningVinylLP", discPivot.transform,
                    discPivot.transform.position, Quaternion.identity, Vector3.one, mats, false);
                if (lpObj != null)
                {
                    lpObj.transform.localPosition = Vector3.zero;
                    lpObj.transform.localRotation = Quaternion.identity;
                    lpObj.transform.localScale = Vector3.one;
                    Transform lblTf = lpObj.transform.Find("VinylLP_CenterLabel");
                    if (lblTf != null)
                    {
                        vinylDiscLabelMr = lblTf.GetComponent<MeshRenderer>();
                        if (vinylDiscLabelMr != null)
                        {
                            // Dedicated unique material instance so updating cover texture never alters shared CreamSleeve!
                            Material lpLabelMat = CreatePbrMat("Mat_SpinningVinyl_CoverLabel",
                                "Assets/_HachimiWorld/Textures/Brand/Brand_Turntable_Slipmat.png", null, null, "#FFFFFF", 0.0f, 0.34f, Vector2.one);
                            vinylDiscLabelMr.sharedMaterial = lpLabelMat;
                        }
                    }
                }
            }
            AudioSource vinylDropAudioSrc = CreateOneShotAudioSource(turntable, "Assets/_HachimiWorld/Audio/SFX/Sfx_VinylDropNeedle.wav", 0.85f, 9.0f);

            // Editorial Hi-Fi OLED Now Playing Wall Display above Back Bar (unified matte-obsidian surface + strict left-aligned hierarchy!)
            GameObject nowPlayingRoot = new GameObject("NowPlaying_DisplayWall");
            nowPlayingRoot.transform.SetParent(vinylRoot.transform);
            nowPlayingRoot.transform.position = new Vector3(6.82f, 2.38f, 2.15f);
            nowPlayingRoot.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

            Material matOledBack = CreateColorMat("Mat_Editorial_OledBack", "#141311", 0.05f, 0.25f);
            CreatePbBox("NowPlaying_Frame", nowPlayingRoot.transform, new Vector3(0f, 0f, 0.04f), new Vector3(3.32f, 1.54f, 0.08f), mats["DarkWood"], true, false);
            CreatePbBox("NowPlaying_OledBack", nowPlayingRoot.transform, new Vector3(0f, 0.14f, -0.006f), new Vector3(3.16f, 1.14f, 0.010f), matOledBack, true, false);
            CreatePbBox("NowPlaying_CoverBrassRim", nowPlayingRoot.transform, new Vector3(-1.00f, 0.15f, -0.015f), new Vector3(1.08f, 1.08f, 0.006f), mats["Brass"], true, false);

            GameObject npCoverQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            npCoverQuad.name = "NowPlaying_CoverQuad";
            npCoverQuad.transform.SetParent(nowPlayingRoot.transform, false);
            npCoverQuad.transform.localPosition = new Vector3(-1.00f, 0.15f, -0.022f);
            npCoverQuad.transform.localScale = new Vector3(1.04f, 1.04f, 1f);
            Object.DestroyImmediate(npCoverQuad.GetComponent<Collider>());
            MeshRenderer npCoverRenderer = npCoverQuad.GetComponent<MeshRenderer>();
            npCoverRenderer.sharedMaterial = mats["NowPlayingCover"];

            // 4-Tier Editorial Left-Aligned Typography (Eyebrow -> Hero Title -> Artist/Origin/ID -> Hairline Progress -> Split Left/Right Telemetry!)
            Text npEyebrowText = CreateEditorialText("NowPlaying_Eyebrow", nowPlayingRoot.transform,
                new Vector3(0.58f, 0.56f, -0.020f), Vector3.zero,
                "▶  NOW PLAYING   ·   随机轮播   ·   NO.01", 1.88f, 0.13f, HexColor("#D9B26F"), Color.clear,
                TextAnchor.MiddleLeft, 16, 24, FontStyle.Normal, 380f);
            Text npTitleText = CreateEditorialText("NowPlaying_Title", nowPlayingRoot.transform,
                new Vector3(0.58f, 0.32f, -0.020f), Vector3.zero,
                "基米深夜黑胶 Nocturne", 1.88f, 0.28f, HexColor("#FAF5EC"), Color.clear,
                TextAnchor.MiddleLeft, 24, 52, FontStyle.Bold, 380f);
            Text npSubText = CreateEditorialText("NowPlaying_Sub", nowPlayingRoot.transform,
                new Vector3(0.58f, 0.05f, -0.020f), Vector3.zero,
                "<color=#F4EDE2>Hachimi Artist</color>   <color=#787066>/</color>   原曲: 深夜黑胶", 1.88f, 0.18f, HexColor("#B9B0A4"), Color.clear,
                TextAnchor.MiddleLeft, 16, 27, FontStyle.Normal, 380f);
            Text npTransitionStripText = CreateNowPlayingTransitionStrip(nowPlayingRoot.transform, out GameObject npTransitionStripRoot);
            Image npProgressFill = CreateProgressBar("NowPlaying_ProgressBar", nowPlayingRoot.transform,
                new Vector3(0.58f, -0.14f, -0.020f), 1.88f, 0.024f, HexColor("#433D36"), HexColor("#FF7022"));
            Text npStatusText = CreateEditorialText("NowPlaying_Status", nowPlayingRoot.transform,
                new Vector3(0.11f, -0.29f, -0.020f), Vector3.zero,
                "等待播放", 0.94f, 0.14f, HexColor("#A7B894"), Color.clear,
                TextAnchor.MiddleLeft, 14, 22, FontStyle.Normal, 380f);
            Text npTelemetryRight = CreateEditorialText("NowPlaying_TelemetryRight", nowPlayingRoot.transform,
                new Vector3(1.05f, -0.29f, -0.020f), Vector3.zero,
                "00:00 / 00:00 <color=#6E665C>|</color> VOL 30%", 0.94f, 0.14f, HexColor("#E2D9CB"), Color.clear,
                TextAnchor.MiddleRight, 14, 22, FontStyle.Normal, 380f);
            CreateEditorialText("NowPlaying_BrandAttribution", nowPlayingRoot.transform,
                new Vector3(0.58f, -0.395f, -0.020f), Vector3.zero,
                "曲库同步自 hachimi.world  ·  开源哈基米音乐社区  ·  提供桌面与手机客户端", 1.88f, 0.068f, HexColor("#CFAF7E"), Color.clear,
                TextAnchor.MiddleLeft, 12, 19, FontStyle.Normal, 380f);

            // Sprint 4: Boutique 20-Band McIntosh/Pioneer VFD Segmented LED Spectrum Analyzer + 20 Falling Peak-Hold Caps!
            SpawnHero("Hero_HiFiSpectrumBezel", "NowPlaying_SpectrumBezel", nowPlayingRoot.transform,
                new Vector3(0f, -0.58f, -0.015f), Quaternion.identity, Vector3.one, mats, true);
            GameObject specHolder = new GameObject("NowPlaying_HiFiSpectrum");
            specHolder.transform.SetParent(nowPlayingRoot.transform, false);
            Transform[] specBars = new Transform[20];
            Renderer[] specBarRenderers = new Renderer[20];
            Transform[] specPeakCaps = new Transform[20];

            string vfdMatPath = $"{MatDir}/Mat_HiFiSpec_VfdBar.mat";
            Material specVfdMat = AssetDatabase.LoadAssetAtPath<Material>(vfdMatPath);
            Shader vfdShader = Shader.Find("HachimiWorld/VfdSpectrumBar") ?? Shader.Find("Unlit/Color");
            if (specVfdMat == null) { specVfdMat = new Material(vfdShader); AssetDatabase.CreateAsset(specVfdMat, vfdMatPath); }
            else specVfdMat.shader = vfdShader;
            specVfdMat.enableInstancing = true;
            specVfdMat.SetFloat("_Level", 0.10f);
            specVfdMat.SetFloat("_Segments", 12.0f);
            specVfdMat.SetFloat("_GapRatio", 0.24f);
            specVfdMat.SetColor("_LowColor", HexColor("#FFB84D"));
            specVfdMat.SetColor("_MidColor", HexColor("#FF7022"));
            specVfdMat.SetColor("_HighColor", HexColor("#FF3B1F"));
            specVfdMat.SetColor("_UnlitColor", new Color(0.11f, 0.088f, 0.070f, 1.0f));
            specVfdMat.SetColor("_BezelColor", new Color(0.032f, 0.028f, 0.024f, 1.0f));
            specVfdMat.SetFloat("_EmissionGain", 2.15f);
            EditorUtility.SetDirty(specVfdMat);

            Material specPeakMat = CreateColorMat("Mat_HiFiSpec_PeakCap", "#FFE2A6", 0.0f, 0.20f, "#FFD17A", 2.65f);
            specPeakMat.enableInstancing = true;
            EditorUtility.SetDirty(specPeakMat);
            float vfdFullH = 0.176f;
            float vfdBaseY = -0.668f;
            for (int sb = 0; sb < 20; sb++)
            {
                float bx = -1.425f + sb * 0.15f;
                GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bar.name = $"SpecBar_{sb:00}";
                bar.transform.SetParent(specHolder.transform, false);
                bar.transform.localPosition = new Vector3(bx, vfdBaseY + vfdFullH * 0.5f, -0.026f);
                bar.transform.localScale = new Vector3(0.096f, vfdFullH, 0.012f);
                Object.DestroyImmediate(bar.GetComponent<Collider>());
                MeshRenderer barMr = bar.GetComponent<MeshRenderer>();
                barMr.sharedMaterial = specVfdMat;
                barMr.shadowCastingMode = ShadowCastingMode.Off;
                barMr.receiveShadows = false;
                specBars[sb] = bar.transform;
                specBarRenderers[sb] = barMr;

                // Crisp 3D champagne-gold falling peak-hold cap proud 1mm in front of VFD bar (ZERO Z-fighting!)
                GameObject cap = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cap.name = $"SpecPeak_{sb:00}";
                cap.transform.SetParent(specHolder.transform, false);
                cap.transform.localPosition = new Vector3(bx, vfdBaseY + 0.018f, -0.037f);
                cap.transform.localScale = new Vector3(0.096f, 0.010f, 0.008f);
                Object.DestroyImmediate(cap.GetComponent<Collider>());
                MeshRenderer capMr = cap.GetComponent<MeshRenderer>();
                capMr.sharedMaterial = specPeakMat;
                capMr.shadowCastingMode = ShadowCastingMode.Off;
                capMr.receiveShadows = false;
                specPeakCaps[sb] = cap.transform;
            }
            HiFiSpectrumVisualizer specVis = specHolder.AddUdonSharpComponent<HiFiSpectrumVisualizer>();

            // #1708 Surprise 6: Delicate floating warm-gold music sparkles rising gently above the spinning turntable!
            ParticleSystem ttMotes = CreateTurntableMusicMotes(turntable.transform);

            // Wire TurntableController UdonSharpBehaviour
            TurntableController ttCtrl = turntable.AddUdonSharpComponent<TurntableController>();
            SerializedObject soTt = new SerializedObject(ttCtrl);
            soTt.FindProperty("platterTransform").objectReferenceValue = turntable.transform.Find("Turntable_Platter");
            soTt.FindProperty("tonearmTransform").objectReferenceValue = turntable.transform.Find("Turntable_Tonearm");
            soTt.FindProperty("vinylDiscPivot").objectReferenceValue = vinylDiscPivotTf;
            soTt.FindProperty("vinylDiscLabelRenderer").objectReferenceValue = vinylDiscLabelMr;
            soTt.FindProperty("vinylDropAudio").objectReferenceValue = vinylDropAudioSrc;
            soTt.FindProperty("playingMusicMotes").objectReferenceValue = ttMotes;
            soTt.FindProperty("nowPlayingCoverRenderer").objectReferenceValue = npCoverRenderer;
            soTt.FindProperty("nowPlayingEaselCoverRenderer").objectReferenceValue = easelCoverRenderer;
            SerializedProperty haloArrProp = soTt.FindProperty("vinylSlotHaloRenderers");
            haloArrProp.arraySize = vinylSlotHalos.Length;
            for (int hi = 0; hi < vinylSlotHalos.Length; hi++)
            {
                haloArrProp.GetArrayElementAtIndex(hi).objectReferenceValue = vinylSlotHalos[hi];
            }
            soTt.FindProperty("placeholderCoverTexture").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/Brand/Brand_Turntable_Slipmat.png");
            soTt.FindProperty("nowPlayingEyebrowText").objectReferenceValue = npEyebrowText;
            soTt.FindProperty("nowPlayingTitleText").objectReferenceValue = npTitleText;
            soTt.FindProperty("nowPlayingSubText").objectReferenceValue = npSubText;
            SerializedProperty catalogProp = soTt.FindProperty("vinylCatalog");
            catalogProp.arraySize = vinylItems.Count;
            for (int i = 0; i < vinylItems.Count; i++)
            {
                catalogProp.GetArrayElementAtIndex(i).objectReferenceValue = vinylItems[i];
            }
            soTt.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ttCtrl);

            // Wire TurntableController -> PlayerBridge & link each VinylRecordItem -> TurntableController for QuickPlay!
            foreach (VinylRecordItem vi in vinylItems)
            {
                SerializedObject soVi = new SerializedObject(vi);
                soVi.FindProperty("turntableController").objectReferenceValue = ttCtrl;
                soVi.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(vi);
            }
            // Wire HiFiSpectrumVisualizer -> VFD renderers, 20 peak-hold caps & TurntableController
            SerializedObject soSpec = new SerializedObject(specVis);
            SerializedProperty barsProp = soSpec.FindProperty("bars");
            SerializedProperty barRendsProp = soSpec.FindProperty("barRenderers");
            SerializedProperty peakCapsProp = soSpec.FindProperty("peakCaps");
            barsProp.arraySize = specBars.Length;
            barRendsProp.arraySize = specBarRenderers.Length;
            peakCapsProp.arraySize = specPeakCaps.Length;
            for (int sb = 0; sb < specBars.Length; sb++)
            {
                barsProp.GetArrayElementAtIndex(sb).objectReferenceValue = specBars[sb];
                barRendsProp.GetArrayElementAtIndex(sb).objectReferenceValue = specBarRenderers[sb];
                peakCapsProp.GetArrayElementAtIndex(sb).objectReferenceValue = specPeakCaps[sb];
            }
            soSpec.FindProperty("baseLocalY").floatValue = vfdBaseY;
            soSpec.FindProperty("maxHeight").floatValue = vfdFullH;
            soSpec.FindProperty("turntableController").objectReferenceValue = ttCtrl;
            soSpec.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(specVis);

            // Unified Flat-Base Walnut + Charcoal + Brushed-Brass 2x5 Hi-Fi Control Console housing ALL 10 buttons including ↻ 重试!
            // Strictly grounded at Y=1.075 (minY=0.000), 10cm clear of Turntable (Z=2.05) and 13cm clear of Soundboard (Z=0.96)!
            SpawnHero("Hero_BarControlDeck", "BarCounter_HiFiControlDeck", vinylRoot.transform,
                new Vector3(4.31f, 1.075f, 1.52f), Quaternion.Euler(0f, -90f, 0f), Vector3.one, mats, true);

            // Front row of unified 2x5 Bar Console (X = 4.205, uniform keycap height 0.018m seated on Z=0.0355 brass wells -> center Y = 1.1195m!):
            // Columns N->S along Z: { 1.84, 1.68, 1.52, 1.36, 1.20 }
            CreateTopInteractButton("Btn_Turntable_PlayPause", vinylRoot.transform,
                new Vector3(4.205f, 1.1195f, 1.84f), new Vector3(0f, -90f, 0f),
                new Vector3(0.132f, 0.018f, 0.168f), mats["BtnOrange"], "▶ / II", ttCtrl, "TogglePlayPause");
            CreateTopInteractButton("Btn_Turntable_Prev", vinylRoot.transform,
                new Vector3(4.205f, 1.1195f, 1.68f), new Vector3(0f, -90f, 0f),
                new Vector3(0.132f, 0.018f, 0.168f), mats["Steel"], "⏮ 上一首", ttCtrl, "PrevTrack");
            CreateTopInteractButton("Btn_Turntable_Next", vinylRoot.transform,
                new Vector3(4.205f, 1.1195f, 1.52f), new Vector3(0f, -90f, 0f),
                new Vector3(0.132f, 0.018f, 0.168f), mats["Steel"], "⏭ 下一首", ttCtrl, "NextTrack");
            Text randomModeLabel = CreateTopInteractButton("Btn_Turntable_RandomMode", vinylRoot.transform,
                new Vector3(4.205f, 1.1195f, 1.36f), new Vector3(0f, -90f, 0f),
                new Vector3(0.132f, 0.018f, 0.168f), mats["Brass"], "随机轮播", ttCtrl, "ToggleRandomMode");
            SerializedObject soTtRnd = new SerializedObject(ttCtrl);
            soTtRnd.FindProperty("randomModeButtonLabel").objectReferenceValue = randomModeLabel;
            soTtRnd.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ttCtrl);

            // Hero VR 古基语 3x3 Soundboard Launchpad with STRICTLY FLAT HORIZONTAL base (minY=1.075, integrated rear header, 13cm clear of console!)
            GameObject sbObj = SpawnHero("Hero_SoundboardPad", "Hero_SoundboardPad", vinylRoot.transform,
                new Vector3(4.30f, 1.075f, 0.72f), Quaternion.Euler(0f, -90f, 0f), Vector3.one, mats, false);
            SetupSoundboardPad(sbObj, vinylRoot.transform, mats);

            // Grabbable Interactive Hachimi Meme Props + Official 3D Hachimi Desk Trophy on Bar Counter (#1699 C)!
            GameObject trophyProp = SpawnPickupHero("Prop_OfficialHachimiTrophy", "Pickup_OfficialHachimiTrophy", decorRoot.transform,
                new Vector3(4.25f, 1.075f, 2.94f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 1.08f, mats, new Vector3(0.22f, 0.30f, 0.22f));
            AttachInteractiveProp(trophyProp, "Assets/_HachimiWorld/Audio/Soundboard/Pad_08_WarmApplause.wav", 1.2f, 0.14f);
            GameObject honeyProp = SpawnPickupHero("Prop_HoneyJar", "Pickup_HoneyJar", decorRoot.transform,
                new Vector3(4.44f, 1.075f, 3.22f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 1.12f, mats, new Vector3(0.22f, 0.28f, 0.22f));
            AttachInteractiveProp(honeyProp, "Assets/_HachimiWorld/Audio/Soundboard/Pad_00_HachimiChord.wav", 1.2f, 0.15f);
            GameObject barMamboLamp = SpawnPickupHero("Prop_MamboPatLamp", "Pickup_MamboPatLamp", decorRoot.transform,
                new Vector3(4.38f, 1.075f, 3.52f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 1.10f, mats, new Vector3(0.26f, 0.30f, 0.26f));
            AttachMamboPatLamp(barMamboLamp);
            // #1725 Christmas Edition: Cozy crimson velvet Santa Hat perched jauntily on Bar Mambo (raised clear of Mambo_Ear_R!)
            GameObject barMamboHat = SpawnHero("Hero_SantaHat", "BarMambo_SantaHat", barMamboLamp.transform,
                barMamboLamp.transform.position + new Vector3(0f, 0.235f, 0f), Quaternion.Euler(4f, -72f, -10f), Vector3.one * 0.78f, mats, false);
            if (barMamboHat != null)
            {
                barMamboHat.transform.localPosition = new Vector3(0f, 0.214f, 0f);
                barMamboHat.transform.localRotation = Quaternion.Euler(4f, 18f, -10f);
                barMamboHat.transform.localScale = Vector3.one * 0.76f;
            }

            // Back-bar floating walnut shelf shortened cleanly to Z=[0.44, 3.60] -> 18.1cm crisp gap before EastNorth_DisplayShelf (Z=3.781)!
            CreatePbBox("BackBar_Shelf_Lower", decorRoot.transform, new Vector3(6.65f, 1.15f, 2.02f), new Vector3(0.45f, 0.06f, 3.16f), mats["Walnut"], true);
            GameObject backBarShelfLed = CreatePbBox("BackBar_Shelf_LedStrip", nightAccentGroup.transform, new Vector3(6.72f, 1.11f, 2.02f), new Vector3(0.03f, 0.025f, 3.04f), mats["OrangeGlow"], false, false);
            SpawnCC0Auto("wine_bottles_01", "BackBar_WineBottles_L", decorRoot.transform,
                new Vector3(6.64f, 1.18f, 0.78f), Quaternion.Euler(0f, 90f, 0f), Vector3.one * 0.90f, true, false);
            SpawnCC0Auto("wine_bottles_01", "BackBar_WineBottles_R", decorRoot.transform,
                new Vector3(6.64f, 1.18f, 3.18f), Quaternion.Euler(0f, 90f, 0f), Vector3.one * 0.95f, true, false);
            // #1729 Hero Back-Bar Vintage Stereo Tube Hi-Fi Amplifier with Live Swinging Twin Analog VU Needles!
            SetupBackBarHiFiTubeAmp(decorRoot.transform, new Vector3(6.60f, 1.18f, 2.15f), specVis, ttCtrl, mats);
            GameObject backBarCandles = SpawnCC0Auto("brass_candleholders", "BackBar_Candles", decorRoot.transform,
                new Vector3(6.62f, 1.18f, 1.70f), Quaternion.Euler(0f, 90f, 0f), Vector3.one * 0.44f, false, false);
            CollectEmissiveSlots(backBarCandles, "flame", s6CandleFlames, s6CandleMatIdx);
            // Audiophile Symmetry on Back-Bar: 7" NAB Studio Tape Reel (South, cleanly clear of WineBottles_L & BackBar_Candles!)
            SpawnHero("Hero_ReelToReelSpool", "BackBar_StudioTapeReel", decorRoot.transform,
                new Vector3(6.62f, 1.18f, 1.24f), Quaternion.Euler(0f, -84f, 0f), Vector3.one * 1.10f, mats, true);
            // Curated Walnut Velvet LP Brush + Amber Stylus-Cleaner Bottle + Brass 45 Adapter Puck on Back Bar!
            SpawnHero("Hero_VinylCareKit", "BackBar_VinylCareKit", decorRoot.transform,
                new Vector3(6.62f, 1.18f, 2.68f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 1.12f, mats, true);
            CreateFramedArt("Poster_BackBar_RainyVinyl", decorRoot.transform,
                new Vector3(6.95f, 3.55f, 4.68f), new Vector3(0f, 90f, 0f), 0.56f, 0.76f, mats["DarkWood"], mats["PosterRainy"]);

            // East-North Corner: CURATED INDIE VINYL-SHOP DISPLAY CABINET (flush walnut topper + bespoke Hi-Fi storytelling props, ZERO wicker/grandma clutter!)
            SpawnCC0Auto("wooden_display_shelves_01", "EastNorth_DisplayShelf", decorRoot.transform,
                new Vector3(6.68f, 0.0f, 4.32f), Quaternion.Euler(0f, 180f, 0f), Vector3.one * 1.0f, true, true);
            // Flush walnut topper board cleanly capping the recessed top lip (top surface = Y 1.562m -> zero sunken top props!)
            CreatePbBox("EastNorth_ShelfTopper", decorRoot.transform, new Vector3(6.68f, 1.554f, 4.32f), new Vector3(0.376f, 0.016f, 1.084f), mats["Walnut"], true, false);
            // Sprint 1: Ginza Boutique 3x3 Showcase Recessed Micro-LED Downlight Bars inside the top front lip of all 9 cubbies!
            GameObject shelfLedsRoot = new GameObject("EastNorth_ShelfMicroLEDs");
            shelfLedsRoot.transform.SetParent(decorRoot.transform, false);
            float[] cubbyCeilYs = { 0.758f, 1.133f, 1.514f };
            float[] cubbyColZs  = { 4.675f, 4.320f, 3.965f };
            for (int r = 0; r < 3; r++)
            {
                for (int c = 0; c < 3; c++)
                {
                    CreatePbBox($"ShelfCubby_Housing_{r}_{c}", shelfLedsRoot.transform,
                        new Vector3(6.552f, cubbyCeilYs[r] + 0.004f, cubbyColZs[c]),
                        new Vector3(0.022f, 0.008f, 0.220f), mats["Steel"], true, false);
                    CreatePbBox($"ShelfCubby_LED_{r}_{c}", shelfLedsRoot.transform,
                        new Vector3(6.552f, cubbyCeilYs[r] - 0.003f, cubbyColZs[c]),
                        new Vector3(0.014f, 0.006f, 0.200f), mats["WarmAmberLed"], true, false);
                }
            }

            // 3-COLUMN EXACT CUBBY CENTERS (North Z=4.675, Center Z=4.320, South Z=3.965) — zero divider clipping & every cubby thoughtfully curated!
            // Tier 1 (exact measured plank top Y = 0.415m): Indie Mixtape Cassettes (N) + Collector Books (C) + Staff-Pick Vinyl (S)
            SpawnHero("Hero_CassetteStack", "Shelf_Tier1_CassetteStack", decorRoot.transform,
                new Vector3(6.64f, 0.415f, 4.675f), Quaternion.Euler(0f, -80f, 0f), Vector3.one * 1.08f, mats, true);
            SpawnCC0Auto("book_encyclopedia_set_01", "Shelf_Tier1_Books", decorRoot.transform,
                new Vector3(6.66f, 0.418f, 4.320f), Quaternion.Euler(0f, 90f, 0f), Vector3.one * 0.56f, true, false);
            GameObject spSingleRoot = new GameObject("Shelf_Tier1_FeaturedVinyl");
            spSingleRoot.transform.SetParent(decorRoot.transform, false);
            spSingleRoot.transform.position = new Vector3(6.66f, 0.415f, 3.965f);
            CreatePbBox("FeaturedLP_BrassStand", spSingleRoot.transform, new Vector3(-0.04f, 0.008f, 0f), new Vector3(0.022f, 0.016f, 0.24f), mats["Brass"], true, false);
            GameObject featLp = CreatePbBox("FeaturedLP_Sleeve", spSingleRoot.transform, new Vector3(0.02f, 0.125f, 0f), new Vector3(0.22f, 0.22f, 0.014f), mats["Walnut"], true, false);
            featLp.transform.localRotation = Quaternion.Euler(-10f, 84f, 0f);
            GameObject featCover = GameObject.CreatePrimitive(PrimitiveType.Quad);
            featCover.name = "FeaturedLP_CoverArt";
            featCover.transform.SetParent(featLp.transform, false);
            featCover.transform.localPosition = new Vector3(0f, 0f, -0.011f);
            featCover.transform.localScale = new Vector3(0.212f, 0.212f, 1f);
            Object.DestroyImmediate(featCover.GetComponent<Collider>());
            featCover.GetComponent<MeshRenderer>().sharedMaterial = CreatePbrMat("Mat_StaffPickCover_02", "Assets/_HachimiWorld/Textures/MockCovers/MockCover_05.png", null, null, "#FFFFFF", 0.0f, 0.28f, Vector2.one);
            GameObjectUtility.SetStaticEditorFlags(featCover, RoomStaticFlags);

            // Tier 2 (exact measured plank top Y = 0.791m): 7" NAB Studio Tape Reel (N) + "★ 店长推荐" Leaning Vinyl Duo (C) + Mantel Clock (S)
            SpawnHero("Hero_ReelToReelSpool", "Shelf_Tier2_ReelToReel", decorRoot.transform,
                new Vector3(6.64f, 0.791f, 4.675f), Quaternion.Euler(0f, -94f, 0f), Vector3.one * 0.98f, mats, true);

            GameObject shelfStaffPickRoot = new GameObject("Shelf_Tier2_StaffPickVinyls");
            shelfStaffPickRoot.transform.SetParent(decorRoot.transform, false);
            shelfStaffPickRoot.transform.position = new Vector3(6.66f, 0.791f, 4.320f);
            CreatePbBox("StaffPick_BrassRail", shelfStaffPickRoot.transform, new Vector3(-0.04f, 0.008f, 0f), new Vector3(0.022f, 0.016f, 0.28f), mats["Brass"], true, false);
            string[] staffPickCovers = { "Assets/_HachimiWorld/Textures/MockCovers/MockCover_03.png", "Assets/_HachimiWorld/Textures/MockCovers/MockCover_08.png" };
            float[] staffPickZs = { -0.068f, 0.068f };
            float[] staffPickYaws = { 82f, 96f };
            for (int sp = 0; sp < 2; sp++)
            {
                GameObject miniLp = CreatePbBox($"StaffPick_MiniSleeve_{sp}", shelfStaffPickRoot.transform,
                    new Vector3(0.02f, 0.118f, staffPickZs[sp]), new Vector3(0.18f, 0.18f, 0.014f), mats["Walnut"], true, false);
                miniLp.transform.localRotation = Quaternion.Euler(-11f, staffPickYaws[sp], 0f);
                GameObject miniCover = GameObject.CreatePrimitive(PrimitiveType.Quad);
                miniCover.name = $"StaffPick_CoverArt_{sp}";
                miniCover.transform.SetParent(miniLp.transform, false);
                miniCover.transform.localPosition = new Vector3(0f, 0f, -0.011f);
                miniCover.transform.localScale = new Vector3(0.172f, 0.172f, 1f);
                Object.DestroyImmediate(miniCover.GetComponent<Collider>());
                Material spMat = CreatePbrMat($"Mat_StaffPickCover_{sp:00}", staffPickCovers[sp], null, null, "#FFFFFF", 0.0f, 0.28f, Vector2.one);
                miniCover.GetComponent<MeshRenderer>().sharedMaterial = spMat;
                GameObjectUtility.SetStaticEditorFlags(miniCover, RoomStaticFlags);
            }
            // Flat-base walnut tabletop holder for "★ 店长推荐" seated flush on shelf Y=0.791m!
            GameObject spBase = CreatePbBox("StaffPick_CardBase", shelfStaffPickRoot.transform, new Vector3(-0.085f, 0.008f, 0f), new Vector3(0.032f, 0.016f, 0.19f), mats["Walnut"], true, false);
            GameObject spBadge = CreatePbBox("StaffPick_MiniCard", spBase.transform, new Vector3(0.004f, 0.026f, 0f), new Vector3(0.010f, 0.044f, 0.185f), mats["DarkWood"], true, false);
            spBadge.transform.localRotation = Quaternion.Euler(0f, 0f, -14f);
            CreateWorldSign("StaffPick_CardText", spBadge.transform, new Vector3(-0.008f, 0f, 0f), new Vector3(0f, 90f, 0f),
                "★ 店长推荐", 0.17f, 0.036f, HexColor("#FFE2A8"), Color.clear);

            SpawnCC0Auto("mantel_clock_01", "Shelf_Tier2_MantelClock", decorRoot.transform,
                new Vector3(6.65f, 0.791f, 3.965f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 0.90f, true, false);

            // Tier 3 (exact measured plank top Y = 1.166m): Walnut Vinyl Care Kit (N) + Succulent Accent (C) + Vintage Portable Cassette Deck (S)
            SpawnHero("Hero_VinylCareKit", "Shelf_Tier3_VinylCareKit", decorRoot.transform,
                new Vector3(6.64f, 1.166f, 4.675f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 1.02f, mats, true);
            SpawnCC0Auto("potted_plant_04", "Shelf_Tier3_Succulent", decorRoot.transform,
                new Vector3(6.66f, 1.166f, 4.320f), Quaternion.Euler(0f, 20f, 0f), Vector3.one * 0.80f, true, false);
            SpawnCC0Auto("cassette_player", "Shelf_Tier3_Cassette", decorRoot.transform,
                new Vector3(6.65f, 1.166f, 3.965f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 1.12f, true, false);

            // Top Walnut Surface (exact flush topper Y = 1.562m): Specialty Pour-Over Coffee Server + Sculpted Walnut Studio Monitor Headphones!
            SpawnHero("Hero_PourOverCoffee", "Shelf_Top_PourOverCoffee", decorRoot.transform,
                new Vector3(6.66f, 1.562f, 4.02f), Quaternion.Euler(0f, -75f, 0f), Vector3.one * 1.04f, mats, true);
            SpawnHero("Hero_StudioHeadphones", "Shelf_Top_StudioHeadphones", decorRoot.transform,
                new Vector3(6.66f, 1.562f, 4.62f), Quaternion.Euler(0f, -112f, 0f), Vector3.one * 1.10f, mats, true);

            SpawnCC0Auto("wall_clock", "EastNorth_WallClock", decorRoot.transform,
                new Vector3(6.972f, 2.38f, 4.64f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 1.15f, true, false);
            // Nudged 34cm clear of EastNorth_DisplayShelf face and flush on Terrazzo inlay (Y = 0.004m)!
            SpawnCC0Auto("potted_plant_01", "EastNorth_TallPlant", decorRoot.transform,
                new Vector3(5.82f, 0.004f, 4.55f), Quaternion.Euler(0f, -120f, 0f), Vector3.one * 0.95f, true, true);

            // 6 Spun-Brass Mid-Century Pendant Lamps — ALL brass canopies seated DEAD-FLUSH at Ceiling_Main Y = 5.500m!
            Vector3[] barPendantPositions =
            {
                new Vector3(4.30f, 5.50f, 1.05f),
                new Vector3(4.30f, 5.50f, 2.20f),
                new Vector3(4.30f, 5.50f, 3.35f),
            };
            for (int p = 0; p < barPendantPositions.Length; p++)
            {
                SpawnHero("Hero_PendantLamp", $"PendantLamp_{p:00}", decorRoot.transform,
                    barPendantPositions[p], Quaternion.identity, Vector3.one * 1.25f, mats, true);
            }
            // Short-cord North Gallery & Stair Overhead Pendants — canopies flush at Y=5.50m (zero roof pass-through & clear of CeilingBeam_03!)
            SpawnHero("Hero_PendantLamp_Short", "PendantLamp_03", decorRoot.transform,
                new Vector3(-3.80f, 5.50f, 3.20f), Quaternion.identity, Vector3.one * 1.18f, mats, true);
            SpawnHero("Hero_PendantLamp_Short", "PendantLamp_04", decorRoot.transform,
                new Vector3(-1.20f, 5.50f, 3.20f), Quaternion.identity, Vector3.one * 1.18f, mats, true);
            SpawnHero("Hero_PendantLamp_Short", "PendantLamp_StairOverhead", decorRoot.transform,
                new Vector3(2.06f, 5.50f, 0.40f), Quaternion.identity, Vector3.one * 1.12f, mats, true);

            // Signature Hachimi Angel Halo Pendant Chandeliers (cleanly clear of CeilingBeam_01 & CeilingBeam_04!)
            SpawnHero("Hero_AngelHaloLamp", "Lounge_AngelHaloChandelier", decorRoot.transform,
                new Vector3(-3.60f, 3.92f, 0.85f), Quaternion.Euler(0f, 18f, 0f), Vector3.one, mats, true);
            GameObject loftHaloObj = SpawnHero("Hero_AngelHaloLamp_Loft", "Loft_AngelHaloChandelier", decorRoot.transform,
                new Vector3(4.46f, 5.20f, -3.05f), Quaternion.identity, Vector3.one, mats, false);

            // Real Ceiling-Anchored Track Spotlights (canopies flush at Y=5.50m, uniform scale 1, ZERO squashed cans!)
            SpawnHero("Hero_TrackSpotlight", "SouthWall_TrackLights", decorRoot.transform,
                new Vector3(-1.85f, 5.50f, -3.55f), Quaternion.identity, Vector3.one, mats, true);
            SpawnHero("Hero_TrackSpotlight_Short", "BackBar_TrackLights", decorRoot.transform,
                new Vector3(5.65f, 5.50f, 2.15f), Quaternion.Euler(0f, -90f, 0f), Vector3.one, mats, true);

            // Symmetrical Beam-to-Beam Ceiling Edison Fairy Strings (brass mounts bolted squarely onto CeilingBeam_01/02/03 at Y=5.14m!)
            SpawnHero("Hero_CeilingFairyString_Bay", "MainHall_FairyStringLights", nightAccentGroup.transform,
                new Vector3(1.30f, 5.14f, 0.85f), Quaternion.identity, Vector3.one, mats, false);
            SpawnHero("Hero_CeilingFairyString_Bay", "MainHall_FairyStringLights_West", nightAccentGroup.transform,
                new Vector3(-1.30f, 5.14f, 0.85f), Quaternion.identity, Vector3.one, mats, false);
            // Compact Recessed Brushed-Brass Under-Loft Spot Can anchoring Baked_Secret404_PosterSpot on underside of Loft_Deck!
            GameObject secSpotCan = new GameObject("Secret404_RecessedSpotCan");
            secSpotCan.transform.SetParent(decorRoot.transform, false);
            secSpotCan.transform.position = new Vector3(5.55f, 2.55f, -3.45f);
            secSpotCan.transform.rotation = Quaternion.Euler(35f, 90f, 0f);
            CreatePbBox("SpotCan_Housing", secSpotCan.transform, Vector3.zero, new Vector3(0.085f, 0.085f, 0.11f), mats["Brass"], true, false);
            CreatePbBox("SpotCan_Bulb", secSpotCan.transform, new Vector3(0f, 0f, 0.058f), new Vector3(0.055f, 0.055f, 0.014f), mats["WarmBulb"], true, false);

            // =========================================================================
            // 6. WEST WINDOW LOUNGE: CC0 SOFA, ARMCHAIR, COFFEE TABLE, RADIO, MIRROR & PRESETS
            // =========================================================================
            // Cozy woven area rug cleanly stacked above walnut border & parquet floor (ZERO Z-fighting!)
            CreatePbBox("Lounge_RugBorder", loungeRoot.transform, new Vector3(-3.45f, 0.008f, 0.55f), new Vector3(4.52f, 0.012f, 4.32f), mats["DarkWood"], true, false);
            CreatePbBox("Lounge_WovenRug", loungeRoot.transform, new Vector3(-3.45f, 0.020f, 0.55f), new Vector3(4.4f, 0.012f, 4.2f), mats["Rug"], true, false);

            // Real CC0 Poly Haven Furniture (Quest-decimated, grounded at Y=0, real 1K PBR textures!) + VRCStations!
            SpawnCC0("Sofa_01", "Lounge_CC0_Sofa", loungeRoot.transform,
                new Vector3(-5.15f, 0.024f, 0.85f), Quaternion.Euler(0f, 90f, 0f), Vector3.one * 1.25f, matSofa, true);
            // Sprint 7 S7.3: Ergonomic exit points verified clear of Lounge_OttomanPouf & Lounge_CC0_CoffeeTable!
            CreateVrcSeat("Seat_Sofa_Left", loungeRoot.transform,
                new Vector3(-5.02f, 0.44f, 0.12f), 90f, new Vector3(-4.16f, 0.05f, 0.56f), new Vector3(0.46f, 0.06f, 0.42f));
            CreateVrcSeat("Seat_Sofa_Center", loungeRoot.transform,
                new Vector3(-5.02f, 0.44f, 0.85f), 90f, new Vector3(-4.12f, 0.05f, 0.85f), new Vector3(0.46f, 0.06f, 0.42f));
            CreateVrcSeat("Seat_Sofa_Right", loungeRoot.transform,
                new Vector3(-5.02f, 0.44f, 1.58f), 90f, new Vector3(-4.12f, 0.05f, 1.58f), new Vector3(0.46f, 0.06f, 0.42f));

            SpawnCC0("ArmChair_01", "Lounge_CC0_ArmChair", loungeRoot.transform,
                new Vector3(-3.35f, 0.024f, -0.95f), Quaternion.Euler(0f, 18f, 0f), Vector3.one * 1.05f, matArmchair, true);
            CreateVrcSeat("Seat_ArmChair", loungeRoot.transform,
                new Vector3(-3.35f, 0.44f, -0.92f), 18f, new Vector3(-2.85f, 0.05f, -0.15f), new Vector3(0.44f, 0.06f, 0.42f));

            SpawnCC0("coffee_table_round_01", "Lounge_CC0_CoffeeTable", loungeRoot.transform,
                new Vector3(-3.35f, 0.024f, 0.85f), Quaternion.identity, Vector3.one * 0.92f, matCoffeeTable, true);

            // Vintage Frosted Glass Brand Decal on lower-left pane of the West Window!
            GameObject winDecal = GameObject.CreatePrimitive(PrimitiveType.Quad);
            winDecal.name = "BrandDecal_WestWindow";
            winDecal.transform.SetParent(loungeRoot.transform);
            winDecal.transform.position = new Vector3(-6.91f, 1.48f, -2.15f);
            winDecal.transform.rotation = Quaternion.Euler(0f, -90f, 0f);
            winDecal.transform.localScale = new Vector3(1.18f, 0.59f, 1f);
            Object.DestroyImmediate(winDecal.GetComponent<Collider>());
            winDecal.GetComponent<MeshRenderer>().sharedMaterial = mats["BrandWindowDecal"];

            // Hero Interactive Vintage FM Radio (#1603 reserved) + Cohesive Walnut Tea & Honey-Cookie Serving Tray + Snowglobe + 4-Color Lounge Pens (ZERO ugly bare cake or scattered saucers!)
            GameObject vintageRadioObj = SpawnHero("Hero_VintageRadio", "Hero_VintageRadio_1603", loungeRoot.transform,
                new Vector3(-3.62f, 0.475f, 1.05f), Quaternion.Euler(0f, 130f, 0f), Vector3.one * 0.98f, mats, false);
            SpawnHero("Hero_CoffeeTableDessertTray", "CoffeeTable_DessertTray", loungeRoot.transform,
                new Vector3(-3.18f, 0.475f, 1.02f), Quaternion.Euler(0f, -22f, 0f), Vector3.one * 0.92f, mats, true);
            // Interactive Mung Bean Plushie nestled cozily fully on the West Window Sill Bench (#1699 C)
            GameObject mungProp = SpawnPickupHero("Prop_MungBeanBag", "Pickup_MungBeanBag", loungeRoot.transform,
                new Vector3(-6.78f, 0.42f, -1.02f), Quaternion.Euler(0f, 75f, 0f), Vector3.one * 0.68f, mats, new Vector3(0.24f, 0.22f, 0.24f));
            AttachInteractiveProp(mungProp, "Assets/_HachimiWorld/Audio/Soundboard/Pad_04_MungDingDong.wav", 1.2f, 0.16f);
            // 4-Color 3D Glowing Stylus Pens + Walnut/Brass Tray + One-Click Clear Button on Coffee Table SE arc (#1699 A)
            SetupLoungePenSet(loungeRoot.transform, new Vector3(-3.08f, 0.475f, 0.62f), 18f, mats);

            // Mid-Century Sculpted Lounge Chair + Plush Ottoman Pouf (cleanly clear of ArmChair!) + Sofa Side Table w/ Oil Lamp + Bespoke Corner Throw Pillows!
            SpawnCC0Auto("mid_century_lounge_chair", "Lounge_MidCenturyChair", loungeRoot.transform,
                new Vector3(-1.82f, 0.024f, 1.75f), Quaternion.Euler(0f, -135f, 0f), Vector3.one * 0.84f, true, true);
            CreateVrcSeat("Seat_MidCenturyChair", loungeRoot.transform,
                new Vector3(-1.93f, 0.44f, 1.64f), -135f, new Vector3(-2.22f, 0.05f, 0.92f), new Vector3(0.44f, 0.06f, 0.42f));

            SpawnCC0Auto("Ottoman_01", "Lounge_OttomanPouf", loungeRoot.transform,
                new Vector3(-4.32f, 0.024f, -0.18f), Quaternion.Euler(0f, 32f, 0f), Vector3.one * 0.72f, true, true);
            CreateVrcSeat("Seat_OttomanPouf", loungeRoot.transform,
                new Vector3(-4.32f, 0.46f, -0.18f), 45f, new Vector3(-3.65f, 0.05f, -0.10f), new Vector3(0.38f, 0.06f, 0.36f));

            SpawnCC0Auto("side_table_01", "Lounge_SideTable", loungeRoot.transform,
                new Vector3(-5.20f, 0.024f, -0.82f), Quaternion.Euler(0f, 20f, 0f), Vector3.one * 1.0f, true, true);
            GameObject sideLamp = SpawnHero("Hero_LoftGlassLamp", "SideTable_VintageOilLamp", loungeRoot.transform,
                new Vector3(-5.20f, 0.574f, -0.82f), Quaternion.identity, Vector3.one * 0.90f, mats, false);
            SetupToggleLamp(sideLamp);

            // Mid-Century Sweeping Brushed-Brass Arc Floor Lamp grounded DEAD-FLUSH on parquet floor (Y=0.000m, outside rug -> ZERO 2.4cm float!)
            SpawnHero("Hero_FloorArcLamp", "Lounge_BrassArcFloorLamp", loungeRoot.transform,
                new Vector3(-5.88f, 0.000f, 2.22f), Quaternion.Euler(0f, -44f, 0f), Vector3.one * 1.02f, mats, true);

            // Clean Individual Sculpted Throw Pillows seated ON TOP of Lounge_CC0_Sofa cushion (Y=0.495m), clear of throw blanket & backrest edge!
            SpawnHero("Hero_ThrowPillow", "Sofa_ThrowPillow_North", loungeRoot.transform,
                new Vector3(-5.24f, 0.495f, 1.24f), Quaternion.Euler(-12f, 102f, 0f), Vector3.one * 0.86f, mats, true, mats["PillowTerracotta"]);
            SpawnHero("Hero_ThrowPillow", "Sofa_ThrowPillow_South", loungeRoot.transform,
                new Vector3(-5.24f, 0.495f, 0.34f), Quaternion.Euler(-12f, 78f, 0f), Vector3.one * 0.86f, mats, true, mats["PillowCream"]);
            // Sprint 2 Concept #1: Sculpted Knitted Rust-Terracotta Cashmere Throw Blanket draped organically over Lounge Sofa South armrest!
            SpawnHero("Hero_SofaThrowBlanket", "Lounge_SofaThrowBlanket", loungeRoot.transform,
                new Vector3(-5.15f, 0.024f, 0.85f), Quaternion.Euler(0f, 90f, 0f), Vector3.one * 1.25f, mats, true, mats["PillowTerracotta"]);

            // West Window Walnut Sill Bench Storytelling Props (Glowing Brass Candles, Encyclopedia Books, Succulent — stray peeking cushion removed!)
            GameObject sillCandles = SpawnCC0Auto("brass_candleholders", "WindowSill_BrassCandles", loungeRoot.transform,
                new Vector3(-6.76f, 0.42f, 0.85f), Quaternion.Euler(0f, 90f, 0f), Vector3.one * 0.48f, false, false);
            CollectEmissiveSlots(sillCandles, "flame", s6CandleFlames, s6CandleMatIdx);
            SpawnCC0Auto("book_encyclopedia_set_01", "WindowSill_Books", loungeRoot.transform,
                new Vector3(-6.78f, 0.42f, -0.45f), Quaternion.Euler(0f, 90f, 0f), Vector3.one * 0.85f, true, false);
            // Sprint 21 S21.4: Sculpted Omega Bentwood Walnut & Brass Headphone Stand with draped Studio Headphones on wide-open South West_SillBench bay (+32cm South of Metronome, +1.1m clear of MungBeanBag)!
            SpawnHero("Hero_HeadphoneStand", "WindowSill_HeadphoneStand", loungeRoot.transform,
                new Vector3(-6.760f, 0.420f, -2.180f), Quaternion.Euler(0f, 68f, 0f), Vector3.one, mats, true);
            SpawnCC0Auto("potted_plant_04", "WindowSill_Succulent", loungeRoot.transform,
                new Vector3(-6.76f, 0.42f, 2.25f), Quaternion.Euler(0f, 35f, 0f), Vector3.one * 1.15f, true, false);

            // Real 2K CC0 Botanical Potted Plants + #1725 Boutique Tokyo Christmas Tree (rebuilt minY=0, 0.84x scale -> >10cm clear of SillBench, RugBorder & NorthLeft Speaker!)
            SetupInteractiveChristmasTree(decorRoot.transform, new Vector3(-5.90f, 0f, 3.44f), mats);
            // Grounded charcoal saucer plate + South window botanical plant cleanly seated on warm parquet clear of Terrazzo corner!
            GameObject potSaucer = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            potSaucer.name = "PottedPlant_WindowSouth_Saucer";
            potSaucer.transform.SetParent(decorRoot.transform, false);
            potSaucer.transform.position = new Vector3(-6.28f, 0.011f, -2.92f);
            potSaucer.transform.localScale = new Vector3(0.38f, 0.011f, 0.38f);
            potSaucer.GetComponent<MeshRenderer>().sharedMaterial = mats["DarkWood"];
            UnityEngine.Object.DestroyImmediate(potSaucer.GetComponent<Collider>());
            GameObjectUtility.SetStaticEditorFlags(potSaucer, RoomStaticFlags);
            SpawnCC0Auto("potted_plant_02", "PottedPlant_WindowSouth", decorRoot.transform,
                new Vector3(-6.28f, 0.018f, -2.92f), Quaternion.Euler(0f, 140f, 0f), Vector3.one * 1.08f, true, true);
            // Boutique Photorealistic Feathery Pine Christmas Wreath on open North-East wall (South entrance kept clean for 3D logo & subtitle!)
            SpawnHero("Hero_ChristmasWreath", "NorthEast_ChristmasWreath", decorRoot.transform,
                new Vector3(6.05f, 2.72f, 4.94f), Quaternion.Euler(0f, 180f, 0f), Vector3.one * 1.02f, mats, false);
            // Interactive Grabbable Tokyo Tower Christmas Snowglobe cleanly balanced in SW quadrant of Lounge Coffee Table!
            SetupChristmasSnowglobe(loungeRoot.transform, new Vector3(-3.48f, 0.475f, 0.68f), mats);
            SpawnCC0Auto("potted_plant_01", "PottedPlant_StairsCorner", decorRoot.transform,
                new Vector3(1.18f, 0f, -4.25f), Quaternion.Euler(0f, -50f, 0f), Vector3.one * 1.05f, true, true);

            // South Wall Mid-Century Credenza (top X=[-1.472, +0.772], Y=0.626m) — ALL props solidly grounded with >=6cm margin!
            SpawnCC0Auto("modern_wooden_cabinet", "SouthWall_Credenza", decorRoot.transform,
                new Vector3(-0.35f, 0f, -4.64f), Quaternion.identity, Vector3.one * 0.92f, true, true);
            SpawnCC0Auto("book_encyclopedia_set_01", "Credenza_Books", decorRoot.transform,
                new Vector3(-1.21f, 0.625f, -4.62f), Quaternion.identity, Vector3.one * 0.68f, true, false);
            SpawnCC0Auto("cassette_player", "Credenza_CassetteDeck", decorRoot.transform,
                new Vector3(-0.89f, 0.625f, -4.58f), Quaternion.Euler(0f, 15f, 0f), Vector3.one * 1.15f, true, false);
            // Sprint 12 S12.3: Open Leather Vinyl Catalog Menu Book resting flat on open center bay of SouthWall_Credenza!
            SetupCredenzaVinylMenuBook(decorRoot.transform, mats);
            SetupOmikujiFortuneStation(decorRoot.transform, new Vector3(0.16f, 0.625f, -4.54f), mats);
            SpawnCC0Auto("ceramic_vase_01", "Credenza_CeramicVase", decorRoot.transform,
                new Vector3(0.44f, 0.625f, -4.64f), Quaternion.Euler(0f, -30f, 0f), Vector3.one * 0.88f, true, false);
            SpawnCC0Auto("potted_plant_04", "Credenza_Succulent", decorRoot.transform,
                new Vector3(0.63f, 0.625f, -4.58f), Quaternion.identity, Vector3.one * 0.86f, true, false);
            // Mid-Century Walnut A-Frame Floor Stand cradling SouthWall_Ukulele (ZERO mid-air balancing, flat feet flush on floor Y=0!)
            SpawnHero("Hero_UkuleleStand", "SouthWall_UkuleleStand", decorRoot.transform,
                new Vector3(-1.72f, 0.002f, -4.64f), Quaternion.Euler(0f, 18f, 0f), Vector3.one, mats, true);
            SpawnCC0Auto("Ukulele_01", "SouthWall_Ukulele", decorRoot.transform,
                new Vector3(-1.69f, 0.072f, -4.57f), Quaternion.Euler(-15f, 18f, 0f), Vector3.one * 1.16f, true, false);
            GameObject chalkObj = SpawnCC0Auto("standing_chalkboard_01", "Entrance_CafeChalkboard", decorRoot.transform,
                new Vector3(-2.30f, 0.004f, -4.28f), Quaternion.Euler(0f, -24f, 0f), Vector3.one * 0.78f, true, true);
            // Mount our crisp hand-lettered Welcome & Allow-Untrusted-URLs Menu directly onto the A-frame slate!
            if (chalkObj != null)
            {
                GameObject chalkArt = GameObject.CreatePrimitive(PrimitiveType.Quad);
                chalkArt.name = "Chalkboard_WelcomeMenuArt";
                chalkArt.transform.SetParent(chalkObj.transform, false);
                // Matches standing_chalkboard_01 front A-frame slate angle cleanly (+11.5° tilts top backward with A-frame lean, zero clipping!)
                chalkArt.transform.localPosition = new Vector3(0f, 0.84f, 0.228f);
                chalkArt.transform.localEulerAngles = new Vector3(11.5f, 180f, 0f);
                chalkArt.transform.localScale = new Vector3(0.72f, 0.96f, 1f);
                Object.DestroyImmediate(chalkArt.GetComponent<Collider>());
                chalkArt.GetComponent<MeshRenderer>().sharedMaterial = mats["ChalkboardWelcome"];
                GameObjectUtility.SetStaticEditorFlags(chalkArt, RoomStaticFlags);
            }

            // 4 Bespoke Mid-Century Walnut & Brushed-Brass Opal Globe Wall Sconces mounted DEAD-FLUSH at Z=±5.00m projecting INTO room!
            SpawnHero("Hero_WallSconce", "WallSconce_SouthL", decorRoot.transform,
                new Vector3(-6.05f, 2.55f, -5.00f), Quaternion.identity, Vector3.one, mats, true);
            SpawnHero("Hero_WallSconce", "WallSconce_SouthR", decorRoot.transform,
                new Vector3(1.95f, 2.55f, -5.00f), Quaternion.identity, Vector3.one, mats, true);
            SpawnHero("Hero_WallSconce", "WallSconce_NorthL", decorRoot.transform,
                new Vector3(0.70f, 2.75f, 5.00f), Quaternion.Euler(0f, 180f, 0f), Vector3.one, mats, true);
            SpawnHero("Hero_WallSconce", "WallSconce_NorthR", decorRoot.transform,
                new Vector3(2.42f, 2.75f, 5.00f), Quaternion.Euler(0f, 180f, 0f), Vector3.one, mats, true);

            // 1F North-West Pillar intentionally kept clean plaster so Lounge_ChristmasTree silhouettes crisply with zero occluded poster behind its star!

            // Create persistent Transparent Cutout LQ Mirror material (keeps 3D Tokyo night/rainy window view behind reflected avatars!)
            Material matTransparentLQMirror = null;
            Shader transMirrorShader = Shader.Find("HachimiWorld/TransparentLQMirror");
            if (transMirrorShader != null)
            {
                string transMatPath = "Assets/_HachimiWorld/Materials/MainLounge/Mat_WindowMirror_TransparentLQ.mat";
                matTransparentLQMirror = AssetDatabase.LoadAssetAtPath<Material>(transMatPath);
                if (matTransparentLQMirror == null)
                {
                    matTransparentLQMirror = new Material(transMirrorShader);
                    AssetDatabase.CreateAsset(matTransparentLQMirror, transMatPath);
                }
                else
                {
                    matTransparentLQMirror.shader = transMirrorShader;
                }
                matTransparentLQMirror.SetFloat("_Opacity", 0.96f);
                EditorUtility.SetDirty(matTransparentLQMirror);
            }

            GameObject CreateOfficialMirror(string objName, Transform parentTf, Vector3 pos, Quaternion rot, Vector3 scale, bool highQuality, int lqResolution, Color solidClearColor, Material customMat = null, Mesh customArchMesh = null, bool useLocalSpace = false)
            {
                GameObject mObj;
                GameObject mPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCMirror.prefab");
                if (mPrefab != null)
                {
                    mObj = (GameObject)PrefabUtility.InstantiatePrefab(mPrefab);
                    PrefabUtility.UnpackPrefabInstance(mObj, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                }
                else
                {
                    mObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    Material officialMat = AssetDatabase.LoadAssetAtPath<Material>("Packages/com.vrchat.base/Runtime/VRCSDK/Sample Assets/Materials/MirrorReflection.mat");
                    if (officialMat != null) mObj.GetComponent<MeshRenderer>().sharedMaterial = officialMat;
                    mObj.AddComponent<VRCMirrorReflection>();
                }

                mObj.name = objName;
                mObj.layer = 4; // Water layer (official VRChat Mirror layer — prevents self-reflection & z-fighting!)
                mObj.transform.SetParent(parentTf, false);
                if (useLocalSpace)
                {
                    mObj.transform.localPosition = pos;
                    mObj.transform.localRotation = rot;
                    mObj.transform.localScale = scale;
                }
                else
                {
                    mObj.transform.position = pos;
                    mObj.transform.rotation = rot;
                    mObj.transform.localScale = scale;
                }

                if (customArchMesh != null)
                {
                    MeshFilter mf = mObj.GetComponent<MeshFilter>();
                    if (mf != null) mf.sharedMesh = customArchMesh;
                }

                Collider c = mObj.GetComponent<Collider>();
                if (c != null) Object.DestroyImmediate(c);
                MeshRenderer mr = mObj.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    if (customMat != null) mr.sharedMaterial = customMat;
                }

                VRCMirrorReflection mir = mObj.GetComponent<VRCMirrorReflection>();
                if (mir == null) mir = mObj.AddComponent<VRCMirrorReflection>();
                mir.TurnOffMirrorOcclusion = true;

                if (highQuality)
                {
                    // HQ Full Mirror: Default(0) + Player(9) + Environment(11) + Pickup(13) + PickupNoEnv(14) + Walkthrough(17) + MirrorReflection(18)
                    // Explicitly EXCLUDES Water(4 self), UI(5), PlayerLocal(10 headless body), UiMenu(19)!
                    mir.m_ReflectLayers = (1 << 0) | (1 << 9) | (1 << 11) | (1 << 13) | (1 << 14) | (1 << 17) | (1 << 18);
                    mir.m_DisablePixelLights = false;
                    mir.cameraClearFlags = MirrorClearFlags.FromReferenceCamera;
                }
                else
                {
                    // LQ / VLQ Performance Mirror: Player(9) + MirrorReflection(18) ONLY, pixel lights disabled!
                    mir.m_ReflectLayers = (1 << 9) | (1 << 18);
                    mir.m_DisablePixelLights = true;
                    mir.cameraClearFlags = MirrorClearFlags.SolidColor;
                    mir.customClearColor = solidClearColor;
                }

                // Configure SDK serialized resolution, MSAA & customShader cleanly via SerializedObject
                // (CRITICAL: VRC_MirrorReflection overwrites material.shader with FX/MirrorReflection unless customShader is assigned!)
                SerializedObject soMir = new SerializedObject(mir);
                SerializedProperty resProp = soMir.FindProperty("mirrorResolution");
                if (resProp != null) resProp.intValue = highQuality ? 0 : lqResolution; // 0 = Auto, 512 / 1024 = LQ
                SerializedProperty aaProp = soMir.FindProperty("maximumAntialiasing");
                if (aaProp != null) aaProp.intValue = highQuality ? 4 : 1; // X4 HQ vs X1 LQ
                SerializedProperty customShaderProp = soMir.FindProperty("customShader");
                if (customShaderProp != null && customMat != null) customShaderProp.objectReferenceValue = customMat.shader;
                soMir.ApplyModifiedPropertiesWithoutUndo();

                mObj.SetActive(false);
                return mObj;
            }

            // Mirror A (1F): Panoramic West Floor-to-Ceiling Window Mirror (HQ Full / LQ Transparent Window Overlay / VLQ Gray Studio!)
            GameObject windowMirrorHQ = CreateOfficialMirror("VRChat_WindowMirror_HQ", loungeRoot.transform,
                new Vector3(-7.005f, 2.515f, 0f), Quaternion.Euler(0f, -90f, 0f), new Vector3(6.78f, 4.17f, 1f), true, 1024, Color.black);
            GameObject windowMirrorLQ = CreateOfficialMirror("VRChat_WindowMirror_LQ", loungeRoot.transform,
                new Vector3(-7.005f, 2.515f, 0f), Quaternion.Euler(0f, -90f, 0f), new Vector3(6.78f, 4.17f, 1f), false, 1024, new Color(0f, 0f, 0f, 0f), matTransparentLQMirror);
            GameObject windowMirrorVLQ = CreateOfficialMirror("VRChat_WindowMirror_VLQ", loungeRoot.transform,
                new Vector3(-7.005f, 2.515f, 0f), Quaternion.Euler(0f, -90f, 0f), new Vector3(6.78f, 4.17f, 1f), false, 512, HexColor("#2E3035"));

            // Mirror B (2F Loft): Sculpted Mid-Century Walnut & Brass Standing Arched Full-Length Mirror with hinged rear easel!
            // Note: Blender -Y (front) exports to Unity +Z, so yaw=42° aims the front diagonally North-East across the Loft rug & sofa!
            GameObject loftStandingMirrorObj = SpawnHero("Hero_StandingArchedMirror", "Loft_StandingArchedMirror", loftRoot.transform,
                new Vector3(2.42f, 2.83f, -4.36f), Quaternion.Euler(0f, 42f, 0f), Vector3.one, mats, true);
            AddTightLocalBoxCollider(loftStandingMirrorObj, 0.02f);

            Material matSmokedMirrorOff = CreateColorMat("Mat_MirrorOff_SmokedGlass", "#1C1A18", 0.72f, 0.90f);
            Transform mirrorPanelGroup = loftStandingMirrorObj.transform.Find("Mirror_PanelGroup");
            GameObject loftMirrorHQ = null;
            GameObject loftMirrorLQ = null;
            if (mirrorPanelGroup != null)
            {
                // Front faces local +Z, rear easel is at local -Z: Euler(-5.5f, 0, 0) leans top backward onto rear easel!
                mirrorPanelGroup.localRotation = Quaternion.Euler(-5.5f, 0f, 0f);
                Transform offGlassTf = mirrorPanelGroup.Find("Mirror_OffSmokedGlass");
                if (offGlassTf != null)
                {
                    MeshRenderer offMr = offGlassTf.GetComponent<MeshRenderer>();
                    if (offMr != null) offMr.sharedMaterial = matSmokedMirrorOff;
                }
                Transform archSurfaceTf = mirrorPanelGroup.Find("Mirror_ArchReflectionSurface");
                Mesh archMesh = archSurfaceTf != null && archSurfaceTf.GetComponent<MeshFilter>() != null
                    ? archSurfaceTf.GetComponent<MeshFilter>().sharedMesh
                    : null;
                // archMesh vertices are at z=0 facing local -Z (exact Unity Quad convention); localRotation=(0,180,0) aligns both mesh normal & -transform.forward to parent +Z (front)!
                loftMirrorHQ = CreateOfficialMirror("VRChat_LoftMirror_HQ", mirrorPanelGroup,
                    new Vector3(0f, 0f, 0.008f), Quaternion.Euler(0f, 180f, 0f), Vector3.one, true, 512, Color.black, null, archMesh, true);
                loftMirrorLQ = CreateOfficialMirror("VRChat_LoftMirror_LQ", mirrorPanelGroup,
                    new Vector3(0f, 0f, 0.008f), Quaternion.Euler(0f, 180f, 0f), Vector3.one, false, 512, HexColor("#26272B"), null, archMesh, true);
                if (archSurfaceTf != null) Object.DestroyImmediate(archSurfaceTf.gameObject);
            }

            // Sleek walnut-and-brass 3-tier switch mounted flush against Wall_South (-5.00) at ergonomic loft reach height, +33cm below Loft_PolaroidMemories!
            GameObject loftMirrorPanel = new GameObject("Panel_LoftMirrorSwitch");
            loftMirrorPanel.transform.SetParent(loftRoot.transform, false);
            loftMirrorPanel.transform.position = new Vector3(3.38f, 3.66f, -4.991f);
            loftMirrorPanel.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            CreatePbBox("LoftMirror_Backplate", loftMirrorPanel.transform, new Vector3(0f, 0f, 0f), new Vector3(0.68f, 0.38f, 0.018f), mats["DarkWood"], true, false);
            Text loftMirrorStatusText = CreateEditorialText("LoftMirror_Status", loftMirrorPanel.transform,
                new Vector3(0f, 0.10f, -0.016f), Vector3.zero,
                "阁楼立镜：已关闭", 0.62f, 0.10f, HexColor("#E8C88A"), Color.clear,
                TextAnchor.MiddleCenter, 13, 20, FontStyle.Bold, 440f);

            // Clean 1F Atmosphere, Lights-Off Mode, 4-Tier Panoramic Window Mirror & Ambient Control Panel flush on South-West pillar (-6.92, 1.84, -4.22)
            GameObject ctrlPanel = new GameObject("Panel_AtmosphereAndMirror");
            ctrlPanel.transform.SetParent(loungeRoot.transform);
            ctrlPanel.transform.position = new Vector3(-6.92f, 1.84f, -4.22f);
            ctrlPanel.transform.rotation = Quaternion.Euler(0f, -90f, 0f);
            CreatePbBox("Panel_Backboard", ctrlPanel.transform, new Vector3(0f, 0f, 0.03f), new Vector3(1.40f, 1.64f, 0.06f), mats["DarkWood"], true, false);
            Text envStatusText = CreateEditorialText("Panel_Status", ctrlPanel.transform, new Vector3(0f, 0.62f, -0.01f), Vector3.zero,
                "氛围: 深夜小酒馆 · 灯光: 开灯 · 环境音: 70%\n落地窗全景大镜: 关", 1.28f, 0.28f, HexColor("#F2ECE2"), HexColor("#191714"),
                TextAnchor.MiddleCenter, 13, 21, FontStyle.Normal, 420f, 1.25f);

            // Clean Local Ambient AudioSources (#1701 & #1702: removed looping ocean-wave/chime clip completely!)
            AudioSource rainAmb = CreateAmbientAudioSource("Ambient_RainyNight", lightingRoot.transform,
                new Vector3(-6.80f, 2.20f, 0f), "Assets/_HachimiWorld/Audio/Ambient/Amb_RainyNight_Loop.wav", 0.55f, 3.0f, 16.0f);
            AudioSource crackleAmb = CreateAmbientAudioSource("Ambient_VinylCrackle", lightingRoot.transform,
                new Vector3(4.30f, 1.25f, 2.35f), "Assets/_HachimiWorld/Audio/Ambient/Amb_VinylCrackle_Loop.wav", 1.0f, 0.40f, 2.40f);
            if (crackleAmb != null) crackleAmb.rolloffMode = AudioRolloffMode.Linear;

            // Setup Key Fill Light + REAL Soft-Shadow Afternoon Directional Sunlight + EnvironmentController
            GameObject dirObj = new GameObject("Light_KeyFill_Atmosphere");
            dirObj.transform.SetParent(lightingRoot.transform);
            dirObj.transform.rotation = Quaternion.Euler(36f, 62f, 0f);
            Light keyFillLight = dirObj.AddComponent<Light>();
            keyFillLight.type = LightType.Directional;
            keyFillLight.color = new Color(0.95f, 0.92f, 0.86f);
            keyFillLight.intensity = 0.16f;
            keyFillLight.shadows = LightShadows.None;
            keyFillLight.lightmapBakeType = LightmapBakeType.Realtime;

            // Real Shadow-Casting Golden Afternoon Sun streaming straight through the West Window black-steel mullions!
            GameObject sunObj = new GameObject("Light_SunnyAfternoon_RealSun");
            sunObj.transform.SetParent(lightingRoot.transform);
            sunObj.transform.rotation = Quaternion.Euler(26f, 78f, 0f);
            Light sunnyRealSun = sunObj.AddComponent<Light>();
            sunnyRealSun.type = LightType.Directional;
            sunnyRealSun.color = HexColor("#FFDFAA");
            sunnyRealSun.intensity = 3.80f;
            sunnyRealSun.shadows = LightShadows.Soft;
            sunnyRealSun.shadowStrength = 0.58f;
            sunnyRealSun.shadowBias = 0.025f;
            sunnyRealSun.shadowNormalBias = 0.30f;
            sunnyRealSun.lightmapBakeType = LightmapBakeType.Realtime;
            sunObj.SetActive(false);

            GameObject sunnyPostVol = SetupSunnyPostProcessing(lightingRoot.transform);
            GameObject lightsOffPostVol = SetupLightsOffPostProcessing(lightingRoot.transform);

            EnvironmentController envCtrl = ctrlPanel.AddUdonSharpComponent<EnvironmentController>();

            // Row 1: Atmosphere Presets (Satin High-Contrast Button Materials with dynamic active highlight!)
            CreateInteractButton("Btn_LateNight", ctrlPanel.transform, new Vector3(-0.42f, 0.30f, -0.02f), Vector3.zero,
                new Vector3(0.39f, 0.20f, 0.04f), mats["BtnOrange"], "深夜小酒馆", envCtrl, "SetLateNight");
            CreateInteractButton("Btn_RainyNight", ctrlPanel.transform, new Vector3(0.00f, 0.30f, -0.02f), Vector3.zero,
                new Vector3(0.39f, 0.20f, 0.04f), mats["Steel"], "雨夜黑胶", envCtrl, "SetRainyNight");
            CreateInteractButton("Btn_SunnyAfternoon", ctrlPanel.transform, new Vector3(0.42f, 0.30f, -0.02f), Vector3.zero,
                new Vector3(0.39f, 0.20f, 0.04f), mats["Steel"], "午后阳光", envCtrl, "SetSunnyAfternoon");

            // Row 2: Lights-Off Mode
            CreateInteractButton("Btn_LightsOff", ctrlPanel.transform, new Vector3(0.00f, 0.04f, -0.02f), Vector3.zero,
                new Vector3(1.23f, 0.19f, 0.04f), mats["Steel"], "开灯 / 关灯", envCtrl, "ToggleLightsOff");

            // Sprint 9 S9.2, S9.3, S9.4: 2F Loft Moonbeam Skylight Coffer, Live Instance Guest Counter Plaque & 2F Loft Polaroid Gallery!
            MeshRenderer loftSkylightRend = SetupLoftSkylightCoffer(loftRoot.transform, mats);
            HachimiGuestCounter guestCounter = SetupGuestCounterPlaque(decorRoot.transform, envCtrl, mats);
            SetupLoftPolaroidMemories(loftRoot.transform, mats);
            SetupPlayerToastSystem(systemsRoot.transform);

            SerializedObject soEnv = new SerializedObject(envCtrl);
            soEnv.FindProperty("nightSkyboxMaterial").objectReferenceValue = mats["SkyboxNight"];
            soEnv.FindProperty("rainySkyboxMaterial").objectReferenceValue = mats["SkyboxRainy"];
            soEnv.FindProperty("afternoonSkyboxMaterial").objectReferenceValue = mats["SkyboxAfternoon"];
            soEnv.FindProperty("nightAccentGroup").objectReferenceValue = nightAccentGroup;
            soEnv.FindProperty("cityLightsGroup").objectReferenceValue = cityLightsGroup;
            GameObject winterSnowGroup = CreateExteriorWinterSnowfall(rainyFxGroup.transform.parent);
            soEnv.FindProperty("rainyFxGroup").objectReferenceValue = rainyFxGroup;
            soEnv.FindProperty("winterSnowGroup").objectReferenceValue = winterSnowGroup;
            soEnv.FindProperty("clearGlassObject").objectReferenceValue = clearGlassObj;
            soEnv.FindProperty("rainyGlassObject").objectReferenceValue = rainyGlassObj;
            soEnv.FindProperty("windowDecalObject").objectReferenceValue = winDecal;
            soEnv.FindProperty("sunnyBeamsGroup").objectReferenceValue = sunnyBeamsGroup;
            soEnv.FindProperty("sunnyPostVolume").objectReferenceValue = sunnyPostVol;
            soEnv.FindProperty("lightsOffPostVolume").objectReferenceValue = lightsOffPostVol;
            soEnv.FindProperty("keyFillLight").objectReferenceValue = keyFillLight;
            soEnv.FindProperty("sunnyDirectionalSun").objectReferenceValue = sunnyRealSun;
            soEnv.FindProperty("btnLateNightRenderer").objectReferenceValue = ctrlPanel.transform.Find("Btn_LateNight/Btn_LateNight_Collider")?.GetComponent<MeshRenderer>();
            soEnv.FindProperty("btnRainyNightRenderer").objectReferenceValue = ctrlPanel.transform.Find("Btn_RainyNight/Btn_RainyNight_Collider")?.GetComponent<MeshRenderer>();
            soEnv.FindProperty("btnSunnyAfternoonRenderer").objectReferenceValue = ctrlPanel.transform.Find("Btn_SunnyAfternoon/Btn_SunnyAfternoon_Collider")?.GetComponent<MeshRenderer>();
            soEnv.FindProperty("btnLightsOffRenderer").objectReferenceValue = ctrlPanel.transform.Find("Btn_LightsOff/Btn_LightsOff_Collider")?.GetComponent<MeshRenderer>();
            soEnv.FindProperty("activeButtonMaterial").objectReferenceValue = mats["BtnOrange"];
            soEnv.FindProperty("inactiveButtonMaterial").objectReferenceValue = mats["Steel"];
            soEnv.FindProperty("rainyAmbientSource").objectReferenceValue = rainAmb;
            soEnv.FindProperty("vinylCrackleSource").objectReferenceValue = crackleAmb;
            soEnv.FindProperty("sunnyAmbientSource").objectReferenceValue = null;
            soEnv.FindProperty("turntableController").objectReferenceValue = ttCtrl;
            soEnv.FindProperty("cornerMirrorHQ").objectReferenceValue = loftMirrorHQ;
            soEnv.FindProperty("cornerMirrorLQ").objectReferenceValue = loftMirrorLQ;
            soEnv.FindProperty("windowMirrorHQ").objectReferenceValue = windowMirrorHQ;
            soEnv.FindProperty("windowMirrorLQ").objectReferenceValue = windowMirrorLQ;
            soEnv.FindProperty("windowMirrorVLQ").objectReferenceValue = windowMirrorVLQ;
            soEnv.FindProperty("statusText").objectReferenceValue = envStatusText;
            soEnv.FindProperty("cornerMirrorStatusText").objectReferenceValue = loftMirrorStatusText;
            SerializedProperty bdRendsProp = soEnv.FindProperty("balconyDeckRenderers");
            SerializedProperty bdIdxProp = soEnv.FindProperty("balconyDeckMatIndices");
            bdRendsProp.arraySize = balconyDeckRends.Count;
            bdIdxProp.arraySize = balconyDeckMatIdx.Count;
            for (int bdi = 0; bdi < balconyDeckRends.Count; bdi++)
            {
                bdRendsProp.GetArrayElementAtIndex(bdi).objectReferenceValue = balconyDeckRends[bdi];
                bdIdxProp.GetArrayElementAtIndex(bdi).intValue = balconyDeckMatIdx[bdi];
            }
            soEnv.FindProperty("loftSkylightRenderer").objectReferenceValue = loftSkylightRend;
            soEnv.FindProperty("guestCounter").objectReferenceValue = guestCounter;
            soEnv.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(envCtrl);

            // Row 3: Panoramic Window Mirror (4 tiers: HQ Full / LQ Transparent Window / VLQ Gray / OFF) — right beside this panel!
            CreateEditorialText("Lbl_WindowMirror", ctrlPanel.transform, new Vector3(0f, -0.145f, -0.012f), Vector3.zero,
                "落地窗全景大镜  ·  WINDOW MIRROR", 1.24f, 0.08f, HexColor("#D9B26F"), Color.clear,
                TextAnchor.MiddleLeft, 12, 16, FontStyle.Normal, 420f);
            CreateInteractButton("Btn_WindowMirror_HQ", ctrlPanel.transform, new Vector3(-0.465f, -0.285f, -0.02f), Vector3.zero,
                new Vector3(0.295f, 0.19f, 0.04f), mats["BtnOrange"], "HQ", envCtrl, "SetWindowMirrorHQ");
            CreateInteractButton("Btn_WindowMirror_LQ", ctrlPanel.transform, new Vector3(-0.155f, -0.285f, -0.02f), Vector3.zero,
                new Vector3(0.295f, 0.19f, 0.04f), mats["Brass"], "LQ 透窗", envCtrl, "SetWindowMirrorLQ");
            CreateInteractButton("Btn_WindowMirror_VLQ", ctrlPanel.transform, new Vector3(0.155f, -0.285f, -0.02f), Vector3.zero,
                new Vector3(0.295f, 0.19f, 0.04f), mats["Steel"], "VLQ 灰底", envCtrl, "SetWindowMirrorVLQ");
            CreateInteractButton("Btn_WindowMirror_Off", ctrlPanel.transform, new Vector3(0.465f, -0.285f, -0.02f), Vector3.zero,
                new Vector3(0.295f, 0.19f, 0.04f), mats["Steel"], "关", envCtrl, "SetWindowMirrorOff");

            // Dedicated 3-button walnut-and-brass switch mounted beside the 2F Loft Standing Arched Mirror!
            CreateInteractButton("Btn_LoftMirror_HQ", loftMirrorPanel.transform, new Vector3(-0.205f, -0.06f, -0.022f), Vector3.zero,
                new Vector3(0.185f, 0.145f, 0.026f), mats["BtnOrange"], "HQ", envCtrl, "SetLoftMirrorHQ");
            CreateInteractButton("Btn_LoftMirror_LQ", loftMirrorPanel.transform, new Vector3(0.00f, -0.06f, -0.022f), Vector3.zero,
                new Vector3(0.185f, 0.145f, 0.026f), mats["Brass"], "LQ", envCtrl, "SetLoftMirrorLQ");
            CreateInteractButton("Btn_LoftMirror_Off", loftMirrorPanel.transform, new Vector3(0.205f, -0.06f, -0.022f), Vector3.zero,
                new Vector3(0.185f, 0.145f, 0.026f), mats["Steel"], "关", envCtrl, "SetLoftMirrorOff");

            // Row 4: Ambient White-Noise Volume & Local Vinyl Crackle 3-Mode Toggle (4-button symmetric grid matching Row 3!)
            CreateEditorialText("Lbl_AmbientVol", ctrlPanel.transform, new Vector3(0f, -0.475f, -0.012f), Vector3.zero,
                "环境音 & 黑胶炒豆声  ·  AMBIENT & CRACKLE", 1.24f, 0.08f, HexColor("#B6ADA1"), Color.clear,
                TextAnchor.MiddleLeft, 12, 16, FontStyle.Normal, 420f);
            CreateInteractButton("Btn_AmbVolDown", ctrlPanel.transform, new Vector3(-0.465f, -0.615f, -0.02f), Vector3.zero,
                new Vector3(0.295f, 0.19f, 0.04f), mats["Steel"], "雨声 -", envCtrl, "AmbientVolumeDown");
            CreateInteractButton("Btn_AmbMute", ctrlPanel.transform, new Vector3(-0.155f, -0.615f, -0.02f), Vector3.zero,
                new Vector3(0.295f, 0.19f, 0.04f), mats["DarkWood"], "静音", envCtrl, "ToggleAmbientMute");
            CreateInteractButton("Btn_AmbVolUp", ctrlPanel.transform, new Vector3(0.155f, -0.615f, -0.02f), Vector3.zero,
                new Vector3(0.295f, 0.19f, 0.04f), mats["Brass"], "雨声 +", envCtrl, "AmbientVolumeUp");
            CreateInteractButton("Btn_VinylCrackle", ctrlPanel.transform, new Vector3(0.465f, -0.615f, -0.02f), Vector3.zero,
                new Vector3(0.295f, 0.19f, 0.04f), mats["BtnOrange"], "炒豆声", envCtrl, "CycleVinylCrackle");

            // #1708 Surprise 4: West Window Sill Brushed-Brass Wish Bell + Starry Tokyo Tower Shooting Stars!
            SetupTokyoWishBellAndShootingStar(loungeRoot.transform, envCtrl, mats);
            // Sprint 8 S8.2 & S8.3: Vintage Hanging "OPEN · 营业中" Window Neon Sign + Interactive Brass Pyramid Metronome!
            SetupOpenWindowNeonSign(westWindow.transform, nightAccentGroup.transform, mats);
            SetupWindowSillMetronome(loungeRoot.transform, mats);
            // Sprint 13 S13.1: Interactive Glass-Walled Tabletop Ethanol Hearth on open North-West West_SillBench span!
            SetupTabletopHearth(loungeRoot.transform, mats);

            // Sprint 11 S11.3: Upgraded 5-channel Vintage Tube Radio w/ smooth-sliding glowing orange analog dial needle & VRCSpatialAudioSource!
            if (vintageRadioObj != null)
            {
                if (PrefabUtility.IsPartOfPrefabInstance(vintageRadioObj))
                    PrefabUtility.UnpackPrefabInstance(vintageRadioObj, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                // Remove baked static Radio_DialNeedle from FBX so our live sliding Radio_TuningNeedle has zero duplicate artifact!
                Transform oldNeedle = vintageRadioObj.transform.Find("Radio_DialNeedle");
                if (oldNeedle != null) Object.DestroyImmediate(oldNeedle.gameObject);

                GameObject liveNeedle = CreatePbBox("Radio_TuningNeedle", vintageRadioObj.transform,
                    new Vector3(-0.076f, 0.072f, 0.096f), new Vector3(0.006f, 0.046f, 0.005f), mats["NeonOpenOrange"], false, false);
                GameObjectUtility.SetStaticEditorFlags(liveNeedle, 0);

                BoxCollider radioCol = vintageRadioObj.AddComponent<BoxCollider>();
                radioCol.center = new Vector3(0f, 0.14f, 0f);
                radioCol.size = new Vector3(0.44f, 0.28f, 0.24f);
                AudioSource rClickSrc = CreateOneShotAudioSource(vintageRadioObj, "Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav", 0.55f, 8.0f);
                Text radioDial = CreateWorldSign("Radio_DialReadout", vintageRadioObj.transform,
                    new Vector3(0f, 0.31f, 0f), new Vector3(0f, 180f, 0f),
                    "FM 88.8 · 深夜小酒馆", 0.40f, 0.075f, HexColor("#FFE4B0"), new Color(0.10f, 0.09f, 0.08f, 0.88f));
                VintageRadioTuner radioTuner = vintageRadioObj.AddUdonSharpComponent<VintageRadioTuner>();
                SerializedObject soRad = new SerializedObject(radioTuner);
                soRad.FindProperty("environmentController").objectReferenceValue = envCtrl;
                soRad.FindProperty("clickAudio").objectReferenceValue = rClickSrc;
                soRad.FindProperty("dialLabel").objectReferenceValue = radioDial;
                soRad.FindProperty("tuningNeedle").objectReferenceValue = liveNeedle.transform;
                soRad.FindProperty("needleSpanX").floatValue = 0.076f;
                soRad.FindProperty("needleSmoothSpeed").floatValue = 9.0f;
                soRad.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(radioTuner);
            }

            // =========================================================================
            // 7. SOUTH ENTRANCE SPAWN: OFFICIAL 3D 「基米天堂」 CHANNEL LETTERS, POSTER & MUSEUM CONTRIBUTORS PLAQUE
            // =========================================================================
            // Sculpted Official 3D Hachimi Icon + Glowing 「基米天堂」 Channel Letters floating cleanly on the warm cream wall!
            SpawnHero("Hero_Logo3D_Hachimi", "Logo3D_EntranceHero", decorRoot.transform,
                new Vector3(-3.82f, 3.08f, -4.84f), Quaternion.identity, Vector3.one * 1.28f, mats, true);
            // Clean architectural brushed-brass accent bar & subtitle flush on Wall_South (-5.00), cleanly East of Boutique Entry Door!
            CreatePbBox("Entrance_BrassRule", decorRoot.transform, new Vector3(-3.65f, 2.50f, -4.985f),
                new Vector3(2.46f, 0.024f, 0.03f), mats["Brass"], true, false);
            CreateWorldSign("Sign_EntranceTagline", decorRoot.transform, new Vector3(-3.65f, 2.32f, -4.975f), new Vector3(0f, 180f, 0f),
                "基米黑胶唱片行  ·  HACHIMI VINYL LOUNGE  ·  HACHIMI.WORLD", 2.48f, 0.20f, HexColor("#2B2620"), new Color(0.92f, 0.89f, 0.84f, 0.0f));
            // Sprint 8 S8.1: Boutique Walnut & 6-Pane Backlit Glass Entry Door + Articulated Twin Brass Shopkeeper Chime!
            SetupBoutiqueEntryDoor(decorRoot.transform, mats);
            // Sprint 12 S12.1, S12.2, S12.3 & S12.4: Gooseneck Kettle, Entrance Doormat, Brass Wayfinding Plaques & QRD Acoustic Diffuser!
            SetupSprint12MicroCraft(decorRoot.transform, archRoot.transform, mats);
            // Sprint 14 S14.2: Framed Collector "PLATINUM · 基米天堂 100万播放纪念" 12" Vinyl Award stacked 58cm above EastWall_QrdDiffuser!
            SetupPlatinumRecordAward(decorRoot.transform, mats);
            // Sprint 15 S15.3: Bespoke Machined-Brass Vinyl Record Stabilizer Weight Puck dead-flush on BarCounter_Hero beside Hero_Turntable!
            SpawnHero("Hero_VinylWeightPuck", "Bar_VinylWeightPuck", decorRoot.transform,
                new Vector3(4.020f, 1.075f, 1.980f), Quaternion.Euler(0f, 15f, 0f), Vector3.one, mats, true);
            // Sprint 21 S21.3: Interactive Carbon-Fiber Anti-Static Vinyl Cleaning Brush dead-flush beside Weight Puck & Turntable!
            SetupBarVinylBrush(decorRoot.transform, mats);
            // Sprint 17 S17.1: Synced Boutique Brass Countertop Service Bell at guest-facing SW Bar corner (4.020, 1.075, 0.440)!
            SetupBarServiceBell(decorRoot.transform, mats);
            // #1704: Entrance Website QR & One-Click Copy Portal Plaque flush on Wall_South + Flat-Base Bar QR Card!
            SetupWebsitePortalPlaque(decorRoot.transform, new Vector3(-4.06f, 1.50f, -4.952f), new Vector3(0f, 180f, 0f), mats);
            SetupBarMiniQrCard(decorRoot.transform, new Vector3(4.28f, 1.075f, 0.305f), new Vector3(0f, 90f, 0f), mats);
            SetupHachimiShowcasePhones(decorRoot.transform, mats);
            CreateFramedArt("Poster_Entrance_Hachimi", decorRoot.transform,
                new Vector3(-1.52f, 2.24f, -4.95f), new Vector3(0f, 180f, 0f), 1.00f, 1.34f, mats["DarkWood"], mats["PosterLounge"]);

            // Museum-Grade Editorial Contributors Gallery Plaque flush on Wall_South (-5.00)!
            GameObject contribRoot = new GameObject("Contributors_GalleryPlaque");
            contribRoot.transform.SetParent(decorRoot.transform, false);
            contribRoot.transform.position = new Vector3(0.36f, 2.18f, -4.942f);
            contribRoot.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            contribRoot.transform.localScale = Vector3.one * 0.90f;
            CreatePbBox("Contrib_OuterWalnutFrame", contribRoot.transform, new Vector3(0f, 0f, 0.036f), new Vector3(2.30f, 1.72f, 0.056f), mats["DarkWood"], true, false);
            CreatePbBox("Contrib_InnerBrassTrim", contribRoot.transform, new Vector3(0f, 0f, 0.002f), new Vector3(2.18f, 1.60f, 0.010f), mats["Brass"], true, false);
            CreatePbBox("Contrib_ObsidianBack", contribRoot.transform, new Vector3(0f, 0f, -0.008f), new Vector3(2.10f, 1.52f, 0.008f), matOledBack, true, false);
            CreatePbBox("Contrib_BrassDivider", contribRoot.transform, new Vector3(0f, 0.14f, -0.015f), new Vector3(1.86f, 0.008f, 0.004f), mats["Brass"], true, false);
            CreatePbBox("Contrib_TopPictureLight", contribRoot.transform, new Vector3(0f, 0.94f, -0.08f), new Vector3(0.88f, 0.04f, 0.05f), mats["Brass"], true, false);
            CreatePbBox("Contrib_TopLightGlow", nightAccentGroup.transform, new Vector3(0.36f, 3.00f, -4.82f), new Vector3(0.68f, 0.02f, 0.025f), mats["WarmBulb"], true, false);

            CreateEditorialText("Contrib_Eyebrow", contribRoot.transform, new Vector3(0f, 0.59f, -0.018f), Vector3.zero,
                "HACHIMI WORLD   ·   HALL OF FAME", 1.86f, 0.11f, HexColor("#D9B26F"), Color.clear,
                TextAnchor.MiddleLeft, 15, 21, FontStyle.Normal, 380f);
            Text contributorsWallText = CreateEditorialText("Sign_ContributorsWall", contribRoot.transform, new Vector3(0f, 0.44f, -0.018f), Vector3.zero,
                "开源贡献者荣誉墙", 1.86f, 0.20f, HexColor("#FAF5EC"), Color.clear,
                TextAnchor.MiddleLeft, 24, 38, FontStyle.Bold, 380f);
            Text contribNamesText = CreateEditorialText("Contrib_NamesLine", contribRoot.transform, new Vector3(0f, 0.26f, -0.018f), Vector3.zero,
                "社区贡献者  <color=#8C8275>·</color>  <color=#E8DFD2>加载中...</color>", 1.86f, 0.14f, HexColor("#B6ADA1"), Color.clear,
                TextAnchor.MiddleLeft, 15, 22, FontStyle.Normal, 380f);
            Text contribLeftCol = CreateEditorialText("Contrib_LeftCol", contribRoot.transform, new Vector3(-0.47f, -0.23f, -0.018f), Vector3.zero,
                "<color=#FF8A3D><b>01</b></color>  加载中...", 0.92f, 0.70f, HexColor("#F2ECE2"), Color.clear,
                TextAnchor.UpperLeft, 15, 22, FontStyle.Normal, 380f, 1.78f);
            Text contribRightCol = CreateEditorialText("Contrib_RightCol", contribRoot.transform, new Vector3(0.47f, -0.23f, -0.018f), Vector3.zero,
                "<color=#FF8A3D><b>02</b></color>  ...", 0.92f, 0.70f, HexColor("#F2ECE2"), Color.clear,
                TextAnchor.UpperLeft, 15, 22, FontStyle.Normal, 380f, 1.78f);
            CreateEditorialText("Contrib_FooterNote", contribRoot.transform, new Vector3(0f, -0.64f, -0.018f), Vector3.zero,
                "实时同步自 hachimi.world  ·  感谢每一位基米天堂开源贡献者", 1.86f, 0.10f, HexColor("#7D7468"), Color.clear,
                TextAnchor.MiddleLeft, 13, 17, FontStyle.Normal, 380f);

            // =========================================================================
            // 8. FLOATING OAK STAIRS (WITH BRASS HANDRAIL), COZY ATTIC LOFT & CANDLELIT 404 SHRINE
            // =========================================================================
            CreatePbBox("Loft_Deck", loftRoot.transform, new Vector3(4.30f, 2.72f, -3.05f), new Vector3(5.35f, 0.22f, 3.85f), mats["Walnut"], true);
            // Expanded Loft_Rug (X=[2.78, 6.76], Z=[-4.60, -1.90]) so Loft_SideTable East legs AND Loft_PottedPlant sit 100% evenly on top of rug (Y=2.858)!
            CreatePbBox("Loft_Rug", loftRoot.transform, new Vector3(4.77f, 2.845f, -3.25f), new Vector3(3.98f, 0.025f, 2.70f), mats["Rug"], true, false);
            CreatePbBox("Loft_SteelColumn", loftRoot.transform, new Vector3(1.72f, 1.36f, -1.24f), new Vector3(0.14f, 2.72f, 0.14f), mats["Steel"], true);
            // Complete wrap-around Brass & Steel Loft Guardrail + Photorealistic Pine Garlands cleanly offset above top rail (ZERO Z-fight!)
            CreatePbBox("Loft_RailTop", loftRoot.transform, new Vector3(4.92f, 3.78f, -1.18f), new Vector3(4.05f, 0.06f, 0.09f), mats["Brass"], true);
            GameObject loftGarlandN = SpawnHero("Hero_ChristmasGarland", "Loft_ChristmasGarland", loftRoot.transform,
                new Vector3(4.92f, 3.815f, -1.17f), Quaternion.identity, Vector3.one, mats, false);
            CollectEmissiveSlots(loftGarlandN, "fairy", s6FairyRends, s6FairyMatIdx);
            GameObject loftGarlandW = SpawnHero("Hero_ChristmasGarland_West", "Loft_ChristmasGarland_West", loftRoot.transform,
                new Vector3(1.745f, 3.815f, -3.02f), Quaternion.identity, Vector3.one, mats, false);
            CollectEmissiveSlots(loftGarlandW, "fairy", s6FairyRends, s6FairyMatIdx);
            CreatePbBox("Loft_RailMid", loftRoot.transform, new Vector3(4.92f, 3.30f, -1.18f), new Vector3(4.05f, 0.04f, 0.05f), mats["Steel"], true);
            for (int rp = 0; rp < 5; rp++)
            {
                CreatePbBox($"Loft_RailPost_{rp:00}", loftRoot.transform, new Vector3(2.95f + rp * 0.98f, 3.30f, -1.18f), new Vector3(0.05f, 0.96f, 0.05f), mats["Steel"], true);
            }
            // West Mezzanine Guardrail along X = 1.69 connecting StairHandrail_Brass cleanly back to the South wall!
            CreatePbBox("Loft_WestRailTop", loftRoot.transform, new Vector3(1.69f, 3.78f, -3.05f), new Vector3(0.09f, 0.06f, 3.80f), mats["Brass"], true);
            CreatePbBox("Loft_WestRailMid", loftRoot.transform, new Vector3(1.69f, 3.30f, -3.05f), new Vector3(0.05f, 0.04f, 3.80f), mats["Steel"], true);
            for (int wp = 0; wp < 4; wp++)
            {
                CreatePbBox($"Loft_WestRailPost_{wp:00}", loftRoot.transform, new Vector3(1.69f, 3.30f, -2.08f - wp * 0.94f), new Vector3(0.05f, 0.96f, 0.05f), mats["Steel"], true);
            }

            // DREAMY ATTIC LOFT CAT-NEST: Plush Warm Cream Sofa + Low Walnut Chabudai Table + Star Projector (all seated cleanly ON TOP of Loft_Rug Y=2.858m!)
            SpawnCC0("Sofa_01", "Loft_AtticSofa", loftRoot.transform,
                new Vector3(4.75f, 2.858f, -4.18f), Quaternion.identity, Vector3.one * 1.12f, matSofa, true);
            CreateVrcSeat("Seat_LoftSofa_Left", loftRoot.transform,
                new Vector3(4.32f, 3.24f, -4.08f), 0f, new Vector3(4.32f, 2.88f, -3.35f), new Vector3(0.46f, 0.06f, 0.42f));
            CreateVrcSeat("Seat_LoftSofa_Right", loftRoot.transform,
                new Vector3(5.18f, 3.24f, -4.08f), 0f, new Vector3(5.18f, 2.88f, -3.35f), new Vector3(0.46f, 0.06f, 0.42f));
            // Clean Individual Sculpted Throw Pillows seated ON TOP of Loft_AtticSofa cushion (Y=3.290m), clear of blanket & tucked cleanly!
            SpawnHero("Hero_ThrowPillow", "Loft_ThrowPillow_West", loftRoot.transform,
                new Vector3(4.46f, 3.290f, -4.24f), Quaternion.Euler(-12f, 12f, 0f), Vector3.one * 0.84f, mats, true, mats["PillowOlive"]);
            SpawnHero("Hero_ThrowPillow", "Loft_ThrowPillow_East", loftRoot.transform,
                new Vector3(5.24f, 3.290f, -4.24f), Quaternion.Euler(-12f, -16f, 0f), Vector3.one * 0.84f, mats, true, mats["PillowCream"]);
            // Sprint 2: Sculpted Oatmeal-Cream Knitted Cashmere Throw Blanket draped cleanly over Loft Sofa East armrest!
            SpawnHero("Hero_SofaThrowBlanket", "Loft_SofaThrowBlanket", loftRoot.transform,
                new Vector3(4.75f, 2.858f, -4.18f), Quaternion.identity, Vector3.one * 1.12f, mats, true, mats["PillowCream"]);

            SpawnCC0Auto("round_wooden_table_01", "Loft_LowTable", loftRoot.transform,
                new Vector3(4.75f, 2.858f, -2.72f), Quaternion.identity, new Vector3(0.62f, 0.40f, 0.62f), true, true);
            SpawnCC0Auto("book_encyclopedia_set_01", "Loft_TableBooks", loftRoot.transform,
                new Vector3(4.92f, 3.258f, -2.56f), Quaternion.Euler(0f, -28f, 0f), Vector3.one * 0.48f, true, false);
            SetupInteractiveDrink("Hero_DrinkLatte", "LoftDrink_Latte_01", loftRoot.transform,
                new Vector3(4.52f, 3.258f, -2.52f), Quaternion.Euler(0f, -25f, 0f), mats);
            // Sculpted Walnut Studio Monitor Headphones on the 2F Loft Chabudai (instant private Hi-Fi attic listening nook!)
            SpawnHero("Hero_StudioHeadphones", "Loft_TableHeadphones", loftRoot.transform,
                new Vector3(4.56f, 3.258f, -2.90f), Quaternion.Euler(0f, 42f, 0f), Vector3.one * 0.86f, mats, true);
            // #1729 Interactive Celestial Star-Dome Projector on 2F Loft Low Table (click to cast drifting ceiling starlight canopy & constellations!)
            GameObject loftConstellationDome = SetupLoftStarProjector(loftRoot.transform, new Vector3(4.86f, 3.258f, -2.86f), mats);

            // Framed Bespoke Attic Nocturne & Rainy Vinyl Posters mounted flush against South & East Loft Walls!
            CreateFramedArt("Poster_Loft_Nocturne", loftRoot.transform,
                new Vector3(4.75f, 4.18f, -4.95f), new Vector3(0f, 180f, 0f), 1.00f, 1.32f, mats["DarkWood"], mats["PosterLoft"]);
            CreateFramedArt("Poster_Loft_EastWall", loftRoot.transform,
                new Vector3(6.95f, 4.12f, -3.05f), new Vector3(0f, 90f, 0f), 0.85f, 1.12f, mats["DarkWood"], mats["PosterMidnight"]);

            // REAL 3D Extruded 「基米天堂」 Glowing Channel Letters mounted cleanly proud & clear below top garland swags!
            SpawnHero("Hero_Logo3D_Hachimi", "Logo3D_LoftBalcony", loftRoot.transform,
                new Vector3(4.42f, 3.24f, -1.03f), Quaternion.identity, Vector3.one * 0.72f, mats, true);
            CreatePbBox("Logo3D_MountPin_L", loftRoot.transform, new Vector3(3.98f, 3.30f, -1.11f), new Vector3(0.024f, 0.024f, 0.14f), mats["Brass"], true, false);
            CreatePbBox("Logo3D_MountPin_R", loftRoot.transform, new Vector3(4.86f, 3.30f, -1.11f), new Vector3(0.024f, 0.024f, 0.14f), mats["Brass"], true, false);
            // Sprint 5 S5.1: Cozy Sculpted Woven Floor Pouf seated dead-flush ON Loft_Rug (Y=2.858m -> origin Y=2.993m!) + 17th VRCStation!
            GameObject loftPouf = SpawnHero("Hero_FloorPouf", "Loft_FloorPouf", loftRoot.transform,
                new Vector3(3.38f, 2.993f, -2.92f), Quaternion.Euler(0f, 35f, 0f), Vector3.one, mats, true);
            AddTightLocalBoxCollider(loftPouf, 0.01f);
            CreateVrcSeat("Seat_Loft_FloorPouf", loftRoot.transform,
                new Vector3(3.38f, 3.118f, -2.92f), 58f, new Vector3(3.38f, 2.88f, -2.32f), new Vector3(0.38f, 0.06f, 0.38f));
            // Sprint 16 S16.3: Bespoke Walnut & Brushed-Brass Vintage Stargazing Telescope on flat bare walnut Loft_Deck!
            SetupLoftBrassTelescope(loftRoot.transform, mats);
            // Sprint 17 S17.2: Interactive Flippable Golden-Sand Brass Hourglass on Loft_LowTable (4.730, 3.258, -2.620)!
            SetupLoftBrassHourglass(loftRoot.transform, mats);

            // Sprint 5 S5.2: Backlit Recessed Walnut Wall Vinyl Niche on 2F Loft East Wall (3 collector LPs + warm micro-LED!)
            GameObject loftNiche = new GameObject("Loft_EastVinylNiche");
            loftNiche.transform.SetParent(loftRoot.transform, false);
            loftNiche.transform.position = new Vector3(6.925f, 4.02f, -1.94f);
            CreatePbBox("LoftNiche_Back",   loftNiche.transform, new Vector3( 0.062f,  0.00f,  0.00f), new Vector3(0.016f, 0.42f, 0.86f), mats["DarkWood"], true, false);
            CreatePbBox("LoftNiche_Top",    loftNiche.transform, new Vector3( 0.000f,  0.20f,  0.00f), new Vector3(0.140f, 0.022f, 0.86f), mats["Walnut"], true, false);
            CreatePbBox("LoftNiche_Bot",    loftNiche.transform, new Vector3( 0.000f, -0.20f,  0.00f), new Vector3(0.140f, 0.026f, 0.86f), mats["Walnut"], true, false);
            CreatePbBox("LoftNiche_SideN",  loftNiche.transform, new Vector3( 0.000f,  0.00f,  0.419f), new Vector3(0.140f, 0.42f, 0.022f), mats["Walnut"], true, false);
            CreatePbBox("LoftNiche_SideS",  loftNiche.transform, new Vector3( 0.000f,  0.00f, -0.419f), new Vector3(0.140f, 0.42f, 0.022f), mats["Walnut"], true, false);
            CreatePbBox("LoftNiche_LipBar", loftNiche.transform, new Vector3(-0.056f, -0.178f, 0.00f), new Vector3(0.012f, 0.018f, 0.82f), mats["Brass"], true, false);
            CreatePbBox("LoftNiche_MicroLED", loftNiche.transform, new Vector3(-0.015f, 0.184f, 0.00f), new Vector3(0.014f, 0.009f, 0.78f), mats["WarmAmberLed"], true, false);
            int[] nicheCoverIds = { 2, 9, 15 };
            for (int nc = 0; nc < nicheCoverIds.Length; nc++)
            {
                float nz = -0.265f + nc * 0.265f;
                GameObject nLp = CreatePbBox($"LoftNiche_LP_{nc:00}", loftNiche.transform,
                    new Vector3(0.008f, -0.058f, nz), new Vector3(0.012f, 0.245f, 0.245f), mats["DarkWood"], true, false);
                nLp.transform.localRotation = Quaternion.Euler(0f, 0f, -7f);
                GameObject nArt = GameObject.CreatePrimitive(PrimitiveType.Quad);
                nArt.name = $"LoftNiche_LPArt_{nc:00}";
                nArt.transform.SetParent(nLp.transform, false);
                nArt.transform.localPosition = new Vector3(-0.009f, 0f, 0f);
                nArt.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                nArt.transform.localScale = new Vector3(0.238f, 0.238f, 1f);
                Object.DestroyImmediate(nArt.GetComponent<Collider>());
                string ncTex = $"Assets/_HachimiWorld/Textures/MockCovers/MockCover_{nicheCoverIds[nc]:00}.png";
                nArt.GetComponent<MeshRenderer>().sharedMaterial = CreatePbrMat($"Mat_LoftNicheCover_{nc:00}", ncTex, null, null, "#FFFFFF", 0.0f, 0.24f, Vector2.one);
                GameObjectUtility.SetStaticEditorFlags(nArt, RoomStaticFlags);
            }

            // Sculpted Mid-Century Walnut Nightstand flush ON Loft_Rug (Y=2.858m) + Centered Amber Lamp & Succulent with generous margin (wicker basket purged!)
            GameObject loftNightstand = SpawnHero("Hero_LoftNightstand", "Loft_SideTable", loftRoot.transform,
                new Vector3(6.35f, 2.858f, -3.95f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 1.05f, mats, true);
            AddTightLocalBoxCollider(loftNightstand, 0.01f);
            // Sprint 5 S5.3: Upgraded 3-Mode Local Cozy Mood Dimmer (明亮阅读 -> 微醺暖光 -> 助眠星空, MPB Halo dimming, 0 realtime lights!)
            HachimiStarProjector loftStarProjComp = loftRoot.GetComponentInChildren<HachimiStarProjector>(true);
            SetupLoftMoodDimmer(loftRoot.transform, envCtrl, loftStarProjComp, loftHaloObj, mats);
            GameObject loftLamp = SpawnHero("Hero_LoftGlassLamp", "Loft_MidCenturyDeskLamp", loftRoot.transform,
                new Vector3(6.37f, 3.425f, -4.04f), Quaternion.identity, Vector3.one * 1.04f, mats, false);
            SetupToggleLamp(loftLamp);
            SpawnCC0Auto("potted_plant_02", "Loft_PottedPlant", loftRoot.transform,
                new Vector3(6.24f, 2.858f, -2.26f), Quaternion.Euler(0f, -135f, 0f), Vector3.one * 0.88f, true, true);
            SpawnCC0Auto("potted_plant_04", "Loft_TableSucculent", loftRoot.transform,
                new Vector3(6.32f, 3.425f, -3.81f), Quaternion.identity, Vector3.one * 0.85f, true, false);

            // Compact Walnut Floor Vinyl Crate seated flush ON TOP of Loft_Rug (Y=2.858m) beside the sofa armrest — holds 7 colorful collector LPs!
            GameObject loftCrate = new GameObject("Loft_FloorVinylCrate");
            loftCrate.transform.SetParent(loftRoot.transform, false);
            loftCrate.transform.position = new Vector3(3.52f, 2.858f, -4.22f);
            loftCrate.transform.rotation = Quaternion.Euler(0f, 16f, 0f);
            CreatePbBox("LoftCrate_Floor", loftCrate.transform, new Vector3(0f, 0.012f, 0f), new Vector3(0.38f, 0.024f, 0.36f), mats["Walnut"], true, false);
            CreatePbBox("LoftCrate_SideL", loftCrate.transform, new Vector3(-0.18f, 0.145f, 0f), new Vector3(0.022f, 0.25f, 0.36f), mats["Walnut"], true, false);
            CreatePbBox("LoftCrate_SideR", loftCrate.transform, new Vector3(0.18f, 0.145f, 0f), new Vector3(0.022f, 0.25f, 0.36f), mats["Walnut"], true, false);
            CreatePbBox("LoftCrate_FrontRailLow", loftCrate.transform, new Vector3(0f, 0.075f, 0.172f), new Vector3(0.38f, 0.075f, 0.018f), mats["Walnut"], true, false);
            CreatePbBox("LoftCrate_FrontRailTop", loftCrate.transform, new Vector3(0f, 0.195f, 0.172f), new Vector3(0.38f, 0.068f, 0.018f), mats["Walnut"], true, false);
            CreatePbBox("LoftCrate_BackWall", loftCrate.transform, new Vector3(0f, 0.145f, -0.172f), new Vector3(0.38f, 0.25f, 0.018f), mats["Walnut"], true, false);
            CreatePbBox("LoftCrate_BrassStrip", loftCrate.transform, new Vector3(0f, 0.195f, 0.183f), new Vector3(0.24f, 0.014f, 0.008f), mats["Brass"], true, false);
            int[] crateCoverIds = { 1, 4, 7, 10, 14, 18 };
            for (int cIdx = 0; cIdx < crateCoverIds.Length; cIdx++)
            {
                float cz = -0.125f + cIdx * 0.050f;
                GameObject lp = CreatePbBox($"LoftCrate_LP_{cIdx:00}", loftCrate.transform,
                    new Vector3(0f, 0.185f, cz), new Vector3(0.32f, 0.32f, 0.010f), mats["DarkWood"], true, false);
                lp.transform.localRotation = Quaternion.Euler(-4f, 0f, 0f);
                GameObject lpFront = GameObject.CreatePrimitive(PrimitiveType.Quad);
                lpFront.name = $"LoftCrate_LPArt_{cIdx:00}";
                lpFront.transform.SetParent(lp.transform, false);
                lpFront.transform.localPosition = new Vector3(0f, 0f, 0.0085f);
                lpFront.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                lpFront.transform.localScale = new Vector3(0.312f, 0.312f, 1f);
                Object.DestroyImmediate(lpFront.GetComponent<Collider>());
                string cTex = $"Assets/_HachimiWorld/Textures/MockCovers/MockCover_{crateCoverIds[cIdx]:00}.png";
                lpFront.GetComponent<MeshRenderer>().sharedMaterial = CreatePbrMat($"Mat_LoftCrateCover_{cIdx:00}", cTex, null, null, "#FFFFFF", 0.0f, 0.26f, Vector2.one);
                GameObjectUtility.SetStaticEditorFlags(lpFront, RoomStaticFlags);
            }

            // Physically Anchored Ceiling Edison Fairy Strings spanning CeilingBeam_03 (2.60) -> CeilingBeam_04 (5.20) -> Wall_East (7.00) at Y=5.14m!
            SpawnHero("Hero_CeilingFairyString_Bay", "Loft_FairyStringLights", nightAccentGroup.transform,
                new Vector3(3.90f, 5.14f, -1.65f), Quaternion.identity, Vector3.one, mats, false);
            SpawnHero("Hero_CeilingFairyString_Wall", "Loft_FairyStringLights_East", nightAccentGroup.transform,
                new Vector3(6.10f, 5.14f, -1.65f), Quaternion.identity, Vector3.one, mats, false);

            // Walkable Floating Open-Riser Oak Stairs (X = 2.25, Z from +1.1 to -1.15) + Architectural Brass Handrail!
            GameObject stairsRoot = new GameObject("Stairs_OpenRiserOak");
            stairsRoot.transform.SetParent(loftRoot.transform);
            int stepCount = 11;
            float stairStartZ = 1.10f, stairEndZ = -1.15f, stairWidth = 1.12f, stairX = 2.25f;
            for (int i = 0; i < stepCount; i++)
            {
                float t = (i + 0.5f) / stepCount;
                float stepY = (i + 1) * (2.82f / stepCount);
                float stepZ = Mathf.Lerp(stairStartZ, stairEndZ, t);
                CreatePbBox($"OakTread_{i + 1:00}", stairsRoot.transform,
                    new Vector3(stairX, stepY - 0.04f, stepZ),
                    new Vector3(stairWidth, 0.08f, 0.26f), mats["Walnut"], true, false);
                // Sprint 1: Slender warm-amber micro-LED riser strip & aluminum diffuser tucked cleanly under front lip of each oak tread!
                CreatePbBox($"OakTread_LEDChannel_{i + 1:00}", stairsRoot.transform,
                    new Vector3(stairX, stepY - 0.084f, stepZ + 0.104f),
                    new Vector3(0.98f, 0.009f, 0.022f), mats["Steel"], true, false);
                CreatePbBox($"OakTread_LED_{i + 1:00}", stairsRoot.transform,
                    new Vector3(stairX, stepY - 0.091f, stepZ + 0.104f),
                    new Vector3(0.95f, 0.007f, 0.014f), mats["WarmAmberLed"], true, false);
            }
            // Black steel stair stringers + sleek brushed-brass side handrail + invisible smooth ramp collider
            GameObject rampObj = new GameObject("Stairs_WalkableRampCollider");
            rampObj.transform.SetParent(stairsRoot.transform);
            Vector3 rStart = new Vector3(stairX, 0f, stairStartZ);
            Vector3 rEnd = new Vector3(stairX, 2.82f, stairEndZ);
            rampObj.transform.position = (rStart + rEnd) * 0.5f + new Vector3(0f, -0.05f, 0f);
            float rLen = Vector3.Distance(rStart, rEnd);
            float rAngle = Mathf.Atan2(2.82f, Mathf.Abs(stairEndZ - stairStartZ)) * Mathf.Rad2Deg;
            rampObj.transform.rotation = Quaternion.Euler(rAngle, 0f, 0f);
            BoxCollider rampCol = rampObj.AddComponent<BoxCollider>();
            rampCol.size = new Vector3(stairWidth, 0.14f, rLen + 0.28f);
            CreatePbBox("StairStringer_Left", rampObj.transform, new Vector3(-0.46f, -0.10f, 0f), new Vector3(0.06f, 0.14f, rLen), mats["Steel"], true, false);
            CreatePbBox("StairStringer_Right", rampObj.transform, new Vector3(0.46f, -0.10f, 0f), new Vector3(0.06f, 0.14f, rLen), mats["Steel"], true, false);
            // Architectural Brushed-Brass Handrail & Steel Balusters aligned cleanly from floor to Loft_RailTop!
            Vector3 hStart = new Vector3(stairX - 0.56f, 0.98f, stairStartZ - 0.08f);
            Vector3 hEnd = new Vector3(stairX - 0.56f, 3.78f, -1.18f);
            Vector3 hMid = (hStart + hEnd) * 0.5f;
            GameObject handrailObj = CreatePbBox("StairHandrail_Brass", stairsRoot.transform, hMid,
                new Vector3(0.05f, 0.05f, Vector3.Distance(hStart, hEnd) + 0.06f), mats["Brass"], true, false);
            handrailObj.transform.rotation = Quaternion.LookRotation(hEnd - hStart);
            CreatePbBox("StairBaluster_Bot", stairsRoot.transform, new Vector3(hStart.x, 0.49f, hStart.z), new Vector3(0.042f, 0.98f, 0.042f), mats["Steel"], true, false);
            CreatePbBox("StairBaluster_Mid", stairsRoot.transform, new Vector3(hMid.x, hMid.y - 0.50f, hMid.z), new Vector3(0.042f, 1.00f, 0.042f), mats["Steel"], true, false);
            CreatePbBox("StairBaluster_Top", stairsRoot.transform, new Vector3(hEnd.x, 3.28f, hEnd.z), new Vector3(0.042f, 1.00f, 0.042f), mats["Steel"], true, false);
            // Sprint 1: Solid Brushed-Brass Handrail Mounting Saddle Brackets & Floor/Deck Base Flanges!
            CreatePbBox("StairBracket_Bot", stairsRoot.transform, new Vector3(hStart.x, hStart.y - 0.036f, hStart.z), new Vector3(0.072f, 0.042f, 0.076f), mats["Brass"], true, false);
            CreatePbBox("StairBracket_Mid", stairsRoot.transform, new Vector3(hMid.x, hMid.y - 0.036f, hMid.z), new Vector3(0.072f, 0.042f, 0.076f), mats["Brass"], true, false);
            CreatePbBox("StairBracket_Top", stairsRoot.transform, new Vector3(hEnd.x, hEnd.y - 0.036f, hEnd.z), new Vector3(0.072f, 0.042f, 0.076f), mats["Brass"], true, false);
            CreatePbBox("StairBaseFlange_Bot", stairsRoot.transform, new Vector3(hStart.x, 0.010f, hStart.z), new Vector3(0.095f, 0.020f, 0.095f), mats["Brass"], true, false);
            CreatePbBox("StairBaseFlange_Top", stairsRoot.transform, new Vector3(hEnd.x, 2.830f, hEnd.z), new Vector3(0.095f, 0.020f, 0.095f), mats["Brass"], true, false);

            // =========================================================================
            // CANDLELIT WOOD-SLAT SECRET 404 SHRINE ("404 · 哦马基立，页面没路多") BENEATH LOFT!
            // =========================================================================
            GameObject secretRoot = new GameObject("SecretRoom_404EasterEgg");
            secretRoot.transform.SetParent(loftRoot.transform);
            // Illuminated Floor-to-Ceiling Walnut Vinyl & Art-Book Archive Wall (Euler(-90, -90, 0) faces all 16 lit LP cubbies West into the Main Hall!)
            GameObject libWall = SpawnHero("Hero_UnderLoftLibraryWall", "UnderLoft_VinylLibraryWall", secretRoot.transform,
                new Vector3(3.86f, 0f, -3.55f), Quaternion.Euler(-90f, -90f, 0f), Vector3.one, mats, true);
            AddTightLocalBoxCollider(libWall, 0.01f);
            CreatePbBox("SecretWall_Header", secretRoot.transform, new Vector3(3.85f, 2.30f, -1.70f), new Vector3(0.18f, 0.68f, 0.96f), mats["DarkWood"], true);
            CreateWorldSign("Sign_Secret404_Hint", secretRoot.transform, new Vector3(3.72f, 2.02f, -1.72f), new Vector3(0f, 90f, 0f),
                "404 · 隐藏密室 →", 0.72f, 0.16f, HexColor("#DFB668"), new Color(0.10f, 0.09f, 0.08f, 0.94f));
            // Acoustic wood-slat accent wall (Y-scale 0.48 stays cleanly beneath the 2.72m Loft Deck with zero bleed-through!)
            SpawnHero("Hero_AcousticSlatPanel", "Secret_EastSlats", secretRoot.transform,
                new Vector3(6.92f, 0.96f, -3.45f), Quaternion.Euler(0f, -90f, 0f), new Vector3(1.1f, 0.48f, 1f), mats, true);
            CreatePbBox("Secret_WovenRug", secretRoot.transform, new Vector3(5.35f, 0.012f, -3.45f), new Vector3(2.55f, 0.014f, 2.35f), mats["Rug"], true, false);
            // Subtle warm ivory top cove accent only (removes loud orange side neon bars so under-loft shadow hierarchy stays calm & rich!)
            CreatePbBox("Secret_OrangeNeonBar", secretRoot.transform, new Vector3(6.84f, 2.42f, -3.45f), new Vector3(0.024f, 0.024f, 1.85f), mats["WarmBulb"], true, false);

            // Bespoke Framed "404 · SECRET LOUNGE" Cat Risograph Artwork + Flush Recessed Altar OLED Plaque!
            CreateFramedArt("Poster_Secret404_Shrine", secretRoot.transform,
                new Vector3(6.84f, 1.66f, -3.45f), new Vector3(0f, 90f, 0f), 0.86f, 1.14f, mats["Brass"], mats["Poster404"]);
            Text secret404PlaqueText = CreateEditorialText("Sign_Secret404_Plaque", secretRoot.transform, new Vector3(5.932f, 0.625f, -3.55f), new Vector3(0f, 90f, 0f),
                "404 · 哦马基立，页面没路多\n本房尚未有人打卡 · 点击左侧铜牌留念", 0.82f, 0.135f, HexColor("#FF9E52"), new Color(0.09f, 0.08f, 0.07f, 0.96f),
                TextAnchor.MiddleCenter, 10, 18, FontStyle.Bold, 520f, 1.18f);
            SetupSecret404EasterEgg(secretRoot.transform, secret404PlaqueText, mats);
            SetupSecret404PrivacyPanel(secretRoot.transform, Object.FindObjectOfType<TVManager>(), mats);

            // Hanging Vintage Lantern Chandelier anchored flush into Loft_Deck underside (Y=2.610m -> ZERO 5.9cm floating chain gap!)
            SpawnCC0Auto("lantern_chandelier_01", "Secret_HangingLantern", secretRoot.transform,
                new Vector3(5.35f, 2.040f, -3.45f), Quaternion.identity, Vector3.one * 0.65f, true, false);

            // Sculpted Rounded Fluted Walnut & Brass 404 Sanctum Altar Cabinet (replaces plain cube desk! Concept D!)
            GameObject altarCabinet = SpawnHero("Hero_404AltarCabinet", "Secret_AltarPedestal", secretRoot.transform,
                new Vector3(6.20f, 0.020f, -3.45f), Quaternion.Euler(0f, -90f, 0f), Vector3.one, mats, true);
            AddTightLocalBoxCollider(altarCabinet, 0.01f);
            GameObject shrineMambo = SpawnHero("Prop_MamboPatLamp", "Secret_MamboShrine", secretRoot.transform,
                new Vector3(6.18f, 0.740f, -2.94f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 1.24f, mats, false);
            BoxCollider shrineCol = shrineMambo.AddComponent<BoxCollider>();
            shrineCol.center = new Vector3(0f, 0.16f, 0f);
            shrineCol.size = new Vector3(0.28f, 0.32f, 0.28f);
            AttachMamboPatLamp(shrineMambo);
            GameObject shrineMamboHat = SpawnHero("Hero_SantaHat", "SecretMambo_SantaHat", shrineMambo.transform,
                shrineMambo.transform.position + new Vector3(0f, 0.24f, 0f), Quaternion.Euler(4f, -72f, -10f), Vector3.one * 0.80f, mats, false);
            if (shrineMamboHat != null)
            {
                shrineMamboHat.transform.localPosition = new Vector3(0f, 0.214f, 0f);
                shrineMamboHat.transform.localRotation = Quaternion.Euler(4f, 18f, -10f);
                shrineMamboHat.transform.localScale = Vector3.one * 0.76f;
            }
            GameObject secretCandles = SpawnCC0Auto("brass_candleholders", "Secret_AltarCandles", secretRoot.transform,
                new Vector3(6.24f, 0.740f, -3.86f), Quaternion.Euler(0f, 90f, 0f), Vector3.one * 0.28f, false, false);
            CollectEmissiveSlots(secretCandles, "flame", s6CandleFlames, s6CandleMatIdx);
            GameObject secretCassette = SpawnHero("Hero_404CassetteDeck", "Secret_AltarCassette", secretRoot.transform,
                new Vector3(6.18f, 0.740f, -3.30f), Quaternion.Euler(0f, -86f, 0f), Vector3.one * 0.90f, mats, false);
            SetupSecret404CassetteDeck(secretCassette);
            // Sprint 5 S5.5 + Sprint 6 #165: Strictly flat-base (0 deg) glowing retro "404 NOT FOUND" desk sign — unobstructed & clear of candles/cassette!
            GameObject badge404 = new GameObject("Secret404_MiniNeonBadge");
            badge404.transform.SetParent(secretRoot.transform, false);
            badge404.transform.position = new Vector3(6.12f, 0.740f, -3.60f);
            badge404.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            CreatePbBox("Badge404_WalnutBase", badge404.transform, new Vector3(0f, 0.009f, 0f), new Vector3(0.200f, 0.018f, 0.048f), mats["DarkWood"], true, false);
            CreatePbBox("Badge404_BrassFrame", badge404.transform, new Vector3(0f, 0.052f, 0.004f), new Vector3(0.192f, 0.072f, 0.022f), mats["Brass"], true, false);
            CreatePbBox("Badge404_DarkFace",   badge404.transform, new Vector3(0f, 0.052f, -0.005f), new Vector3(0.178f, 0.058f, 0.010f), mats["Steel"], true, false);
            CreateEditorialText("Badge404_NeonTitle", badge404.transform, new Vector3(0f, 0.060f, -0.013f), Vector3.zero,
                "404 NOT FOUND", 0.172f, 0.032f, HexColor("#FF8A38"), Color.clear,
                TextAnchor.MiddleCenter, 10, 21, FontStyle.Bold, 700f);
            Text badgeSubTxt = CreateEditorialText("Badge404_NeonSub", badge404.transform, new Vector3(0f, 0.037f, -0.013f), Vector3.zero,
                "SECRET SANCTUM · 404", 0.174f, 0.018f, HexColor("#7EE8E8"), Color.clear,
                TextAnchor.MiddleCenter, 6, 10, FontStyle.Normal, 820f);
            if (badgeSubTxt != null) badgeSubTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            // Collect Christmas Tree fairy lights too, then wire HachimiAmbientLife!
            GameObject xmasTreeObjRef = GameObject.Find("Lounge_ChristmasTree");
            CollectEmissiveSlots(xmasTreeObjRef, "fairy", s6FairyRends, s6FairyMatIdx);
            SetupAmbientLifeAnimations(systemsRoot.transform, secretCassette, loftConstellationDome, ttCtrl,
                cityBeaconRenderers.ToArray(), s6CandleFlames.ToArray(), s6CandleMatIdx.ToArray(), s6FairyRends.ToArray(), s6FairyMatIdx.ToArray());
            SpawnCC0Auto("potted_plant_04", "Secret_AltarSucculent", secretRoot.transform,
                new Vector3(5.82f, 0.885f, -4.80f), Quaternion.identity, Vector3.one * 0.92f, true, false);

            // Cozy floor meditation cushion + low tea tray cleanly seated ON TOP of Secret_WovenRug (Y min = 0.020 -> ZERO Z-fighting!)
            CreatePbBox("Secret_MeditationCushion", secretRoot.transform, new Vector3(5.15f, 0.070f, -3.45f), new Vector3(0.78f, 0.10f, 0.78f), mats["MungFabric"], true, false);
            CreatePbBox("Secret_LowTeaTray", secretRoot.transform, new Vector3(5.15f, 0.100f, -4.28f), new Vector3(0.68f, 0.16f, 0.44f), mats["Walnut"], true, false);
            GameObject secretLamp = SpawnHero("Hero_LoftGlassLamp", "Secret_FloorOilLamp", secretRoot.transform,
                new Vector3(4.96f, 0.180f, -4.28f), Quaternion.identity, Vector3.one * 0.78f, mats, false);
            SetupToggleLamp(secretLamp);
            // Matte-charcoal kyusu teapot + 2 cream yunomi teacups cleanly seated on the 404 Sanctum low walnut tea tray (zero Victorian floral saucers!)
            SpawnHero("Hero_SanctumTeaSet", "Secret_SanctumTeaSet", secretRoot.transform,
                new Vector3(5.30f, 0.180f, -4.26f), Quaternion.Euler(0f, -22f, 0f), Vector3.one * 1.08f, mats, true);
            // Single bespoke sculpted floor throw pillow seated cleanly clear of Secret_LowTeaTray (ZERO 7.8cm clip!)
            SpawnHero("Hero_ThrowPillow", "Secret_FloorPillow", secretRoot.transform,
                new Vector3(4.36f, 0.019f, -3.92f), Quaternion.Euler(0f, 38f, 0f), Vector3.one * 0.92f, mats, true, mats["PillowTerracotta"]);
            SpawnCC0Auto("book_encyclopedia_set_01", "Secret_FloorBooks", secretRoot.transform,
                new Vector3(5.72f, 0.02f, -4.48f), Quaternion.Euler(0f, 18f, 0f), Vector3.one * 0.78f, true, false);
            // Dress the South Wall of Secret 404 Room with flush artwork, walnut LP shelf, ceramic vase & bespoke brass sconce!
            CreateFramedArt("Poster_Secret404_SouthWall", secretRoot.transform,
                new Vector3(5.40f, 1.56f, -4.95f), new Vector3(0f, 180f, 0f), 0.78f, 1.04f, mats["DarkWood"], mats["PosterRainy"]);
            CreatePbBox("Secret_SouthShelf", secretRoot.transform, new Vector3(5.40f, 0.86f, -4.82f), new Vector3(1.55f, 0.045f, 0.22f), mats["Walnut"], true, false);
            GameObject secretSouthShelfLed = CreatePbBox("Secret_SouthShelfLed", nightAccentGroup.transform, new Vector3(5.40f, 0.825f, -4.85f), new Vector3(1.45f, 0.018f, 0.02f), mats["OrangeGlow"], false, false);
            SpawnCC0Auto("ceramic_vase_01", "Secret_SouthVase", secretRoot.transform,
                new Vector3(4.82f, 0.885f, -4.80f), Quaternion.identity, Vector3.one * 0.72f, true, false);
            // Sprint 5 S5.4: Bespoke 24K Gold Mini-Vinyl Glass Cloche Trophy centered dead-flush on Secret_SouthShelf (Y=0.8825m)!
            GameObject clocheGo = SpawnHero("Hero_GoldenVinylCloche", "Secret_GoldenVinylCloche", secretRoot.transform,
                new Vector3(5.32f, 0.8825f, -4.80f), Quaternion.Euler(0f, 180f, 0f), Vector3.one, mats, true);
            if (clocheGo != null)
            {
                // Sprint 6 #165: Crisp 1-line plaque text ("金唱片 · 哈基米殿堂") with zero wrapping/clipping!
                Text clocheTxt = CreateEditorialText("GoldenVinyl_PlaqueText", clocheGo.transform,
                    new Vector3(0f, 0.015f, -0.096f), Vector3.zero,
                    "金唱片 · 哈基米殿堂", 0.118f, 0.018f, HexColor("#FFE8A6"), new Color(0.12f, 0.09f, 0.07f, 0.94f),
                    TextAnchor.MiddleCenter, 6, 9, FontStyle.Bold, 1100f);
                if (clocheTxt != null) clocheTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
            // Sprint 15 S15.2: Interactive Ceramic Sandalwood Incense Burner on wide-open East end of Secret_SouthShelf (Y=0.8825m)!
            SetupSecretIncenseBurner(secretRoot.transform, mats);
            SpawnHero("Hero_WallSconce", "Secret_SouthSconce", secretRoot.transform,
                new Vector3(6.28f, 1.88f, -5.00f), Quaternion.identity, Vector3.one * 0.90f, mats, true);
            CreateVrcSeat("Seat_Secret404_Shrine", secretRoot.transform,
                new Vector3(5.15f, 0.13f, -3.45f), 90f, new Vector3(4.55f, 0.05f, -3.45f), new Vector3(0.44f, 0.06f, 0.44f));

            // =========================================================================
            // 9. VRCHAT SYSTEMS: VRCWORLD SPAWN, PROTV 3, AUDIOLINK, #1642 CHART/PLAYER, #1639 BENCH
            // =========================================================================
            SetupVrcWorld(systemsRoot.transform);
            TVManager tvManager = SetupProTv(systemsRoot.transform);
            AudioLink.AudioLink audioLink = SetupAudioLink(systemsRoot.transform);
            WireProTvAudioLink(tvManager, audioLink);
            SetupLoftAudioZone(loftRoot.transform, tvManager);

            // Boutique Walnut-and-Brass North Wall Multi-Channel Selector Plaque (#1676 + Sprint 21 S21.2 elevated clear above Christmas Tree star Y=1.84m!)
            GameObject channelPanel = new GameObject("Panel_VinylChannelSelector");
            channelPanel.transform.SetParent(vinylRoot.transform, false);
            channelPanel.transform.position = new Vector3(-6.18f, 2.26f, 4.989f);
            CreatePbBox("VinylChannel_Backplate", channelPanel.transform, new Vector3(0f, 0f, 0f), new Vector3(1.12f, 0.88f, 0.022f), mats["DarkWood"], true, false);
            CreatePbBox("VinylChannel_BrassRule", channelPanel.transform, new Vector3(0f, 0.13f, -0.015f), new Vector3(0.98f, 0.008f, 0.004f), mats["Brass"], true, false);
            CreateEditorialText("VinylChannel_Eyebrow", channelPanel.transform, new Vector3(0f, 0.34f, -0.016f), Vector3.zero,
                "VINYL WALL  ·  多频道点播", 0.98f, 0.085f, HexColor("#D9B26F"), Color.clear,
                TextAnchor.MiddleCenter, 12, 17, FontStyle.Normal, 440f);
            Text channelPanelStatusText = CreateEditorialText("VinylChannel_Status", channelPanel.transform, new Vector3(0f, 0.22f, -0.016f), Vector3.zero,
                "当前频道：本周热榜（A 区）", 0.98f, 0.11f, HexColor("#FAF5EC"), Color.clear,
                TextAnchor.MiddleCenter, 14, 22, FontStyle.Bold, 440f);

            PlayerBridge playerBridge = SetupPlayerBridge(systemsRoot.transform, tvManager, ttCtrl, vinylItems, npStatusText, npTelemetryRight, npProgressFill, npTransitionStripRoot, npTransitionStripText);
            ChartManager chartManager = SetupChartManager(systemsRoot.transform, vinylItems, ttCtrl, playerBridge, vinylWallHeaderText, channelPanelStatusText, contributorsWallText, contribNamesText, contribLeftCol, contribRightCol, chartStatusText);

            // 3 Channel Selector Buttons (本周热榜 / 实时推荐 / 最新发布) + Dynamic "↻ 刷新 / ↻ 换一批" Button!
            CreateInteractButton("Btn_Channel_Hot", channelPanel.transform, new Vector3(-0.335f, -0.02f, -0.024f), Vector3.zero,
                new Vector3(0.31f, 0.185f, 0.028f), mats["BtnOrange"], "本周热榜", chartManager, "SelectChannelHot");
            CreateInteractButton("Btn_Channel_Recommend", channelPanel.transform, new Vector3(0.00f, -0.02f, -0.024f), Vector3.zero,
                new Vector3(0.31f, 0.185f, 0.028f), mats["Brass"], "实时推荐", chartManager, "SelectChannelRecommend");
            CreateInteractButton("Btn_Channel_Recent", channelPanel.transform, new Vector3(0.335f, -0.02f, -0.024f), Vector3.zero,
                new Vector3(0.31f, 0.185f, 0.028f), mats["Steel"], "最新发布", chartManager, "SelectChannelRecent");
            // Sprint 13 S13.2: Balanced 2-button Row 2 (↻ 刷新 + ♪ 随机抽一首 wired straight to PlayerBridge!)
            Text channelRefreshLbl = CreateInteractButton("Btn_Channel_ShuffleBatch", channelPanel.transform, new Vector3(-0.252f, -0.265f, -0.024f), Vector3.zero,
                new Vector3(0.475f, 0.19f, 0.028f), mats["Brass"], "↻ 刷新", chartManager, "ShuffleBatch");
            CreateInteractButton("Btn_Channel_RandomTrack", channelPanel.transform, new Vector3(0.252f, -0.265f, -0.024f), Vector3.zero,
                new Vector3(0.475f, 0.19f, 0.028f), mats["BtnOrange"], "随机抽一首", playerBridge, "TryRequestFullCatalogRandom");

            // Wire PlayerBridge -> ChartManager (for PrioritizeSlot) & TurntableController -> PlayerBridge
            SerializedObject soPbChart = new SerializedObject(playerBridge);
            soPbChart.FindProperty("chartManager").objectReferenceValue = chartManager;
            soPbChart.FindProperty("autoPlayFirstTrackOnMaster").boolValue = !IncludeMediaTestBench1639;
            soPbChart.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(playerBridge);

            SerializedObject soTtBridge = new SerializedObject(ttCtrl);
            soTtBridge.FindProperty("playerBridge").objectReferenceValue = playerBridge;
            soTtBridge.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ttCtrl);

            // Front Row Slot 5 (integrated INSIDE unified 2x5 Bar Control Console!) + Back Row (X = 4.415, uniform keycap height 0.018m @ Y = 1.1195m!)
            // Cohesive Hi-Fi palette: Charcoal Steel + Brushed Brass + Hachimi Orange (ZERO detached retry box, ZERO garish lime green!)
            CreateTopInteractButton("Btn_Turntable_Retry", vinylRoot.transform,
                new Vector3(4.205f, 1.1195f, 1.20f), new Vector3(0f, -90f, 0f),
                new Vector3(0.132f, 0.018f, 0.168f), mats["Brass"], "↻ 重试", playerBridge, "ReloadCurrent");

            CreateTopInteractButton("Btn_Volume_Down", vinylRoot.transform,
                new Vector3(4.415f, 1.1195f, 1.84f), new Vector3(0f, -90f, 0f),
                new Vector3(0.132f, 0.018f, 0.168f), mats["Steel"], "音量 -", playerBridge, "VolumeDown");
            CreateTopInteractButton("Btn_Volume_Up", vinylRoot.transform,
                new Vector3(4.415f, 1.1195f, 1.68f), new Vector3(0f, -90f, 0f),
                new Vector3(0.132f, 0.018f, 0.168f), mats["Steel"], "音量 +", playerBridge, "VolumeUp");
            CreateTopInteractButton("Btn_Volume_Mute", vinylRoot.transform,
                new Vector3(4.415f, 1.1195f, 1.52f), new Vector3(0f, -90f, 0f),
                new Vector3(0.132f, 0.018f, 0.168f), mats["Steel"], "静音", playerBridge, "ToggleMute");
            Text barRefreshLbl = CreateTopInteractButton("Btn_Chart_Refresh", vinylRoot.transform,
                new Vector3(4.415f, 1.1195f, 1.36f), new Vector3(0f, -90f, 0f),
                new Vector3(0.132f, 0.018f, 0.168f), mats["Brass"], "↻ 刷新", chartManager, "ShuffleBatch");
            SerializedObject soCmBtns = new SerializedObject(chartManager);
            SerializedProperty refLabelsProp = soCmBtns.FindProperty("refreshButtonLabels");
            refLabelsProp.arraySize = 2;
            refLabelsProp.GetArrayElementAtIndex(0).objectReferenceValue = channelRefreshLbl;
            refLabelsProp.GetArrayElementAtIndex(1).objectReferenceValue = barRefreshLbl;
            soCmBtns.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(chartManager);
            CreateTopInteractButton("Btn_Bar_LightsOff", vinylRoot.transform,
                new Vector3(4.415f, 1.1195f, 1.20f), new Vector3(0f, -90f, 0f),
                new Vector3(0.132f, 0.018f, 0.168f), mats["DarkWood"], "关灯", envCtrl, "ToggleLightsOff");

            // Link live AudioLink + ALL ProTV AudioSources (2D stereo first, then all spatial speakers) -> HiFiSpectrumVisualizer!
            if (specVis != null)
            {
                AudioSource[] allTvSpks = tvManager != null
                    ? tvManager.GetComponentsInChildren<AudioSource>(true).Where(s => s != null).ToArray()
                    : Array.Empty<AudioSource>();
                AudioSource primarySrc = (audioLink != null && audioLink.audioSource != null)
                    ? audioLink.audioSource
                    : allTvSpks.FirstOrDefault(s => s.gameObject.name.IndexOf("Stereo", StringComparison.OrdinalIgnoreCase) >= 0)
                      ?? allTvSpks.FirstOrDefault();

                // Order: primary unmuted 2D speaker first, then Stereo speakers, then ALL remaining ProTV speakers
                List<AudioSource> orderedSpks = new List<AudioSource>();
                if (primarySrc != null) orderedSpks.Add(primarySrc);
                foreach (AudioSource s in allTvSpks)
                {
                    if (!orderedSpks.Contains(s) && s.gameObject.name.IndexOf("Stereo", StringComparison.OrdinalIgnoreCase) >= 0)
                        orderedSpks.Add(s);
                }
                foreach (AudioSource s in allTvSpks)
                {
                    if (!orderedSpks.Contains(s))
                        orderedSpks.Add(s);
                }

                SerializedObject soSpecSrc = new SerializedObject(specVis);
                soSpecSrc.FindProperty("audioLink").objectReferenceValue = audioLink;
                soSpecSrc.FindProperty("sampledAudioSource").objectReferenceValue = primarySrc;
                SerializedProperty candProp = soSpecSrc.FindProperty("candidateSpeakers");
                candProp.arraySize = orderedSpks.Count;
                for (int cs = 0; cs < orderedSpks.Count; cs++)
                {
                    candProp.GetArrayElementAtIndex(cs).objectReferenceValue = orderedSpks[cs];
                }
                soSpecSrc.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(specVis);
            }

            // #1699 B: Bar Counter Slanted Free URL Input Kiosk (VRCUrlInputField -> PlayerBridge.PlayCustomUrl)
            SetupFreeUrlKiosk(vinylRoot.transform, playerBridge, mats);

            // #1699 D: Warm Ambient LED Bass Breathing (AudioLinkAmbientPulse) + Back-Bar Live Nixie Wall Clock!
            SetupAudioLinkAmbientPulse(systemsRoot.transform, specVis, ttCtrl,
                new GameObject[] { barLedUnderLip, northEastLedgeLed, backBarShelfLed, secretSouthShelfLed });
            SetupBackBarLiveClock(decorRoot.transform, mats);

            if (IncludeMediaTestBench1639)
            {
                SetupMediaTestBench1639(systemsRoot.transform, tvManager, mats);
            }
            else
            {
                CreateFramedArt("Poster_NorthGallery_MidnightSpin", decorRoot.transform,
                    new Vector3(1.55f, 2.55f, 4.95f), Vector3.zero, 1.05f, 1.40f, mats["DarkWood"], mats["PosterMidnight"]);
            }

            // =========================================================================
            // 10. AAA PC STUDIO BAKED LIGHTING + DUAL 512px REFLECTION PROBES + POST-PROCESSING v2
            // =========================================================================
            SetupStudioBakedLighting(lightingRoot.transform);
            PostProcessProfile ppProfile = SetupPostProcessing(lightingRoot.transform);

            // Establishing Main Camera (also wired as VRCSceneDescriptor ReferenceCamera so PC VRChat gets ACES + Bloom + AO!)
            GameObject camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            camObj.transform.position = new Vector3(-4.8f, 1.75f, -3.6f);
            camObj.transform.LookAt(new Vector3(1.2f, 1.65f, 2.6f));
            Camera cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.allowHDR = true;
            cam.farClipPlane = 200f;
            camObj.AddComponent<AudioListener>();
            AttachPostProcessLayer(camObj);

            VRC_SceneDescriptor sceneDesc = Object.FindObjectOfType<VRC_SceneDescriptor>();
            if (sceneDesc != null)
            {
                sceneDesc.ReferenceCamera = camObj;
                EditorUtility.SetDirty(sceneDesc);
            }

            // Final VRChat SDK AutoFix compliance pass:
            // 1. Add VRCSpatialAudioSource to every bare AudioSource (preserving exact 2D/3D falloff curves)
            // 2. Disable billboard particle rolling (allowRoll = false) for VR head-tilt comfort
            // 3. Upgrade UI/Default Graphic components to VRChat Supersampled UI for razor-sharp VR readability
            ApplyVrcSdkComplianceFixes(scene);

            // Save & register MainLounge.unity as Scene #0 in Build Settings
            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterSceneAsPrimary(ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[HachimiWorld] MainLounge.unity generated successfully!");
        }

        private static void ApplyVrcSdkComplianceFixes(Scene scene)
        {
            int fixedAudio = 0;
            int fixedParticles = 0;
            int fixedUi = 0;

            Material ssUiMat = AssetDatabase.LoadAssetAtPath<Material>(
                "Packages/com.vrchat.worlds/Editor/VRCSDK/SDK3/VRCSuperSampledUIMaterial.mat");

            GameObject[] roots = scene.GetRootGameObjects();
            foreach (GameObject root in roots)
            {
                // 1. Ensure every AudioSource has a VRCSpatialAudioSource component
                foreach (AudioSource src in root.GetComponentsInChildren<AudioSource>(true))
                {
                    if (src.GetComponent<VRC_SpatialAudioSource>() != null) continue;
                    VRCSpatialAudioSource sp = src.gameObject.AddComponent<VRCSpatialAudioSource>();
                    bool is3D = src.spatialBlend > 0.05f;
                    sp.EnableSpatialization = is3D;
                    sp.UseAudioSourceVolumeCurve = true;
                    sp.Gain = is3D ? 10f : 0f;
                    sp.Near = is3D ? Mathf.Clamp(src.minDistance, 0f, 1.5f) : 0f;
                    sp.Far = is3D ? Mathf.Max(src.maxDistance, 4f) : 25f;
                    fixedAudio++;
                }

                // 2. Disable camera roll on all Billboard ParticleSystemRenderers
                foreach (ParticleSystemRenderer psr in root.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    if (psr.renderMode == ParticleSystemRenderMode.Billboard && psr.allowRoll)
                    {
                        psr.allowRoll = false;
                        fixedParticles++;
                    }
                }

                // 3. Upgrade built-in UI/Default Graphics to VRChat Supersampled UI
                if (ssUiMat != null)
                {
                    foreach (Graphic g in root.GetComponentsInChildren<Graphic>(true))
                    {
                        if (g == null) continue;
                        Material m = g.material;
                        if (m != null && m.shader != null && m.shader.name == "UI/Default")
                        {
                            g.material = ssUiMat;
                            fixedUi++;
                        }
                    }
                }
            }

            Debug.Log($"[HachimiWorld] VRChat SDK Compliance Fixes applied: AudioSources={fixedAudio}, Particles={fixedParticles}, SupersampledUI={fixedUi}");
        }

        [MenuItem("Hachimi World/Capture 6 Audit Screenshots")]
        public static void CaptureAuditScreenshots()
        {
            string outDir = Path.Combine(Path.GetTempPath(), "HachimiWorld_AuditShots");
            Directory.CreateDirectory(outDir);

            var shots = new (string file, Vector3 pos, Vector3 lookAt, float fov)[]
            {
                ("01_overview_entrance.png", new Vector3(-5.0f, 2.0f, -3.8f), new Vector3(0.5f, 1.7f, 2.8f), 62f),
                ("02_west_lounge_window.png", new Vector3(-0.6f, 1.65f, -2.5f), new Vector3(-5.2f, 1.65f, 0.8f), 62f),
                ("03_north_vinyl_wall.png", new Vector3(-2.4f, 2.0f, 0.3f), new Vector3(-2.4f, 2.2f, 4.8f), 58f),
                ("04_east_bar_turntable.png", new Vector3(1.2f, 1.85f, 2.1f), new Vector3(4.8f, 1.50f, 2.4f), 62f),
                ("05_loft_and_stairs.png", new Vector3(-0.8f, 3.6f, 1.8f), new Vector3(4.4f, 2.8f, -2.8f), 62f),
                ("06_secret404_room.png", new Vector3(4.2f, 1.5f, -2.0f), new Vector3(6.4f, 1.35f, -3.55f), 64f),
                ("07_south_entrance_panel.png", new Vector3(-1.5f, 1.9f, 0.5f), new Vector3(-3.2f, 1.8f, -4.8f), 64f),
                ("08_closeup_logo3d_entrance.png", new Vector3(-4.10f, 3.05f, -2.25f), new Vector3(-4.10f, 3.05f, -4.84f), 46f),
                ("09_closeup_bar_controls.png", new Vector3(3.15f, 1.72f, 1.50f), new Vector3(4.32f, 1.10f, 1.48f), 52f),
            };

            GameObject camObj = new GameObject("Temp_AuditCamera");
            Camera cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.allowHDR = true;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 200f;
            AttachPostProcessLayer(camObj);

            int w = 1280, h = 720;
            RenderTexture rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf);
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            cam.targetTexture = rt;

            // Capture default Late-Night Lounge shots, then temporarily toggle Rainy Night & Sunny Afternoon to visually verify ALL 3 presets!
            Material origSky = RenderSettings.skybox;
            Color origAmbSky = RenderSettings.ambientSkyColor;
            Color origAmbEq = RenderSettings.ambientEquatorColor;
            Color origAmbGnd = RenderSettings.ambientGroundColor;
            Color origFog = RenderSettings.fogColor;
            Transform lightRoot = GameObject.Find("07_Lighting_And_Atmosphere")?.transform;
            Transform archRoot = GameObject.Find("01_Architecture")?.transform;
            GameObject rainyFx = lightRoot != null ? lightRoot.Find("Atmosphere_Rainy3DParticles")?.gameObject : null;
            GameObject sunnyFx = lightRoot != null ? lightRoot.Find("Atmosphere_SunnyLightShafts")?.gameObject : null;
            GameObject clearGlass = archRoot != null ? archRoot.Find("WestWindow_And_3DExterior/Window_ClearGlass")?.gameObject : null;
            GameObject rainyGlass = archRoot != null ? archRoot.Find("WestWindow_And_3DExterior/Window_RainyGlass")?.gameObject : null;
            GameObject cityLights = archRoot != null ? archRoot.Find("WestWindow_And_3DExterior/Exterior_CitySkyline3D/City_GlowingWindows")?.gameObject : null;
            GameObject nightAccents = lightRoot != null ? lightRoot.Find("Atmosphere_NightAccents")?.gameObject : null;
            GameObject lightsOffVol = lightRoot != null ? lightRoot.Find("LightsOff_PostProcessVolume")?.gameObject : null;
            GameObject keyLightObj = lightRoot != null ? lightRoot.Find("Light_KeyFill_Atmosphere")?.gameObject : null;
            GameObject sunnySunObj = lightRoot != null ? lightRoot.Find("Light_SunnyAfternoon_RealSun")?.gameObject : null;
            Light keyLight = keyLightObj != null ? keyLightObj.GetComponent<Light>() : null;
            Color origKeyCol = keyLight != null ? keyLight.color : Color.white;
            float origKeyInt = keyLight != null ? keyLight.intensity : 0.42f;

            void RenderOne(string file, Vector3 pos, Vector3 lookAt, float fov)
            {
                camObj.transform.position = pos;
                camObj.transform.LookAt(lookAt);
                cam.fieldOfView = fov;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(outDir, file), tex.EncodeToPNG());
                Debug.Log($"[HachimiWorld] Captured audit shot: {file}");
            }

            try
            {
                foreach (var s in shots)
                {
                    RenderOne(s.file, s.pos, s.lookAt, s.fov);
                }

                // Floor & Rich Lounge Props wide angle + Top-down Turntable circular LP + Center Island & Bistro + Chalkboard!
                RenderOne("13_floor_and_lounge_props.png", new Vector3(1.8f, 2.35f, -3.4f), new Vector3(-3.2f, 0.85f, 1.4f), 64f);
                RenderOne("14_closeup_turntable_disc.png", new Vector3(3.75f, 1.82f, 2.35f), new Vector3(4.30f, 1.12f, 2.35f), 42f);
                RenderOne("15_center_island_bistro.png", new Vector3(-2.1f, 2.05f, -0.4f), new Vector3(1.6f, 0.95f, -0.8f), 64f);
                RenderOne("16_closeup_chalkboard.png", new Vector3(-3.05f, 1.20f, -2.55f), new Vector3(-2.15f, 0.82f, -4.32f), 45f);
                // VR Avatar Eye-Level MACRO Audit (35cm-80cm close-up inspection of every single hero prop!)
                RenderOne("17_macro_turntable_tonearm.png", new Vector3(3.82f, 1.46f, 2.00f), new Vector3(4.32f, 1.18f, 2.34f), 44f);
                RenderOne("18_macro_coffee_table_radio.png", new Vector3(-2.45f, 1.08f, 0.25f), new Vector3(-3.36f, 0.58f, 0.82f), 46f);
                RenderOne("19_macro_bistro_and_library.png", new Vector3(0.85f, 1.42f, -2.45f), new Vector3(3.65f, 1.28f, -3.35f), 58f);
                RenderOne("20_macro_window_sill_and_curtain.png", new Vector3(-5.25f, 1.32f, -1.25f), new Vector3(-6.85f, 0.95f, 0.55f), 56f);
                RenderOne("21_macro_loft_sofa_and_table.png", new Vector3(3.15f, 3.85f, -1.65f), new Vector3(4.95f, 3.25f, -3.75f), 58f);
                RenderOne("22_macro_vinyl_wall_record.png", new Vector3(-3.55f, 3.15f, 3.10f), new Vector3(-3.55f, 3.32f, 4.78f), 50f);
                RenderOne("25_closeup_atmosphere_panel.png", new Vector3(-4.80f, 1.84f, -4.22f), new Vector3(-6.90f, 1.84f, -4.22f), 52f);
                RenderOne("26_closeup_mirror_corner.png", new Vector3(-4.35f, 1.65f, 3.35f), new Vector3(-6.85f, 1.70f, 4.25f), 58f);
                RenderOne("27_secret404_backwall_zfight_check.png", new Vector3(5.85f, 1.45f, -2.55f), new Vector3(3.95f, 1.25f, -3.75f), 62f);
                RenderOne("28_macro_vinyl_crates_closeup.png", new Vector3(-2.50f, 0.98f, 3.65f), new Vector3(-2.50f, 0.56f, 4.52f), 50f);
                RenderOne("29_closeup_contributors_board.png", new Vector3(0.55f, 2.25f, -2.55f), new Vector3(0.55f, 2.30f, -4.90f), 46f);
                RenderOne("30_closeup_nowplaying_board.png", new Vector3(4.15f, 2.35f, 2.15f), new Vector3(6.82f, 2.35f, 2.15f), 46f);

                // Preset Audit 10 & 12: Rainy Night (REAL GrabPass Refractive RainyWindowGlass + subtle distant rain!)
                Material rainySky = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_Skybox_Rainy360.mat");
                if (rainySky != null) RenderSettings.skybox = rainySky;
                RenderSettings.fogColor = new Color(0.06f, 0.09f, 0.14f);
                if (clearGlass != null) clearGlass.SetActive(false);
                if (rainyGlass != null) rainyGlass.SetActive(true);
                if (rainyFx != null)
                {
                    rainyFx.SetActive(true);
                    foreach (var ps in rainyFx.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        ps.Simulate(1.5f, true, true);
                    }
                }
                RenderOne("10_preset_rainy_window.png", new Vector3(-2.6f, 1.75f, -2.8f), new Vector3(-7.0f, 2.15f, 0.35f), 62f);
                // Side-angle stress test matching user's exact glancing-angle screenshot!
                RenderOne("12_preset_rainy_sideangle.png", new Vector3(-6.1f, 1.65f, -3.7f), new Vector3(-4.2f, 1.85f, 3.2f), 64f);

                // Preset Audit 11: Sunny Afternoon (Crystal-Clear Sky & City — ZERO Fog! + Soft Directional Sun + Delicate Sunbeams!)
                if (rainyFx != null) rainyFx.SetActive(false);
                if (rainyGlass != null) rainyGlass.SetActive(false);
                if (clearGlass != null) clearGlass.SetActive(true);
                Material sunnySky = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_Skybox_Afternoon360.mat");
                if (sunnySky != null) RenderSettings.skybox = sunnySky;
                RenderSettings.ambientSkyColor = new Color(0.84f, 0.85f, 0.84f);
                RenderSettings.ambientEquatorColor = new Color(0.76f, 0.74f, 0.70f);
                RenderSettings.fog = false;
                if (cityLights != null) cityLights.SetActive(false);
                if (nightAccents != null) nightAccents.SetActive(false);
                if (keyLight != null) { keyLight.color = new Color(1f, 0.96f, 0.90f); keyLight.intensity = 0.68f; }
                if (sunnySunObj != null) sunnySunObj.SetActive(true);
                if (sunnyFx != null)
                {
                    sunnyFx.SetActive(true);
                    foreach (var ps in sunnyFx.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        ps.Simulate(2.5f, true, true);
                    }
                }
                RenderOne("11_preset_sunny_window.png", new Vector3(-2.2f, 1.85f, -2.9f), new Vector3(-5.8f, 1.65f, 0.75f), 64f);

                // Preset Audit 23 & 24: Local Lights-Off Cozy Sleep Mode (Exposure Dimmer + Glowing Accents & City Skyline!)
                if (sunnyFx != null) sunnyFx.SetActive(false);
                if (sunnySunObj != null) sunnySunObj.SetActive(false);
                if (origSky != null) RenderSettings.skybox = origSky;
                RenderSettings.ambientSkyColor = origAmbSky;
                RenderSettings.ambientEquatorColor = origAmbEq;
                RenderSettings.ambientGroundColor = origAmbGnd;
                RenderSettings.fog = true;
                RenderSettings.fogColor = new Color(0.03f, 0.04f, 0.08f);
                if (cityLights != null) cityLights.SetActive(true);
                if (nightAccents != null) nightAccents.SetActive(false);
                if (keyLight != null) { keyLight.color = new Color(0.55f, 0.68f, 0.92f); keyLight.intensity = 0.06f; }
                if (lightsOffVol != null) lightsOffVol.SetActive(true);
                RenderOne("23_preset_lights_off.png", new Vector3(-4.8f, 1.95f, -3.6f), new Vector3(0.8f, 1.65f, 2.5f), 62f);
                RenderOne("24_preset_lights_off_loft.png", new Vector3(2.9f, 3.85f, -1.6f), new Vector3(5.3f, 3.35f, -3.75f), 60f);
            }
            finally
            {
                // Restore Late-Night Lounge default state cleanly!
                if (lightsOffVol != null) lightsOffVol.SetActive(false);
                RenderSettings.skybox = origSky;
                RenderSettings.ambientSkyColor = origAmbSky;
                RenderSettings.ambientEquatorColor = origAmbEq;
                RenderSettings.ambientGroundColor = origAmbGnd;
                RenderSettings.fog = true;
                RenderSettings.fogColor = origFog;
                RenderSettings.fogStartDistance = 28f;
                RenderSettings.fogEndDistance = 140f;
                if (rainyFx != null) rainyFx.SetActive(false);
                if (rainyGlass != null) rainyGlass.SetActive(false);
                if (clearGlass != null) clearGlass.SetActive(true);
                if (sunnyFx != null) sunnyFx.SetActive(false);
                if (sunnySunObj != null) sunnySunObj.SetActive(false);
                if (cityLights != null) cityLights.SetActive(true);
                if (nightAccents != null) nightAccents.SetActive(true);
                if (keyLight != null) { keyLight.color = origKeyCol; keyLight.intensity = origKeyInt; }

                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(camObj);
            }
        }

        private static void ConfigureQuestLightmapSettings()
        {
            if (!Lightmapping.TryGetLightingSettings(out LightingSettings ls) || ls == null)
            {
                string lsPath = "Assets/_HachimiWorld/Scenes/HachimiQuestLightingSettings.lighting";
                ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(lsPath);
                if (ls == null)
                {
                    ls = new LightingSettings { name = "HachimiQuestLightingSettings" };
                    AssetDatabase.CreateAsset(ls, lsPath);
                }
                Lightmapping.lightingSettings = ls;
            }
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            ls.bakedGI = true;
            ls.realtimeGI = false;
            ls.mixedBakeMode = MixedLightingMode.IndirectOnly;
            // ArchViz Multi-Bounce Progressive GPU GI (4 bounces + 1.48 calibrated bounce warmth + deep crisp loft-overhang AO!)
            ls.lightmapResolution = 26f;
            ls.lightmapMaxSize = 2048;
            ls.directSampleCount = 64;
            ls.indirectSampleCount = 256;
            ls.environmentSampleCount = 64;
            ls.maxBounces = 4;
            ls.indirectScale = 1.78f;
            ls.ao = true;
            ls.aoMaxDistance = 1.25f;
            ls.aoExponentIndirect = 1.75f;
            ls.aoExponentDirect = 1.05f;
            ls.lightmapCompression = LightmapCompression.HighQuality;
            EditorUtility.SetDirty(ls);
        }

        private static void SetupStudioBakedLighting(Transform parent)
        {
            // TRUE ARCHVIZ CINEMA LIGHTING (Pass 2 precision-matched to Nano Banana reference!):
            // - Crisp directional pendant cones + ceiling Edison string lights ABOVE loft & stairs
            // - Restrained wall bounce so upper corners & the underside of Loft_Deck keep deep velvety architectural contrast!

            // 1. Bar Counter Brass Pendants: luminous downward SpotLights aligned directly under PendantLamp_00/01/02
            CreateBakedSpotLight("Baked_BarPendantSpot_01", parent, new Vector3(4.30f, 3.85f, 1.05f), Quaternion.Euler(90f, 0f, 0f), HexColor("#FFEAD0"), 8.8f, 6.8f, 96f, 48f);
            CreateBakedSpotLight("Baked_BarPendantSpot_02", parent, new Vector3(4.30f, 3.85f, 2.20f), Quaternion.Euler(90f, 0f, 0f), HexColor("#FFEFDA"), 9.8f, 7.2f, 98f, 50f);
            CreateBakedSpotLight("Baked_BarPendantSpot_03", parent, new Vector3(4.30f, 3.85f, 3.35f), Quaternion.Euler(90f, 0f, 0f), HexColor("#FFEAD0"), 8.4f, 6.8f, 96f, 48f);
            CreateBakedPointLight("Baked_BarShadeBounce_N", parent, new Vector3(4.20f, 3.45f, 3.05f), HexColor("#FFE8C8"), 1.65f, 6.8f);
            CreateBakedPointLight("Baked_BarShadeBounce_S", parent, new Vector3(4.20f, 3.45f, 1.35f), HexColor("#FFE8C8"), 1.40f, 6.0f);
            CreateBakedSpotLight("Baked_BackBar_ShelfSpot", parent, new Vector3(5.70f, 4.82f, 2.15f), Quaternion.Euler(58f, 90f, 0f), HexColor("#FFE4BC"), 6.4f, 6.4f, 88f, 36f);
            // Warm glowing Mambo cat lamp focal pool right on the walnut bar counter!
            CreateBakedPointLight("Baked_BarMambo_Glow", parent, new Vector3(4.26f, 1.34f, 3.40f), HexColor("#FFE4B4"), 1.75f, 2.2f);

            // 2. Physical Ceiling Edison String Bulbs (synced to exact beam-anchored bay spans!)
            CreateBakedPointLight("Baked_EdisonString_LoftE", parent, new Vector3(4.50f, 4.78f, -1.65f), HexColor("#FFE4B8"), 2.95f, 7.8f);
            CreateBakedPointLight("Baked_EdisonString_Stairs", parent, new Vector3(1.30f, 4.75f, 0.85f), HexColor("#FFE6BC"), 2.80f, 7.8f);
            CreateBakedPointLight("Baked_EdisonString_MidHall", parent, new Vector3(-1.30f, 4.75f, 0.85f), HexColor("#FFE8C4"), 2.45f, 8.2f);

            // 3. North Vinyl Gallery Track SpotLights (anchored right at VinylWall_TrackLights cans!)
            CreateBakedSpotLight("Baked_VinylTrackSpot_L", parent, new Vector3(-3.95f, 4.82f, 3.68f), Quaternion.Euler(46f, 0f, 0f), HexColor("#FFEFDA"), 7.6f, 7.8f, 84f, 44f);
            CreateBakedSpotLight("Baked_VinylTrackSpot_C", parent, new Vector3(-2.50f, 4.82f, 3.68f), Quaternion.Euler(46f, 0f, 0f), HexColor("#FFEFDA"), 7.4f, 7.8f, 84f, 44f);
            CreateBakedSpotLight("Baked_VinylTrackSpot_R", parent, new Vector3(-1.05f, 4.82f, 3.68f), Quaternion.Euler(46f, 0f, 0f), HexColor("#FFEFDA"), 7.4f, 7.8f, 84f, 44f);
            CreateBakedPointLight("Baked_VinylGallery_CeilingBounce", parent, new Vector3(-2.45f, 4.35f, 2.35f), HexColor("#FFEAD0"), 1.85f, 7.4f);

            // 4. Living Lounge & Coffee Table Angel Halo Chandelier + Arc Lamp + Christmas Tree Warm Glow (synced to X=-3.60!)
            CreateBakedSpotLight("Baked_LoungePendantSpot", parent, new Vector3(-3.60f, 3.85f, 0.85f), Quaternion.Euler(90f, 0f, 0f), HexColor("#FFECD4"), 9.2f, 7.6f, 102f, 50f);
            CreateBakedPointLight("Baked_LoungePendantBounce", parent, new Vector3(-3.60f, 3.80f, 0.85f), HexColor("#FFEAD0"), 2.15f, 8.2f);
            CreateBakedSpotLight("Baked_ArcLamp_Spot", parent, new Vector3(-5.06f, 1.76f, 1.37f), Quaternion.Euler(86f, 0f, 0f), HexColor("#FFE4BE"), 3.6f, 4.6f, 76f, 38f);

            // 5. Cool Midnight-Blue Moonlight Rim through the West Floor-to-Ceiling Window
            CreateBakedSpotLight("Baked_WestWindow_MoonRim", parent, new Vector3(-6.45f, 3.25f, 0.20f), Quaternion.Euler(18f, 90f, 0f), HexColor("#8AB0F0"), 2.5f, 9.5f, 108f, 52f);

            // 6. Entrance & South Wall Gallery Track SpotLights (soft museum-gallery wall washes anchored at SouthWall_TrackLights!)
            CreateBakedSpotLight("Baked_EntranceSpot", parent, new Vector3(-3.60f, 4.88f, -3.55f), Quaternion.Euler(56f, 180f, 0f), HexColor("#FFEAD0"), 3.2f, 8.5f, 112f, 10f);
            CreateBakedSpotLight("Baked_HallOfFameSpot", parent, new Vector3(0.36f, 4.88f, -3.55f), Quaternion.Euler(54f, 180f, 0f), HexColor("#FFECD4"), 3.4f, 8.5f, 108f, 10f);

            // 7. Upstairs 2F Loft Angel Halo Chandelier & Stair Overhead Pendant (synced to shifted beam-clear positions!)
            CreateBakedSpotLight("Baked_LoftCeilingSpot", parent, new Vector3(4.46f, 5.15f, -3.05f), Quaternion.Euler(90f, 0f, 0f), HexColor("#FFE8C6"), 7.0f, 5.8f, 108f, 56f);
            CreateBakedPointLight("Baked_Loft_AmberGlassLamp", parent, new Vector3(6.36f, 3.64f, -4.04f), HexColor("#FFC87C"), 3.0f, 4.6f);
            CreateBakedSpotLight("Baked_StairOverheadSpot", parent, new Vector3(2.06f, 4.55f, 0.40f), Quaternion.Euler(78f, 180f, 0f), HexColor("#FFEAD0"), 5.8f, 7.2f, 76f, 36f);

            // 8. UNDER-LOFT 404 SANCTUM — EXACT NANO BANANA 3-TIER SHADOW GRADIENT (anchored to Secret404_RecessedSpotCan!):
            CreateBakedPointLight("Baked_Secret404_MamboPool", parent, new Vector3(5.96f, 1.04f, -3.14f), HexColor("#FFE0AA"), 3.6f, 3.4f);
            CreateBakedSpotLight("Baked_Secret404_PosterSpot", parent, new Vector3(5.58f, 2.48f, -3.45f), Quaternion.Euler(35f, 90f, 0f), HexColor("#FFE6C2"), 2.9f, 3.4f, 60f, 26f);

            // 9. Intimate Localized Micro-Accents
            CreateBakedPointLight("Baked_SideTable_GlassLamp", parent, new Vector3(-5.20f, 0.88f, -0.82f), HexColor("#FFC882"), 2.0f, 3.2f);
            CreateBakedPointLight("Baked_WindowSill_Candles", parent, new Vector3(-6.50f, 0.78f, 0.85f), HexColor("#FFD090"), 1.5f, 2.9f);
            CreateBakedPointLight("Baked_Bistro_WarmCandle", parent, new Vector3(-0.25f, 1.02f, -2.05f), HexColor("#FFD296"), 1.6f, 3.4f);
            CreateBakedPointLight("Baked_ChristmasTree_Glow", parent, new Vector3(-5.55f, 1.28f, 3.18f), HexColor("#FFD084"), 3.6f, 5.2f);
            // Sprint 1 Baked GI accents (0 realtime light cost!) for 3x3 Ginza showcase cabinet, floating stair risers & balcony deck bollards
            CreateBakedPointLight("Baked_DisplayShelf_Glow", parent, new Vector3(6.30f, 1.06f, 4.32f), HexColor("#FFD89E"), 1.65f, 2.8f);
            CreateBakedPointLight("Baked_StairRiser_Warmth", parent, new Vector3(2.25f, 1.38f, 0.15f), HexColor("#FFD494"), 1.35f, 3.2f);
            CreateBakedPointLight("Baked_BalconyBollard_Glow", parent, new Vector3(-8.85f, 0.62f, 0.0f), HexColor("#FFCF86"), 1.40f, 4.8f);

            // Sprint 10 S10.2: Dense Multi-Zone LightProbeGroup (Main Hall + 404 Secret Sanctum + 2F Loft + Bar Counter + Entrance Foyer = 135 probes!)
            GameObject probeObj = new GameObject("LightProbeGroup_MainLounge");
            probeObj.transform.SetParent(parent);
            LightProbeGroup lpg = probeObj.AddComponent<LightProbeGroup>();
            var probes = new List<Vector3>();
            float[] xs = { -5.6f, -2.6f, 0.5f, 3.4f, 5.8f };
            float[] ys = { 0.8f, 2.1f, 3.9f };
            float[] zs = { -3.8f, -0.8f, 2.0f, 4.0f };
            foreach (float x in xs)
                foreach (float y in ys)
                    foreach (float z in zs)
                        probes.Add(new Vector3(x, y, z));
            // Sub-grid A: 404 Secret Sanctum (27 probes)
            foreach (float x in new[] { 4.3f, 5.2f, 6.0f })
                foreach (float y in new[] { 0.45f, 1.25f, 2.15f })
                    foreach (float z in new[] { -4.4f, -3.6f, -2.7f })
                        probes.Add(new Vector3(x, y, z));
            // Sub-grid B: 2F Sleeping Loft (18 probes)
            foreach (float x in new[] { 2.8f, 4.2f, 5.8f })
                foreach (float y in new[] { 3.25f, 4.35f })
                    foreach (float z in new[] { -4.3f, -2.9f, -1.7f })
                        probes.Add(new Vector3(x, y, z));
            // Sub-grid C: Bar Counter & Pickup Tabletop Zone (18 probes)
            foreach (float x in new[] { 3.8f, 4.5f, 5.5f })
                foreach (float y in new[] { 1.35f, 2.05f })
                    foreach (float z in new[] { 0.8f, 2.2f, 3.5f })
                        probes.Add(new Vector3(x, y, z));
            // Sub-grid D: South Entrance Foyer (12 probes)
            foreach (float x in new[] { -5.8f, -4.2f, -2.6f })
                foreach (float y in new[] { 0.75f, 1.85f })
                    foreach (float z in new[] { -4.2f, -3.1f })
                        probes.Add(new Vector3(x, y, z));
            lpg.probePositions = probes.ToArray();

            // Sprint 10 S10.1: 4 Box-Projected Baked Reflection Probes (MainLounge 256px, BarZone 256px, Dedicated 2F Loft 128px & 404 Sanctum 128px!)
            GameObject reflObj = new GameObject("ReflectionProbe_MainLounge");
            reflObj.transform.SetParent(parent);
            reflObj.transform.position = new Vector3(-1.8f, 2.1f, 0.4f);
            ReflectionProbe rp = reflObj.AddComponent<ReflectionProbe>();
            rp.mode = ReflectionProbeMode.Baked;
            rp.resolution = 256;
            rp.size = new Vector3(11.0f, 5.8f, 10.4f);
            rp.boxProjection = true;
            rp.intensity = 1.24f;
            rp.importance = 1;

            GameObject reflBarObj = new GameObject("ReflectionProbe_BarZone");
            reflBarObj.transform.SetParent(parent);
            reflBarObj.transform.position = new Vector3(4.5f, 2.0f, 2.0f);
            ReflectionProbe rpBar = reflBarObj.AddComponent<ReflectionProbe>();
            rpBar.mode = ReflectionProbeMode.Baked;
            rpBar.resolution = 256;
            rpBar.size = new Vector3(5.6f, 5.8f, 6.8f);
            rpBar.boxProjection = true;
            rpBar.intensity = 1.24f;
            rpBar.importance = 1;

            GameObject reflLoftObj = new GameObject("ReflectionProbe_Loft");
            reflLoftObj.transform.SetParent(parent);
            reflLoftObj.transform.position = new Vector3(4.35f, 4.12f, -3.08f);
            ReflectionProbe rpLoft = reflLoftObj.AddComponent<ReflectionProbe>();
            rpLoft.mode = ReflectionProbeMode.Baked;
            rpLoft.resolution = 128;
            rpLoft.size = new Vector3(5.40f, 2.75f, 3.85f);
            rpLoft.boxProjection = true;
            rpLoft.intensity = 1.18f;
            rpLoft.importance = 2;

            GameObject refl404Obj = new GameObject("ReflectionProbe_Secret404");
            refl404Obj.transform.SetParent(parent);
            refl404Obj.transform.position = new Vector3(5.35f, 1.32f, -3.65f);
            ReflectionProbe rp404 = refl404Obj.AddComponent<ReflectionProbe>();
            rp404.mode = ReflectionProbeMode.Baked;
            rp404.resolution = 128;
            rp404.size = new Vector3(3.60f, 2.65f, 3.05f);
            rp404.boxProjection = true;
            rp404.intensity = 1.15f;
            rp404.importance = 3;
        }

        private static PostProcessProfile SetupPostProcessing(Transform parent)
        {
            string profilePath = "Assets/_HachimiWorld/Scenes/MainLounge_PC_PostProcess.asset";
            PostProcessProfile profile = AssetDatabase.LoadAssetAtPath<PostProcessProfile>(profilePath);
            if (profile != null) AssetDatabase.DeleteAsset(profilePath);
            profile = ScriptableObject.CreateInstance<PostProcessProfile>();
            profile.name = "MainLounge_PC_PostProcess";

            // 1. ACES Filmic Color Grading (Inviting ArchViz Warm-Ivory Balance — bright cozy plaster, crisp dark shadows, ZERO yellow wash!)
            ColorGrading cg = profile.AddSettings<ColorGrading>();
            cg.enabled.Override(true);
            cg.gradingMode.Override(GradingMode.HighDefinitionRange);
            cg.tonemapper.Override(Tonemapper.ACES);
            cg.postExposure.Override(0.68f);
            cg.temperature.Override(3.2f);
            cg.tint.Override(0.0f);
            cg.saturation.Override(7.5f);
            cg.contrast.Override(11.0f);

            // 2. Selective Cinema Bloom (clean luminous warm-ivory glow on Edison bulbs, Angel Halo, Mambo lanterns & Christmas lights!)
            Bloom bloom = profile.AddSettings<Bloom>();
            bloom.enabled.Override(true);
            bloom.intensity.Override(0.50f);
            bloom.threshold.Override(1.10f);
            bloom.softKnee.Override(0.64f);
            bloom.diffusion.Override(7.2f);
            bloom.color.Override(HexColor("#FFF4E2"));

            // 3. Subtle Filmic Vignette (screen-space MSVO AO intentionally omitted: we use 4-bounce Progressive Baked AO for zero VR stereo ghosting & +20% FPS!)
            Vignette vig = profile.AddSettings<Vignette>();
            vig.enabled.Override(true);
            vig.intensity.Override(0.13f);
            vig.smoothness.Override(0.54f);

            AssetDatabase.CreateAsset(profile, profilePath);
            AssetDatabase.AddObjectToAsset(cg, profile);
            AssetDatabase.AddObjectToAsset(bloom, profile);
            AssetDatabase.AddObjectToAsset(vig, profile);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            GameObject volObj = new GameObject("Global_PostProcessVolume");
            volObj.transform.SetParent(parent, false);
            volObj.layer = 0; // Default layer matched by volumeLayer = ~0 on Main Camera
            PostProcessVolume vol = volObj.AddComponent<PostProcessVolume>();
            vol.isGlobal = true;
            vol.priority = 10f;
            vol.sharedProfile = profile;
            return profile;
        }

        private static GameObject SetupSunnyPostProcessing(Transform parent)
        {
            string profilePath = "Assets/_HachimiWorld/Scenes/MainLounge_SunnyAfternoon_PostProcess.asset";
            PostProcessProfile profile = AssetDatabase.LoadAssetAtPath<PostProcessProfile>(profilePath);
            if (profile != null) AssetDatabase.DeleteAsset(profilePath);
            profile = ScriptableObject.CreateInstance<PostProcessProfile>();
            profile.name = "MainLounge_SunnyAfternoon_PostProcess";

            ColorGrading cg = profile.AddSettings<ColorGrading>();
            cg.enabled.Override(true);
            cg.gradingMode.Override(GradingMode.HighDefinitionRange);
            cg.tonemapper.Override(Tonemapper.ACES);
            cg.postExposure.Override(0.80f);
            cg.temperature.Override(3.2f);
            cg.tint.Override(0.0f);
            cg.saturation.Override(8.0f);
            cg.contrast.Override(10.0f);

            Bloom bloom = profile.AddSettings<Bloom>();
            bloom.enabled.Override(true);
            bloom.intensity.Override(0.22f);
            bloom.threshold.Override(1.48f);
            bloom.softKnee.Override(0.55f);
            bloom.diffusion.Override(6.0f);
            bloom.color.Override(HexColor("#FFF6E6"));

            Vignette vig = profile.AddSettings<Vignette>();
            vig.enabled.Override(true);
            vig.intensity.Override(0.08f);
            vig.smoothness.Override(0.58f);

            AssetDatabase.CreateAsset(profile, profilePath);
            AssetDatabase.AddObjectToAsset(cg, profile);
            AssetDatabase.AddObjectToAsset(bloom, profile);
            AssetDatabase.AddObjectToAsset(vig, profile);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            GameObject volObj = new GameObject("SunnyAfternoon_PostProcessVolume");
            volObj.transform.SetParent(parent, false);
            volObj.layer = 0;
            PostProcessVolume vol = volObj.AddComponent<PostProcessVolume>();
            vol.isGlobal = true;
            vol.priority = 18f;
            vol.sharedProfile = profile;
            volObj.SetActive(false);
            return volObj;
        }

        private static GameObject SetupLightsOffPostProcessing(Transform parent)
        {
            string profilePath = "Assets/_HachimiWorld/Scenes/MainLounge_LightsOff_PostProcess.asset";
            PostProcessProfile profile = AssetDatabase.LoadAssetAtPath<PostProcessProfile>(profilePath);
            if (profile != null) AssetDatabase.DeleteAsset(profilePath);
            profile = ScriptableObject.CreateInstance<PostProcessProfile>();
            profile.name = "MainLounge_LightsOff_PostProcess";

            ColorGrading cg = profile.AddSettings<ColorGrading>();
            cg.enabled.Override(true);
            cg.gradingMode.Override(GradingMode.HighDefinitionRange);
            cg.tonemapper.Override(Tonemapper.ACES);
            cg.postExposure.Override(-1.35f);
            cg.temperature.Override(-5.5f);
            cg.saturation.Override(2.0f);
            cg.contrast.Override(10.0f);

            Bloom bloom = profile.AddSettings<Bloom>();
            bloom.enabled.Override(true);
            bloom.intensity.Override(0.62f);
            bloom.threshold.Override(0.82f);
            bloom.softKnee.Override(0.65f);
            bloom.diffusion.Override(7.0f);
            bloom.color.Override(HexColor("#FFE8C8"));

            Vignette vig = profile.AddSettings<Vignette>();
            vig.enabled.Override(true);
            vig.intensity.Override(0.28f);
            vig.smoothness.Override(0.52f);

            AssetDatabase.CreateAsset(profile, profilePath);
            AssetDatabase.AddObjectToAsset(cg, profile);
            AssetDatabase.AddObjectToAsset(bloom, profile);
            AssetDatabase.AddObjectToAsset(vig, profile);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            GameObject volObj = new GameObject("LightsOff_PostProcessVolume");
            volObj.transform.SetParent(parent, false);
            volObj.layer = 0;
            PostProcessVolume vol = volObj.AddComponent<PostProcessVolume>();
            vol.isGlobal = true;
            vol.priority = 20f;
            vol.sharedProfile = profile;
            volObj.SetActive(false);
            return volObj;
        }

        private static void AttachPostProcessLayer(GameObject camObj)
        {
            PostProcessLayer ppl = camObj.GetComponent<PostProcessLayer>();
            if (ppl == null) ppl = camObj.AddComponent<PostProcessLayer>();
            PostProcessResources ppRes = AssetDatabase.LoadAssetAtPath<PostProcessResources>(
                "Packages/com.unity.postprocessing/PostProcessing/PostProcessResources.asset");
            if (ppRes != null) ppl.Init(ppRes);
            ppl.volumeTrigger = camObj.transform;
            ppl.volumeLayer = ~0;
            ppl.antialiasingMode = PostProcessLayer.Antialiasing.SubpixelMorphologicalAntialiasing;
            ppl.stopNaNPropagation = true;
        }

        private static void CreateBakedPointLight(string name, Transform parent, Vector3 pos, Color color, float intensity, float range)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent);
            obj.transform.position = pos;
            Light l = obj.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.Soft;
            l.shadowRadius = 0.14f;
            l.lightmapBakeType = LightmapBakeType.Baked;
        }

        private static void CreateBakedSpotLight(string name, Transform parent, Vector3 pos, Quaternion rot, Color color,
            float intensity, float range, float outerAngle, float innerAngle)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent);
            obj.transform.position = pos;
            obj.transform.rotation = rot;
            Light l = obj.AddComponent<Light>();
            l.type = LightType.Spot;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.spotAngle = outerAngle;
            l.innerSpotAngle = innerAngle;
            l.shadows = LightShadows.Soft;
            l.shadowRadius = 0.16f;
            l.lightmapBakeType = LightmapBakeType.Baked;
        }

        private static GameObject SpawnExterior(string modelName, string instanceName, Transform parent,
            Vector3 pos, Quaternion rot, Vector3 scale, Dictionary<string, Material> mats, bool isStatic)
        {
            string path = $"Assets/_HachimiWorld/Models/Exterior/{modelName}.fbx";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                Debug.LogWarning($"[HachimiWorld] Exterior FBX not found: {path}");
                return null;
            }
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.name = instanceName;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = scale;

            foreach (MeshRenderer mr in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material[] shared = mr.sharedMaterials;
                for (int i = 0; i < shared.Length; i++)
                {
                    if (shared[i] != null) shared[i] = MapBlenderMaterial(shared[i].name, mats);
                }
                mr.sharedMaterials = shared;
                if (isStatic) GameObjectUtility.SetStaticEditorFlags(mr.gameObject, RoomStaticFlags);
            }
            if (isStatic) GameObjectUtility.SetStaticEditorFlags(go, RoomStaticFlags);
            return go;
        }

        private static GameObject SpawnHero(string modelName, string instanceName, Transform parent,
            Vector3 pos, Quaternion rot, Vector3 scale, Dictionary<string, Material> mats, bool isStatic, Material overrideAllMat = null)
        {
            string path = $"Assets/_HachimiWorld/Models/Hero/{modelName}.fbx";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            GameObject go;
            if (prefab != null)
            {
                go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            }
            else
            {
                Debug.LogWarning($"[HachimiWorld] Hero FBX not found: {path}");
                go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            }
            go.name = instanceName;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = scale;

            foreach (MeshRenderer mr in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material[] shared = mr.sharedMaterials;
                for (int i = 0; i < shared.Length; i++)
                {
                    if (overrideAllMat != null)
                    {
                        shared[i] = overrideAllMat;
                    }
                    else if (shared[i] != null)
                    {
                        shared[i] = MapBlenderMaterial(shared[i].name, mats);
                    }
                }
                mr.sharedMaterials = shared;
                if (isStatic)
                {
                    GameObjectUtility.SetStaticEditorFlags(mr.gameObject, RoomStaticFlags);
                    // Sprint 21 S21.1: Small curved plush textiles shade buttery-smooth via 135 Light Probes (zero 2-texel lightmap bleed blotches!)
                    if (modelName == "Hero_ThrowPillow" || modelName == "Hero_SofaThrowBlanket")
                    {
                        mr.receiveGI = ReceiveGI.LightProbes;
                    }
                }
            }
            if (isStatic)
            {
                GameObjectUtility.SetStaticEditorFlags(go, RoomStaticFlags);
            }
            return go;
        }

        private static GameObject SpawnPickupHero(string modelName, string instanceName, Transform parent,
            Vector3 pos, Quaternion rot, Vector3 scale, Dictionary<string, Material> mats, Vector3 colliderSize)
        {
            GameObject go = SpawnHero(modelName, instanceName, parent, pos, rot, scale, mats, false);
            Bounds lb = CalculateLocalMeshBounds(go);
            BoxCollider bc = go.AddComponent<BoxCollider>();
            if (lb.size.sqrMagnitude > 0.0001f)
            {
                bc.center = lb.center;
                bc.size = new Vector3(
                    Mathf.Max(0.14f, lb.size.x),
                    Mathf.Max(0.14f, lb.size.y),
                    Mathf.Max(0.14f, lb.size.z));
            }
            else
            {
                bc.center = new Vector3(0f, colliderSize.y * 0.5f, 0f);
                bc.size = colliderSize;
            }
            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.isKinematic = true;
            VRCPickup pickup = go.AddComponent<VRCPickup>();
            pickup.AutoHold = VRC_Pickup.AutoHoldMode.AutoDetect;
            go.AddComponent<VRCObjectSync>();
            return go;
        }

        private static GameObject SpawnCC0(string folderName, string instanceName, Transform parent,
            Vector3 pos, Quaternion rot, Vector3 scale, Material questMat, bool isStatic)
        {
            string path = $"Assets/_HachimiWorld/Models/CC0/{folderName}/CC0_{folderName}.fbx";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                Debug.LogWarning($"[HachimiWorld] CC0 FBX missing: {path}");
                return null;
            }
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.name = instanceName;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = scale;

            foreach (MeshRenderer mr in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material[] arr = new Material[mr.sharedMaterials.Length];
                for (int i = 0; i < arr.Length; i++) arr[i] = questMat;
                mr.sharedMaterials = arr;
                if (isStatic) GameObjectUtility.SetStaticEditorFlags(mr.gameObject, RoomStaticFlags);
            }

            // #1703: True rotation-safe local-space colliders! Seatable furniture gets low base + thin backrest so VRCStation seats are 100% raycast-reachable!
            string fLow = folderName.ToLowerInvariant();
            if (fLow.Contains("sofa"))
            {
                AddSeatableFurnitureColliders(go, 0.36f, true);
            }
            else if (fLow.Contains("armchair"))
            {
                AddSeatableFurnitureColliders(go, 0.38f, true);
            }
            else if (fLow.Contains("coffee_table_round") || fLow.Contains("round_wooden_table"))
            {
                AddTightRoundTableCollider(go);
            }
            else
            {
                AddTightLocalBoxCollider(go, 0.02f);
            }
            return go;
        }

        private static readonly Dictionary<string, Material> _cc0AutoMatCache = new Dictionary<string, Material>();

        /// <summary>
        /// Spawns a high-detail 2K CC0 Poly Haven FBX and automatically maps EVERY individual material slot
        /// (leaves, pots, wood, ceramics, wine glass, brass, glowing candle flames, sconce bulbs!) to full PC Standard PBR.
        /// </summary>
        private static GameObject SpawnCC0Auto(string folderName, string instanceName, Transform parent,
            Vector3 pos, Quaternion rot, Vector3 scale, bool isStatic, bool addCollider)
        {
            string path = $"Assets/_HachimiWorld/Models/CC0/{folderName}/CC0_{folderName}.fbx";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                Debug.LogWarning($"[HachimiWorld] CC0Auto FBX missing: {path}");
                return null;
            }
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.name = instanceName;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = scale;

            string texDir = $"Assets/_HachimiWorld/Models/CC0/{folderName}/textures";
            string[] texGuids = AssetDatabase.IsValidFolder(texDir)
                ? AssetDatabase.FindAssets("t:Texture2D", new[] { texDir })
                : Array.Empty<string>();
            string[] texPaths = texGuids.Select(AssetDatabase.GUIDToAssetPath).ToArray();

            foreach (MeshRenderer mr in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material[] shared = mr.sharedMaterials;
                Material[] mapped = new Material[shared.Length];
                for (int i = 0; i < shared.Length; i++)
                {
                    string slotName = shared[i] != null ? shared[i].name : folderName;
                    mapped[i] = ResolveCC0SlotMaterial(folderName, slotName, texPaths);
                }
                mr.sharedMaterials = mapped;
                if (isStatic) GameObjectUtility.SetStaticEditorFlags(mr.gameObject, RoomStaticFlags);
            }
            if (isStatic) GameObjectUtility.SetStaticEditorFlags(go, RoomStaticFlags);

            if (addCollider)
            {
                string fLow = folderName.ToLowerInvariant();
                if (fLow.Contains("lounge_chair"))
                {
                    AddSeatableFurnitureColliders(go, 0.38f, true, 0.86f);
                }
                else if (fLow.Contains("ottoman"))
                {
                    AddSeatableFurnitureColliders(go, 0.65f, false, 0.90f);
                }
                else if (fLow.Contains("round_wooden_table") || fLow.Contains("coffee_table_round"))
                {
                    AddTightRoundTableCollider(go);
                }
                else if (fLow.Contains("potted_plant"))
                {
                    // Tight pot-width collider so overhanging leaves don't create giant invisible walls!
                    AddTightLocalBoxCollider(go, 0.28f);
                }
                else
                {
                    AddTightLocalBoxCollider(go, 0.02f);
                }
            }
            return go;
        }

        /// <summary>
        /// Computes mathematically exact LOCAL-space bounds of all MeshFilters under go.transform,
        /// immune to any object rotation (0..360 deg) or non-uniform scale!
        /// </summary>
        private static Bounds CalculateLocalMeshBounds(GameObject go)
        {
            if (go == null) return new Bounds(Vector3.zero, Vector3.zero);
            MeshFilter[] mfs = go.GetComponentsInChildren<MeshFilter>(true);
            bool hasBounds = false;
            Bounds localBounds = new Bounds();
            Transform rootTf = go.transform;

            foreach (MeshFilter mf in mfs)
            {
                if (mf == null || mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Vector3 mn = mb.min;
                Vector3 mx = mb.max;
                Transform tf = mf.transform;
                for (int ix = 0; ix < 2; ix++)
                for (int iy = 0; iy < 2; iy++)
                for (int iz = 0; iz < 2; iz++)
                {
                    Vector3 corner = new Vector3(ix == 0 ? mn.x : mx.x, iy == 0 ? mn.y : mx.y, iz == 0 ? mn.z : mx.z);
                    Vector3 localPt = rootTf.InverseTransformPoint(tf.TransformPoint(corner));
                    if (!hasBounds)
                    {
                        localBounds = new Bounds(localPt, Vector3.zero);
                        hasBounds = true;
                    }
                    else
                    {
                        localBounds.Encapsulate(localPt);
                    }
                }
            }
            return localBounds;
        }

        private static void AddTightLocalBoxCollider(GameObject go, float insetFractionXZ = 0.02f)
        {
            if (go == null) return;
            Bounds lb = CalculateLocalMeshBounds(go);
            if (lb.size.sqrMagnitude <= 0.00001f) return;
            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.center = lb.center;
            float keep = Mathf.Clamp(1.0f - insetFractionXZ, 0.35f, 1.0f);
            bc.size = new Vector3(lb.size.x * keep, lb.size.y, lb.size.z * keep);
        }

        /// <summary>
        /// Splits a seatable sofa/chair/stool collider into a tight lower base (below the seat cushion)
        /// plus an optional thin rear backrest (local -Z rear 22%) so players cannot clip through furniture
        /// while the entire seat cushion surface stays 100% unobstructed for VRChat VRCStation raycasts!
        /// </summary>
        private static void AddTightRoundTableCollider(GameObject go)
        {
            if (go == null) return;
            Bounds lb = CalculateLocalMeshBounds(go);
            if (lb.size.sqrMagnitude <= 0.00001f) return;
            // Tight inscribed square (0.86x) for round tables so players never bump into empty square corners!
            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.center = lb.center;
            bc.size = new Vector3(lb.size.x * 0.86f, lb.size.y, lb.size.z * 0.86f);
        }

        private static void AddSeatableFurnitureColliders(GameObject go, float seatCutHeightRatio, bool addBackrest, float footprintRatio = 0.94f)
        {
            if (go == null) return;
            Bounds lb = CalculateLocalMeshBounds(go);
            if (lb.size.sqrMagnitude <= 0.00001f) return;

            float ratio = Mathf.Clamp(seatCutHeightRatio, 0.25f, 0.80f);
            float baseH = lb.size.y * ratio;
            BoxCollider baseCol = go.AddComponent<BoxCollider>();
            baseCol.center = new Vector3(lb.center.x, lb.min.y + baseH * 0.5f, lb.center.z);
            baseCol.size = new Vector3(lb.size.x * footprintRatio, baseH, lb.size.z * footprintRatio);

            if (addBackrest)
            {
                float backH = lb.size.y - baseH;
                if (backH > 0.08f)
                {
                    float backDepth = Mathf.Max(0.08f, lb.size.z * 0.22f);
                    BoxCollider backCol = go.AddComponent<BoxCollider>();
                    backCol.center = new Vector3(lb.center.x, lb.min.y + baseH + backH * 0.5f, lb.min.z + backDepth * 0.5f);
                    backCol.size = new Vector3(lb.size.x * footprintRatio, backH, backDepth);
                }
            }
        }

        private static Material ResolveCC0SlotMaterial(string folderName, string slotName, string[] texPaths)
        {
            string key = $"{folderName}__{slotName}";
            if (_cc0AutoMatCache.TryGetValue(key, out Material cached) && cached != null) return cached;

            string safeKey = key.Replace(" ", "_").Replace(".", "_");
            string matPath = $"{MatDir}/Mat_CC0_{safeKey}.mat";
            string lower = slotName.ToLowerInvariant();

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            Shader sh = Shader.Find("Standard");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, matPath); }
            else mat.shader = sh;

            // Match texture files for this specific slot (e.g. leaves, pot, cover, paper, flame, bulb, frame, board, label)
            string FindTex(string suffix)
            {
                // 1. Exact slot prefix match
                string exact = texPaths.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant().StartsWith(lower) && p.ToLowerInvariant().Contains(suffix));
                if (exact != null) return exact;
                // 2. Last token match (e.g. "leaves", "pot", "paper", "cover", "frame", "board", "bulb", "flame", "candles", "tape", "body", "glass")
                string[] tokens = lower.Split('_');
                for (int t = tokens.Length - 1; t >= 0; t--)
                {
                    if (tokens[t].Length < 3 || tokens[t] == "01" || tokens[t] == "02" || tokens[t] == "03") continue;
                    string tokHit = texPaths.FirstOrDefault(p => p.ToLowerInvariant().Contains(tokens[t]) && p.ToLowerInvariant().Contains(suffix));
                    if (tokHit != null) return tokHit;
                }
                // 3. Fallback to first matching suffix in folder
                return texPaths.FirstOrDefault(p => p.ToLowerInvariant().Contains(suffix));
            }

            string diffPath = FindTex("_diff_");
            string normPath = FindTex("_nor_gl_");

            Texture2D diffTex = !string.IsNullOrEmpty(diffPath) ? AssetDatabase.LoadAssetAtPath<Texture2D>(diffPath) : null;
            Texture2D normTex = !string.IsNullOrEmpty(normPath) ? AssetDatabase.LoadAssetAtPath<Texture2D>(normPath) : null;

            if (diffTex != null) mat.SetTexture("_MainTex", diffTex);
            if (normTex != null)
            {
                mat.SetTexture("_BumpMap", normTex);
                mat.SetFloat("_BumpScale", 0.85f);
                mat.EnableKeyword("_NORMALMAP");
            }

            // Special realistic PC PBR material behaviors by slot type!
            if (lower.Contains("flame") || lower.Contains("bulb") || lower.EndsWith("_lamp"))
            {
                mat.SetColor("_Color", HexColor("#FFE8B8"));
                mat.SetFloat("_Metallic", 0f);
                mat.SetFloat("_Glossiness", 0.35f);
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", HexColor("#FFAA44") * 3.4f);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            }
            else if (lower.Contains("glass") || lower.Contains("flap"))
            {
                // Real glossy translucent glass for wine bottles, oil lamp chimney, wall clock glass & cassette cover!
                mat.SetFloat("_Mode", 3f); // Transparent
                mat.SetInt("_SrcBlend", (int)BlendMode.One);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.DisableKeyword("_ALPHABLEND_ON");
                mat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = 3000;
                Color glassCol = lower.Contains("green") ? new Color(0.18f, 0.36f, 0.16f, 0.58f)
                               : lower.Contains("orange") || lower.Contains("yellow") ? new Color(0.55f, 0.32f, 0.10f, 0.55f)
                               : new Color(0.88f, 0.93f, 0.98f, 0.24f);
                mat.SetColor("_Color", glassCol);
                mat.SetFloat("_Metallic", 0.05f);
                mat.SetFloat("_Glossiness", 0.94f);
            }
            else if (lower.Contains("wine_"))
            {
                Color wineCol = lower.Contains("clear") ? HexColor("#D8C27A") : HexColor("#4A0E16");
                mat.SetColor("_Color", wineCol);
                mat.SetFloat("_Metallic", 0.0f);
                mat.SetFloat("_Glossiness", 0.88f);
            }
            else if (lower.Contains("brass") && !lower.Contains("candle") && !lower.Contains("flame"))
            {
                mat.SetColor("_Color", Color.white);
                mat.SetFloat("_Metallic", 0.84f);
                mat.SetFloat("_Glossiness", 0.72f);
            }
            else if (lower.Contains("ceramic") || lower.Contains("tea_set"))
            {
                mat.SetColor("_Color", Color.white);
                mat.SetFloat("_Metallic", 0.04f);
                mat.SetFloat("_Glossiness", 0.78f);
            }
            else if (lower.Contains("leaves"))
            {
                mat.SetColor("_Color", new Color(0.95f, 1.0f, 0.92f, 1f));
                mat.SetFloat("_Metallic", 0.0f);
                mat.SetFloat("_Glossiness", 0.38f);
            }
            else if (lower.Contains("pillow") || lower.Contains("ottoman") || lower.Contains("sofa") || lower.Contains("paper"))
            {
                mat.SetColor("_Color", Color.white);
                mat.SetFloat("_Metallic", 0.0f);
                mat.SetFloat("_Glossiness", 0.12f);
            }
            else
            {
                mat.SetColor("_Color", Color.white);
                mat.SetFloat("_Metallic", 0.08f);
                mat.SetFloat("_Glossiness", 0.44f);
            }

            EditorUtility.SetDirty(mat);
            _cc0AutoMatCache[key] = mat;
            return mat;
        }

        private static Bounds CalculateHierarchyBounds(GameObject go)
        {
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.one * 0.5f);
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b;
        }

        private static Material MapBlenderMaterial(string blMatName, Dictionary<string, Material> mats)
        {
            string n = blMatName.ToLowerInvariant();
            if (n.Contains("logo3d_shell")) return mats["Logo3DShell"];
            if (n.Contains("logo3d_face")) return mats["Logo3DFace"];
            if (n.Contains("logo3d_orangehalo")) return mats["Logo3DOrangeHalo"];
            if (n.Contains("officialhandle") || n.Contains("honeywood")) return mats["Logo3DHoneyWood"];
            if (n.Contains("officialhoneyring")) return mats["Logo3DHoneyRing"];
            if (n.Contains("officialbluehalo") || n.Contains("bluehalo")) return mats["Logo3DBlueHalo"];
            if (n.Contains("halo_brasshardware")) return mats["HaloBrassHardware"];
            if (n.Contains("halo_warmdiffuser")) return mats["HaloWarmDiffuser"];
            if (n.Contains("halo_skyaccent")) return mats["HaloSkyAccent"];
            if (n.Contains("prop_walnutwood")) return mats["Walnut"];
            if (n.Contains("prop_brushedbrass")) return mats["Brass"];
            if (n.Contains("prop_brushedaluminum")) return mats["Aluminum"];
            if (n.Contains("prop_matteblack")) return mats["Steel"];
            if (n.Contains("prop_cognacleather")) return mats["CognacLeather"];
            if (n.Contains("prop_darkleather")) return mats["PropDarkLeather"];
            if (n.Contains("prop_magnetictape")) return mats["PropMagneticTape"];
            if (n.Contains("prop_velvetpad")) return mats["PropVelvetPad"];
            if (n.Contains("prop_amberglass")) return mats["PropAmberGlass"];
            if (n.Contains("prop_clearglass")) return mats["PropClearGlass"];
            if (n.Contains("prop_coffeeliquid")) return mats["PropCoffeeLiquid"];
            if (n.Contains("prop_mattecharcoal")) return mats["PropMatteCharcoal"];
            if (n.Contains("prop_warmceramic")) return mats["Ceramic"];
            if (n.Contains("prop_creamlabel")) return mats["PropCreamLabel"];
            if (n.Contains("prop_hachimiorange")) return mats["PropHachimiOrange"];
            if (n.Contains("prop_munggreen")) return mats["PropMungGreen"];
            if (n.Contains("prop_ambertea")) return mats["PropAmberTea"];
            if (n.Contains("prop_cakecream")) return mats["PropCakeCream"];
            if (n.Contains("prop_caramelcrust")) return mats["PropCaramelCrust"];
            if (n.Contains("prop_amberhoney")) return mats["PropAmberHoney"];
            if (n.Contains("prop_strawberryred")) return mats["PropStrawberryRed"];
            if (n.Contains("prop_mintleaf")) return mats["PropMintLeaf"];
            if (n.Contains("prop_honeycookie")) return mats["PropHoneyCookie"];
            if (n.Contains("doorbacklitglass")) return mats["DoorBacklitGlass"];
            if (n.Contains("hearthflamecore")) return mats["HearthFlameCore"];
            if (n.Contains("obsidianvelvet")) return mats["ObsidianVelvet"];
            if (n.Contains("platinumvinyl")) return mats["PlatinumVinyl"];
            if (n.Contains("vinyllabelcrimson")) return mats["VinylLabelCrimson"];
            if (n.Contains("darkwalnut")) return mats["DarkWood"];
            if (n.Contains("brushedbrass")) return mats["Brass"];
            if (n.Contains("celadonceramic")) return mats["CeladonCeramic"];
            if (n.Contains("incenseember")) return mats["IncenseEmber"];
            if (n.Contains("goldensand")) return mats["GoldenSand"];
            if (n.Contains("tokyofacade_day")) return mats["TokyoFacadeDay"];
            if (n.Contains("tokyofacade_night")) return mats["TokyoFacadeNightGlow"];
            if (n.Contains("tokyoneonsigns")) return mats["TokyoNeonSigns"];
            if (n.Contains("citywin_warm")) return mats["CityWinWarm"];
            if (n.Contains("citywin_orange")) return mats["CityWinOrange"];
            if (n.Contains("citywin_cool")) return mats["CityWinCool"];
            if (n.Contains("citywin_green")) return mats["CityWinGreen"];
            if (n.Contains("citybuilding_dark")) return mats["CityBldgDark"];
            if (n.Contains("citybuilding_mid")) return mats["CityBldgMid"];
            if (n.Contains("citybuilding_warm")) return mats["CityBldgWarm"];
            if (n.Contains("cityground")) return mats["CityGround"];
            if (n.Contains("pineboughcard")) return mats["PineBoughCard"];
            if (n.Contains("vinylmicrogroove")) return mats["VinylMicroGroove"];
            if (n.Contains("vumeterdial")) return mats["VuMeterDial"];
            if (n.Contains("radiodialglass")) return mats["RadioDialGlass"];
            if (n.Contains("speakertweed")) return mats["SpeakerTweed"];
            if (n.Contains("mambocatface")) return mats["MamboCatFace"];
            if (n.Contains("latteart")) return mats["LatteArt"];
            if (n.Contains("honeylabel")) return mats["HoneyLabel"];
            if (n.Contains("goldenhoney")) return mats["Honey"];
            if (n.Contains("whiskeydeepamber")) return mats["WhiskeyAmber"];
            if (n.Contains("tubefilamentglow")) return mats["TubeFilamentGlow"];
            if (n.Contains("amberlampglass")) return mats["AmberLampGlass"];
            if (n.Contains("champagneribbon")) return mats["ChampagneRibbon"];
            if (n.Contains("velvetburgundy")) return mats["VelvetBurgundy"];
            if (n.Contains("pinecone")) return mats["PineCone"];
            if (n.Contains("treeskirtwoven")) return mats["TreeSkirtWoven"];
            if (n.Contains("pineneedle_deep") || n.Contains("pineneedles")) return mats["XmasPineDeep"];
            if (n.Contains("pineneedle_spruce") || n.Contains("pinegreen") || n.Contains("xmaspine")) return mats["XmasPine"];
            if (n.Contains("holidayred") || n.Contains("xmasvelvet")) return mats["XmasVelvet"];
            if (n.Contains("warmglow_fairylights") || n.Contains("warmglow_treestar")) return mats["XmasFairyLights"];
            if (n.Contains("warmglow_vubacklight") || n.Contains("warmglow_radiodial")) return mats["VuAmberBacklight"];
            if (n.Contains("warmglow_vacuumtube")) return mats["VacuumTubeGlow"];
            if (n.Contains("warmglow_starcore")) return mats["StarProjectorCore"];
            if (n.Contains("darkwood_stardome")) return mats["StarProjectorDome"];
            if (n.Contains("darkwood_ampfaceplate")) return mats["AmpFaceplate"];
            if (n.Contains("darkwood_vuneedle")) return mats["Felt"];
            if (n.Contains("crystalglass")) return mats["CrystalGlass"];
            if (n.Contains("crystalice")) return mats["CrystalIce"];
            if (n.Contains("curtainlinen")) return mats["CurtainLinen"];
            if (n.Contains("darkmarble")) return mats["DarkMarble"];
            if (n.Contains("orangeaccent")) return mats["OrangeSleeve"];
            if (n.Contains("creamsleeve")) return mats["CreamSleeve"];
            if (n.Contains("munggreen")) return mats["GreenSleeve"];
            if (n.Contains("darkgunmetal")) return mats["DarkGunmetal"];
            if (n.Contains("pillow_terracotta")) return mats["PillowTerracotta"];
            if (n.Contains("pillow_warmcream") || n.Contains("pillowfabric") || n.Contains("pillowcream")) return mats["PillowCream"];
            if (n.Contains("blacksteel")) return mats["Steel"];
            if (n.Contains("orange")) return mats["OrangeGlow"];
            if (n.Contains("mungplantbright")) return mats["PlantBright"];
            if (n.Contains("mungplant")) return mats["PlantDark"];
            if (n.Contains("mungfabric")) return mats["MungFabric"];
            if (n.Contains("mung") || n.Contains("green")) return mats["GreenGlow"];
            if (n.Contains("goldenvinyl24k")) return mats["GoldenVinyl24K"];
            if (n.Contains("brass")) return mats["Brass"];
            if (n.Contains("alu")) return mats["Aluminum"];
            if (n.Contains("bulb")) return mats["WarmBulb"];
            if (n.Contains("vinyl")) return mats["VinylBlack"];
            if (n.Contains("honey")) return mats["Honey"];
            if (n.Contains("mambo")) return mats["MamboGlow"];
            if (n.Contains("ceramic") || n.Contains("cream") || n.Contains("cone")) return mats["Ceramic"];
            if (n.Contains("leatherseat")) return mats["CognacLeather"];
            if (n.Contains("felt") || n.Contains("charcoal") || n.Contains("cloth") || n.Contains("cord") || n.Contains("soil")) return mats["Felt"];
            if (n.Contains("dark")) return mats["DarkWood"];
            if (n.Contains("beanbag")) return mats["Beanbag"];
            return mats["Walnut"];
        }

        private static void SetupVrcWorld(Transform parent)
        {
            GameObject spawnPoint = new GameObject("SpawnPoint_Entrance");
            spawnPoint.transform.SetParent(parent);
            spawnPoint.transform.position = new Vector3(-4.2f, 0.08f, -3.4f);
            spawnPoint.transform.rotation = Quaternion.Euler(0f, 34f, 0f);

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(VrcWorldPrefabPath);
            GameObject worldObj = prefab != null ? (GameObject)PrefabUtility.InstantiatePrefab(prefab) : new GameObject("VRCWorld");
            worldObj.transform.SetParent(parent);
            worldObj.transform.position = spawnPoint.transform.position;
            worldObj.transform.rotation = spawnPoint.transform.rotation;

            VRC_SceneDescriptor desc = worldObj.GetComponent<VRC_SceneDescriptor>();
            if (desc == null) desc = worldObj.AddComponent<VRCSceneDescriptor>();
            desc.spawns = new[] { spawnPoint.transform };
            desc.RespawnHeightY = -10f;
            EditorUtility.SetDirty(desc);

            // Preserve the uploaded VRChat World Blueprint ID across future scene regenerations!
            PipelineManager pm = worldObj.GetComponent<PipelineManager>();
            if (pm == null) pm = worldObj.AddComponent<PipelineManager>();
            if (!string.IsNullOrEmpty(WorldBlueprintId))
            {
                pm.blueprintId = WorldBlueprintId;
                pm.contentType = PipelineManager.ContentType.world;
                EditorUtility.SetDirty(pm);
                PrefabUtility.RecordPrefabInstancePropertyModifications(pm);
            }
        }

        private static TVManager SetupProTv(Transform parent)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProTvSimplePrefabPath);
            if (prefab == null) return null;
            GameObject proTv = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            proTv.name = "ProTV3_MainPlayer";
            proTv.transform.SetParent(parent);
            // Unpack so we can position speakers across the room & override ProTV's tight 6.5m custom rolloff!
            if (PrefabUtility.IsPartOfPrefabInstance(proTv))
            {
                PrefabUtility.UnpackPrefabInstance(proTv, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            }
            // Place acoustic center right in the middle of the 14m x 10m lounge at unit scale!
            proTv.transform.position = new Vector3(0f, 2.20f, 0.50f);
            proTv.transform.rotation = Quaternion.identity;
            proTv.transform.localScale = Vector3.one;

            // Hide ProTV's default purple "PROTV 3" splash screen & floating canvas so NowPlaying_DisplayWall stays the sole visual hero
            foreach (MeshRenderer mr in proTv.GetComponentsInChildren<MeshRenderer>(true))
            {
                mr.enabled = false;
            }
            foreach (Canvas cv in proTv.GetComponentsInChildren<Canvas>(true))
            {
                cv.enabled = false;
            }

            // Configure EVERY ProTV AudioSource & VRCSpatialAudioSource for lush, even, FULL-ROOM Hi-Fi coverage (20m..40m)!
            foreach (AudioSource src in proTv.GetComponentsInChildren<AudioSource>(true))
            {
                string n = src.gameObject.name.ToLowerInvariant();
                if (n.Contains("left"))
                {
                    src.transform.position = new Vector3(-5.85f, 1.35f, 4.20f);
                }
                else if (n.Contains("right"))
                {
                    src.transform.position = new Vector3(4.50f, 1.35f, 3.80f);
                }
                else
                {
                    src.transform.position = new Vector3(0f, 2.20f, 0.50f);
                }

                bool isStereo = n.Contains("stereo") || n.Contains("center");
                src.rolloffMode = AudioRolloffMode.Linear;
                src.minDistance = 20.0f;
                src.maxDistance = 42.0f;
                src.spatialBlend = isStereo ? 0.0f : 0.18f;
                src.spread = 180f;
                src.dopplerLevel = 0f;
                EditorUtility.SetDirty(src);
            }

            foreach (VRC_SpatialAudioSource vrcSp in proTv.GetComponentsInChildren<VRC_SpatialAudioSource>(true))
            {
                vrcSp.Near = 20.0f;
                vrcSp.Far = 42.0f;
                vrcSp.VolumetricRadius = 12.0f;
                vrcSp.EnableSpatialization = false;
                vrcSp.UseAudioSourceVolumeCurve = true;
                EditorUtility.SetDirty(vrcSp);
            }

            TVManager tv = proTv.GetComponentInChildren<TVManager>(true);
            if (tv != null)
            {
                // NOTE: Do NOT call CopyUdonToProxy(tv) on UdonSharp 1.x ProTV prefabs — the proxy holds the serialized prefab values!
                SerializedObject so = new SerializedObject(tv);
                SetFloatIfFound(so, "defaultVolume", 0.30f);
                // ProTV 3 real serialized field for 2D stereo default is "startWith2DAudio" ("audio3d" is [NonSerialized]!)
                SetBoolIfFound(so, "startWith2DAudio", true);
                SetBoolIfFound(so, "playVideoAfterLoad", true);
                SetFloatIfFound(so, "bufferDelayAfterLoad", 0.0f);
                SetFloatIfFound(so, "maxAllowedLoadingTime", 30.0f);
                SetBoolIfFound(so, "retryUsingAlternateUrl", false);
                SetBoolIfFound(so, "preferAlternateUrlForQuest", false);
                SerializedProperty retryProp = so.FindProperty("defaultRetryCount");
                if (retryProp != null) retryProp.intValue = 0;
                so.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(tv);
            }
            return tv;
        }

        private static AudioLink.AudioLink SetupAudioLink(Transform parent)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AudioLinkPrefabPath);
            if (prefab == null) return null;
            GameObject al = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            al.name = "AudioLink";
            al.transform.SetParent(parent);
            al.transform.position = new Vector3(5.6f, 0.2f, 4.3f);
            // Unpack read-only package prefab so we can clean up the duplicate AudioLink component shipped in 3.1.2
            if (PrefabUtility.IsPartOfPrefabInstance(al))
            {
                PrefabUtility.UnpackPrefabInstance(al, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            }

            AudioLink.AudioLink[] allComps = al.GetComponentsInChildren<AudioLink.AudioLink>(true);
            AudioLink.AudioLink backed = allComps.FirstOrDefault(c => UdonSharpEditorUtility.GetBackingUdonBehaviour(c) != null);
            AudioLink.AudioLink assetDonor = allComps.FirstOrDefault(c => c.audioRenderTexture != null);

            if (backed != null && assetDonor != null && backed != assetDonor)
            {
                UdonSharpEditorUtility.CopyUdonToProxy(backed);
                SerializedObject soBacked = new SerializedObject(backed);
                SerializedObject soDonor = new SerializedObject(assetDonor);
                string[] copyFields = { "audioRenderTexture", "audioMaterial", "audioData2D", "audioSource", "autoDetectAudioTarget" };
                foreach (string f in copyFields)
                {
                    SerializedProperty dst = soBacked.FindProperty(f);
                    SerializedProperty src = soDonor.FindProperty(f);
                    if (dst != null && src != null)
                    {
                        if (src.propertyType == SerializedPropertyType.ObjectReference && src.objectReferenceValue != null)
                            dst.objectReferenceValue = src.objectReferenceValue;
                        else if (src.propertyType == SerializedPropertyType.Boolean)
                            dst.boolValue = src.boolValue;
                    }
                }
                SetBoolIfFound(soBacked, "audioDataToggle", true);
                soBacked.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(backed);
                Object.DestroyImmediate(assetDonor);
                Debug.Log("[HachimiWorld] Fixed AudioLink 3.1.2 duplicate component, transferred audioRenderTexture & enabled audioDataToggle.");
                return backed;
            }

            AudioLink.AudioLink resolved = backed ?? assetDonor;
            if (resolved != null)
            {
                SerializedObject soAlToggle = new SerializedObject(resolved);
                SetBoolIfFound(soAlToggle, "audioDataToggle", true);
                soAlToggle.ApplyModifiedPropertiesWithoutUndo();
                if (UdonSharpEditorUtility.GetBackingUdonBehaviour(resolved) != null)
                    UdonSharpEditorUtility.CopyProxyToUdon(resolved);
            }
            return resolved;
        }

        private static AudioSource GetFirstNonNullSpeakerFromProp(SerializedProperty arrProp)
        {
            if (arrProp == null || !arrProp.isArray) return null;
            for (int k = 0; k < arrProp.arraySize; k++)
            {
                AudioSource s = arrProp.GetArrayElementAtIndex(k).objectReferenceValue as AudioSource;
                if (s != null) return s;
            }
            return null;
        }

        private static void WireProTvAudioLink(TVManager tv, AudioLink.AudioLink audioLink)
        {
            if (tv == null || audioLink == null) return;

            AudioAdapter adapter = tv.GetComponentInChildren<AudioAdapter>(true);
            if (adapter == null)
            {
                GameObject adapterObj = new GameObject("AudioAdapter_AudioLink");
                adapterObj.transform.SetParent(tv.transform, false);
                adapter = adapterObj.AddUdonSharpComponent<AudioAdapter>();
            }

            // Read VPManagers strictly in TVManager.videoManagers serialized index order so AudioAdapter.targetSpeakers[tv.videoPlayer] matches 1-to-1!
            // NOTE: Never call CopyUdonToProxy on ProTV 3 UdonSharp 1.x prefabs (their C# proxy IS the source of truth!).
            SerializedObject soTv = new SerializedObject(tv);
            SerializedProperty vmProp = soTv.FindProperty("videoManagers");
            List<VPManager> managerList = new List<VPManager>();
            if (vmProp != null && vmProp.isArray && vmProp.arraySize > 0)
            {
                for (int i = 0; i < vmProp.arraySize; i++)
                {
                    VPManager m = vmProp.GetArrayElementAtIndex(i).objectReferenceValue as VPManager;
                    if (m != null) managerList.Add(m);
                }
            }
            if (managerList.Count == 0)
            {
                managerList.AddRange(tv.GetComponentsInChildren<VPManager>(true));
            }
            VPManager[] managers = managerList.ToArray();
            AudioSource[] speakers = new AudioSource[managers.Length];
            VRCAVProVideoSpeaker[] allAvProSpeakers = Object.FindObjectsOfType<VRCAVProVideoSpeaker>(true);

            for (int i = 0; i < managers.Length; i++)
            {
                VPManager mgr = managers[i];
                SerializedObject soMgr = new SerializedObject(mgr);

                // Resolve from VPManager's actual serialized stereoSpeakers[] (unmuted in 2D audio mode), falling back to spatialSpeakers[]
                AudioSource resolvedSpk =
                    GetFirstNonNullSpeakerFromProp(soMgr.FindProperty("stereoSpeakers"))
                    ?? GetFirstNonNullSpeakerFromProp(soMgr.FindProperty("spatialSpeakers"));

                if (resolvedSpk == null)
                {
                    BaseVRCVideoPlayer vp = mgr.GetComponent<BaseVRCVideoPlayer>();
                    if (vp is VRCAVProVideoPlayer avpro)
                    {
                        VRCAVProVideoSpeaker match =
                            allAvProSpeakers.FirstOrDefault(s => s.VideoPlayer == avpro && s.gameObject.activeInHierarchy)
                            ?? allAvProSpeakers.FirstOrDefault(s => s.VideoPlayer == avpro);
                        if (match != null) resolvedSpk = match.GetComponent<AudioSource>();
                    }
                    else if (vp is VRCUnityVideoPlayer unityVp)
                    {
                        FieldInfo fi = typeof(VRCUnityVideoPlayer).GetField("targetAudioSources", BindingFlags.Instance | BindingFlags.NonPublic);
                        AudioSource[] arr = fi?.GetValue(unityVp) as AudioSource[];
                        if (arr != null) resolvedSpk = arr.FirstOrDefault(s => s != null);
                    }
                }
                speakers[i] = resolvedSpk;
            }

            SerializedObject soAdapter = new SerializedObject(adapter);
            soAdapter.FindProperty("tv").objectReferenceValue = tv;
            soAdapter.FindProperty("enableAudioLink").boolValue = true;
            soAdapter.FindProperty("audioLinkInstance").objectReferenceValue = audioLink;
            SerializedProperty spProp = soAdapter.FindProperty("targetSpeakers");
            spProp.arraySize = speakers.Length;
            for (int i = 0; i < speakers.Length; i++)
            {
                spProp.GetArrayElementAtIndex(i).objectReferenceValue = speakers[i];
            }
            soAdapter.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(adapter);

            if (speakers.Length > 0 && speakers[0] != null)
            {
                SerializedObject soAl = new SerializedObject(audioLink);
                SerializedProperty srcProp = soAl.FindProperty("audioSource");
                if (srcProp != null) srcProp.objectReferenceValue = speakers[0];
                SetBoolIfFound(soAl, "audioDataToggle", true);
                soAl.ApplyModifiedPropertiesWithoutUndo();
                if (UdonSharpEditorUtility.GetBackingUdonBehaviour(audioLink) != null)
                {
                    UdonSharpEditorUtility.CopyProxyToUdon(audioLink);
                }
            }
            string summary = string.Join(", ", managers.Select((m, idx) => $"{m.name}->{(speakers[idx] != null ? speakers[idx].name : "NULL")}"));
            Debug.Log($"[HachimiWorld] Wired ProTV AudioAdapter -> AudioLink ({speakers.Count(s => s != null)}/{speakers.Length}): {summary}");
        }

        private static PlayerBridge SetupPlayerBridge(Transform parent, TVManager tv, TurntableController ttCtrl,
            List<VinylRecordItem> vinylItems, Text statusText, Text telemetryRightText, Image progressFill,
            GameObject transitionBannerRoot = null, Text transitionBannerText = null)
        {
            GameObject go = new GameObject("PlayerBridge_ProTV");
            go.transform.SetParent(parent);
            PlayerBridge pb = go.AddUdonSharpComponent<PlayerBridge>();

            SerializedObject so = new SerializedObject(pb);
            so.FindProperty("tv").objectReferenceValue = tv;
            so.FindProperty("turntableController").objectReferenceValue = ttCtrl;
            so.FindProperty("playbackStatusText").objectReferenceValue = statusText;
            so.FindProperty("playbackTelemetryRightText").objectReferenceValue = telemetryRightText;
            so.FindProperty("progressFillImage").objectReferenceValue = progressFill;
            so.FindProperty("transitionBannerRoot").objectReferenceValue = transitionBannerRoot;
            so.FindProperty("transitionBannerText").objectReferenceValue = transitionBannerText;
            so.FindProperty("autoAdvanceNextTrack").boolValue = true;
            so.FindProperty("videoPlayerCount").intValue = tv != null ? Mathf.Max(1, tv.GetComponentsInChildren<VPManager>(true).Length) : 3;

            SerializedProperty catArr = so.FindProperty("vinylCatalog");
            catArr.arraySize = vinylItems.Count;
            for (int i = 0; i < vinylItems.Count; i++)
            {
                catArr.GetArrayElementAtIndex(i).objectReferenceValue = vinylItems[i];
            }

            // Production Multi-Channel 4-Buffer Ring Flat URLs (#1641/#1676: 3 channels x 80 slots = 240 flat VRCUrls!)
            string[] channelKeys = { "hot", "recommend", "recent" };
            const int SlotsPerChannel = 80;
            int totalFlatSlots = channelKeys.Length * SlotsPerChannel;
            SerializedProperty chAudioArr = so.FindProperty("channelAudioUrls");
            SerializedProperty chCoverArr = so.FindProperty("channelCoverUrls");
            chAudioArr.arraySize = totalFlatSlots;
            chCoverArr.arraySize = totalFlatSlots;
            for (int c = 0; c < channelKeys.Length; c++)
            {
                string chKey = channelKeys[c];
                for (int s = 0; s < SlotsPerChannel; s++)
                {
                    int flatIdx = c * SlotsPerChannel + s;
                    SetVrcUrl(chAudioArr.GetArrayElementAtIndex(flatIdx), $"{API_BASE}/vrc/channel/audio?world={WORLD_ID}&channel={chKey}&slot={s}");
                    SetVrcUrl(chCoverArr.GetArrayElementAtIndex(flatIdx), $"{COVER_BASE}/vrc/{WORLD_ID}/channel/{chKey}/slot-{s}.jpg");
                }
            }

            // 8 rotating full-catalog global random slots (#1660)
            const int RandomSlotCount = 8;
            SerializedProperty rndNextArr = so.FindProperty("randomNextUrls");
            SerializedProperty rndAudioArr = so.FindProperty("randomAudioUrls");
            SerializedProperty rndCoverArr = so.FindProperty("randomCoverUrls");
            rndNextArr.arraySize = RandomSlotCount;
            rndAudioArr.arraySize = RandomSlotCount;
            rndCoverArr.arraySize = RandomSlotCount;
            for (int r = 0; r < RandomSlotCount; r++)
            {
                SetVrcUrl(rndNextArr.GetArrayElementAtIndex(r), $"{API_BASE}/vrc/random/next?world={WORLD_ID}&slot={r}");
                SetVrcUrl(rndAudioArr.GetArrayElementAtIndex(r), $"{API_BASE}/vrc/random/audio?world={WORLD_ID}&slot={r}");
                SetVrcUrl(rndCoverArr.GetArrayElementAtIndex(r), $"{COVER_BASE}/vrc/{WORLD_ID}/random/slot-{r}.jpg");
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(pb);
            return pb;
        }

        private static ChartManager SetupChartManager(Transform parent, List<VinylRecordItem> vinylItems,
            TurntableController ttCtrl, PlayerBridge playerBridge, Text headerText, Text channelPanelStatusText, Text contributorsText,
            Text contributorsNamesText, Text contributorsLeftCol, Text contributorsRightCol, Text statusText)
        {
            GameObject go = new GameObject("ChartManager_Hachimi");
            go.transform.SetParent(parent);
            ChartManager cm = go.AddUdonSharpComponent<ChartManager>();

            SerializedObject so = new SerializedObject(cm);
            SetVrcUrl(so.FindProperty("contributorsUrl"), $"{API_BASE}/vrc/contributors?world={WORLD_ID}");
            SerializedProperty catArr = so.FindProperty("vinylCatalog");
            catArr.arraySize = vinylItems.Count;
            for (int i = 0; i < vinylItems.Count; i++)
            {
                catArr.GetArrayElementAtIndex(i).objectReferenceValue = vinylItems[i];
            }

            // Production Multi-Channel 4-Buffer Ring URLs (#1641/#1676: hot / recommend / recent x 80 flat slots = 240)
            string[] channelKeys = { "hot", "recommend", "recent" };
            const int SlotsPerChannel = 80;
            SerializedProperty chListArr = so.FindProperty("channelListUrls");
            SerializedProperty chRefreshArr = so.FindProperty("channelRefreshUrls");
            SerializedProperty chCoverArr = so.FindProperty("channelCoverUrls");
            chListArr.arraySize = channelKeys.Length;
            chRefreshArr.arraySize = channelKeys.Length;
            chCoverArr.arraySize = channelKeys.Length * SlotsPerChannel;
            for (int c = 0; c < channelKeys.Length; c++)
            {
                string chKey = channelKeys[c];
                SetVrcUrl(chListArr.GetArrayElementAtIndex(c), $"{API_BASE}/vrc/channel/list?world={WORLD_ID}&channel={chKey}");
                SetVrcUrl(chRefreshArr.GetArrayElementAtIndex(c), $"{API_BASE}/vrc/channel/refresh?world={WORLD_ID}&channel={chKey}");
                for (int s = 0; s < SlotsPerChannel; s++)
                {
                    int flatIdx = c * SlotsPerChannel + s;
                    SetVrcUrl(chCoverArr.GetArrayElementAtIndex(flatIdx), $"{COVER_BASE}/vrc/{WORLD_ID}/channel/{chKey}/slot-{s}.jpg");
                }
            }

            so.FindProperty("turntableController").objectReferenceValue = ttCtrl;
            so.FindProperty("playerBridge").objectReferenceValue = playerBridge;
            so.FindProperty("chartHeaderText").objectReferenceValue = headerText;
            so.FindProperty("channelPanelStatusText").objectReferenceValue = channelPanelStatusText;
            so.FindProperty("contributorsWallText").objectReferenceValue = contributorsText;
            so.FindProperty("contributorsNamesText").objectReferenceValue = contributorsNamesText;
            so.FindProperty("contributorsLeftColText").objectReferenceValue = contributorsLeftCol;
            so.FindProperty("contributorsRightColText").objectReferenceValue = contributorsRightCol;
            so.FindProperty("statusText").objectReferenceValue = statusText;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(cm);

            // Sprint 15 S15.1: Back-wire ChartManager onto TurntableController for channel-aware Vinyl Wall active-slot halo!
            if (ttCtrl != null)
            {
                SerializedObject soTtCm = new SerializedObject(ttCtrl);
                soTtCm.FindProperty("chartManager").objectReferenceValue = cm;
                soTtCm.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(ttCtrl);
            }
            return cm;
        }

        private static void SetupMediaTestBench1639(Transform parent, TVManager tv, Dictionary<string, Material> mats)
        {
            GameObject root = new GameObject("MediaTestBench_1639");
            root.transform.SetParent(parent);
            // Mounted cleanly on North Wall between HiFiSpeaker_Right (0.85) and ProTV (4.35), facing South into the room!
            root.transform.position = new Vector3(2.22f, 1.95f, 4.82f);
            root.transform.rotation = Quaternion.identity;

            CreatePbBox("Bench_Backboard", root.transform, new Vector3(0f, 0f, 0.04f), new Vector3(2.38f, 1.85f, 0.08f), mats["DarkWood"], true, false);

            // Cover Preview Quad (top-left)
            GameObject coverQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            coverQuad.name = "Bench_CoverPreview";
            coverQuad.transform.SetParent(root.transform, false);
            coverQuad.transform.localPosition = new Vector3(-0.78f, 0.42f, -0.01f);
            coverQuad.transform.localScale = new Vector3(0.68f, 0.68f, 1f);
            Object.DestroyImmediate(coverQuad.GetComponent<Collider>());
            MeshRenderer coverMr = coverQuad.GetComponent<MeshRenderer>();
            coverMr.sharedMaterial = CreateColorMat("Mat_BenchCoverPreview", "#24221E", 0f, 0.2f);

            // 7-Row Scorecard (top-right)
            Text summaryText = CreateWorldSign("Bench_Summary", root.transform,
                new Vector3(0.36f, 0.36f, -0.01f), Vector3.zero,
                "#1639 实时媒体矩阵验证\n等待 ProTV 就绪...", 1.50f, 0.96f, HexColor("#EBE9E7"), HexColor("#181614"));
            summaryText.alignment = TextAnchor.UpperLeft;
            summaryText.resizeTextMinSize = 10;
            summaryText.resizeTextMaxSize = 20;

            // Live Timestamped Log (middle)
            Text detailLogText = CreateWorldSign("Bench_DetailLog", root.transform,
                new Vector3(0f, -0.34f, -0.01f), Vector3.zero,
                "Logs...", 2.22f, 0.38f, HexColor("#94C33E"), HexColor("#141311"));
            detailLogText.alignment = TextAnchor.UpperLeft;
            detailLogText.resizeTextMinSize = 8;
            detailLogText.resizeTextMaxSize = 15;

            MediaTestBench bench = root.AddUdonSharpComponent<MediaTestBench>();
            SerializedObject so = new SerializedObject(bench);
            so.FindProperty("tv").objectReferenceValue = tv;
            SetVrcUrl(so.FindProperty("channelListUrl"), $"{API_BASE}/vrc/channel/list?world={WORLD_ID}&channel=hot");
            SetVrcUrl(so.FindProperty("contributorsUrl"), $"{API_BASE}/vrc/contributors?world={WORLD_ID}");
            SetVrcUrl(so.FindProperty("coverJpgUrl"), $"{COVER_BASE}/vrc/{WORLD_ID}/channel/hot/slot-0.jpg");
            SetVrcUrl(so.FindProperty("channelAudioUrl"), $"{API_BASE}/vrc/channel/audio?world={WORLD_ID}&channel=hot&slot=0");
            SetVrcUrl(so.FindProperty("randomNextUrl"), $"{API_BASE}/vrc/random/next?world={WORLD_ID}&slot=0");
            SetVrcUrl(so.FindProperty("randomAudioUrl"), $"{API_BASE}/vrc/random/audio?world={WORLD_ID}&slot=0");
            so.FindProperty("coverPreviewRenderer").objectReferenceValue = coverMr;
            so.FindProperty("summaryText").objectReferenceValue = summaryText;
            so.FindProperty("detailLogText").objectReferenceValue = detailLogText;
            so.FindProperty("autoRunOnReady").boolValue = true;
            so.FindProperty("videoPlayerCount").intValue = tv != null ? Mathf.Max(1, tv.GetComponentsInChildren<VPManager>(true).Length) : 3;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(bench);

            // 6 Interactive Buttons along bottom row of the test bench
            float by = -0.72f;
            CreateInteractButton("Btn_1639_AutoRun", root.transform, new Vector3(-0.92f, by, -0.02f), Vector3.zero,
                new Vector3(0.34f, 0.22f, 0.04f), mats["OrangeGlow"], "▶ 自动全测", bench, "RunAutoMatrix");
            CreateInteractButton("Btn_1639_ChAudio", root.transform, new Vector3(-0.55f, by, -0.02f), Vector3.zero,
                new Vector3(0.34f, 0.22f, 0.04f), mats["GreenGlow"], "频道音频", bench, "TestChannelAudio");
            CreateInteractButton("Btn_1639_RndNext", root.transform, new Vector3(-0.18f, by, -0.02f), Vector3.zero,
                new Vector3(0.34f, 0.22f, 0.04f), mats["GreenGlow"], "随机抽取", bench, "TestRandomNext");
            CreateInteractButton("Btn_1639_RndAudio", root.transform, new Vector3(0.19f, by, -0.02f), Vector3.zero,
                new Vector3(0.34f, 0.22f, 0.04f), mats["Brass"], "随机音频", bench, "TestRandomAudio");
            CreateInteractButton("Btn_1639_Cover", root.transform, new Vector3(0.56f, by, -0.02f), Vector3.zero,
                new Vector3(0.34f, 0.22f, 0.04f), mats["Brass"], "R2 封面", bench, "TestCoverJpg");
            CreateInteractButton("Btn_1639_SwitchVP", root.transform, new Vector3(0.93f, by, -0.02f), Vector3.zero,
                new Vector3(0.34f, 0.22f, 0.04f), mats["Steel"], "切播放器", bench, "CycleVideoPlayer");
        }

        private static void SetVrcUrl(SerializedProperty prop, string url)
        {
            if (prop == null) return;
            SerializedProperty urlField = prop.FindPropertyRelative("url");
            if (urlField != null) urlField.stringValue = url;
        }

        private static void SetFloatIfFound(SerializedObject so, string name, float value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p != null) p.floatValue = value;
        }

        private static void SetBoolIfFound(SerializedObject so, string name, bool value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p != null) p.boolValue = value;
        }

        private static Image CreateProgressBar(string name, Transform parent, Vector3 localPos,
            float widthMeters, float heightMeters, Color bgColor, Color fillColor)
        {
            GameObject canvasObj = new GameObject(name);
            canvasObj.transform.SetParent(parent, false);
            canvasObj.transform.localPosition = localPos;
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;

            float pxPerMeter = 220f;
            RectTransform rect = canvasObj.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(widthMeters * pxPerMeter, heightMeters * pxPerMeter);
            rect.localScale = Vector3.one / pxPerMeter;

            GameObject bgObj = new GameObject("Track");
            bgObj.transform.SetParent(canvasObj.transform, false);
            Image bgImg = bgObj.AddComponent<Image>();
            bgImg.color = bgColor;
            RectTransform bgRect = bgObj.GetComponent<RectTransform>();
            bgRect.anchorMin = Vector2.zero;
            bgRect.anchorMax = Vector2.one;
            bgRect.offsetMin = Vector2.zero;
            bgRect.offsetMax = Vector2.zero;

            GameObject fillObj = new GameObject("Fill");
            fillObj.transform.SetParent(canvasObj.transform, false);
            Image fillImg = fillObj.AddComponent<Image>();
            fillImg.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            fillImg.color = fillColor;
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillOrigin = 0;
            fillImg.fillAmount = 0f;
            RectTransform fillRect = fillObj.GetComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            return fillImg;
        }

        private static Material CreateAudioLinkSpectrumMat(string name)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("AudioLink/Internal/AudioLinkSpectrumUI")
                ?? Shader.Find("AudioLink/Internal/AudioLink_4Band")
                ?? Shader.Find("Unlit/Color");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", HexColor("#151412"));
            if (mat.HasProperty("_SpectrumFixedColor")) mat.SetColor("_SpectrumFixedColor", HexColor("#FF7022"));
            if (mat.HasProperty("_UnderSpectrumColor")) mat.SetColor("_UnderSpectrumColor", new Color(1f, 0.44f, 0.13f, 0.25f));
            if (mat.HasProperty("_Band0Color")) mat.SetColor("_Band0Color", HexColor("#FF7022"));
            if (mat.HasProperty("_Band1Color")) mat.SetColor("_Band1Color", HexColor("#DFB668"));
            if (mat.HasProperty("_Band2Color")) mat.SetColor("_Band2Color", HexColor("#94C33E"));
            if (mat.HasProperty("_Band3Color")) mat.SetColor("_Band3Color", HexColor("#EBE9E7"));
            if (mat.HasProperty("_SpectrumGain")) mat.SetFloat("_SpectrumGain", 1.35f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void SetupM0CoverTest(Transform parent, Material frameMat, Material coverMat)
        {
            GameObject root = new GameObject("LiveCover_TestBay");
            root.transform.SetParent(parent);
            root.transform.position = new Vector3(1.55f, 2.45f, 4.84f);

            CreatePbBox("CoverFrame", root.transform, Vector3.zero, new Vector3(1.10f, 1.10f, 0.06f), frameMat, true, false);
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "M0_CoverQuad_ClickToReload";
            quad.transform.SetParent(root.transform, false);
            quad.transform.localPosition = new Vector3(0f, 0f, -0.045f);
            quad.transform.localScale = new Vector3(0.98f, 0.98f, 1f);
            MeshRenderer mr = quad.GetComponent<MeshRenderer>();
            mr.sharedMaterial = coverMat;

            Text st = CreateWorldSign("CoverStatusText", root.transform, new Vector3(0f, -0.78f, -0.04f), Vector3.zero,
                "Live R2 Direct Cover\n(Click to test)", 1.35f, 0.42f, HexColor("#EBE9E7"), HexColor("#23211D"));

            M0CoverImageTest comp = quad.AddUdonSharpComponent<M0CoverImageTest>();
            SerializedObject so = new SerializedObject(comp);
            SetVrcUrl(so.FindProperty("coverUrl"), $"{COVER_BASE}/vrc/{WORLD_ID}/channel/hot/slot-0.jpg");
            so.FindProperty("targetRenderer").objectReferenceValue = mr;
            so.FindProperty("statusText").objectReferenceValue = st;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(comp);
        }

        private static Text CreateTopInteractButton(string name, Transform parent, Vector3 localPos, Vector3 localEuler,
            Vector3 size, Material mat, string label, UdonSharpBehaviour target, string eventName)
        {
            GameObject holder = new GameObject(name);
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = localPos;
            holder.transform.localEulerAngles = localEuler;

            GameObject btn = GameObject.CreatePrimitive(PrimitiveType.Cube);
            btn.name = $"{name}_Collider";
            btn.transform.SetParent(holder.transform, false);
            btn.transform.localPosition = Vector3.zero;
            btn.transform.localScale = size;
            btn.GetComponent<MeshRenderer>().sharedMaterial = mat;

            // Rotate label (90, 180, 0) so text faces straight UP; satin buttons use crisp warm-white text, only high-emission glow uses dark text!
            bool isBrightMat = mat != null && (mat.name.Contains("OrangeGlow") || mat.name.Contains("GreenGlow"));
            Color lblCol = isBrightMat ? HexColor("#171512") : HexColor("#FFFBF4");
            Color lblBg = isBrightMat ? new Color(1f, 1f, 1f, 0.0f) : new Color(0f, 0f, 0f, 0.22f);
            Text labelText = CreateWorldSign($"{name}_Label", holder.transform, new Vector3(0f, size.y * 0.5f + 0.004f, 0f), new Vector3(90f, 180f, 0f),
                label, size.x * 0.92f, size.z * 0.88f, lblCol, lblBg);

            AudioClip clickClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav");
            AudioSource clickSrc = null;
            if (clickClip != null)
            {
                clickSrc = btn.AddComponent<AudioSource>();
                clickSrc.clip = clickClip;
                clickSrc.playOnAwake = false;
                clickSrc.spatialBlend = 0.85f;
                clickSrc.volume = 0.55f;
            }

            SimpleInteractButton sib = btn.AddUdonSharpComponent<SimpleInteractButton>();
            SerializedObject so = new SerializedObject(sib);
            so.FindProperty("targetBehaviour").objectReferenceValue = target;
            so.FindProperty("eventName").stringValue = eventName;
            so.FindProperty("clickAudio").objectReferenceValue = clickSrc;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(sib);
            return labelText;
        }

        private static Text CreateInteractButton(string name, Transform parent, Vector3 localPos, Vector3 localEuler,
            Vector3 size, Material mat, string label, UdonSharpBehaviour target, string eventName)
        {
            GameObject holder = new GameObject(name);
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = localPos;
            holder.transform.localEulerAngles = localEuler;

            GameObject btn = GameObject.CreatePrimitive(PrimitiveType.Cube);
            btn.name = $"{name}_Collider";
            btn.transform.SetParent(holder.transform, false);
            btn.transform.localPosition = Vector3.zero;
            btn.transform.localScale = size;
            btn.GetComponent<MeshRenderer>().sharedMaterial = mat;

            bool isBrightMat = mat != null && (mat.name.Contains("OrangeGlow") || mat.name.Contains("GreenGlow"));
            Color lblCol = isBrightMat ? HexColor("#171512") : HexColor("#FFFBF4");
            Color lblBg = isBrightMat ? new Color(1f, 1f, 1f, 0.0f) : new Color(0f, 0f, 0f, 0.22f);
            Text labelText = CreateWorldSign($"{name}_Label", holder.transform, new Vector3(0f, 0f, -size.z * 0.5f - 0.008f), Vector3.zero,
                label, size.x * 0.94f, size.y * 0.88f, lblCol, lblBg);

            AudioClip clickClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav");
            AudioSource clickSrc = null;
            if (clickClip != null)
            {
                clickSrc = btn.AddComponent<AudioSource>();
                clickSrc.clip = clickClip;
                clickSrc.playOnAwake = false;
                clickSrc.spatialBlend = 0.85f;
                clickSrc.volume = 0.55f;
            }

            SimpleInteractButton sib = btn.AddUdonSharpComponent<SimpleInteractButton>();
            SerializedObject so = new SerializedObject(sib);
            so.FindProperty("targetBehaviour").objectReferenceValue = target;
            so.FindProperty("eventName").stringValue = eventName;
            so.FindProperty("clickAudio").objectReferenceValue = clickSrc;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(sib);
            return labelText;
        }

        /// <summary>
        /// Builds a crisp 4-rail recessed architectural molding rectangle with clean butt joints (ZERO corner Z-fighting!).
        /// wallAxis: 0 = North (Z face, spans X), 1 = South (Z face, spans X), 2 = East (X face, spans Z).
        /// </summary>
        private static void CreateWallMoldingFrame(string name, Transform parent, Vector3 center,
            float width, float height, int wallAxis, Material mat, float railThick = 0.020f, float depth = 0.010f)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = center;
            float innerH = Mathf.Max(0.05f, height - railThick * 2f);
            float halfW = width * 0.5f - railThick * 0.5f;
            float halfH = height * 0.5f - railThick * 0.5f;

            if (wallAxis == 2)
            {
                // East wall: spans along Z & Y, protrudes along X
                CreatePbBox("Top",    root.transform, new Vector3(0f,  halfH, 0f),     new Vector3(depth, railThick, width),  mat, true, false);
                CreatePbBox("Bot",    root.transform, new Vector3(0f, -halfH, 0f),     new Vector3(depth, railThick, width),  mat, true, false);
                CreatePbBox("Left",   root.transform, new Vector3(0f, 0f, -halfW),     new Vector3(depth, innerH, railThick), mat, true, false);
                CreatePbBox("Right",  root.transform, new Vector3(0f, 0f,  halfW),     new Vector3(depth, innerH, railThick), mat, true, false);
            }
            else
            {
                // North/South walls: spans along X & Y, protrudes along Z
                CreatePbBox("Top",    root.transform, new Vector3(0f,  halfH, 0f),     new Vector3(width, railThick, depth),  mat, true, false);
                CreatePbBox("Bot",    root.transform, new Vector3(0f, -halfH, 0f),     new Vector3(width, railThick, depth),  mat, true, false);
                CreatePbBox("Left",   root.transform, new Vector3(-halfW, 0f, 0f),     new Vector3(railThick, innerH, depth), mat, true, false);
                CreatePbBox("Right",  root.transform, new Vector3( halfW, 0f, 0f),     new Vector3(railThick, innerH, depth), mat, true, false);
            }
        }

        private static void CreateFramedArt(string name, Transform parent, Vector3 pos, Vector3 euler,
            float width, float height, Material frameMat, Material artMat)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = pos;
            root.transform.eulerAngles = euler;

            CreatePbBox("Frame", root.transform, new Vector3(0f, 0f, 0.025f), new Vector3(width + 0.10f, height + 0.10f, 0.05f), frameMat, true, false);
            GameObject art = GameObject.CreatePrimitive(PrimitiveType.Quad);
            art.name = "Canvas";
            art.transform.SetParent(root.transform, false);
            art.transform.localPosition = new Vector3(0f, 0f, -0.008f);
            art.transform.localScale = new Vector3(width, height, 1f);
            Object.DestroyImmediate(art.GetComponent<Collider>());
            art.GetComponent<MeshRenderer>().sharedMaterial = artMat;
            GameObjectUtility.SetStaticEditorFlags(art, RoomStaticFlags);
        }

        private static GameObject CreatePbBox(string name, Transform parent, Vector3 localPos, Vector3 size,
            Material mat, bool isStatic, bool addCollider = true)
        {
            ProBuilderMesh pb = ShapeGenerator.GenerateCube(PivotLocation.Center, size);
            GameObject go = pb.gameObject;
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null) mr.sharedMaterial = mat;
            pb.ToMesh();
            pb.Refresh();

            MeshFilter mf = go.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                // Clone into a pure standard Unity Mesh and strip ProBuilderMesh so ZERO non-whitelisted ProBuilder components ship to VRChat!
                Mesh cleanMesh = Object.Instantiate(mf.sharedMesh);
                cleanMesh.name = $"{name}_Mesh";
                if (isStatic)
                {
                    Unwrapping.GenerateSecondaryUVSet(cleanMesh);
                }
                mf.sharedMesh = cleanMesh;
            }
            Object.DestroyImmediate(pb);

            MeshCollider mc = go.GetComponent<MeshCollider>();
            if (mc != null) Object.DestroyImmediate(mc);
            if (addCollider)
            {
                BoxCollider bc = go.AddComponent<BoxCollider>();
                bc.size = size;
            }
            if (isStatic) GameObjectUtility.SetStaticEditorFlags(go, RoomStaticFlags);
            return go;
        }

        private static Font LoadBrandEditorialFont()
        {
            Font f = AssetDatabase.LoadAssetAtPath<Font>("Assets/_HachimiWorld/Fonts/LXGWWenKaiLite-Medium.ttf");
            if (f == null) f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return f;
        }

        private static Text CreateNowPlayingTransitionStrip(Transform nowPlayingRoot, out GameObject stripRoot)
        {
            const float pxPerMeter = 380f;
            const float widthMeters = 1.88f;
            const float heightMeters = 0.082f;
            float wPx = widthMeters * pxPerMeter;
            float hPx = heightMeters * pxPerMeter;

            stripRoot = new GameObject("NowPlaying_TransitionStrip");
            stripRoot.transform.SetParent(nowPlayingRoot, false);
            stripRoot.transform.localPosition = new Vector3(0.58f, -0.068f, -0.021f);
            stripRoot.transform.localEulerAngles = Vector3.zero;

            Canvas canvas = stripRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            RectTransform rect = stripRoot.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(wPx, hPx);
            rect.localScale = Vector3.one / pxPerMeter;

            // Warm dark amber-charcoal translucent OLED pill backdrop
            GameObject bgObj = new GameObject("Background");
            bgObj.transform.SetParent(stripRoot.transform, false);
            Image bgImg = bgObj.AddComponent<Image>();
            bgImg.color = new Color(0.145f, 0.105f, 0.072f, 0.94f);
            RectTransform bgRect = bgObj.GetComponent<RectTransform>();
            bgRect.anchorMin = Vector2.zero;
            bgRect.anchorMax = Vector2.one;
            bgRect.offsetMin = Vector2.zero;
            bgRect.offsetMax = Vector2.zero;

            // Subtle top & bottom warm amber hairline edges (1px)
            Color hairline = new Color(1.0f, 0.439f, 0.133f, 0.26f);
            for (int edge = 0; edge < 2; edge++)
            {
                GameObject lineObj = new GameObject(edge == 0 ? "TopBorder" : "BottomBorder");
                lineObj.transform.SetParent(stripRoot.transform, false);
                Image lineImg = lineObj.AddComponent<Image>();
                lineImg.color = hairline;
                RectTransform lr = lineObj.GetComponent<RectTransform>();
                lr.anchorMin = new Vector2(0f, edge == 0 ? 1f : 0f);
                lr.anchorMax = new Vector2(1f, edge == 0 ? 1f : 0f);
                lr.pivot = new Vector2(0.5f, edge == 0 ? 1f : 0f);
                lr.sizeDelta = new Vector2(0f, 1.5f);
                lr.anchoredPosition = Vector2.zero;
            }

            // Crisp vibrant-orange left accent bar (#FF7022)
            GameObject barObj = new GameObject("AccentBar");
            barObj.transform.SetParent(stripRoot.transform, false);
            Image barImg = barObj.AddComponent<Image>();
            barImg.color = HexColor("#FF7022");
            RectTransform barRect = barObj.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0f, 0f);
            barRect.anchorMax = new Vector2(0f, 1f);
            barRect.pivot = new Vector2(0f, 0.5f);
            barRect.sizeDelta = new Vector2(6f, 0f);
            barRect.anchoredPosition = Vector2.zero;

            GameObject txtObj = new GameObject("Label");
            txtObj.transform.SetParent(stripRoot.transform, false);
            Text txt = txtObj.AddComponent<Text>();
            txt.text = "";
            txt.alignment = TextAnchor.MiddleLeft;
            txt.color = HexColor("#FAF5EC");
            txt.fontStyle = FontStyle.Normal;
            txt.supportRichText = true;
            txt.fontSize = 19;
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 12;
            txt.resizeTextMaxSize = 19;
            txt.font = LoadBrandEditorialFont();
            RectTransform txtRect = txtObj.GetComponent<RectTransform>();
            txtRect.anchorMin = Vector2.zero;
            txtRect.anchorMax = Vector2.one;
            txtRect.offsetMin = new Vector2(18f, 3f);
            txtRect.offsetMax = new Vector2(-12f, -3f);

            stripRoot.SetActive(false);
            return txt;
        }

        private static Text CreateEditorialText(string name, Transform parent, Vector3 localPos, Vector3 localEuler,
            string label, float widthMeters, float heightMeters, Color textColor, Color bgColor,
            TextAnchor alignment, int minSize, int maxSize, FontStyle style = FontStyle.Normal,
            float pxPerMeter = 380f, float lineSpacing = 1.15f)
        {
            GameObject canvasObj = new GameObject(name);
            canvasObj.transform.SetParent(parent, false);
            canvasObj.transform.localPosition = localPos;
            canvasObj.transform.localEulerAngles = localEuler;

            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;

            RectTransform rect = canvasObj.GetComponent<RectTransform>();
            float wPx = widthMeters * pxPerMeter;
            float hPx = heightMeters * pxPerMeter;
            rect.sizeDelta = new Vector2(wPx, hPx);
            rect.localScale = Vector3.one / pxPerMeter;

            if (bgColor.a > 0.005f)
            {
                GameObject bgObj = new GameObject("Background");
                bgObj.transform.SetParent(canvasObj.transform, false);
                Image bgImg = bgObj.AddComponent<Image>();
                bgImg.color = bgColor;
                RectTransform bgRect = bgObj.GetComponent<RectTransform>();
                bgRect.anchorMin = Vector2.zero;
                bgRect.anchorMax = Vector2.one;
                bgRect.offsetMin = Vector2.zero;
                bgRect.offsetMax = Vector2.zero;
            }

            GameObject txtObj = new GameObject("Label");
            txtObj.transform.SetParent(canvasObj.transform, false);
            Text txt = txtObj.AddComponent<Text>();
            txt.text = label;
            txt.alignment = alignment;
            txt.color = textColor;
            txt.fontStyle = style;
            txt.supportRichText = true;
            txt.lineSpacing = lineSpacing;
            txt.fontSize = maxSize;
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = minSize;
            txt.resizeTextMaxSize = maxSize;
            txt.font = LoadBrandEditorialFont();

            float padX = bgColor.a > 0.005f ? Mathf.Min(16f, wPx * 0.04f) : 4f;
            float padY = bgColor.a > 0.005f ? Mathf.Min(6f, hPx * 0.08f) : 2f;
            RectTransform txtRect = txtObj.GetComponent<RectTransform>();
            txtRect.anchorMin = Vector2.zero;
            txtRect.anchorMax = Vector2.one;
            txtRect.offsetMin = new Vector2(padX, padY);
            txtRect.offsetMax = new Vector2(-padX, -padY);
            return txt;
        }

        private static Text CreateWorldSign(string name, Transform parent, Vector3 localPos, Vector3 localEuler,
            string label, float widthMeters, float heightMeters, Color textColor, Color bgColor)
        {
            float pxPerMeter = heightMeters < 0.22f ? 520f : 320f;
            int maxSz = heightMeters < 0.18f ? 30 : 38;
            return CreateEditorialText(name, parent, localPos, localEuler, label, widthMeters, heightMeters,
                textColor, bgColor, TextAnchor.MiddleCenter, 12, maxSz, FontStyle.Normal, pxPerMeter, 1.15f);
        }

        private static Material CreatePbrMat(string name, string albedoPath, string normalPath, string aoPath,
            string tintHex, float metallic, float smoothness, Vector2 tiling)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            // AAA PC Full Unity Standard PBR Shader (real specular, Fresnel sheen, normal maps, reflection probes!)
            Shader sh = Shader.Find("Standard");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;

            mat.SetColor("_Color", HexColor(tintHex));
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Glossiness", smoothness);
            mat.SetFloat("_SpecularHighlights", 1.0f);
            mat.SetFloat("_GlossyReflections", 1.0f);
            mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.DisableKeyword("_GLOSSYREFLECTIONS_OFF");

            Texture2D albedo = !string.IsNullOrEmpty(albedoPath) ? AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath) : null;
            if (albedo != null)
            {
                mat.SetTexture("_MainTex", albedo);
                mat.SetTextureScale("_MainTex", tiling);
            }

            Texture2D normal = !string.IsNullOrEmpty(normalPath) ? AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath) : null;
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", 0.85f);
                mat.EnableKeyword("_NORMALMAP");
            }

            Texture2D ao = !string.IsNullOrEmpty(aoPath) ? AssetDatabase.LoadAssetAtPath<Texture2D>(aoPath) : null;
            if (ao != null)
            {
                mat.SetTexture("_OcclusionMap", ao);
                mat.SetFloat("_OcclusionStrength", 0.72f);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateColorMat(string name, string hex, float metallic, float smoothness,
            string emissionHex = null, float emissionIntensity = 0f)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Standard");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;

            mat.SetTexture("_MainTex", null);
            mat.SetTexture("_BumpMap", null);
            mat.SetTexture("_OcclusionMap", null);
            mat.DisableKeyword("_NORMALMAP");
            mat.SetColor("_Color", HexColor(hex));
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Glossiness", smoothness);
            if (!string.IsNullOrEmpty(emissionHex) && emissionIntensity > 0f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", HexColor(emissionHex) * emissionIntensity);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", Color.black);
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateCustomShaderMat(string name, string shaderName)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find(shaderName) ?? Shader.Find("Sprites/Default");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateVolumetricSunbeamMat(string name, string texPath, Color tint)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("HachimiWorld/VolumetricSunbeam") ?? Shader.Find("Legacy Shaders/Particles/Additive");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreatePanoramicSkyboxMat(string name, string texPath, float exposure, float rotation)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Skybox/Panoramic") ?? Shader.Find("Unlit/Texture");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null)
            {
                mat.SetTexture("_MainTex", tex);
            }
            mat.SetFloat("_Exposure", exposure);
            mat.SetFloat("_Rotation", rotation);
            mat.SetFloat("_Mapping", 1f); // Latitude Longitude Layout
            mat.SetFloat("_ImageType", 0f); // 360 Degrees
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateEmissiveTexMat(string name, string texPath, float emissionBoost)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            // Unlit/Texture guarantees crisp, self-lit backlit acrylic look on both PC & Quest with zero washout
            Shader sh = Shader.Find("Unlit/Texture") ?? Shader.Find("VRChat/Mobile/Standard Lite");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null) mat.SetTexture("_MainTex", tex);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateTransparentTexMat(string name, string texPath, Color tint)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null) mat.SetTexture("_MainTex", tex);
            mat.SetColor("_Color", tint);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void CreateBrandLightbox(string name, Transform parent, Vector3 pos, Vector3 euler,
            float width, float height, float depth, Material frameMat, Material faceMat)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = pos;
            root.transform.eulerAngles = euler;

            // Recessed 3D cabinet housing
            CreatePbBox("Cabinet", root.transform, new Vector3(0f, 0f, depth * 0.5f),
                new Vector3(width + 0.08f, height + 0.08f, depth), frameMat, true, false);
            // Glowing backlit diffuser face
            GameObject face = GameObject.CreatePrimitive(PrimitiveType.Quad);
            face.name = "LightboxFace";
            face.transform.SetParent(root.transform, false);
            face.transform.localPosition = new Vector3(0f, 0f, -0.008f);
            face.transform.localScale = new Vector3(width, height, 1f);
            Object.DestroyImmediate(face.GetComponent<Collider>());
            face.GetComponent<MeshRenderer>().sharedMaterial = faceMat;
            GameObjectUtility.SetStaticEditorFlags(face, RoomStaticFlags);
        }

        private static void CreateVrcSeat(string name, Transform parent, Vector3 sitPos, float facingYaw,
            Vector3 exitPos, Vector3 triggerSize)
        {
            GameObject seatObj = new GameObject(name);
            seatObj.transform.SetParent(parent, false);
            seatObj.transform.position = sitPos;
            seatObj.transform.rotation = Quaternion.Euler(0f, facingYaw, 0f);

            GameObject enterTf = new GameObject("EnterPoint");
            enterTf.transform.SetParent(seatObj.transform, false);
            // Calibrated VRChat VRCStation EnterPoint (-0.26m below cushion top, +0.06m forward clearance -> zero cushion sinking or backrest clipping!)
            enterTf.transform.localPosition = new Vector3(0f, -0.26f, 0.06f);
            enterTf.transform.localRotation = Quaternion.identity;

            GameObject exitTf = new GameObject("ExitPoint");
            exitTf.transform.SetParent(seatObj.transform, false);
            exitTf.transform.position = exitPos;
            exitTf.transform.rotation = Quaternion.Euler(0f, facingYaw, 0f);

            VRC.SDK3.Components.VRCStation station = seatObj.AddComponent<VRC.SDK3.Components.VRCStation>();
            station.PlayerMobility = VRC.SDKBase.VRCStation.Mobility.Immobilize;
            station.canUseStationFromStation = true;
            station.disableStationExit = false;
            station.seated = true;
            station.stationEnterPlayerLocation = enterTf.transform;
            station.stationExitPlayerLocation = exitTf.transform;

            BoxCollider col = seatObj.AddComponent<BoxCollider>();
            col.isTrigger = true;
            // Slim surface-only interact pad sitting flush on the seat cushion (6cm tall, zero tall invisible hitbox to misclick!)
            col.center = new Vector3(0f, triggerSize.y * 0.5f, 0f);
            col.size = triggerSize;

            VRCSeatInteract seatInteract = seatObj.AddUdonSharpComponent<VRCSeatInteract>();
            SerializedObject so = new SerializedObject(seatInteract);
            so.FindProperty("station").objectReferenceValue = station;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(seatInteract);

            VRC.Udon.UdonBehaviour udon = UdonSharpEditorUtility.GetBackingUdonBehaviour(seatInteract);
            if (udon != null)
            {
                udon.interactText = "入座";
                EditorUtility.SetDirty(udon);
            }
        }

        private static void SetupSoundboardPad(GameObject sbObj, Transform parent, Dictionary<string, Material> mats)
        {
            if (sbObj == null) return;

            AudioSource src = sbObj.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = false;
            src.spatialBlend = 0.35f;
            src.minDistance = 8.0f;
            src.maxDistance = 28.0f;
            src.rolloffMode = AudioRolloffMode.Linear;

            string[] clipPaths =
            {
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_00_Hachimi.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_01_Onameruto.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_02_Hayaku.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_03_Axiga.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_04_Manbo.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_05_Omajiri.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_06_HuaxiaManbo.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_07_Zafu.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_08_DingDongJi.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_09_DaGouJiao.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_10_DaiShuJi.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_11_Youla.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_12_Hachimi3x.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_13_Manbo2x.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_14_NaiLong.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_15_Yue.wav",
            };
            string[] labels =
            {
                "哈基米", "哦那咩路多", "哈压库", "阿西噶",
                "曼波", "哦马吉里", "华夏曼波", "杂服",
                "叮咚鸡", "大狗叫", "袋鼠鸡", "幽啦",
                "哈基米三连", "曼波，曼波", "我是奶龙", "哕",
            };

            // Integrated Status & Local Mute Readout mounted squarely onto Hero_SoundboardPad's upward-tilted (+14°) rear header!
            GameObject plaque = new GameObject("Soundboard_ControlPlaque");
            plaque.transform.SetParent(sbObj.transform, false);
            plaque.transform.localPosition = new Vector3(0f, 0.150f, -0.184f);
            plaque.transform.localRotation = Quaternion.Euler(14f, 180f, 0f);
            Text sbStatus = CreateWorldSign("Soundboard_StatusText", plaque.transform, new Vector3(0f, 0.026f, -0.004f), Vector3.zero,
                "音效打击垫 · 已开启", 0.37f, 0.048f, HexColor("#FAF5EC"), HexColor("#191714"));
            sbStatus.resizeTextMinSize = 8;
            sbStatus.resizeTextMaxSize = 18;

            SoundboardPad padCtrl = sbObj.AddUdonSharpComponent<SoundboardPad>();
            Transform[] padTfs = new Transform[16];
            for (int i = 0; i < 16; i++)
            {
                Transform pad = sbObj.transform.Find($"Soundboard_Pad_{i:00}");
                padTfs[i] = pad;
                if (pad == null) continue;
                int row = i / 4;
                int col = i % 4;
                MeshRenderer padMr = pad.GetComponent<MeshRenderer>();
                if (padMr != null)
                {
                    padMr.sharedMaterial = ((row + col) % 2 == 0) ? mats["BtnOrange"] : mats["GreenSleeve"];
                }

                BoxCollider bc = pad.gameObject.GetComponent<BoxCollider>();
                if (bc == null) bc = pad.gameObject.AddComponent<BoxCollider>();

                SimpleInteractButton btn = pad.gameObject.AddUdonSharpComponent<SimpleInteractButton>();
                SerializedObject soBtn = new SerializedObject(btn);
                soBtn.FindProperty("targetBehaviour").objectReferenceValue = padCtrl;
                soBtn.FindProperty("eventName").stringValue = $"PlayPad{i}";
                soBtn.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(btn);

                VRC.Udon.UdonBehaviour ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(btn);
                if (ub != null)
                {
                    ub.interactText = labels[i];
                    EditorUtility.SetDirty(ub);
                }
            }

            SerializedObject soPad = new SerializedObject(padCtrl);
            soPad.FindProperty("padAudioSource").objectReferenceValue = src;
            soPad.FindProperty("statusText").objectReferenceValue = sbStatus;
            soPad.FindProperty("debounceSeconds").floatValue = 0.08f;

            SerializedProperty clipsProp = soPad.FindProperty("padClips");
            SerializedProperty labelsProp = soPad.FindProperty("padLabels");
            SerializedProperty tfsProp = soPad.FindProperty("padTransforms");
            clipsProp.arraySize = 16;
            labelsProp.arraySize = 16;
            tfsProp.arraySize = 16;
            for (int i = 0; i < 16; i++)
            {
                clipsProp.GetArrayElementAtIndex(i).objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(clipPaths[i]);
                labelsProp.GetArrayElementAtIndex(i).stringValue = labels[i];
                tfsProp.GetArrayElementAtIndex(i).objectReferenceValue = padTfs[i];
            }
            soPad.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(padCtrl);

            // Player-local one-click Mute button cleanly integrated on the lower half of the soundboard header
            CreateInteractButton("Btn_Soundboard_LocalMute", plaque.transform, new Vector3(0f, -0.028f, -0.010f), Vector3.zero,
                new Vector3(0.32f, 0.042f, 0.016f), mats["BtnOrange"], "本地静音", padCtrl, "ToggleLocalMute");
        }

        private static void BuildBarPetiteStepPlatform(Transform parent, Dictionary<string, Material> mats)
        {
            GameObject root = new GameObject("Bar_PetiteStepSystem");
            root.transform.SetParent(parent, false);
            root.transform.position = Vector3.zero;
            root.transform.rotation = Quaternion.identity;

            // 1. Low Step (+35 cm, locally toggleable, default OFF) along bar front (Z=[1.02..3.88], 2.86m long — completely clear of floating stairs!)
            //    with a 17.5 cm walk-up step on the West side (X=[2.64..2.92]) so tiny avatars walk straight up without jumping!
            GameObject lowGroup = new GameObject("Bar_PetiteStep_Low35");
            lowGroup.transform.SetParent(root.transform, false);
            CreatePbBox("StepLow_MainDeck", lowGroup.transform, new Vector3(3.36f, 0.179f, 2.45f), new Vector3(0.88f, 0.350f, 2.86f), mats["Walnut"], false, true);
            CreatePbBox("StepLow_BrassEdge", lowGroup.transform, new Vector3(2.922f, 0.351f, 2.45f), new Vector3(0.016f, 0.010f, 2.864f), mats["Brass"], false, false);
            CreatePbBox("StepLow_WalkStep", lowGroup.transform, new Vector3(2.78f, 0.0915f, 2.45f), new Vector3(0.28f, 0.175f, 2.86f), mats["DarkWood"], false, true);
            CreatePbBox("StepLow_WalkBrassEdge", lowGroup.transform, new Vector3(2.642f, 0.176f, 2.45f), new Vector3(0.014f, 0.008f, 2.864f), mats["Brass"], false, false);
            lowGroup.SetActive(false);

            // 2. High Step (+60 cm, locally toggleable, default OFF) with 2 smooth 20 cm risers on the West edge (Z=[1.02..3.88], completely clear of stairs!)
            GameObject highGroup = new GameObject("Bar_PetiteStep_High60");
            highGroup.transform.SetParent(root.transform, false);
            CreatePbBox("StepHigh_MainDeck", highGroup.transform, new Vector3(3.38f, 0.304f, 2.45f), new Vector3(0.84f, 0.600f, 2.86f), mats["Walnut"], false, true);
            CreatePbBox("StepHigh_BrassEdge", highGroup.transform, new Vector3(2.962f, 0.601f, 2.45f), new Vector3(0.016f, 0.010f, 2.864f), mats["Brass"], false, false);
            CreatePbBox("StepHigh_MidStep", highGroup.transform, new Vector3(2.83f, 0.204f, 2.45f), new Vector3(0.26f, 0.400f, 2.86f), mats["DarkWood"], false, true);
            CreatePbBox("StepHigh_MidBrassEdge", highGroup.transform, new Vector3(2.702f, 0.401f, 2.45f), new Vector3(0.014f, 0.008f, 2.864f), mats["Brass"], false, false);
            CreatePbBox("StepHigh_LowStep", highGroup.transform, new Vector3(2.58f, 0.104f, 2.45f), new Vector3(0.24f, 0.200f, 2.86f), mats["DarkWood"], false, true);
            CreatePbBox("StepHigh_LowBrassEdge", highGroup.transform, new Vector3(2.462f, 0.201f, 2.45f), new Vector3(0.014f, 0.008f, 2.864f), mats["Brass"], false, false);
            highGroup.SetActive(false);

            // 3. Flush Brushed-Brass & Walnut Switch Plaque mounted on Bar Front Wall (X=3.928, Y=0.72m, Z=1.52m — reachable from ground & cleanly above +60cm deck!)
            GameObject sw = new GameObject("Bar_PetiteStepSwitch");
            sw.transform.SetParent(root.transform, false);
            sw.transform.position = new Vector3(3.928f, 0.720f, 1.520f);
            sw.transform.rotation = Quaternion.Euler(0f, 90f, 0f); // Local -Z faces -X (toward lounge/player!)
            CreatePbBox("StepSw_Backplate", sw.transform, new Vector3(0f, 0f, 0.008f), new Vector3(0.28f, 0.095f, 0.016f), mats["DarkWood"], true, false);
            CreatePbBox("StepSw_BrassFrame", sw.transform, new Vector3(0f, 0f, 0.002f), new Vector3(0.264f, 0.080f, 0.008f), mats["Brass"], true, false);
            CreatePbBox("StepSw_Face", sw.transform, new Vector3(0f, 0f, -0.002f), new Vector3(0.252f, 0.068f, 0.006f), mats["DarkWood"], true, false);

            Text swLabel = CreateEditorialText("StepSw_LabelText", sw.transform,
                new Vector3(0f, 0f, -0.007f), Vector3.zero,
                "增高踏台：关", 0.242f, 0.056f, HexColor("#FFE8BD"), Color.clear,
                TextAnchor.MiddleCenter, 10, 20, FontStyle.Bold, 900f);

            // Trigger collider extends cleanly past BarCounter_Hero's overhanging lip BoxCollider (world minX=3.797 -> switch front at X=3.728)
            // so VRChat crosshair / VR laser ALWAYS hits Bar_PetiteStepSwitch first without blocking player legs!
            BoxCollider swCol = sw.AddComponent<BoxCollider>();
            swCol.isTrigger = true;
            swCol.center = new Vector3(0f, 0f, -0.09f);
            swCol.size = new Vector3(0.32f, 0.14f, 0.22f);

            AudioSource swAudio = sw.AddComponent<AudioSource>();
            swAudio.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav");
            swAudio.playOnAwake = false;
            swAudio.spatialBlend = 0.85f;
            swAudio.volume = 0.55f;
            VRCSpatialAudioSource swSp = sw.AddComponent<VRCSpatialAudioSource>();
            swSp.EnableSpatialization = true;
            swSp.UseAudioSourceVolumeCurve = true;
            swSp.Gain = 10f;
            swSp.Near = 0f;
            swSp.Far = 8f;

            BarStepPlatform stepCtrl = sw.AddUdonSharpComponent<BarStepPlatform>();
            SerializedObject soStep = new SerializedObject(stepCtrl);
            soStep.FindProperty("lowStepGroup").objectReferenceValue = lowGroup;
            soStep.FindProperty("highStepGroup").objectReferenceValue = highGroup;
            var hideList = new List<GameObject>();
            for (int i = 0; i < 3; i++)
            {
                GameObject st = GameObject.Find($"BarStool_{i:00}");
                if (st != null) hideList.Add(st);
                GameObject seat = GameObject.Find($"Seat_BarStool_{i:00}");
                if (seat != null) hideList.Add(seat);
            }
            SerializedProperty hideProp = soStep.FindProperty("hideWhileStepActive");
            hideProp.arraySize = hideList.Count;
            for (int i = 0; i < hideList.Count; i++)
            {
                hideProp.GetArrayElementAtIndex(i).objectReferenceValue = hideList[i];
            }
            soStep.FindProperty("buttonLabel").objectReferenceValue = swLabel;
            soStep.FindProperty("clickAudio").objectReferenceValue = swAudio;
            soStep.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(stepCtrl);

            VRC.Udon.UdonBehaviour swUb = UdonSharpEditorUtility.GetBackingUdonBehaviour(stepCtrl);
            if (swUb != null)
            {
                swUb.interactText = "开启增高踏台（+35 cm）";
                EditorUtility.SetDirty(swUb);
            }
        }

        private static AudioSource CreateAmbientAudioSource(string name, Transform parent, Vector3 pos,
            string clipPath, float spatialBlend, float minDist, float maxDist)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(clipPath);
            src.loop = true;
            src.playOnAwake = false;
            src.volume = 0f;
            src.spatialBlend = spatialBlend;
            src.minDistance = minDist;
            src.maxDistance = maxDist;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            return src;
        }

        private static void SetupLoftAudioZone(Transform loftParent, TVManager tv)
        {
            GameObject zoneObj = new GameObject("Loft_AudioAttenuationZone");
            zoneObj.layer = 2; // Ignore Raycast so audio trigger volume NEVER blocks Loft VRCStations or mirror switches!
            zoneObj.transform.SetParent(loftParent, false);
            zoneObj.transform.position = new Vector3(4.30f, 4.15f, -3.05f);
            BoxCollider bc = zoneObj.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            bc.size = new Vector3(5.30f, 2.50f, 3.80f);

            LoftAudioZone zone = zoneObj.AddUdonSharpComponent<LoftAudioZone>();
            SerializedObject so = new SerializedObject(zone);
            so.FindProperty("tv").objectReferenceValue = tv;
            so.FindProperty("loftVolumeMultiplier").floatValue = 0.42f;
            so.FindProperty("fadeDurationSeconds").floatValue = 0.8f;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(zone);
        }

        private static void AttachMamboPatLamp(GameObject lampObj)
        {
            if (lampObj == null) return;
            AudioSource chime = lampObj.AddComponent<AudioSource>();
            chime.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_HachimiWorld/Audio/SFX/Sfx_MamboLampChime.wav");
            chime.playOnAwake = false;
            chime.spatialBlend = 0.9f;
            chime.minDistance = 1.0f;
            chime.maxDistance = 10.0f;

            // Strictly exclude SantaHat children so patting Mambo only glows the silicone cat lamp body!
            Renderer[] renderers = lampObj.GetComponentsInChildren<Renderer>(true)
                .Where(r => r != null
                    && r.gameObject.name.IndexOf("SantaHat", StringComparison.OrdinalIgnoreCase) < 0
                    && (r.transform.parent == null || r.transform.parent.name.IndexOf("SantaHat", StringComparison.OrdinalIgnoreCase) < 0))
                .ToArray();
            MamboPatLamp pat = lampObj.AddUdonSharpComponent<MamboPatLamp>();
            SerializedObject so = new SerializedObject(pat);
            so.FindProperty("chimeAudio").objectReferenceValue = chime;
            SerializedProperty arr = so.FindProperty("glowRenderers");
            arr.arraySize = renderers.Length;
            for (int i = 0; i < renderers.Length; i++)
            {
                arr.GetArrayElementAtIndex(i).objectReferenceValue = renderers[i];
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(pat);
        }

        private static void AttachInteractiveProp(GameObject propObj, string audioAssetPath, float cooldown, float bounceAmp)
        {
            if (propObj == null) return;
            AudioSource sfx = propObj.AddComponent<AudioSource>();
            sfx.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(audioAssetPath);
            sfx.playOnAwake = false;
            sfx.spatialBlend = 0.85f;
            sfx.minDistance = 1.5f;
            sfx.maxDistance = 12.0f;
            sfx.volume = 0.72f;

            HachimiInteractiveProp ip = propObj.AddUdonSharpComponent<HachimiInteractiveProp>();
            SerializedObject so = new SerializedObject(ip);
            so.FindProperty("reactionAudio").objectReferenceValue = sfx;
            so.FindProperty("cooldownSeconds").floatValue = cooldown;
            so.FindProperty("bounceAmplitude").floatValue = bounceAmp;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ip);
        }

        private static void SetupLoungePenSet(Transform parent, Vector3 trayPos, float yawDeg, Dictionary<string, Material> mats)
        {
            GameObject penRoot = new GameObject("Lounge_4ColorPenSet");
            penRoot.transform.SetParent(parent, false);
            penRoot.transform.position = trayPos;
            penRoot.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

            // Walnut & brass pen cradle tray grounded cleanly on coffee table
            SpawnHero("Hero_PenTray", "Lounge_PenTray", penRoot.transform,
                penRoot.transform.position, penRoot.transform.rotation, Vector3.one, mats, true);

            string[] penNames = { "Orange", "Cream", "Green", "Blue" };
            string[] glowMatKeys = { "PenGlowOrange", "PenGlowCream", "PenGlowGreen", "PenGlowBlue" };
            Color[] trailColors =
            {
                HexColor("#FF7022"),
                HexColor("#FAF5EC"),
                HexColor("#94C33E"),
                HexColor("#6EA8FF"),
            };

            AudioClip clickClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav");
            HachimiLoungePen[] penScripts = new HachimiLoungePen[4];

            for (int i = 0; i < 4; i++)
            {
                float rx = -0.069f + i * 0.046f;
                Vector3 localPenPos = new Vector3(rx, 0.027f, -0.089f);
                Quaternion localPenRot = Quaternion.Euler(90f, 0f, 0f);
                Vector3 worldPenPos = penRoot.transform.TransformPoint(localPenPos);
                Quaternion worldPenRot = penRoot.transform.rotation * localPenRot;

                GameObject penObj = SpawnHero("Hero_LoungePen", $"LoungePen_{i:00}_{penNames[i]}", penRoot.transform,
                    worldPenPos, worldPenRot, Vector3.one * 1.02f, mats, false);
                if (penObj == null) continue;

                // Apply pen's distinct glowing ink color to its nib & tail band
                Material glowMat = mats[glowMatKeys[i]];
                foreach (MeshRenderer mr in penObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string mn = mr.gameObject.name.ToLowerInvariant();
                    if (mn.Contains("nib") || mn.Contains("band"))
                    {
                        mr.sharedMaterial = glowMat;
                    }
                }

                BoxCollider bc = penObj.AddComponent<BoxCollider>();
                bc.center = new Vector3(0f, 0.090f, 0f);
                bc.size = new Vector3(0.036f, 0.20f, 0.036f);

                Rigidbody rb = penObj.AddComponent<Rigidbody>();
                rb.useGravity = false;
                rb.isKinematic = true;

                VRCPickup pickup = penObj.AddComponent<VRCPickup>();
                pickup.AutoHold = VRC_Pickup.AutoHoldMode.Yes;
                pickup.orientation = VRC_Pickup.PickupOrientation.Grip;
                penObj.AddComponent<VRCObjectSync>();

                // Luminous 3D ink trail emitted cleanly from the pen's nib tip (+Y in local pen space)
                GameObject nibObj = new GameObject("Pen_TrailNib");
                nibObj.transform.SetParent(penObj.transform, false);
                nibObj.transform.localPosition = new Vector3(0f, 0.176f, 0f);
                TrailRenderer tr = nibObj.AddComponent<TrailRenderer>();
                tr.time = 120f;
                tr.minVertexDistance = 0.015f;
                tr.startWidth = 0.014f;
                tr.endWidth = 0.010f;
                tr.numCapVertices = 3;
                tr.emitting = false;
                tr.shadowCastingMode = ShadowCastingMode.Off;
                tr.receiveShadows = false;
                Material trailMat = CreatePenTrailMaterial($"Mat_PenTrail_{penNames[i]}", trailColors[i]);
                tr.sharedMaterial = trailMat;

                AudioSource clickSrc = penObj.AddComponent<AudioSource>();
                clickSrc.clip = clickClip;
                clickSrc.playOnAwake = false;
                clickSrc.spatialBlend = 0.85f;
                clickSrc.volume = 0.45f;

                HachimiLoungePen penCtrl = penObj.AddUdonSharpComponent<HachimiLoungePen>();
                SerializedObject soPen = new SerializedObject(penCtrl);
                soPen.FindProperty("trailRenderer").objectReferenceValue = tr;
                soPen.FindProperty("clickAudio").objectReferenceValue = clickSrc;
                soPen.FindProperty("autoReturnIdleSeconds").floatValue = 120f;
                soPen.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(penCtrl);
                penScripts[i] = penCtrl;
            }

            // Sleek dark-walnut & brushed-brass valet "清空画笔" plaque cleanly separated in front of the tray (ZERO PenTray overlap!)
            GameObject eraserHolder = new GameObject("Btn_ClearLoungePens");
            eraserHolder.transform.SetParent(penRoot.transform, false);
            eraserHolder.transform.localPosition = new Vector3(0f, 0.008f, -0.198f);
            CreatePbBox("Eraser_BrassRim", eraserHolder.transform, new Vector3(0f, -0.001f, 0f), new Vector3(0.148f, 0.011f, 0.048f), mats["Brass"], false, false);
            CreatePbBox("Eraser_WalnutCap", eraserHolder.transform, new Vector3(0f, 0.002f, 0f), new Vector3(0.140f, 0.012f, 0.040f), mats["DarkWood"], false, false);
            BoxCollider eraserCol = eraserHolder.AddComponent<BoxCollider>();
            eraserCol.size = new Vector3(0.155f, 0.032f, 0.060f);
            Text eraserLabel = CreateEditorialText("Eraser_Label", eraserHolder.transform,
                new Vector3(0f, 0.0095f, 0f), new Vector3(90f, 180f, 0f),
                "清空画笔", 0.132f, 0.036f, HexColor("#F2D498"), Color.clear,
                TextAnchor.MiddleCenter, 9, 18, FontStyle.Bold, 650f);

            AudioSource eraserAudio = eraserHolder.AddComponent<AudioSource>();
            eraserAudio.clip = clickClip;
            eraserAudio.playOnAwake = false;
            eraserAudio.spatialBlend = 0.85f;
            eraserAudio.volume = 0.55f;

            HachimiPenEraser eraserCtrl = eraserHolder.AddUdonSharpComponent<HachimiPenEraser>();
            SerializedObject soEraser = new SerializedObject(eraserCtrl);
            SerializedProperty pensProp = soEraser.FindProperty("pens");
            pensProp.arraySize = penScripts.Length;
            for (int i = 0; i < penScripts.Length; i++)
            {
                pensProp.GetArrayElementAtIndex(i).objectReferenceValue = penScripts[i];
            }
            soEraser.FindProperty("clickAudio").objectReferenceValue = eraserAudio;
            soEraser.FindProperty("buttonLabel").objectReferenceValue = eraserLabel;
            soEraser.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(eraserCtrl);
        }

        private static Material CreatePenTrailMaterial(string name, Color color)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;
            mat.color = color;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void SetupSecret404EasterEgg(Transform secretRoot, Text plaqueText, Dictionary<string, Material> mats)
        {
            GameObject btnHolder = new GameObject("Btn_Secret404_CheckIn");
            btnHolder.transform.SetParent(secretRoot, false);
            btnHolder.transform.position = new Vector3(5.932f, 0.625f, -3.02f);
            btnHolder.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

            CreatePbBox("CheckIn_BrassPlate", btnHolder.transform, Vector3.zero, new Vector3(0.185f, 0.132f, 0.018f), mats["Brass"], false, false);
            BoxCollider col = btnHolder.AddComponent<BoxCollider>();
            col.size = new Vector3(0.20f, 0.15f, 0.036f);

            Text btnLabel = CreateEditorialText("CheckIn_Label", btnHolder.transform,
                new Vector3(0f, 0f, -0.013f), Vector3.zero,
                "404 打卡", 0.17f, 0.115f, HexColor("#1A1714"), Color.clear,
                TextAnchor.MiddleCenter, 10, 19, FontStyle.Bold, 560f);

            AudioSource eggAudio = btnHolder.AddComponent<AudioSource>();
            eggAudio.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_HachimiWorld/Audio/Soundboard/Pad_07_404EasterEgg.wav");
            eggAudio.playOnAwake = false;
            eggAudio.spatialBlend = 0.85f;
            eggAudio.minDistance = 1.5f;
            eggAudio.maxDistance = 12.0f;
            eggAudio.volume = 0.80f;

            Secret404EasterEgg eggCtrl = btnHolder.AddUdonSharpComponent<Secret404EasterEgg>();
            SerializedObject soEgg = new SerializedObject(eggCtrl);
            soEgg.FindProperty("plaqueText").objectReferenceValue = plaqueText;
            soEgg.FindProperty("buttonLabel").objectReferenceValue = btnLabel;
            soEgg.FindProperty("easterEggAudio").objectReferenceValue = eggAudio;
            soEgg.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(eggCtrl);
        }

        private static void SetupFreeUrlKiosk(Transform parent, PlayerBridge playerBridge, Dictionary<string, Material> mats)
        {
            GameObject kiosk = new GameObject("Bar_FreeUrlKiosk");
            kiosk.transform.SetParent(parent, false);
            // STRICTLY HORIZONTAL flat-base root seated DEAD-FLUSH on bar counter Y = 1.075m (rotX = 0, rotZ = 0!)
            kiosk.transform.position = new Vector3(4.26f, 1.075f, 3.84f);
            kiosk.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

            Material matOled = CreateColorMat("Mat_FreeUrlKiosk_Oled", "#151412", 0.05f, 0.25f);
            // Strictly level flat walnut base resting flush on bar (Y=[1.075, 1.103]) + brass pedestal collar
            CreatePbBox("Kiosk_StandBase", kiosk.transform, new Vector3(0f, 0.014f, 0.028f), new Vector3(0.46f, 0.028f, 0.145f), mats["DarkWood"], true, false);
            CreatePbBox("Kiosk_StandNeck", kiosk.transform, new Vector3(0f, 0.038f, 0.044f), new Vector3(0.32f, 0.020f, 0.048f), mats["Brass"], true, false);

            // ONLY the upper display wedge tilts -16 deg ergonomically upward from the flat base!
            GameObject head = new GameObject("Kiosk_TiltHead");
            head.transform.SetParent(kiosk.transform, false);
            head.transform.localPosition = new Vector3(0f, 0.168f, 0.012f);
            head.transform.localRotation = Quaternion.Euler(16f, 0f, 0f);

            CreatePbBox("Kiosk_WalnutBody", head.transform, new Vector3(0f, 0f, 0.018f), new Vector3(0.50f, 0.26f, 0.032f), mats["DarkWood"], true, false);
            CreatePbBox("Kiosk_BrassTrim", head.transform, new Vector3(0f, 0.126f, -0.004f), new Vector3(0.48f, 0.008f, 0.008f), mats["Brass"], true, false);
            CreatePbBox("Kiosk_OledBack", head.transform, new Vector3(0f, 0f, -0.004f), new Vector3(0.47f, 0.23f, 0.008f), matOled, true, false);

            // Interactive WorldSpace Canvas with VRCUiShape + VRCUrlInputField
            GameObject canvasObj = new GameObject("Kiosk_UrlCanvas");
            canvasObj.transform.SetParent(head.transform, false);
            canvasObj.transform.localPosition = new Vector3(0f, 0.015f, -0.016f);
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvasObj.AddComponent<GraphicRaycaster>();
            canvasObj.AddComponent<VRCUiShape>();

            RectTransform cRect = canvasObj.GetComponent<RectTransform>();
            cRect.sizeDelta = new Vector2(460f, 220f);
            cRect.localScale = Vector3.one * 0.001f;

            Font brandFont = LoadBrandEditorialFont();

            // Header eyebrow
            GameObject hdrObj = new GameObject("Header");
            hdrObj.transform.SetParent(canvasObj.transform, false);
            Text hdrTxt = hdrObj.AddComponent<Text>();
            hdrTxt.text = "FREE DECK  ·  链接点歌";
            hdrTxt.font = brandFont;
            hdrTxt.fontSize = 21;
            hdrTxt.fontStyle = FontStyle.Bold;
            hdrTxt.alignment = TextAnchor.MiddleLeft;
            hdrTxt.color = HexColor("#D9B26F");
            RectTransform hdrRect = hdrObj.GetComponent<RectTransform>();
            hdrRect.anchorMin = new Vector2(0.04f, 0.74f);
            hdrRect.anchorMax = new Vector2(0.96f, 0.96f);
            hdrRect.offsetMin = Vector2.zero;
            hdrRect.offsetMax = Vector2.zero;

            // VRCUrlInputField box
            GameObject inputObj = new GameObject("UrlInputField");
            inputObj.transform.SetParent(canvasObj.transform, false);
            Image inputBg = inputObj.AddComponent<Image>();
            inputBg.color = HexColor("#23201C");
            RectTransform inRect = inputObj.GetComponent<RectTransform>();
            inRect.anchorMin = new Vector2(0.04f, 0.36f);
            inRect.anchorMax = new Vector2(0.72f, 0.70f);
            inRect.offsetMin = Vector2.zero;
            inRect.offsetMax = Vector2.zero;

            GameObject phObj = new GameObject("Placeholder");
            phObj.transform.SetParent(inputObj.transform, false);
            Text phTxt = phObj.AddComponent<Text>();
            phTxt.text = "粘贴链接后按回车……";
            phTxt.font = brandFont;
            phTxt.fontSize = 18;
            phTxt.alignment = TextAnchor.MiddleLeft;
            phTxt.color = HexColor("#8E8579");
            RectTransform phRect = phObj.GetComponent<RectTransform>();
            phRect.anchorMin = Vector2.zero;
            phRect.anchorMax = Vector2.one;
            phRect.offsetMin = new Vector2(10f, 4f);
            phRect.offsetMax = new Vector2(-10f, -4f);

            GameObject txtObj = new GameObject("Text");
            txtObj.transform.SetParent(inputObj.transform, false);
            Text valTxt = txtObj.AddComponent<Text>();
            valTxt.text = "";
            valTxt.font = brandFont;
            valTxt.fontSize = 18;
            valTxt.alignment = TextAnchor.MiddleLeft;
            valTxt.supportRichText = false;
            valTxt.color = HexColor("#FAF5EC");
            RectTransform valRect = txtObj.GetComponent<RectTransform>();
            valRect.anchorMin = Vector2.zero;
            valRect.anchorMax = Vector2.one;
            valRect.offsetMin = new Vector2(10f, 4f);
            valRect.offsetMax = new Vector2(-10f, -4f);

            VRCUrlInputField urlField = inputObj.AddComponent<VRCUrlInputField>();
            urlField.textComponent = valTxt;
            urlField.placeholder = phTxt;

            // Status readout text
            GameObject stObj = new GameObject("FreeUrl_StatusText");
            stObj.transform.SetParent(canvasObj.transform, false);
            Text stTxt = stObj.AddComponent<Text>();
            stTxt.text = "输入音频或视频链接后按回车，或点击「播放」";
            stTxt.font = brandFont;
            stTxt.fontSize = 16;
            stTxt.alignment = TextAnchor.MiddleLeft;
            stTxt.color = HexColor("#A7B894");
            RectTransform stRect = stObj.GetComponent<RectTransform>();
            stRect.anchorMin = new Vector2(0.04f, 0.06f);
            stRect.anchorMax = new Vector2(0.96f, 0.30f);
            stRect.offsetMin = Vector2.zero;
            stRect.offsetMax = Vector2.zero;

            AudioSource clickSrc = kiosk.AddComponent<AudioSource>();
            clickSrc.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav");
            clickSrc.playOnAwake = false;
            clickSrc.spatialBlend = 0.85f;
            clickSrc.volume = 0.55f;

            FreeUrlInputPanel panelCtrl = kiosk.AddUdonSharpComponent<FreeUrlInputPanel>();
            SerializedObject soPanel = new SerializedObject(panelCtrl);
            soPanel.FindProperty("urlInputField").objectReferenceValue = urlField;
            soPanel.FindProperty("playerBridge").objectReferenceValue = playerBridge;
            soPanel.FindProperty("statusText").objectReferenceValue = stTxt;
            soPanel.FindProperty("clickAudio").objectReferenceValue = clickSrc;
            soPanel.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(panelCtrl);

            // Bind VRCUrlInputField.onEndEdit -> UdonBehaviour.SendCustomEvent("OnUrlSubmit")
            UdonBehaviour backingUdon = UdonSharpEditorUtility.GetBackingUdonBehaviour(panelCtrl);
            if (backingUdon != null)
            {
                UnityEventTools.AddStringPersistentListener(urlField.onEndEdit, backingUdon.SendCustomEvent, "OnUrlSubmit");
            }

            // Brushed-brass physical "播放" button cleanly proud of Kiosk_OledBack (localZ = -0.026 -> ZERO Z-fight!)
            GameObject playBtn = new GameObject("Btn_FreeUrl_Play");
            playBtn.transform.SetParent(head.transform, false);
            playBtn.transform.localPosition = new Vector3(0.155f, 0.022f, -0.026f);
            CreatePbBox("FreeUrlPlay_Brass", playBtn.transform, Vector3.zero, new Vector3(0.105f, 0.072f, 0.014f), mats["Brass"], false, false);
            BoxCollider playCol = playBtn.AddComponent<BoxCollider>();
            playCol.size = new Vector3(0.115f, 0.082f, 0.030f);
            CreateEditorialText("FreeUrlPlay_Label", playBtn.transform,
                new Vector3(0f, 0f, -0.011f), Vector3.zero,
                "播放", 0.095f, 0.062f, HexColor("#1A1714"), Color.clear,
                TextAnchor.MiddleCenter, 12, 26, FontStyle.Bold, 560f);
            SimpleInteractButton playSib = playBtn.AddUdonSharpComponent<SimpleInteractButton>();
            SerializedObject soPlaySib = new SerializedObject(playSib);
            soPlaySib.FindProperty("targetBehaviour").objectReferenceValue = panelCtrl;
            soPlaySib.FindProperty("eventName").stringValue = "OnUrlSubmit";
            soPlaySib.FindProperty("clickAudio").objectReferenceValue = clickSrc;
            soPlaySib.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(playSib);
        }

        private static void SetupAudioLinkAmbientPulse(Transform systemsRoot, HiFiSpectrumVisualizer specVis,
            TurntableController ttCtrl, GameObject[] ledObjects)
        {
            GameObject holder = new GameObject("Systems_AudioLinkAmbientPulse");
            holder.transform.SetParent(systemsRoot, false);

            List<Renderer> renderers = new List<Renderer>();
            if (ledObjects != null)
            {
                for (int i = 0; i < ledObjects.Length; i++)
                {
                    if (ledObjects[i] == null) continue;
                    Renderer r = ledObjects[i].GetComponent<Renderer>();
                    if (r != null) renderers.Add(r);
                }
            }

            AudioLinkAmbientPulse pulse = holder.AddUdonSharpComponent<AudioLinkAmbientPulse>();
            SerializedObject so = new SerializedObject(pulse);
            SerializedProperty arr = so.FindProperty("ledRenderers");
            arr.arraySize = renderers.Count;
            for (int i = 0; i < renderers.Count; i++)
            {
                arr.GetArrayElementAtIndex(i).objectReferenceValue = renderers[i];
            }
            so.FindProperty("spectrumVisualizer").objectReferenceValue = specVis;
            so.FindProperty("turntableController").objectReferenceValue = ttCtrl;
            so.FindProperty("baseEmissionColor").colorValue = HexColor("#FF7022");
            so.FindProperty("minIntensity").floatValue = 1.15f;
            so.FindProperty("maxIntensity").floatValue = 2.05f;
            so.FindProperty("smoothSpeed").floatValue = 7.5f;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(pulse);
        }

        private static void SetupBackBarLiveClock(Transform parent, Dictionary<string, Material> mats)
        {
            GameObject clockRoot = new GameObject("BackBar_LiveNixieClock");
            clockRoot.transform.SetParent(parent, false);
            clockRoot.transform.position = new Vector3(6.82f, 3.46f, 2.15f);
            clockRoot.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

            Material matOled = CreateColorMat("Mat_NixieClock_Oled", "#12110F", 0.06f, 0.24f);
            CreatePbBox("Clock_WalnutHousing", clockRoot.transform, new Vector3(0f, 0f, 0.024f), new Vector3(0.96f, 0.30f, 0.044f), mats["DarkWood"], true, false);
            CreatePbBox("Clock_OledFace", clockRoot.transform, new Vector3(0f, 0f, -0.004f), new Vector3(0.88f, 0.23f, 0.008f), matOled, true, false);
            CreatePbBox("Clock_BrassRuleTop", clockRoot.transform, new Vector3(0f, 0.118f, -0.011f), new Vector3(0.88f, 0.008f, 0.006f), mats["Brass"], true, false);
            CreatePbBox("Clock_BrassRuleBot", clockRoot.transform, new Vector3(0f, -0.118f, -0.011f), new Vector3(0.88f, 0.008f, 0.006f), mats["Brass"], true, false);

            Text timeTxt = CreateEditorialText("Clock_TimeText", clockRoot.transform,
                new Vector3(0f, 0.032f, -0.018f), Vector3.zero,
                "23:59", 0.84f, 0.15f, HexColor("#FFA23A"), Color.clear,
                TextAnchor.MiddleCenter, 24, 56, FontStyle.Bold, 440f);
            Text dateTxt = CreateEditorialText("Clock_DateText", clockRoot.transform,
                new Vector3(0f, -0.072f, -0.018f), Vector3.zero,
                "2026.12.16 · WED · HACHIMI LOUNGE", 0.84f, 0.065f, HexColor("#C8BFA8"), Color.clear,
                TextAnchor.MiddleCenter, 10, 18, FontStyle.Normal, 440f);

            AudioSource hourlyChime = clockRoot.AddComponent<AudioSource>();
            hourlyChime.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_HachimiWorld/Audio/SFX/Sfx_MamboLampChime.wav");
            hourlyChime.playOnAwake = false;
            hourlyChime.spatialBlend = 0.75f;
            hourlyChime.minDistance = 2.0f;
            hourlyChime.maxDistance = 16.0f;
            hourlyChime.volume = 0.22f;

            LoungeLiveClock clockCtrl = clockRoot.AddUdonSharpComponent<LoungeLiveClock>();
            SerializedObject soClock = new SerializedObject(clockCtrl);
            soClock.FindProperty("timeText").objectReferenceValue = timeTxt;
            soClock.FindProperty("dateText").objectReferenceValue = dateTxt;
            soClock.FindProperty("hourlyChimeAudio").objectReferenceValue = hourlyChime;
            soClock.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(clockCtrl);
        }

        private static void ConfigurePromoScreenshotImporters()
        {
            string promoDir = "Assets/_HachimiWorld/Textures/Promo";
            string fullDir = Path.GetFullPath(promoDir);
            if (!Directory.Exists(fullDir)) return;

            foreach (string file in Directory.GetFiles(fullDir))
            {
                if (file.EndsWith(".meta")) continue;
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext != ".jpg" && ext != ".jpeg" && ext != ".png") continue;

                string rel = $"{promoDir}/{Path.GetFileName(file)}";
                TextureImporter ti = AssetImporter.GetAtPath(rel) as TextureImporter;
                if (ti == null) continue;

                string fn = Path.GetFileName(file);
                bool isHiResBoard = fn.Contains("Board_Page") || fn.Contains("Desktop");
                int pcSize = isHiResBoard ? 2048 : 1024;
                int androidSize = fn.Contains("Board_Page") ? 2048 : 1024;

                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = true;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.filterMode = FilterMode.Trilinear;
                ti.anisoLevel = 8;
                ti.mipmapEnabled = true;
                ti.mipmapFilter = TextureImporterMipFilter.KaiserFilter;
                ti.maxTextureSize = pcSize;
                ti.crunchedCompression = true;
                ti.compressionQuality = fn.Contains("Board_Page") ? 90 : 85;

                TextureImporterPlatformSettings android = ti.GetPlatformTextureSettings("Android");
                android.overridden = true;
                android.maxTextureSize = androidSize;
                android.format = TextureImporterFormat.ASTC_6x6;
                ti.SetPlatformTextureSettings(android);
                ti.SaveAndReimport();
            }
        }

        private static Material CreateScreenDisplayMat(string matName, string texPath)
        {
            string path = $"{MatDir}/{matName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Unlit/Texture") ?? Shader.Find("VRChat/Mobile/Standard Lite");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null) mat.SetTexture("_MainTex", tex);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void SetupWebsitePortalPlaque(Transform parent, Vector3 pos, Vector3 euler, Dictionary<string, Material> mats)
        {
            GameObject root = new GameObject("Entrance_WebsitePortal");
            root.transform.SetParent(parent, false);
            root.transform.position = pos;
            root.transform.rotation = Quaternion.Euler(euler);

            // Direction-B Boutique Gallery Lightbox Frame (1.60m x 0.935m outer walnut + hairline brushed brass + 1.52m x 0.855m 16:9 exhibition plate!)
            CreatePbBox("WebPortal_WalnutFrame", root.transform, new Vector3(0f, 0f, 0.024f), new Vector3(1.60f, 0.935f, 0.042f), mats["DarkWood"], true, false);
            CreatePbBox("WebPortal_BrassRim", root.transform, new Vector3(0f, 0f, 0.001f), new Vector3(1.545f, 0.880f, 0.006f), mats["Brass"], true, false);

            GameObject plate = GameObject.CreatePrimitive(PrimitiveType.Quad);
            plate.name = "WebPortal_ExhibitionPlate";
            plate.transform.SetParent(root.transform, false);
            plate.transform.localPosition = new Vector3(0f, 0f, -0.007f);
            plate.transform.localScale = new Vector3(1.52f, 0.855f, 1f);
            Object.DestroyImmediate(plate.GetComponent<Collider>());
            MeshRenderer plateMr = plate.GetComponent<MeshRenderer>();
            plateMr.sharedMaterial = CreateScreenDisplayMat("Mat_WebsitePortal_Plate", "Assets/_HachimiWorld/Textures/Promo/Promo_Board_Page0.png");
            plateMr.shadowCastingMode = ShadowCastingMode.Off;

            // Minimal Copyable URL Toast (hidden at rest so the board stays 100% pure museum print art; reveals on CTA click!)
            GameObject toastCanvasObj = new GameObject("WebPortal_CopyToast");
            toastCanvasObj.transform.SetParent(root.transform, false);
            toastCanvasObj.transform.localPosition = new Vector3(0.383f, -0.233f, -0.015f);
            Canvas canvas = toastCanvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            toastCanvasObj.AddComponent<GraphicRaycaster>();
            toastCanvasObj.AddComponent<VRCUiShape>();

            RectTransform cRect = toastCanvasObj.GetComponent<RectTransform>();
            cRect.sizeDelta = new Vector2(460f, 110f);
            cRect.localScale = Vector3.one * 0.001f;

            Image toastBg = toastCanvasObj.AddComponent<Image>();
            toastBg.color = new Color(0.11f, 0.10f, 0.09f, 0.96f);

            Font brandFont = LoadBrandEditorialFont();

            GameObject inObj = new GameObject("WebPortal_UrlInput");
            inObj.transform.SetParent(toastCanvasObj.transform, false);
            Image inBg = inObj.AddComponent<Image>();
            inBg.color = HexColor("#24201B");
            RectTransform inR = inObj.GetComponent<RectTransform>();
            inR.anchorMin = new Vector2(0.04f, 0.44f);
            inR.anchorMax = new Vector2(0.96f, 0.90f);
            inR.offsetMin = inR.offsetMax = Vector2.zero;

            GameObject inTxtObj = new GameObject("Text");
            inTxtObj.transform.SetParent(inObj.transform, false);
            Text inTxt = inTxtObj.AddComponent<Text>();
            inTxt.text = "https://hachimi.world";
            inTxt.font = brandFont;
            inTxt.fontSize = 24;
            inTxt.fontStyle = FontStyle.Bold;
            inTxt.alignment = TextAnchor.MiddleCenter;
            inTxt.supportRichText = false;
            inTxt.color = HexColor("#FF9952");
            RectTransform inTxtR = inTxtObj.GetComponent<RectTransform>();
            inTxtR.anchorMin = Vector2.zero;
            inTxtR.anchorMax = Vector2.one;
            inTxtR.offsetMin = inTxtR.offsetMax = Vector2.zero;

            InputField urlField = inObj.AddComponent<InputField>();
            urlField.textComponent = inTxt;
            urlField.text = "https://hachimi.world";
            urlField.readOnly = true;

            GameObject hintObj = new GameObject("ToastHint");
            hintObj.transform.SetParent(toastCanvasObj.transform, false);
            Text hintTxt = hintObj.AddComponent<Text>();
            hintTxt.text = "已选中网址，按 Ctrl+C 复制后在浏览器打开";
            hintTxt.font = brandFont;
            hintTxt.fontSize = 18;
            hintTxt.alignment = TextAnchor.MiddleCenter;
            hintTxt.color = HexColor("#A8D65E");
            RectTransform hintR = hintObj.GetComponent<RectTransform>();
            hintR.anchorMin = new Vector2(0.04f, 0.06f);
            hintR.anchorMax = new Vector2(0.96f, 0.40f);
            hintR.offsetMin = hintR.offsetMax = Vector2.zero;

            toastCanvasObj.SetActive(false);

            AudioSource clickSrc = root.AddComponent<AudioSource>();
            clickSrc.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav");
            clickSrc.playOnAwake = false;
            clickSrc.spatialBlend = 0.85f;
            clickSrc.volume = 0.38f;

            WebsitePortalPanel portalCtrl = root.AddUdonSharpComponent<WebsitePortalPanel>();

            // Invisible precision BoxCollider hotspots aligned 1:1 to the 1.52m x 0.855m printed plate!
            var hotspots = new (string name, Vector3 lPos, Vector3 size, string ev, string interactTxt)[]
            {
                ("Btn_WebPortal_Tab0",      new Vector3(-0.2969f, -0.3540f, -0.014f), new Vector3(0.285f, 0.080f, 0.028f), "ShowPage0",        "使用"),
                ("Btn_WebPortal_Tab1",      new Vector3( 0.0000f, -0.3540f, -0.014f), new Vector3(0.245f, 0.080f, 0.028f), "ShowPage1",        "使用"),
                ("Btn_WebPortal_Tab2",      new Vector3( 0.2969f, -0.3540f, -0.014f), new Vector3(0.245f, 0.080f, 0.028f), "ShowPage2",        "使用"),
                ("Btn_WebPortal_SelectUrl", new Vector3( 0.3829f, -0.1558f, -0.014f), new Vector3(0.335f, 0.068f, 0.028f), "SelectUrlForCopy", "使用"),
            };

            foreach (var h in hotspots)
            {
                GameObject hs = new GameObject(h.name);
                hs.transform.SetParent(root.transform, false);
                hs.transform.localPosition = h.lPos;
                BoxCollider col = hs.AddComponent<BoxCollider>();
                col.isTrigger = true;
                col.size = h.size;

                SimpleInteractButton sib = hs.AddUdonSharpComponent<SimpleInteractButton>();
                sib.InteractionText = h.interactTxt;
                SerializedObject soSib = new SerializedObject(sib);
                soSib.FindProperty("targetBehaviour").objectReferenceValue = portalCtrl;
                soSib.FindProperty("eventName").stringValue = h.ev;
                soSib.FindProperty("clickAudio").objectReferenceValue = clickSrc;
                soSib.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(sib);
            }

            Texture2D tex0 = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/Promo/Promo_Board_Page0.png");
            Texture2D tex1 = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/Promo/Promo_Board_Page1.png");
            Texture2D tex2 = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/Promo/Promo_Board_Page2.png");

            SerializedObject soPortal = new SerializedObject(portalCtrl);
            soPortal.FindProperty("plateRenderer").objectReferenceValue = plateMr;
            SerializedProperty arr = soPortal.FindProperty("plateTextures");
            arr.arraySize = 3;
            arr.GetArrayElementAtIndex(0).objectReferenceValue = tex0;
            arr.GetArrayElementAtIndex(1).objectReferenceValue = tex1;
            arr.GetArrayElementAtIndex(2).objectReferenceValue = tex2;
            soPortal.FindProperty("copyToastRoot").objectReferenceValue = toastCanvasObj;
            soPortal.FindProperty("urlField").objectReferenceValue = urlField;
            soPortal.FindProperty("toastText").objectReferenceValue = hintTxt;
            soPortal.FindProperty("clickAudio").objectReferenceValue = clickSrc;
            soPortal.FindProperty("websiteUrl").stringValue = "https://hachimi.world";
            soPortal.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(portalCtrl);
        }

        private static void SetupBarMiniQrCard(Transform parent, Vector3 pos, Vector3 euler, Dictionary<string, Material> mats)
        {
            GameObject card = new GameObject("Bar_WebsiteQrCard");
            card.transform.SetParent(parent, false);
            // STRICTLY HORIZONTAL flat-base root seated DEAD-FLUSH on bar counter Y = 1.075m (rotX = 0, rotZ = 0!)
            card.transform.position = pos;
            card.transform.rotation = Quaternion.Euler(0f, euler.y, 0f);

            CreatePbBox("BarQr_StandBase", card.transform, new Vector3(0f, 0.012f, 0.016f), new Vector3(0.185f, 0.024f, 0.095f), mats["DarkWood"], true, false);
            CreatePbBox("BarQr_BrassTrim", card.transform, new Vector3(0f, 0.026f, 0.016f), new Vector3(0.175f, 0.004f, 0.085f), mats["Brass"], true, false);

            // ONLY the upper QR card tilts +14 deg upward (reclining backward) from the flat base!
            GameObject head = new GameObject("BarQr_TiltHead");
            head.transform.SetParent(card.transform, false);
            head.transform.localPosition = new Vector3(0f, 0.132f, 0.008f);
            head.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);

            CreatePbBox("BarQr_WalnutBack", head.transform, new Vector3(0f, 0f, 0.010f), new Vector3(0.178f, 0.220f, 0.018f), mats["DarkWood"], true, false);
            CreateEditorialText("BarQr_Eyebrow", head.transform,
                new Vector3(0f, 0.088f, -0.005f), Vector3.zero,
                "基米天堂", 0.164f, 0.026f, HexColor("#FF964A"), Color.clear,
                TextAnchor.MiddleCenter, 8, 14, FontStyle.Bold, 700f);

            GameObject qr = GameObject.CreatePrimitive(PrimitiveType.Quad);
            qr.name = "BarQr_Quad";
            qr.transform.SetParent(head.transform, false);
            qr.transform.localPosition = new Vector3(0f, 0.010f, -0.003f);
            qr.transform.localScale = new Vector3(0.126f, 0.126f, 1f);
            Object.DestroyImmediate(qr.GetComponent<Collider>());
            qr.GetComponent<MeshRenderer>().sharedMaterial = mats["WebsiteQr"];
            qr.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;

            CreateEditorialText("BarQr_Label", head.transform,
                new Vector3(0f, -0.078f, -0.005f), Vector3.zero,
                "扫码下载客户端\nhachimi.world", 0.166f, 0.044f, HexColor("#FAF4EA"), Color.clear,
                TextAnchor.MiddleCenter, 8, 15, FontStyle.Bold, 700f);
        }

        private static void SetupHachimiShowcasePhones(Transform parent, Dictionary<string, Material> mats)
        {
            Texture2D[] mobileSlides = new[]
            {
                AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/Promo/Promo_Mobile_Home.jpg"),
                AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/Promo/Promo_Mobile_PlayerCover.jpg"),
                AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/Promo/Promo_Mobile_Lyrics.jpg"),
                AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/Promo/Promo_Mobile_DownloadCard.png")
            };

            Material matPhoneBody = CreateColorMat("Mat_HachimiPhone_Body", "#23211E", 0.80f, 0.68f);
            Material matPhoneBack = CreateColorMat("Mat_HachimiPhone_Back", "#2B2925", 0.18f, 0.72f);
            Material matPhoneLens = CreateColorMat("Mat_HachimiPhone_Lens", "#0C0D10", 0.25f, 0.90f);
            Material matPhoneScreen = CreateScreenDisplayMat("Mat_HachimiPhone_Screen", "Assets/_HachimiWorld/Textures/Promo/Promo_Mobile_Home.jpg");

            // 1. Bar Counter Showcase Phone (front guest rail at X=3.96, Z=1.004 — 100% clear in BOTH X & Z of Control Deck and Soundboard!)
            SpawnSingleShowcasePhone(parent, "Bar", new Vector3(3.96f, 1.075f, 1.004f), 90f, 0,
                mobileSlides, mats, matPhoneBody, matPhoneBack, matPhoneLens, matPhoneScreen);

            // 2. Lounge Coffee Table Showcase Phone (SW quadrant (-3.68, 0.475, 0.64) — 21cm inside marble rim, +16cm clear of Radio & +5.4cm clear of Snowglobe!)
            SpawnSingleShowcasePhone(parent, "Lounge", new Vector3(-3.68f, 0.475f, 0.64f), -118f, 1,
                mobileSlides, mats, matPhoneBody, matPhoneBack, matPhoneLens, matPhoneScreen);
        }

        private static void SpawnSingleShowcasePhone(Transform parent, string tag, Vector3 tableSurfacePos, float yawDeg, int defaultSlide,
            Texture2D[] mobileSlides, Dictionary<string, Material> mats,
            Material matBody, Material matBack, Material matLens, Material matScreen)
        {
            // Sleek static walnut/brass cradle seated dead-flush on table surface
            GameObject stand = new GameObject($"Stand_HachimiPhone_{tag}");
            stand.transform.SetParent(parent, false);
            stand.transform.position = tableSurfacePos;
            stand.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

            // Sleek precision walnut/brass cradle seated dead-flush on table surface (10.2cm x 1.2cm x 7.8cm base, 5mm precision clearance behind phone)
            CreatePbBox($"PhoneStand_Base_{tag}", stand.transform, new Vector3(0f, 0.006f, 0.008f), new Vector3(0.102f, 0.012f, 0.078f), mats["DarkWood"], true, false);
            CreatePbBox($"PhoneStand_Lip_{tag}", stand.transform, new Vector3(0f, 0.015f, -0.021f), new Vector3(0.098f, 0.008f, 0.007f), mats["Brass"], true, false);
            GameObject backProp = CreatePbBox($"PhoneStand_Back_{tag}", stand.transform, new Vector3(0f, 0.056f, 0.020f), new Vector3(0.082f, 0.088f, 0.010f), mats["DarkWood"], true, false);
            backProp.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);

            // Grabbable 3D Smartphone resting cleanly above base lip (Y + 0.016m) tilted +14 deg
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_HachimiWorld/Models/Hero/Hero_HachimiPhone.fbx");
            if (prefab == null)
            {
                Debug.LogWarning($"[HachimiWorld] Missing Hero_HachimiPhone.fbx for {tag}!");
                return;
            }

            GameObject phone = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            phone.name = $"Pickup_HachimiPhone_{tag}";
            phone.transform.SetParent(parent, false);
            Quaternion yawRot = Quaternion.Euler(0f, yawDeg, 0f);
            // Position phone bottom slightly above base (0.015m) & cleanly in front of stand backplate (-0.008m local Z)
            // Rotate 180 deg local Y so the Blender -Y screen face (Unity +Z) faces local -Z toward the guest, tilted +14 deg upward!
            phone.transform.position = tableSurfacePos + yawRot * new Vector3(0f, 0.015f, -0.006f);
            phone.transform.rotation = yawRot * Quaternion.Euler(14f, 0f, 0f) * Quaternion.Euler(0f, 180f, 0f);

            if (PrefabUtility.IsPartOfPrefabInstance(phone))
                PrefabUtility.UnpackPrefabInstance(phone, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            GameObjectUtility.SetStaticEditorFlags(phone, 0);
            foreach (Transform t in phone.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);

            Renderer screenMr = null;
            foreach (MeshRenderer mr in phone.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr.gameObject.name.Contains("Screen"))
                {
                    mr.sharedMaterial = matScreen;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    screenMr = mr;
                }
                else
                {
                    Material[] srcMats = mr.sharedMaterials;
                    Material[] mapped = new Material[srcMats.Length];
                    for (int m = 0; m < srcMats.Length; m++)
                    {
                        string mn = srcMats[m] != null ? srcMats[m].name : "";
                        if (mn.Contains("Brass")) mapped[m] = mats["Brass"];
                        else if (mn.Contains("Back")) mapped[m] = matBack;
                        else if (mn.Contains("Lens")) mapped[m] = matLens;
                        else mapped[m] = matBody;
                    }
                    mr.sharedMaterials = mapped;
                }
            }

            BoxCollider col = phone.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.109f, 0f);
            col.size = new Vector3(0.106f, 0.222f, 0.022f);

            Rigidbody rb = phone.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.isKinematic = true;
            rb.mass = 0.22f;

            VRCPickup pickup = phone.AddComponent<VRCPickup>();
            pickup.AutoHold = VRC_Pickup.AutoHoldMode.Yes;
            pickup.orientation = VRC_Pickup.PickupOrientation.Any;
            pickup.pickupable = true;
            pickup.proximity = 2.0f;
            pickup.InteractionText = "";
            pickup.UseText = "使用";

            phone.AddComponent<VRCObjectSync>();

            HachimiShowcasePhone ctrl = phone.AddUdonSharpComponent<HachimiShowcasePhone>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("screenRenderer").objectReferenceValue = screenMr;
            so.FindProperty("defaultSlideIndex").intValue = defaultSlide;
            so.FindProperty("autoReturnSeconds").floatValue = 30f;
            SerializedProperty arr = so.FindProperty("slideTextures");
            arr.arraySize = mobileSlides.Length;
            for (int i = 0; i < mobileSlides.Length; i++)
                arr.GetArrayElementAtIndex(i).objectReferenceValue = mobileSlides[i];
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
        }

        private static void SetupSecret404PrivacyPanel(Transform secretParent, TVManager tv, Dictionary<string, Material> mats)
        {
            GameObject root = new GameObject("Secret404_PrivacyPanel");
            root.transform.SetParent(secretParent, false);
            // Mounted dead-flush and 100% centered on East acoustic slat wall inside 404 doorway (cleanly clear of Poster_Secret404_Shrine!)
            root.transform.position = new Vector3(6.84f, 1.48f, -2.64f);
            root.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

            Material matOled = CreateColorMat("Mat_WebsitePortal_Oled", "#141210", 0.05f, 0.24f);
            Material matBtn = CreateColorMat("Mat_Secret404_MusicBtn", "#36312C", 0.08f, 0.40f);
            Material matLed = CreateColorMat("Mat_Secret404_PrivacyLed", "#94C33E", 0.05f, 0.20f);

            CreatePbBox("Privacy404_WalnutFrame", root.transform, new Vector3(0f, 0f, 0.022f), new Vector3(0.56f, 0.34f, 0.036f), mats["DarkWood"], true, false);
            CreatePbBox("Privacy404_BrassRim", root.transform, new Vector3(0f, 0f, 0.002f), new Vector3(0.51f, 0.29f, 0.006f), mats["Brass"], true, false);
            CreatePbBox("Privacy404_OledBack", root.transform, new Vector3(0f, 0f, -0.005f), new Vector3(0.48f, 0.26f, 0.006f), matOled, true, false);

            CreateEditorialText("Privacy404_Title", root.transform,
                new Vector3(0f, 0.088f, -0.012f), Vector3.zero,
                "404 隔音室", 0.44f, 0.044f, HexColor("#E8C478"), Color.clear,
                TextAnchor.MiddleCenter, 11, 18, FontStyle.Bold, 560f);

            GameObject led = CreatePbBox("Privacy404_VoiceLed", root.transform, new Vector3(-0.195f, 0.032f, -0.012f), new Vector3(0.018f, 0.018f, 0.008f), matLed, false, false);
            Renderer ledRend = led.GetComponent<Renderer>();

            Text voiceStatusTxt = CreateEditorialText("Privacy404_VoiceStatus", root.transform,
                new Vector3(0.020f, 0.032f, -0.012f), Vector3.zero,
                "语音隔音：进房自动开启", 0.40f, 0.040f, HexColor("#A8D65E"), Color.clear,
                TextAnchor.MiddleLeft, 9, 15, FontStyle.Normal, 560f);

            // Local Music Mute Toggle Button inside 404 room
            GameObject btnHolder = new GameObject("Btn_Secret404_ToggleMusic");
            btnHolder.transform.SetParent(root.transform, false);
            btnHolder.transform.localPosition = new Vector3(0f, -0.058f, -0.018f);

            GameObject btnMesh = CreatePbBox("Privacy404_MusicBtnMesh", btnHolder.transform, Vector3.zero, new Vector3(0.41f, 0.082f, 0.014f), matBtn, false, false);
            Renderer btnRend = btnMesh.GetComponent<Renderer>();

            BoxCollider col = btnHolder.AddComponent<BoxCollider>();
            col.size = new Vector3(0.42f, 0.090f, 0.032f);

            Text btnLbl = CreateEditorialText("Privacy404_MusicBtnLabel", btnHolder.transform,
                new Vector3(0f, 0f, -0.011f), Vector3.zero,
                "房内音乐：开启", 0.39f, 0.066f, HexColor("#FFFBF4"), Color.clear,
                TextAnchor.MiddleCenter, 11, 18, FontStyle.Bold, 540f);

            Secret404PrivacyZone zoneCtrl = root.AddUdonSharpComponent<Secret404PrivacyZone>();
            SerializedObject soZone = new SerializedObject(zoneCtrl);
            soZone.FindProperty("zoneMin").vector3Value = new Vector3(3.92f, -0.25f, -5.05f);
            soZone.FindProperty("zoneMax").vector3Value = new Vector3(7.15f, 2.55f, -1.75f);
            soZone.FindProperty("tv").objectReferenceValue = tv;
            soZone.FindProperty("voiceStatusText").objectReferenceValue = voiceStatusTxt;
            soZone.FindProperty("musicBtnLabel").objectReferenceValue = btnLbl;
            soZone.FindProperty("musicBtnRenderer").objectReferenceValue = btnRend;
            soZone.FindProperty("voiceLedRenderer").objectReferenceValue = ledRend;
            soZone.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(zoneCtrl);

            SimpleInteractButton sib = btnHolder.AddUdonSharpComponent<SimpleInteractButton>();
            sib.InteractionText = "使用";
            SerializedObject soSib = new SerializedObject(sib);
            soSib.FindProperty("targetBehaviour").objectReferenceValue = zoneCtrl;
            soSib.FindProperty("eventName").stringValue = "ToggleLocalMusicIn404";
            soSib.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(sib);
        }

        public static void ApplyPromoShowcaseUpgradeBatch()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ConfigurePromoScreenshotImporters();
            EnsureAllUdonSharpProgramAssets();

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            // Load existing scene materials cleanly without touching baked lightmaps
            var mats = new Dictionary<string, Material>
            {
                ["DarkWood"]  = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_PBR_WalnutWood.mat"),
                ["Brass"]     = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_PBR_BrushedBrass.mat"),
                ["WebsiteQr"] = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_WebsiteQr.mat"),
            };
            if (mats["WebsiteQr"] == null)
            {
                mats["WebsiteQr"] = CreateUnlitTexMat("Mat_WebsiteQr", "Assets/_HachimiWorld/Textures/Brand/QR_HachimiWorld_Website.png");
            }

            // 1. Replace Entrance_WebsitePortal in-place with upgraded 3-page App Showcase Lightbox
            GameObject oldPortal = GameObject.Find("Entrance_WebsitePortal");
            Transform decorParent = oldPortal != null ? oldPortal.transform.parent : null;
            if (oldPortal != null) Object.DestroyImmediate(oldPortal);
            SetupWebsitePortalPlaque(decorParent, new Vector3(-4.06f, 1.50f, -4.952f), new Vector3(0f, 180f, 0f), mats);

            // 2. Replace Bar_WebsiteQrCard in-place with upgraded App download hook (2.3cm inside South counter edge Z=0.190)
            GameObject oldBarQr = GameObject.Find("Bar_WebsiteQrCard");
            Transform barParent = oldBarQr != null ? oldBarQr.transform.parent : decorParent;
            if (oldBarQr != null) Object.DestroyImmediate(oldBarQr);
            SetupBarMiniQrCard(barParent, new Vector3(4.28f, 1.075f, 0.305f), new Vector3(0f, 90f, 0f), mats);

            // 3. Add/Refresh NowPlaying_BrandAttribution strip on NowPlaying_DisplayWall
            GameObject npWall = GameObject.Find("NowPlaying_DisplayWall");
            if (npWall != null)
            {
                Transform oldAttr = npWall.transform.Find("NowPlaying_BrandAttribution");
                if (oldAttr != null) Object.DestroyImmediate(oldAttr.gameObject);
                CreateEditorialText("NowPlaying_BrandAttribution", npWall.transform,
                    new Vector3(0.58f, -0.395f, -0.020f), Vector3.zero,
                    "曲库同步自 hachimi.world  ·  开源哈基米音乐社区  ·  提供桌面与手机客户端", 1.88f, 0.068f, HexColor("#CFAF7E"), Color.clear,
                    TextAnchor.MiddleLeft, 12, 19, FontStyle.Normal, 380f);
            }

            // 4. Spawn/Refresh 2 Grabbable 3D Showcase Phones (Bar + Lounge Coffee Table)
            foreach (string oldName in new[] { "Stand_HachimiPhone_Bar", "Pickup_HachimiPhone_Bar", "Stand_HachimiPhone_Lounge", "Pickup_HachimiPhone_Lounge", "Secret404_PrivacyPanel" })
            {
                GameObject existing = GameObject.Find(oldName);
                if (existing != null) Object.DestroyImmediate(existing);
            }
            SetupHachimiShowcasePhones(barParent, mats);

            // 5. Add 404 Secret Sanctum Privacy & Local Music Mute Panel
            GameObject secret404Room = GameObject.Find("SecretRoom_404EasterEgg");
            TVManager tvRef = Object.FindObjectOfType<TVManager>();
            SetupSecret404PrivacyPanel(secret404Room != null ? secret404Room.transform : barParent, tvRef, mats);

            ApplyVrcSdkComplianceFixes(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            // 6. Final Review Gate: Exact Geometry Clip Audit + 5-Angle Visual Inspection Captures!
            SceneGeometryAuditor.AuditCurrentScene();

            string outDir = Path.Combine(Path.GetTempPath(), "HachimiWorld_PromoVerify");
            Directory.CreateDirectory(outDir);
            CaptureReviewShot(Path.Combine(outDir, "promo_01_entrance_showcase.png"), new Vector3(-4.10f, 1.50f, -3.35f), new Vector3(-4.10f, 1.48f, -4.95f), 46f);
            CaptureReviewShot(Path.Combine(outDir, "promo_02_bar_phone_and_qr.png"), new Vector3(3.25f, 1.38f, 0.85f), new Vector3(4.15f, 1.16f, 0.92f), 50f);
            CaptureReviewShot(Path.Combine(outDir, "promo_02b_bar_phone_topdown.png"), new Vector3(3.65f, 1.75f, 1.00f), new Vector3(4.12f, 1.08f, 1.00f), 42f);
            CaptureReviewShot(Path.Combine(outDir, "promo_02c_bar_phone_side.png"), new Vector3(3.82f, 1.24f, 0.48f), new Vector3(4.02f, 1.15f, 1.04f), 42f);
            CaptureReviewShot(Path.Combine(outDir, "promo_03_lounge_phone.png"), new Vector3(-3.12f, 0.78f, 0.52f), new Vector3(-3.76f, 0.58f, 0.68f), 42f);
            CaptureReviewShot(Path.Combine(outDir, "promo_03b_lounge_phone_topdown.png"), new Vector3(-3.45f, 1.18f, 0.78f), new Vector3(-3.66f, 0.48f, 0.78f), 48f);
            CaptureReviewShot(Path.Combine(outDir, "promo_04_nowplaying_strip.png"), new Vector3(4.35f, 2.38f, 2.15f), new Vector3(6.82f, 2.38f, 2.15f), 44f);
            CaptureReviewShot(Path.Combine(outDir, "promo_05_404_privacy_panel.png"), new Vector3(5.35f, 1.48f, -2.64f), new Vector3(6.84f, 1.48f, -2.64f), 42f);
            Debug.Log($"[HachimiWorld] Promo showcase + 404 privacy upgrade applied & verified! Shots saved to: {outDir}");
        }

        public static void ApplyHardGateDefectFixesBatch()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            void Adjust(string name, Vector3 pos, Vector3? euler = null, Vector3? scale = null)
            {
                GameObject go = GameObject.Find(name);
                if (go == null) { Debug.LogWarning($"[HardGateFix] Missing {name}"); return; }
                go.transform.position = pos;
                if (euler.HasValue) go.transform.rotation = Quaternion.Euler(euler.Value);
                if (scale.HasValue) go.transform.localScale = scale.Value;
                EditorUtility.SetDirty(go);
            }

            // 1. BackBar_Candles <-> BackBar_StudioTapeReel (+9cm clean gap!)
            Adjust("BackBar_Candles", new Vector3(6.62f, 1.18f, 1.70f));
            Adjust("BackBar_StudioTapeReel", new Vector3(6.62f, 1.18f, 1.24f));

            // 2. Shelf_Tier1_Books fits cleanly inside EastNorth_DisplayShelf center cubby (0 divider clip!)
            Adjust("Shelf_Tier1_Books", new Vector3(6.66f, 0.418f, 4.320f), new Vector3(0f, 90f, 0f), Vector3.one * 0.56f);

            // 3. Entrance_CafeChalkboard clear of SouthWall_UkuleleStand (+16cm gap!)
            Adjust("Entrance_CafeChalkboard", new Vector3(-2.30f, 0.004f, -4.28f), new Vector3(0f, -24f, 0f));

            // 4. Lounge sofa pillows clear of throw blanket & tucked cleanly on cushion
            Adjust("Sofa_ThrowPillow_North", new Vector3(-5.24f, 0.495f, 1.24f), new Vector3(-12f, 102f, 0f), Vector3.one * 0.86f);
            Adjust("Sofa_ThrowPillow_South", new Vector3(-5.24f, 0.495f, 0.34f), new Vector3(-12f, 78f, 0f), Vector3.one * 0.86f);

            // 5. Credenza_Books cleanly inside West edge of SouthWall_Credenza & clear of CassetteDeck
            Adjust("Credenza_Books", new Vector3(-1.21f, 0.625f, -4.62f), Vector3.zero, Vector3.one * 0.68f);

            // 6. 2F Loft pillows seated flush on loft sofa cushion & clear of throw blanket (0 float, 0 sink, 0 overhang, 0 clip!)
            Adjust("Loft_ThrowPillow_West", new Vector3(4.46f, 3.290f, -4.24f), new Vector3(-12f, 12f, 0f), Vector3.one * 0.84f);
            Adjust("Loft_ThrowPillow_East", new Vector3(5.24f, 3.290f, -4.24f), new Vector3(-12f, -16f, 0f), Vector3.one * 0.84f);

            // 7. 2F Loft_TableBooks pulled inward cleanly inside circular Loft_LowTable rim & clear of BrassHourglass!
            Adjust("Loft_TableBooks", new Vector3(4.92f, 3.258f, -2.56f), new Vector3(0f, -28f, 0f), Vector3.one * 0.48f);

            // 8. 2F Loft_FloorPouf raised +13.5cm so its actual base sits dead-flush ON Loft_Rug (Y=2.858m, not buried in floor!)
            GameObject pouf = GameObject.Find("Loft_FloorPouf");
            if (pouf != null)
            {
                Renderer r = pouf.GetComponentInChildren<Renderer>();
                if (r != null)
                {
                    float deltaY = 2.858f - r.bounds.min.y;
                    pouf.transform.position += new Vector3(0f, deltaY, 0f);
                    EditorUtility.SetDirty(pouf);
                }
            }

            // 9. 404 Secret_AltarPedestal evenly spaced: Mambo (-2.94), Cassette (-3.30), 404 Neon Badge (X=6.12, Z=-3.60), Candles (X=6.24, Z=-3.86, 0.28x)!
            Adjust("Secret_MamboShrine", new Vector3(6.18f, 0.740f, -2.94f));
            Adjust("Secret_AltarCassette", new Vector3(6.18f, 0.740f, -3.30f));
            Adjust("Secret404_MiniNeonBadge", new Vector3(6.12f, 0.740f, -3.60f));
            Adjust("Secret_AltarCandles", new Vector3(6.24f, 0.740f, -3.86f), new Vector3(0f, 90f, 0f), Vector3.one * 0.28f);

            // 10. Detach official blueprintId before saving so wrld_ never leaks into git
            PipelineManager pm = Object.FindObjectOfType<PipelineManager>();
            if (pm != null && !string.IsNullOrEmpty(pm.blueprintId))
            {
                pm.blueprintId = "";
                EditorUtility.SetDirty(pm);
                PrefabUtility.RecordPrefabInstancePropertyModifications(pm);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            // Run HARD FULL-SCENE AUDIT + Capture 3-angle forensic triplets for ALL modified areas + showcase phones!
            var report = SceneGeometryAuditor.RunFullSceneAudit(true);
            string forensicDir = Path.Combine(Path.GetTempPath(), "HachimiWorld_ForensicQA");
            if (Directory.Exists(forensicDir)) Directory.Delete(forensicDir, true);
            foreach (string target in new[]
            {
                "Stand_HachimiPhone_Bar",
                "Stand_HachimiPhone_Lounge",
                "BackBar_StudioTapeReel",
                "Entrance_CafeChalkboard",
                "Credenza_Books",
                "Loft_FloorPouf",
                "Loft_TableBooks",
                "Secret_AltarCandles"
            })
            {
                SceneGeometryAuditor.CaptureForensicTriplet(target, forensicDir);
            }
            Debug.Log($"[HardGateFix] DONE: HARD_GATE_STATUS={(report.Passed ? "PASS" : "BLOCKED")} | Forensic shots -> {forensicDir}");
        }

        public static void TightenSeatCollidersBatch()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var seatSizes = new Dictionary<string, Vector3>
            {
                ["Seat_Bistro_W"]         = new Vector3(0.42f, 0.06f, 0.40f),
                ["Seat_Bistro_E"]         = new Vector3(0.42f, 0.06f, 0.40f),
                ["Seat_BarStool_00"]      = new Vector3(0.28f, 0.06f, 0.28f),
                ["Seat_BarStool_01"]      = new Vector3(0.28f, 0.06f, 0.28f),
                ["Seat_BarStool_02"]      = new Vector3(0.28f, 0.06f, 0.28f),
                ["Seat_Sofa_Left"]        = new Vector3(0.46f, 0.06f, 0.42f),
                ["Seat_Sofa_Center"]      = new Vector3(0.46f, 0.06f, 0.42f),
                ["Seat_Sofa_Right"]       = new Vector3(0.46f, 0.06f, 0.42f),
                ["Seat_ArmChair"]         = new Vector3(0.44f, 0.06f, 0.42f),
                ["Seat_MidCenturyChair"]  = new Vector3(0.44f, 0.06f, 0.42f),
                ["Seat_OttomanPouf"]      = new Vector3(0.38f, 0.06f, 0.36f),
                ["Seat_LoftSofa_Left"]    = new Vector3(0.46f, 0.06f, 0.42f),
                ["Seat_LoftSofa_Right"]   = new Vector3(0.46f, 0.06f, 0.42f),
                ["Seat_Loft_FloorPouf"]   = new Vector3(0.38f, 0.06f, 0.38f),
                ["Seat_Secret404_Shrine"] = new Vector3(0.44f, 0.06f, 0.44f),
            };

            int updated = 0;
            foreach (var kv in seatSizes)
            {
                GameObject go = GameObject.Find(kv.Key);
                if (go == null) { Debug.LogWarning($"[SeatTighten] Missing {kv.Key}"); continue; }
                BoxCollider col = go.GetComponent<BoxCollider>();
                if (col == null) continue;
                col.isTrigger = true;
                col.size = kv.Value;
                col.center = new Vector3(0f, kv.Value.y * 0.5f, 0f);
                EditorUtility.SetDirty(col);
                updated++;
            }

            PipelineManager pm = Object.FindObjectOfType<PipelineManager>();
            if (pm != null && !string.IsNullOrEmpty(pm.blueprintId))
            {
                pm.blueprintId = "";
                EditorUtility.SetDirty(pm);
                PrefabUtility.RecordPrefabInstancePropertyModifications(pm);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            var gate = SceneGeometryAuditor.RunFullSceneAudit(true);
            Debug.Log($"[SeatTighten] Updated {updated}/15 seat triggers -> HARD_GATE_STATUS={(gate.Passed ? "PASS" : "BLOCKED")}");
        }

        private static Material CreateUnlitTexMat(string name, string texPath)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Unlit/Texture") ?? Shader.Find("VRChat/Mobile/Standard Lite");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null) mat.SetTexture("_MainTex", tex);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreatePineCutoutMat(string name, string texPath)
        {
            TextureImporter ti = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (ti != null && (!ti.alphaIsTransparency || ti.mipmapEnabled == false))
            {
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = true;
                ti.SaveAndReimport();
            }
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Standard");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null) mat.SetTexture("_MainTex", tex);
            mat.SetColor("_Color", Color.white);
            mat.SetFloat("_Mode", 1f); // Cutout
            mat.SetFloat("_Cutoff", 0.36f);
            mat.SetFloat("_Metallic", 0.0f);
            mat.SetFloat("_Glossiness", 0.18f);
            mat.SetInt("_SrcBlend", (int)BlendMode.One);
            mat.SetInt("_DstBlend", (int)BlendMode.Zero);
            mat.SetInt("_ZWrite", 1);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.DisableKeyword("_ALPHABLEND_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = 2450;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateVinylGrooveMat(string name, string albedoPath, string normalPath)
        {
            TextureImporter nti = AssetImporter.GetAtPath(normalPath) as TextureImporter;
            if (nti != null && nti.textureType != TextureImporterType.NormalMap)
            {
                nti.textureType = TextureImporterType.NormalMap;
                nti.SaveAndReimport();
            }
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Standard");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;
            Texture2D alb = AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath);
            Texture2D nrm = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
            if (alb != null) mat.SetTexture("_MainTex", alb);
            if (nrm != null)
            {
                mat.SetTexture("_BumpMap", nrm);
                mat.SetFloat("_BumpScale", 0.85f);
                mat.EnableKeyword("_NORMALMAP");
            }
            mat.SetColor("_Color", Color.white);
            mat.SetFloat("_Metallic", 0.34f);
            mat.SetFloat("_Glossiness", 0.88f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void SetupInteractiveDrink(string heroName, string objName, Transform parent, Vector3 pos, Quaternion rot, Dictionary<string, Material> mats)
        {
            GameObject drink = SpawnHero(heroName, objName, parent, pos, rot, Vector3.one, mats, false);
            if (drink == null) return;

            BoxCollider col = drink.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.058f, 0f);
            col.size = new Vector3(0.095f, 0.12f, 0.095f);

            // Slightly wider Layer-2 Ignore-Raycast trigger sphere for effortless cheers clinking without blocking grabs!
            GameObject clinkZone = new GameObject("CheersClink_Trigger");
            clinkZone.transform.SetParent(drink.transform, false);
            clinkZone.layer = 2;
            SphereCollider trigger = clinkZone.AddComponent<SphereCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, 0.065f, 0f);
            trigger.radius = 0.088f;

            Rigidbody rb = drink.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.isKinematic = true;

            VRCPickup pickup = drink.AddComponent<VRCPickup>();
            pickup.AutoHold = VRC_Pickup.AutoHoldMode.Yes;
            pickup.orientation = VRC_Pickup.PickupOrientation.Grip;
            pickup.UseText = "使用";
            drink.AddComponent<VRCObjectSync>();

            AudioSource sipSrc = CreateOneShotAudioSource(drink, "Assets/_HachimiWorld/Audio/SFX/Sfx_DrinkSip.wav", 0.85f, 6.5f);
            AudioSource clinkSrc = CreateOneShotAudioSource(drink, "Assets/_HachimiWorld/Audio/SFX/Sfx_GlassClink.wav", 0.92f, 10.0f);
            ParticleSystem sparkles = CreateBurstSparkleParticles(drink.transform, "Cheers_Sparkles", new Vector3(0f, 0.132f, 0f), HexColor("#FFE082"), 12, 0.24f);
            var spMain = sparkles.main;
            spMain.startSize = new ParticleSystem.MinMaxCurve(0.024f, 0.046f);
            spMain.gravityModifier = -0.06f;
            var spPsr = sparkles.GetComponent<ParticleSystemRenderer>();
            if (spPsr != null)
            {
                spPsr.sharedMaterial = CreateAdditiveTexMat("Mat_ChampagneSparkleMote", "Assets/_HachimiWorld/Textures/VFX/VFX_SoftBokeh.png", new Color(1.0f, 0.84f, 0.36f, 0.92f));
                spPsr.allowRoll = false;
            }

            Transform liquidTf = drink.transform.Find("Drink_Liquid");
            if (liquidTf != null && heroName.Contains("Whiskey") && mats.ContainsKey("WhiskeyAmber"))
            {
                Renderer lr = liquidTf.GetComponent<Renderer>();
                if (lr != null) lr.sharedMaterial = mats["WhiskeyAmber"];
            }
            Transform iceTf = drink.transform.Find("Drink_IceCube") ?? drink.transform.Find("Latte_FoamRosette");

            HachimiDrinkGlass ctrl = drink.AddUdonSharpComponent<HachimiDrinkGlass>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("liquidTransform").objectReferenceValue = liquidTf;
            so.FindProperty("iceOrFoamObject").objectReferenceValue = iceTf != null ? iceTf.gameObject : null;
            so.FindProperty("sipAudio").objectReferenceValue = sipSrc;
            so.FindProperty("clinkAudio").objectReferenceValue = clinkSrc;
            so.FindProperty("cheersParticles").objectReferenceValue = sparkles;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
        }

        private static void SetupOmikujiFortuneStation(Transform parent, Vector3 boxPos, Dictionary<string, Material> mats)
        {
            GameObject station = new GameObject("Credenza_OmikujiStation");
            station.transform.SetParent(parent, false);
            station.transform.position = boxPos;

            GameObject boxObj = SpawnHero("Hero_OmikujiBox", "Credenza_OmikujiBox", station.transform,
                boxPos, Quaternion.Euler(0f, 18f, 0f), Vector3.one, mats, false);
            if (boxObj == null) return;

            BoxCollider col = boxObj.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.16f, 0f);
            col.size = new Vector3(0.18f, 0.34f, 0.18f);

            // STRICTLY HORIZONTAL flat-base Walnut & Brass Synced Fortune Plaque seated flush on credenza Y = 0.625m!
            GameObject plaque = new GameObject("Credenza_OmikujiPlaque");
            plaque.transform.SetParent(station.transform, false);
            plaque.transform.localPosition = new Vector3(-0.34f, 0.0f, -0.02f);
            plaque.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            Material matOled = CreateColorMat("Mat_Omikuji_Oled", "#141311", 0.05f, 0.24f);
            CreatePbBox("Omikuji_Base", plaque.transform, new Vector3(0f, 0.013f, 0.020f), new Vector3(0.42f, 0.026f, 0.115f), mats["DarkWood"], true, false);
            CreatePbBox("Omikuji_BaseNeck", plaque.transform, new Vector3(0f, 0.038f, 0.018f), new Vector3(0.28f, 0.024f, 0.045f), mats["Brass"], true, false);

            GameObject head = new GameObject("Omikuji_TiltHead");
            head.transform.SetParent(plaque.transform, false);
            head.transform.localPosition = new Vector3(0f, 0.165f, 0.008f);
            head.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);

            CreatePbBox("Omikuji_Frame", head.transform, new Vector3(0f, 0f, 0.015f), new Vector3(0.46f, 0.27f, 0.026f), mats["DarkWood"], true, false);
            CreatePbBox("Omikuji_BrassBar", head.transform, new Vector3(0f, 0.130f, -0.002f), new Vector3(0.44f, 0.009f, 0.008f), mats["Brass"], true, false);
            CreatePbBox("Omikuji_Oled", head.transform, new Vector3(0f, 0f, -0.003f), new Vector3(0.43f, 0.24f, 0.006f), matOled, true, false);

            Text rankTxt = CreateEditorialText("Omikuji_RankText", head.transform, new Vector3(0f, 0.072f, -0.011f), Vector3.zero,
                "深夜求签", 0.40f, 0.068f, HexColor("#FFB55A"), Color.clear,
                TextAnchor.MiddleCenter, 12, 22, FontStyle.Bold, 780f);
            Text bodyTxt = CreateEditorialText("Omikuji_BodyText", head.transform, new Vector3(0f, -0.012f, -0.011f), Vector3.zero,
                "摇动左侧签筒\n抽取今日一签", 0.40f, 0.105f, HexColor("#F2ECE2"), Color.clear,
                TextAnchor.MiddleCenter, 10, 17, FontStyle.Normal, 780f, 1.24f);
            Text drawerTxt = CreateEditorialText("Omikuji_DrawerText", head.transform, new Vector3(0f, -0.088f, -0.011f), Vector3.zero,
                "全房间同步", 0.40f, 0.044f, HexColor("#A89E90"), Color.clear,
                TextAnchor.MiddleCenter, 9, 14, FontStyle.Normal, 780f);

            AudioSource shakeSrc = CreateOneShotAudioSource(boxObj, "Assets/_HachimiWorld/Audio/SFX/Sfx_OmikujiShake.wav", 0.90f, 10.0f);
            AudioSource chimeSrc = CreateOneShotAudioSource(boxObj, "Assets/_HachimiWorld/Audio/SFX/Sfx_WishStarChime.wav", 0.55f, 11.0f);
            ParticleSystem jackpotFx = CreateBurstSparkleParticles(boxObj.transform, "Omikuji_JackpotSparkles", new Vector3(0f, 0.28f, 0f), HexColor("#FFB948"), 22, 0.48f);

            Transform stickTf = boxObj.transform.Find("Omikuji_FortuneStick");
            Transform tipTf = boxObj.transform.Find("Omikuji_StickTip");
            if (stickTf != null && tipTf != null)
            {
                tipTf.SetParent(stickTf, true);
            }
            HachimiFortuneShaker shaker = boxObj.AddUdonSharpComponent<HachimiFortuneShaker>();
            SerializedObject so = new SerializedObject(shaker);
            so.FindProperty("shakerBoxTransform").objectReferenceValue = boxObj.transform;
            so.FindProperty("fortuneStickTransform").objectReferenceValue = stickTf;
            so.FindProperty("shakeAudio").objectReferenceValue = shakeSrc;
            so.FindProperty("jackpotChimeAudio").objectReferenceValue = chimeSrc;
            so.FindProperty("celebrationParticles").objectReferenceValue = jackpotFx;
            so.FindProperty("fortuneRankText").objectReferenceValue = rankTxt;
            so.FindProperty("fortuneBodyText").objectReferenceValue = bodyTxt;
            so.FindProperty("fortuneDrawerText").objectReferenceValue = drawerTxt;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(shaker);
        }

        private static void SetupConcertGlowsticks(Transform parent, Vector3 standPos, Dictionary<string, Material> mats)
        {
            GameObject standRoot = new GameObject("Bar_GlowstickStand");
            standRoot.transform.SetParent(parent, false);
            standRoot.transform.position = standPos;

            // Sleek miniature walnut + brass twin stand resting flush on the bar counter
            CreatePbBox("GlowStand_Base", standRoot.transform, new Vector3(0f, 0.011f, 0f), new Vector3(0.085f, 0.022f, 0.165f), mats["DarkWood"], true, false);
            CreatePbBox("GlowStand_BrassTrim", standRoot.transform, new Vector3(0f, 0.025f, 0f), new Vector3(0.075f, 0.004f, 0.155f), mats["Brass"], true, false);

            Material trailMat = CreateAdditiveMat("Mat_Glowstick_RibbonTrail", new Color(1f, 1f, 1f, 0.85f));
            float[] zOffsets = { -0.042f, 0.042f };
            int[] initColors = { 0, 1 }; // Hachimi Orange & Mung Bean Green!
            for (int i = 0; i < 2; i++)
            {
                GameObject gs = SpawnHero("Hero_Glowstick", $"LoungeGlowstick_{i:00}", standRoot.transform,
                    standPos + new Vector3(0f, 0.026f, zOffsets[i]), Quaternion.Euler(0f, 0f, i == 0 ? 5f : -5f), Vector3.one, mats, false);
                if (gs == null) continue;

                BoxCollider col = gs.AddComponent<BoxCollider>();
                col.center = new Vector3(0f, 0.145f, 0f);
                col.size = new Vector3(0.055f, 0.295f, 0.055f);
                Rigidbody rb = gs.AddComponent<Rigidbody>();
                rb.useGravity = false;
                rb.isKinematic = true;
                VRCPickup pickup = gs.AddComponent<VRCPickup>();
                pickup.AutoHold = VRC_Pickup.AutoHoldMode.Yes;
                pickup.orientation = VRC_Pickup.PickupOrientation.Grip;
                pickup.UseText = "使用";
                gs.AddComponent<VRCObjectSync>();

                // Shimmering ribbon TrailRenderer mounted at the glowing dome tip
                GameObject tipObj = new GameObject("Glowstick_TrailTip");
                tipObj.transform.SetParent(gs.transform, false);
                tipObj.transform.localPosition = new Vector3(0f, 0.275f, 0f);
                TrailRenderer tr = tipObj.AddComponent<TrailRenderer>();
                tr.sharedMaterial = trailMat;
                tr.time = 0.42f;
                tr.startWidth = 0.032f;
                tr.endWidth = 0.003f;
                tr.minVertexDistance = 0.02f;
                tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                tr.receiveShadows = false;
                tr.emitting = false;

                Transform tubeTf = gs.transform.Find("Glowstick_LightTube");
                Renderer tubeRend = tubeTf != null ? tubeTf.GetComponent<Renderer>() : null;

                HachimiGlowstick ctrl = gs.AddUdonSharpComponent<HachimiGlowstick>();
                SerializedObject so = new SerializedObject(ctrl);
                so.FindProperty("lightTubeRenderer").objectReferenceValue = tubeRend;
                so.FindProperty("ribbonTrail").objectReferenceValue = tr;
                so.FindProperty("initialColorIndex").intValue = initColors[i];
                so.ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
            }
        }

        private static void SetupTokyoWishBellAndShootingStar(Transform parent, EnvironmentController envCtrl, Dictionary<string, Material> mats)
        {
            // Place brushed-brass temple Wish Bell centered cleanly ON West_SillBench (X=-6.78 -> zero overhang!)
            GameObject bellObj = SpawnHero("Hero_WishBell", "WindowSill_WishBell", parent,
                new Vector3(-6.78f, 0.42f, 0.22f), Quaternion.Euler(0f, -90f, 0f), Vector3.one * 1.05f, mats, false);
            if (bellObj == null) return;

            BoxCollider bellCol = bellObj.AddComponent<BoxCollider>();
            bellCol.center = new Vector3(0f, 0.11f, 0f);
            bellCol.size = new Vector3(0.16f, 0.24f, 0.16f);

            // Flat-base walnut mini tabletop sign seated 100% INSIDE West_SillBench beside the bell (ZERO overhang, ZERO floating card!)
            GameObject wbStand = CreatePbBox("WindowSill_WishBellStand", parent,
                new Vector3(-6.78f, 0.428f, -0.02f), new Vector3(0.052f, 0.016f, 0.24f), mats["Walnut"], true, false);
            GameObject wbCard = CreatePbBox("WindowSill_WishBellCard", wbStand.transform,
                new Vector3(-0.006f, 0.026f, 0f), new Vector3(0.010f, 0.048f, 0.23f), mats["DarkWood"], true, false);
            wbCard.transform.localRotation = Quaternion.Euler(0f, 0f, 14f);
            CreateEditorialText("WindowSill_WishBellLabel", wbCard.transform,
                new Vector3(0.008f, 0f, 0f), new Vector3(0f, -90f, 0f),
                "许愿铃", 0.21f, 0.040f, HexColor("#FFE6B0"), Color.clear,
                TextAnchor.MiddleCenter, 10, 15, FontStyle.Bold, 900f);

            // Distant Tokyo night-sky Shooting Star comet with warm golden TrailRenderer
            GameObject starHead = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            starHead.name = "Tokyo_ShootingStar";
            starHead.transform.SetParent(parent, false);
            starHead.transform.position = new Vector3(-36f, 14f, 18f);
            starHead.transform.localScale = Vector3.one * 0.36f;
            Object.DestroyImmediate(starHead.GetComponent<Collider>());
            starHead.GetComponent<MeshRenderer>().sharedMaterial = CreateColorMat("Mat_ShootingStar_Core", "#FFFBF0", 0f, 0.1f, "#FFD880", 4.5f);

            TrailRenderer starTrail = starHead.AddComponent<TrailRenderer>();
            starTrail.sharedMaterial = CreateAdditiveMat("Mat_ShootingStar_Trail", new Color(1.0f, 0.88f, 0.56f, 0.92f));
            starTrail.time = 0.52f;
            starTrail.startWidth = 0.34f;
            starTrail.endWidth = 0.02f;
            starTrail.startColor = new Color(1.0f, 0.94f, 0.72f, 0.95f);
            starTrail.endColor = new Color(1.0f, 0.62f, 0.22f, 0.0f);
            starTrail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            starTrail.receiveShadows = false;
            starTrail.emitting = false;

            AudioSource chimeSrc = CreateOneShotAudioSource(bellObj, "Assets/_HachimiWorld/Audio/SFX/Sfx_WishStarChime.wav", 0.85f, 14.0f);
            ParticleSystem wishFx = CreateBurstSparkleParticles(bellObj.transform, "WishBell_Sparkles", new Vector3(0f, 0.13f, 0f), HexColor("#FFE28A"), 18, 0.35f);

            Transform bellDomeTf = bellObj.transform.Find("WishBell_BellDome");
            Transform starBeadTf = bellObj.transform.Find("WishBell_StarBead");
            if (bellDomeTf != null && starBeadTf != null)
            {
                starBeadTf.SetParent(bellDomeTf, true);
            }
            TokyoShootingStarController ctrl = bellObj.AddUdonSharpComponent<TokyoShootingStarController>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("starHeadTransform").objectReferenceValue = starHead.transform;
            so.FindProperty("starTrail").objectReferenceValue = starTrail;
            so.FindProperty("bellDomeTransform").objectReferenceValue = bellDomeTf;
            so.FindProperty("wishChimeAudio").objectReferenceValue = chimeSrc;
            so.FindProperty("wishSparkleParticles").objectReferenceValue = wishFx;
            so.FindProperty("environmentController").objectReferenceValue = envCtrl;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
        }

        private static void SetupBoutiqueEntryDoor(Transform parent, Dictionary<string, Material> mats)
        {
            // Flush on Wall_South at (-5.420, 0.000, -4.925): back sits dead-flush at Z=-5.000, front sits proud of Wainscot/Baseboard, +8cm clear of WebsitePortal!
            GameObject doorObj = SpawnHero("Hero_BoutiqueEntryDoor", "Entrance_BoutiqueDoor", parent,
                new Vector3(-5.420f, 0.000f, -4.925f), Quaternion.identity, Vector3.one, mats, false);
            if (doorObj == null) return;

            if (PrefabUtility.IsPartOfPrefabInstance(doorObj))
                PrefabUtility.UnpackPrefabInstance(doorObj, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            Transform bellPivot = null;
            foreach (Transform t in doorObj.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.Contains("DoorChime_BellPivot"))
                {
                    bellPivot = t;
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                }
                else if (t != doorObj.transform)
                {
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, RoomStaticFlags);
                }
            }

            // Clickable collider centered on brass pull handle & door front so players can ring the shopkeeper bell easily
            BoxCollider chimeCol = doorObj.AddComponent<BoxCollider>();
            chimeCol.center = new Vector3(0.08f, 1.38f, 0.06f);
            chimeCol.size = new Vector3(0.76f, 1.65f, 0.16f);

            AudioSource chimeSrc = CreateOneShotAudioSource(doorObj, "Assets/_HachimiWorld/Audio/SFX/Sfx_WishStarChime.wav", 0.55f, 9.0f);

            HachimiDoorChime chime = doorObj.AddUdonSharpComponent<HachimiDoorChime>();
            SerializedObject so = new SerializedObject(chime);
            so.FindProperty("bellPivot").objectReferenceValue = bellPivot;
            so.FindProperty("chimeAudio").objectReferenceValue = chimeSrc;
            so.FindProperty("maxSwingDeg").floatValue = 26f;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(chime);
        }

        private static void SetupOpenWindowNeonSign(Transform windowParent, Transform nightAccentParent, Dictionary<string, Material> mats)
        {
            // Suspended cleanly from Ceiling_Main (Y=5.50m) inside upper-South West window bay at (-6.68, 3.88, -2.30),
            // +1.8cm proud of WestWindow_PleatedCurtains (X_max=-6.729) & centered cleanly clear of curtain edge (#189)!
            Vector3 signPos = new Vector3(-6.68f, 3.88f, -2.30f);
            Quaternion signRot = Quaternion.Euler(0f, -90f, 0f);

            // Physical dark anodized frame + dual slender brass wires stay mounted in daytime (unlit matte dark sign in Sunny Afternoon!)
            GameObject frameRoot = new GameObject("Entrance_OpenNeonSign");
            frameRoot.transform.SetParent(windowParent, false);
            frameRoot.transform.position = signPos;
            frameRoot.transform.rotation = signRot;

            Material matSignBack = CreateColorMat("Mat_OpenSign_DarkBacking", "#181513", 0.12f, 0.35f);
            CreatePbBox("OpenSign_Backing", frameRoot.transform, new Vector3(0f, 0f, 0.008f), new Vector3(0.64f, 0.30f, 0.018f), matSignBack, true, false);
            CreatePbBox("OpenSign_BrassTopTrim", frameRoot.transform, new Vector3(0f, 0.155f, 0.008f), new Vector3(0.66f, 0.012f, 0.022f), mats["Brass"], true, false);
            CreatePbBox("OpenSign_BrassBotTrim", frameRoot.transform, new Vector3(0f, -0.155f, 0.008f), new Vector3(0.66f, 0.012f, 0.022f), mats["Brass"], true, false);
            // Sprint 19 S19.2: Bespoke warm walnut backplate + slim brushed-brass inner border on rear (+Z -> Window Mirror reflection!)
            CreatePbBox("OpenSign_RearWalnutPlate", frameRoot.transform, new Vector3(0f, 0f, 0.0165f), new Vector3(0.61f, 0.275f, 0.003f), mats["Walnut"], true, false);
            CreatePbBox("OpenSign_RearBrassTop", frameRoot.transform, new Vector3(0f, 0.118f, 0.0182f), new Vector3(0.56f, 0.009f, 0.002f), mats["Brass"], true, false);
            CreatePbBox("OpenSign_RearBrassBot", frameRoot.transform, new Vector3(0f, -0.118f, 0.0182f), new Vector3(0.56f, 0.009f, 0.002f), mats["Brass"], true, false);
            CreatePbBox("OpenSign_RearBrassLeft", frameRoot.transform, new Vector3(-0.276f, 0f, 0.0182f), new Vector3(0.009f, 0.245f, 0.002f), mats["Brass"], true, false);
            CreatePbBox("OpenSign_RearBrassRight", frameRoot.transform, new Vector3(0.276f, 0f, 0.0182f), new Vector3(0.009f, 0.245f, 0.002f), mats["Brass"], true, false);
            CreatePbBox("OpenSign_RearBrassBar", frameRoot.transform, new Vector3(0f, 0f, 0.0182f), new Vector3(0.22f, 0.012f, 0.002f), mats["Brass"], true, false);

            // Dual slender brushed-brass suspension wires rising cleanly from Y=4.04m into Ceiling_Main (Y=5.50m) with ceiling anchors!
            for (int wi = 0; wi < 2; wi++)
            {
                float wx = wi == 0 ? -0.25f : 0.25f;
                CreatePbBox($"OpenSign_Wire_{wi}", frameRoot.transform, new Vector3(wx, 0.890f, 0.008f), new Vector3(0.006f, 1.46f, 0.006f), mats["Brass"], true, false);
                CreatePbBox($"OpenSign_CeilingAnchor_{wi}", frameRoot.transform, new Vector3(wx, 1.612f, 0.008f), new Vector3(0.026f, 0.016f, 0.026f), mats["Brass"], true, false);
            }

            // Unlit daytime muted silhouette text behind neon (visible softly when neon is OFF in Sunny Afternoon!)
            Text offMain = CreateEditorialText("OpenSign_DaytimeMain", frameRoot.transform,
                new Vector3(0f, 0.032f, -0.004f), Vector3.zero,
                "OPEN · 营业中", 0.58f, 0.12f, HexColor("#5B4535"), Color.clear,
                TextAnchor.MiddleCenter, 18, 34, FontStyle.Bold, 520f);
            if (offMain != null) offMain.horizontalOverflow = HorizontalWrapMode.Overflow;
            Text offSub = CreateEditorialText("OpenSign_DaytimeSub", frameRoot.transform,
                new Vector3(0f, -0.072f, -0.004f), Vector3.zero,
                "HACHIMI RECORDS", 0.54f, 0.06f, HexColor("#4A3F36"), Color.clear,
                TextAnchor.MiddleCenter, 10, 16, FontStyle.Normal, 520f);
            if (offSub != null) offSub.horizontalOverflow = HorizontalWrapMode.Overflow;

            // Glowing Vintage Neon Tube Border + Bright Luminous Sign Text parented to nightAccentGroup (turns cleanly OFF in Sunny Afternoon!)
            GameObject glowRoot = new GameObject("Entrance_OpenNeonSign_Glow");
            glowRoot.transform.SetParent(nightAccentParent, false);
            glowRoot.transform.position = signPos;
            glowRoot.transform.rotation = signRot;

            // 4 crisp neon tube border rails proud of backing (-0.007m) — 0 Z-fighting!
            CreatePbBox("OpenNeon_TubeTop", glowRoot.transform, new Vector3(0f, 0.128f, -0.007f), new Vector3(0.59f, 0.012f, 0.010f), mats["NeonOpenOrange"], false, false);
            CreatePbBox("OpenNeon_TubeBot", glowRoot.transform, new Vector3(0f, -0.128f, -0.007f), new Vector3(0.59f, 0.012f, 0.010f), mats["NeonOpenOrange"], false, false);
            CreatePbBox("OpenNeon_TubeLeft", glowRoot.transform, new Vector3(-0.295f, 0f, -0.007f), new Vector3(0.012f, 0.268f, 0.010f), mats["NeonOpenOrange"], false, false);
            CreatePbBox("OpenNeon_TubeRight", glowRoot.transform, new Vector3(0.295f, 0f, -0.007f), new Vector3(0.012f, 0.268f, 0.010f), mats["NeonOpenOrange"], false, false);

            Text neonMain = CreateEditorialText("OpenNeon_MainText", glowRoot.transform,
                new Vector3(0f, 0.032f, -0.012f), Vector3.zero,
                "OPEN · 营业中", 0.58f, 0.12f, HexColor("#FFB260"), Color.clear,
                TextAnchor.MiddleCenter, 18, 34, FontStyle.Bold, 520f);
            if (neonMain != null) neonMain.horizontalOverflow = HorizontalWrapMode.Overflow;
            Text neonSub = CreateEditorialText("OpenNeon_SubText", glowRoot.transform,
                new Vector3(0f, -0.072f, -0.012f), Vector3.zero,
                "HACHIMI RECORDS", 0.54f, 0.06f, HexColor("#FFE8C2"), Color.clear,
                TextAnchor.MiddleCenter, 10, 16, FontStyle.Bold, 520f);
            if (neonSub != null) neonSub.horizontalOverflow = HorizontalWrapMode.Overflow;
        }

        private static void SetupWindowSillMetronome(Transform parent, Dictionary<string, Material> mats)
        {
            // Seated dead-flush (0 deg flat base) on West_SillBench at (-6.76, 0.420, -1.68), >=1.15m clear of books & window plant!
            // Blender -Y front -> Unity +Z, so Euler(0, 78, 0) aims front BPM scale face East-North-East toward Lounge seating!
            GameObject metObj = SpawnHero("Hero_BrassMetronome", "WindowSill_BrassMetronome", parent,
                new Vector3(-6.76f, 0.420f, -1.68f), Quaternion.Euler(0f, 78f, 0f), Vector3.one, mats, false);
            if (metObj == null) return;

            if (PrefabUtility.IsPartOfPrefabInstance(metObj))
                PrefabUtility.UnpackPrefabInstance(metObj, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            Transform pendPivot = null;
            foreach (Transform t in metObj.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.Contains("Metronome_PendulumPivot"))
                {
                    pendPivot = t;
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                }
                else if (t != metObj.transform)
                {
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, RoomStaticFlags);
                }
            }

            BoxCollider col = metObj.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.115f, 0f);
            col.size = new Vector3(0.14f, 0.24f, 0.14f);

            AudioSource tickSrc = CreateOneShotAudioSource(metObj, "Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav", 0.35f, 4.5f);

            HachimiMetronome met = metObj.AddUdonSharpComponent<HachimiMetronome>();
            SerializedObject so = new SerializedObject(met);
            so.FindProperty("pendulumPivot").objectReferenceValue = pendPivot;
            so.FindProperty("tickAudio").objectReferenceValue = tickSrc;
            so.FindProperty("maxAngleDeg").floatValue = 28f;
            so.FindProperty("autoStopSeconds").floatValue = 120f;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(met);
        }

        private static void SetupCityTrafficTrails(Transform cityLightsParent)
        {
            if (cityLightsParent == null) return;
            GameObject root = new GameObject("City_TrafficTrails");
            root.transform.SetParent(cityLightsParent, false);

            Material matAmber = CreateCustomShaderMat("Mat_City_TrafficAmber", "HachimiWorld/CityTrafficTrails");
            matAmber.SetColor("_Color", HexColor("#FFD27A"));
            matAmber.SetFloat("_Speed", 0.068f);
            matAmber.SetFloat("_Density", 18.0f);
            matAmber.SetFloat("_Intensity", 1.42f);
            matAmber.SetFloat("_Seed", 1.37f);
            EditorUtility.SetDirty(matAmber);

            Material matRuby = CreateCustomShaderMat("Mat_City_TrafficRuby", "HachimiWorld/CityTrafficTrails");
            matRuby.SetColor("_Color", HexColor("#FF4026"));
            matRuby.SetFloat("_Speed", -0.054f);
            matRuby.SetFloat("_Density", 17.0f);
            matRuby.SetFloat("_Intensity", 1.34f);
            matRuby.SetFloat("_Seed", 7.83f);
            EditorUtility.SetDirty(matRuby);

            // #197+#198 Polish: Distant street-canyon expressways far below penthouse balustrade (visible softly through tempered glass railing!)
            CreateTrafficRibbon("City_TrafficLane_Northbound", root.transform,
                new Vector3(-16.80f, -2.10f, 0.0f), new Vector3(58.0f, 0.24f, 1.0f), matAmber);
            CreateTrafficRibbon("City_TrafficLane_Southbound", root.transform,
                new Vector3(-17.30f, -2.32f, 0.0f), new Vector3(58.0f, 0.24f, 1.0f), matRuby);
        }

        private static void CreateTrafficRibbon(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = name;
            q.transform.SetParent(parent, false);
            q.transform.position = pos;
            q.transform.rotation = Quaternion.Euler(0f, -90f, 0f);
            q.transform.localScale = scale;
            Object.DestroyImmediate(q.GetComponent<Collider>());
            GameObjectUtility.SetStaticEditorFlags(q, 0);
            MeshRenderer mr = q.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private static MeshRenderer SetupLoftSkylightCoffer(Transform loftParent, Dictionary<string, Material> mats)
        {
            // Centered cleanly in ceiling bay between CeilingBeam_03 (X_max=2.72) & Loft_AngelHaloChandelier (X_min=4.011)!
            GameObject root = new GameObject("Loft_SkylightCoffer");
            root.transform.SetParent(loftParent, false);
            root.transform.position = new Vector3(3.36f, 5.475f, -2.98f);

            float outerW = 1.18f;
            float outerL = 2.12f;
            float frameThick = 0.075f;
            float frameH = 0.050f;
            float innerW = outerW - frameThick * 2f; // 1.03m
            float innerL = outerL - frameThick * 2f; // 1.97m

            // 4 mitered dark-walnut perimeter coffer beams (flush into Ceiling_Main Y=5.50, hollow center!)
            CreatePbBox("Skylight_Frame_W", root.transform, new Vector3(-(outerW - frameThick) * 0.5f, 0f, 0f), new Vector3(frameThick, frameH, outerL), mats["DarkWood"], true, false);
            CreatePbBox("Skylight_Frame_E", root.transform, new Vector3((outerW - frameThick) * 0.5f, 0f, 0f), new Vector3(frameThick, frameH, outerL), mats["DarkWood"], true, false);
            CreatePbBox("Skylight_Frame_N", root.transform, new Vector3(0f, 0f, (outerL - frameThick) * 0.5f), new Vector3(innerW, frameH, frameThick), mats["DarkWood"], true, false);
            CreatePbBox("Skylight_Frame_S", root.transform, new Vector3(0f, 0f, -(outerL - frameThick) * 0.5f), new Vector3(innerW, frameH, frameThick), mats["DarkWood"], true, false);

            // Inner brushed-brass skylight reveal bead
            CreatePbBox("Skylight_Brass_W", root.transform, new Vector3(-innerW * 0.5f + 0.006f, -0.020f, 0f), new Vector3(0.012f, 0.010f, innerL), mats["Brass"], true, false);
            CreatePbBox("Skylight_Brass_E", root.transform, new Vector3(innerW * 0.5f - 0.006f, -0.020f, 0f), new Vector3(0.012f, 0.010f, innerL), mats["Brass"], true, false);
            CreatePbBox("Skylight_Brass_N", root.transform, new Vector3(0f, -0.020f, innerL * 0.5f - 0.006f), new Vector3(innerW - 0.024f, 0.010f, 0.012f), mats["Brass"], true, false);
            CreatePbBox("Skylight_Brass_S", root.transform, new Vector3(0f, -0.020f, -innerL * 0.5f + 0.006f), new Vector3(innerW - 0.024f, 0.010f, 0.012f), mats["Brass"], true, false);

            // 2x3 architectural matte-black steel skylight mullions cleanly proud below glass pane (zero Z-fighting!)
            CreatePbBox("Skylight_Mullion_CenterZ", root.transform, new Vector3(0f, -0.008f, 0f), new Vector3(0.024f, 0.020f, innerL), mats["Steel"], true, false);
            CreatePbBox("Skylight_Mullion_Cross1", root.transform, new Vector3(0f, -0.012f, -innerL / 6f), new Vector3(innerW, 0.014f, 0.022f), mats["Steel"], true, false);
            CreatePbBox("Skylight_Mullion_Cross2", root.transform, new Vector3(0f, -0.012f, innerL / 6f), new Vector3(innerW, 0.014f, 0.022f), mats["Steel"], true, false);

            // Dynamic MPB-driven starry midnight skylight glass pane (StaticEditorFlags = 0, facing straight DOWN -Y!)
            Material matSky = CreateColorMat("Mat_Loft_SkylightGlass", "#141D34", 0.05f, 0.85f, "#1E2B4E", 1.0f);
            Texture2D starSkyTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/VFX/Tex_Skylight_MidnightStars.png");
            if (starSkyTex != null)
            {
                matSky.SetTexture("_MainTex", starSkyTex);
                matSky.SetTexture("_EmissionMap", starSkyTex);
                EditorUtility.SetDirty(matSky);
            }
            GameObject pane = GameObject.CreatePrimitive(PrimitiveType.Quad);
            pane.name = "Loft_SkylightPane";
            pane.transform.SetParent(root.transform, false);
            pane.transform.localPosition = new Vector3(0f, 0.008f, 0f);
            pane.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            pane.transform.localScale = new Vector3(innerW, innerL, 1f);
            Object.DestroyImmediate(pane.GetComponent<Collider>());
            GameObjectUtility.SetStaticEditorFlags(pane, 0);
            MeshRenderer mr = pane.GetComponent<MeshRenderer>();
            mr.sharedMaterial = matSky;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return mr;
        }

        private static HachimiGuestCounter SetupGuestCounterPlaque(Transform parent, EnvironmentController envCtrl, Dictionary<string, Material> mats)
        {
            // Flush on Wall_South at (-2.78, 1.66, -4.955): +15cm East of WebsitePortal, +23cm West of WallMolding_South_PosterBay, +14cm above Wainscot!
            GameObject root = new GameObject("Entrance_GuestCounterPlaque");
            root.transform.SetParent(parent, false);
            root.transform.position = new Vector3(-2.78f, 1.66f, -4.955f);
            root.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

            Material matOled = CreateColorMat("Mat_GuestCounter_Oled", "#141210", 0.06f, 0.28f);
            CreatePbBox("GuestCounter_WalnutFrame", root.transform, new Vector3(0f, 0f, 0.018f), new Vector3(0.78f, 0.94f, 0.036f), mats["DarkWood"], true, false);
            CreatePbBox("GuestCounter_BrassRim", root.transform, new Vector3(0f, 0f, -0.003f), new Vector3(0.72f, 0.88f, 0.006f), mats["Brass"], true, false);
            CreatePbBox("GuestCounter_OledBack", root.transform, new Vector3(0f, 0f, -0.009f), new Vector3(0.68f, 0.84f, 0.006f), matOled, true, false);
            CreatePbBox("GuestCounter_BrassRuleTop", root.transform, new Vector3(0f, 0.258f, -0.014f), new Vector3(0.58f, 0.004f, 0.003f), mats["Brass"], true, false);
            CreatePbBox("GuestCounter_BrassRuleBot", root.transform, new Vector3(0f, -0.324f, -0.014f), new Vector3(0.58f, 0.004f, 0.003f), mats["Brass"], true, false);

            Text eyebrow = CreateEditorialText("GuestCounter_Eyebrow", root.transform,
                new Vector3(0f, 0.362f, -0.016f), Vector3.zero,
                "GUEST LOG  ·  来客记录", 0.62f, 0.055f, HexColor("#D9B26F"), Color.clear,
                TextAnchor.MiddleCenter, 12, 16, FontStyle.Bold, 540f);
            if (eyebrow != null) eyebrow.horizontalOverflow = HorizontalWrapMode.Overflow;

            Text countTxt = CreateEditorialText("GuestCounter_CountText", root.transform,
                new Vector3(0f, 0.302f, -0.016f), Vector3.zero,
                "当前在线 1 人  ·  深夜小酒馆", 0.62f, 0.065f, HexColor("#FAF5EC"), Color.clear,
                TextAnchor.MiddleCenter, 13, 18, FontStyle.Bold, 540f);
            if (countTxt != null) countTxt.horizontalOverflow = HorizontalWrapMode.Overflow;

            Text logBodyTxt = CreateEditorialText("GuestCounter_LogBody", root.transform,
                new Vector3(0f, -0.032f, -0.016f), Vector3.zero,
                "<color=#7E756B>暂无进出记录……</color>", 0.58f, 0.55f, HexColor("#F6F0E6"), Color.clear,
                TextAnchor.UpperLeft, 13, 14, FontStyle.Normal, 540f);
            if (logBodyTxt != null)
            {
                logBodyTxt.supportRichText = true;
                logBodyTxt.resizeTextForBestFit = false;
                logBodyTxt.fontSize = 14;
                logBodyTxt.lineSpacing = 1.24f;
                logBodyTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
                logBodyTxt.verticalOverflow = VerticalWrapMode.Truncate;
            }

            Text footerTxt = CreateEditorialText("GuestCounter_FooterStats", root.transform,
                new Vector3(0f, -0.368f, -0.016f), Vector3.zero,
                "本场累计到访 1 人次  ·  保留最近 10 条", 0.62f, 0.055f, HexColor("#8C8275"), Color.clear,
                TextAnchor.MiddleCenter, 11, 13, FontStyle.Normal, 540f);
            if (footerTxt != null) footerTxt.horizontalOverflow = HorizontalWrapMode.Overflow;

            HachimiGuestCounter counter = root.AddUdonSharpComponent<HachimiGuestCounter>();
            SerializedObject so = new SerializedObject(counter);
            so.FindProperty("countText").objectReferenceValue = countTxt;
            so.FindProperty("moodBadgeText").objectReferenceValue = null;
            so.FindProperty("logBodyText").objectReferenceValue = logBodyTxt;
            so.FindProperty("footerStatsText").objectReferenceValue = footerTxt;
            so.FindProperty("environmentController").objectReferenceValue = envCtrl;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(counter);
            return counter;
        }

        private static void SetupLoftPolaroidMemories(Transform loftParent, Dictionary<string, Material> mats)
        {
            // Flush on empty 2F Loft South-West plaster wall at (3.38, 4.52, -4.955): +33cm above Panel_LoftMirrorSwitch & +24cm West of WallMolding_Loft_SouthBay!
            GameObject root = new GameObject("Loft_PolaroidMemories");
            root.transform.SetParent(loftParent, false);
            root.transform.position = new Vector3(3.38f, 4.52f, -4.955f);
            root.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

            Material matPolaroidPaper = CreateColorMat("Mat_Polaroid_CreamPaper", "#F4EFE6", 0.0f, 0.22f);
            CreatePbBox("Polaroid_WalnutFrame", root.transform, new Vector3(0f, 0f, 0.018f), new Vector3(0.88f, 0.68f, 0.036f), mats["DarkWood"], true, false);
            CreatePbBox("Polaroid_BrassFillet", root.transform, new Vector3(0f, 0f, -0.002f), new Vector3(0.82f, 0.62f, 0.008f), mats["Brass"], true, false);
            CreatePbBox("Polaroid_LinenBoard", root.transform, new Vector3(0f, 0f, -0.008f), new Vector3(0.78f, 0.58f, 0.006f), mats["CurtainLinen"], true, false);

            // Subtle header label at top of gallery board
            Text hdr = CreateEditorialText("Polaroid_BoardTitle", root.transform,
                new Vector3(0f, 0.252f, -0.014f), Vector3.zero,
                "VINYL MEMORIES · 基米时光墙", 0.72f, 0.052f, HexColor("#2A221B"), Color.clear,
                TextAnchor.MiddleCenter, 10, 14, FontStyle.Bold, 540f);
            if (hdr != null) hdr.horizontalOverflow = HorizontalWrapMode.Overflow;

            // 6 curated playfully tilted Polaroid snapshots reusing existing high-res poster & chalkboard materials (0 texture bloat!)
            Material[] snapMats =
            {
                mats["PosterLounge"], mats["PosterMidnight"], mats["PosterRainy"],
                mats["PosterLoft"],   mats["Poster404"],      mats["ChalkboardWelcome"]
            };
            Vector2[] offsets =
            {
                new Vector2(-0.24f,  0.095f), new Vector2( 0.00f,  0.100f), new Vector2( 0.24f,  0.092f),
                new Vector2(-0.24f, -0.145f), new Vector2( 0.00f, -0.140f), new Vector2( 0.24f, -0.148f)
            };
            float[] tilts = { -6.5f, 3.8f, -4.2f, 5.2f, -3.5f, 4.8f };

            for (int i = 0; i < 6; i++)
            {
                GameObject card = new GameObject($"Polaroid_Snap_{i:00}");
                card.transform.SetParent(root.transform, false);
                card.transform.localPosition = new Vector3(offsets[i].x, offsets[i].y, -0.015f - (i % 2) * 0.002f);
                card.transform.localRotation = Quaternion.Euler(0f, 0f, tilts[i]);

                // Classic cream-white Polaroid frame (extra chin at bottom!)
                CreatePbBox($"Polaroid_Card_{i:00}", card.transform, Vector3.zero, new Vector3(0.185f, 0.215f, 0.004f), matPolaroidPaper, true, false);

                // Photo image quad cleanly proud (-0.0035m) of Polaroid card (0 Z-fighting!)
                GameObject photo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                photo.name = $"Polaroid_Photo_{i:00}";
                photo.transform.SetParent(card.transform, false);
                photo.transform.localPosition = new Vector3(0f, 0.016f, -0.0035f);
                photo.transform.localScale = new Vector3(0.156f, 0.156f, 1f);
                Object.DestroyImmediate(photo.GetComponent<Collider>());
                GameObjectUtility.SetStaticEditorFlags(photo, RoomStaticFlags);
                MeshRenderer pmr = photo.GetComponent<MeshRenderer>();
                pmr.sharedMaterial = snapMats[i];
                pmr.shadowCastingMode = ShadowCastingMode.Off;

                // Tiny 3D brushed-brass pushpin centered at top edge of Polaroid
                GameObject pin = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                pin.name = $"Polaroid_Pin_{i:00}";
                pin.transform.SetParent(card.transform, false);
                pin.transform.localPosition = new Vector3(0f, 0.095f, -0.006f);
                pin.transform.localScale = new Vector3(0.014f, 0.014f, 0.010f);
                Object.DestroyImmediate(pin.GetComponent<Collider>());
                GameObjectUtility.SetStaticEditorFlags(pin, RoomStaticFlags);
                pin.GetComponent<MeshRenderer>().sharedMaterial = mats["Brass"];
            }
        }

        private static void SetupCredenzaVinylMenuBook(Transform parent, Dictionary<string, Material> mats)
        {
            // Open Leather-Bound Vinyl Catalog Menu Book seated dead-flush (minY=0) on SouthWall_Credenza (Y=0.625m)!
            GameObject book = SpawnHero("Hero_VinylMenuBook", "Credenza_VinylMenuBook", parent,
                new Vector3(-0.575f, 0.625f, -4.555f), Quaternion.Euler(0f, 6f, 0f), Vector3.one, mats, true);
            if (book == null) return;

            // Crisp printed page typography cleanly +3mm proud of curved ivory pages (Euler(90, 180, 0) reads right-side-up from Lounge!)
            Text leftPage = CreateEditorialText("VinylMenu_LeftPageText", book.transform,
                new Vector3(-0.060f, 0.0285f, 0f), new Vector3(90f, 180f, 0f),
                "HACHIMI\nVINYL MENU\n\n· 深夜爵士\n· City Pop\n· 雨夜 Lo-Fi", 0.096f, 0.145f, HexColor("#2A2118"), Color.clear,
                TextAnchor.MiddleCenter, 8, 12, FontStyle.Bold, 1100f, 1.25f);
            if (leftPage != null) leftPage.horizontalOverflow = HorizontalWrapMode.Overflow;

            Text rightPage = CreateEditorialText("VinylMenu_RightPageText", book.transform,
                new Vector3(0.060f, 0.0285f, 0f), new Vector3(90f, 180f, 0f),
                "馆藏精选目录\n\nNO.01 本周热榜\nNO.02 实时推荐\nNO.03 最新发布\n33⅓ RPM · HI-FI", 0.096f, 0.145f, HexColor("#3A2B1D"), Color.clear,
                TextAnchor.MiddleCenter, 8, 12, FontStyle.Normal, 1100f, 1.25f);
            if (rightPage != null) rightPage.horizontalOverflow = HorizontalWrapMode.Overflow;
        }

        private static void SetupSprint12MicroCraft(Transform decorParent, Transform archParent, Dictionary<string, Material> mats)
        {
            // S12.1: Fellow-Stagg-style Matte-Black & Walnut Gooseneck Pour-Over Kettle dead-flush on Bistro_RoundTable (Y=0.685m), spout aimed at V60!
            SpawnHero("Hero_GooseneckKettle", "Bistro_GooseneckKettle", decorParent,
                new Vector3(-0.335f, 0.685f, -2.045f), Quaternion.Euler(0f, -28f, 0f), Vector3.one * 0.86f, mats, true);

            // S12.2: Woven Charcoal Coir & Walnut "WELCOME · 基米唱片行" Entrance Doormat dead-flush on Floor_Terrazzo_Entrance (top Y=0.004m)!
            GameObject doormat = new GameObject("Entrance_WelcomeDoormat");
            doormat.transform.SetParent(archParent, false);
            doormat.transform.position = new Vector3(-5.420f, 0.009f, -4.460f);
            CreatePbBox("Doormat_WalnutBorder", doormat.transform, Vector3.zero, new Vector3(0.86f, 0.010f, 0.50f), mats["DarkWood"], true, false);
            CreatePbBox("Doormat_BrassPiping", doormat.transform, new Vector3(0f, 0.001f, 0f), new Vector3(0.80f, 0.010f, 0.44f), mats["Brass"], true, false);
            CreatePbBox("Doormat_WovenCoir", doormat.transform, new Vector3(0f, 0.002f, 0f), new Vector3(0.77f, 0.010f, 0.41f), mats["Felt"], true, false);
            Text matTxt = CreateEditorialText("Doormat_WelcomeText", doormat.transform,
                new Vector3(0f, 0.0095f, 0f), new Vector3(90f, 180f, 0f),
                "WELCOME · 基米唱片行", 0.72f, 0.18f, HexColor("#EFE4CC"), Color.clear,
                TextAnchor.MiddleCenter, 16, 28, FontStyle.Bold, 560f);
            if (matTxt != null) matTxt.horizontalOverflow = HorizontalWrapMode.Overflow;

            // S12.3A: Brushed-Brass & Walnut Staircase Wayfinding Micro-Plaque flush on West face of Loft_SteelColumn!
            GameObject stairSign = new GameObject("Sign_Wayfinding_LoftStairs");
            stairSign.transform.SetParent(decorParent, false);
            stairSign.transform.position = new Vector3(1.640f, 1.620f, -1.240f);
            stairSign.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            CreatePbBox("StairWay_WalnutBack", stairSign.transform, new Vector3(0f, 0f, 0.006f), new Vector3(0.32f, 0.10f, 0.014f), mats["DarkWood"], true, false);
            CreatePbBox("StairWay_BrassRim", stairSign.transform, new Vector3(0f, 0f, -0.002f), new Vector3(0.295f, 0.078f, 0.005f), mats["Brass"], true, false);
            CreatePbBox("StairWay_OledFace", stairSign.transform, new Vector3(0f, 0f, -0.006f), new Vector3(0.28f, 0.064f, 0.004f), mats["Steel"], true, false);
            Text stairTxt = CreateEditorialText("StairWay_Label", stairSign.transform,
                new Vector3(0f, 0f, -0.010f), Vector3.zero,
                "↑ 2F · 星空阁楼", 0.27f, 0.056f, HexColor("#FFE6B2"), Color.clear,
                TextAnchor.MiddleCenter, 12, 18, FontStyle.Bold, 700f);
            if (stairTxt != null) stairTxt.horizontalOverflow = HorizontalWrapMode.Overflow;

            // S12.3B: Brushed-Brass & Walnut Hi-Fi Bar Header Micro-Plaque flush on Wall_North (+25cm above WallMolding_North_LedgeBay)!
            GameObject barSign = new GameObject("Sign_Wayfinding_HiFiBar");
            barSign.transform.SetParent(decorParent, false);
            barSign.transform.position = new Vector3(4.350f, 3.920f, 4.975f);
            barSign.transform.rotation = Quaternion.identity;
            CreatePbBox("BarWay_WalnutBack", barSign.transform, new Vector3(0f, 0f, 0.012f), new Vector3(1.18f, 0.17f, 0.024f), mats["DarkWood"], true, false);
            CreatePbBox("BarWay_BrassRim", barSign.transform, new Vector3(0f, 0f, -0.002f), new Vector3(1.13f, 0.13f, 0.006f), mats["Brass"], true, false);
            CreatePbBox("BarWay_OledFace", barSign.transform, new Vector3(0f, 0f, -0.007f), new Vector3(1.09f, 0.105f, 0.004f), mats["Steel"], true, false);
            Text barTxt = CreateEditorialText("BarWay_Label", barSign.transform,
                new Vector3(0f, 0f, -0.012f), Vector3.zero,
                "HI-FI VINYL BAR  ·  黑胶酒吧", 1.04f, 0.092f, HexColor("#FFE4AC"), Color.clear,
                TextAnchor.MiddleCenter, 16, 26, FontStyle.Bold, 520f);
            if (barTxt != null) barTxt.horizontalOverflow = HorizontalWrapMode.Overflow;

            // S12.4: Iconic 7x7 Audiophile QRD Wooden Acoustic Skyline Diffuser flush on empty Wall_East bay behind HiFiSpeaker_BarSouth!
            SpawnHero("Hero_QrdDiffuser", "EastWall_QrdDiffuser", decorParent,
                new Vector3(6.956f, 1.920f, -0.350f), Quaternion.Euler(0f, -90f, 0f), Vector3.one, mats, true);
        }

        private static void SetupTabletopHearth(Transform parent, Dictionary<string, Material> mats)
        {
            // Seated dead-flush (0° flat base) on wide-open North-West span of West_SillBench at (-6.76, 0.420, 1.60),
            // +44.5cm clear of WindowSill_BrassCandles & +46.5cm clear of WindowSill_Succulent!
            GameObject hearthObj = SpawnHero("Hero_TabletopHearth", "WindowSill_TabletopHearth", parent,
                new Vector3(-6.76f, 0.420f, 1.60f), Quaternion.identity, Vector3.one, mats, false);
            if (hearthObj == null) return;

            if (PrefabUtility.IsPartOfPrefabInstance(hearthObj))
                PrefabUtility.UnpackPrefabInstance(hearthObj, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            Transform flameTf = null;
            Renderer flameRend = null;
            foreach (Transform t in hearthObj.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.Contains("Hearth_FlameCore"))
                {
                    flameTf = t;
                    flameRend = t.GetComponent<Renderer>();
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                }
                else if (t != hearthObj.transform)
                {
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, RoomStaticFlags);
                }
            }

            // Delicate rising warm micro-embers (maxParticles=8, allowRoll=false, 0 realtime lights!)
            GameObject emberGo = new GameObject("Hearth_Embers");
            emberGo.transform.SetParent(hearthObj.transform, false);
            emberGo.transform.localPosition = new Vector3(0f, 0.115f, 0f);
            ParticleSystem emberPs = emberGo.AddComponent<ParticleSystem>();
            var emMain = emberPs.main;
            emMain.loop = true;
            emMain.playOnAwake = true;
            emMain.prewarm = true;
            emMain.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 1.8f);
            emMain.startSpeed = new ParticleSystem.MinMaxCurve(0.06f, 0.14f);
            emMain.startSize = new ParticleSystem.MinMaxCurve(0.008f, 0.015f);
            emMain.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.72f, 0.28f, 0.85f), new Color(1.0f, 0.46f, 0.12f, 0.65f));
            emMain.maxParticles = 8;
            emMain.simulationSpace = ParticleSystemSimulationSpace.World;
            var emEmit = emberPs.emission;
            emEmit.rateOverTime = 3.2f;
            var emShape = emberPs.shape;
            emShape.shapeType = ParticleSystemShapeType.Cone;
            emShape.angle = 12f;
            emShape.radius = 0.018f;
            emShape.rotation = new Vector3(-90f, 0f, 0f);
            var emNoise = emberPs.noise;
            emNoise.enabled = true;
            emNoise.separateAxes = true;
            emNoise.strengthX = 0.04f;
            emNoise.strengthY = 0f;
            emNoise.strengthZ = 0.04f;
            emNoise.frequency = 1.4f;
            var emCol = emberPs.colorOverLifetime;
            emCol.enabled = true;
            Gradient eg = new Gradient();
            eg.SetKeys(
                new[] { new GradientColorKey(new Color(1.0f, 0.85f, 0.45f), 0f), new GradientColorKey(new Color(1.0f, 0.42f, 0.10f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 0.2f), new GradientAlphaKey(0f, 1f) });
            emCol.color = eg;
            ParticleSystemRenderer emPsr = emberGo.GetComponent<ParticleSystemRenderer>();
            emPsr.renderMode = ParticleSystemRenderMode.Billboard;
            emPsr.allowRoll = false;
            emPsr.sharedMaterial = mats["DustMote"];
            emPsr.shadowCastingMode = ShadowCastingMode.Off;
            emPsr.receiveShadows = false;

            BoxCollider col = hearthObj.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.115f, 0f);
            col.size = new Vector3(0.16f, 0.23f, 0.16f);

            AudioSource toggleSrc = CreateOneShotAudioSource(hearthObj, "Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav", 0.45f, 6.0f);

            HachimiTabletopHearth hearthCtrl = hearthObj.AddUdonSharpComponent<HachimiTabletopHearth>();
            SerializedObject so = new SerializedObject(hearthCtrl);
            so.FindProperty("flameCoreTransform").objectReferenceValue = flameTf;
            so.FindProperty("flameCoreRenderer").objectReferenceValue = flameRend;
            so.FindProperty("emberParticles").objectReferenceValue = emberPs;
            so.FindProperty("toggleAudio").objectReferenceValue = toggleSrc;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(hearthCtrl);
        }

        private static void SetupBeamJoineryBrackets(Transform archParent, Dictionary<string, Material> mats)
        {
            // Sprint 14 S14.1: 10 architectural matte-steel & brushed-brass U-stirrup beam end-cap joinery brackets
            // Hugging lower 2/3 of CeilingBeam_00..04 (Y=5.14..5.50) at (bx, 5.255, +-4.910):
            // Top Y = 5.379m -> 7.0cm cleanly below CoveLight_North (Y_min = 5.449m), 0 realtime lights, 0 Z-fighting!
            for (int b = 0; b < 5; b++)
            {
                float bx = -5.2f + b * 2.6f;
                for (int side = 0; side < 2; side++)
                {
                    bool isNorth = (side == 0);
                    float bz = isNorth ? 4.910f : -4.910f;
                    string tag = isNorth ? "N" : "S";
                    float innerDir = isNorth ? -1f : 1f;

                    GameObject bracket = new GameObject($"BeamBracket_{tag}_{b:00}");
                    bracket.transform.SetParent(archParent, false);
                    bracket.transform.position = new Vector3(bx, 5.255f, bz);

                    // U-stirrup matte-steel sleeve hugging beam sides + bottom (0.268 x 0.248 x 0.140m -> Y [5.131, 5.379])
                    CreatePbBox("Bracket_SteelCollar", bracket.transform, Vector3.zero,
                        new Vector3(0.268f, 0.248f, 0.140f), mats["Steel"], true, false);
                    // Brushed-brass architectural bottom flange / reveal lip (Y [5.127, 5.145])
                    CreatePbBox("Bracket_BrassLip", bracket.transform, new Vector3(0f, -0.119f, 0f),
                        new Vector3(0.276f, 0.018f, 0.150f), mats["Brass"], true, false);
                    // Twin brushed-brass structural side hex bolts (East & West cheeks)
                    CreatePbBox("Bracket_Bolt_W", bracket.transform, new Vector3(-0.138f, -0.026f, innerDir * 0.024f),
                        new Vector3(0.016f, 0.024f, 0.024f), mats["Brass"], true, false);
                    CreatePbBox("Bracket_Bolt_E", bracket.transform, new Vector3(0.138f, -0.026f, innerDir * 0.024f),
                        new Vector3(0.016f, 0.024f, 0.024f), mats["Brass"], true, false);
                }
            }
        }

        private static void SetupPlatinumRecordAward(Transform decorParent, Dictionary<string, Material> mats)
        {
            // Sprint 14 S14.2: Framed Collector "PLATINUM · 基米天堂 100万播放纪念" 12" Vinyl Award Plaque
            // Mounted flush on 100%-empty Wall_East museum bay at (6.972, 3.320, -0.350), facing -X into Main Hall!
            // Symmetrically stacked +58cm directly above EastWall_QrdDiffuser (Y_max=2.38, Z=-0.350),
            // +55cm North of Loft_RailTop, +51cm South of BackBar -> ZERO collisions!
            GameObject award = SpawnHero("Hero_PlatinumRecordFrame", "EastWall_PlatinumRecordAward", decorParent,
                new Vector3(6.972f, 3.320f, -0.350f), Quaternion.Euler(0f, -90f, 0f), Vector3.one, mats, true);
            if (award == null) return;

            // Engraved brushed-brass lower presentation plaque typography (local +Z faces -X into room; Canvas rotated 180° Y)
            Text line1 = CreateEditorialText("PlatinumAward_TitleText", award.transform,
                new Vector3(0f, -0.178f, 0.019f), new Vector3(0f, 180f, 0f),
                "PLATINUM  ·  基米天堂", 0.365f, 0.038f, HexColor("#F7D884"), Color.clear,
                TextAnchor.MiddleCenter, 16, 23, FontStyle.Bold, 660f);
            if (line1 != null) line1.horizontalOverflow = HorizontalWrapMode.Overflow;

            Text line2 = CreateEditorialText("PlatinumAward_SubText", award.transform,
                new Vector3(0f, -0.216f, 0.019f), new Vector3(0f, 180f, 0f),
                "100 万播放纪念", 0.365f, 0.034f, HexColor("#FFF2DC"), Color.clear,
                TextAnchor.MiddleCenter, 14, 20, FontStyle.Bold, 660f);
            if (line2 != null) line2.horizontalOverflow = HorizontalWrapMode.Overflow;

            // Crisp micro-engraved center LP label text on the crimson hub
            Text hubTop = CreateEditorialText("PlatinumAward_HubTop", award.transform,
                new Vector3(0f, 0.114f, 0.019f), new Vector3(0f, 180f, 0f),
                "HACHIMI", 0.086f, 0.020f, HexColor("#FFE39A"), Color.clear,
                TextAnchor.MiddleCenter, 9, 13, FontStyle.Bold, 820f);
            if (hubTop != null) hubTop.horizontalOverflow = HorizontalWrapMode.Overflow;

            Text hubBot = CreateEditorialText("PlatinumAward_HubBot", award.transform,
                new Vector3(0f, 0.062f, 0.019f), new Vector3(0f, 180f, 0f),
                "PLATINUM LP", 0.086f, 0.018f, HexColor("#FFE39A"), Color.clear,
                TextAnchor.MiddleCenter, 8, 11, FontStyle.Normal, 820f);
            if (hubBot != null) hubBot.horizontalOverflow = HorizontalWrapMode.Overflow;
        }

        private static void SetupNightCloudWisps(Transform cityLightsParent)
        {
            // Sprint 14 S14.3: Pure GPU High-Altitude Night Cloud Wisps (1 draw call, 0 particles, VR SPI + Quest safe!)
            // Parented under cityLightsGroup so it disappears cleanly in Sunny Afternoon!
            if (cityLightsParent == null) return;

            Material matClouds = CreateCustomShaderMat("Mat_Exterior_NightCloudWisps", "HachimiWorld/NightCloudWisps");
            matClouds.SetColor("_Color", new Color(0.56f, 0.68f, 0.88f, 0.30f));
            matClouds.SetColor("_HighlightColor", new Color(0.84f, 0.90f, 1.00f, 0.38f));
            matClouds.SetFloat("_Speed", 0.012f);
            matClouds.SetFloat("_ScaleX", 3.8f);
            matClouds.SetFloat("_ScaleY", 2.6f);
            matClouds.SetFloat("_Density", 1.25f);
            EditorUtility.SetDirty(matClouds);

            GameObject cloudQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            cloudQuad.name = "Exterior_NightCloudWisps";
            cloudQuad.transform.SetParent(cityLightsParent, false);
            cloudQuad.transform.position = new Vector3(-36.0f, 21.5f, 0.0f);
            cloudQuad.transform.rotation = Quaternion.Euler(16f, -90f, 0f);
            cloudQuad.transform.localScale = new Vector3(68.0f, 14.0f, 1.0f);
            UnityEngine.Object.DestroyImmediate(cloudQuad.GetComponent<Collider>());
            GameObjectUtility.SetStaticEditorFlags(cloudQuad, 0);

            MeshRenderer mr = cloudQuad.GetComponent<MeshRenderer>();
            mr.sharedMaterial = matClouds;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private static void SetupSecretIncenseBurner(Transform secretParent, Dictionary<string, Material> mats)
        {
            // Sprint 15 S15.2: Interactive Ceramic Sandalwood Incense Burner dead-flush on East end of Secret_SouthShelf!
            // Pos = (6.050, 0.8825, -4.800) -> +23cm E of Secret_AltarSucculent, 12.5cm inside shelf edge, >=75cm below Secret_SouthSconce!
            GameObject burner = SpawnHero("Hero_IncenseBurner", "Secret_IncenseBurner", secretParent,
                new Vector3(6.050f, 0.8825f, -4.800f), Quaternion.Euler(0f, -28f, 0f), Vector3.one, mats, false);
            if (burner == null) return;

            if (PrefabUtility.IsPartOfPrefabInstance(burner))
                PrefabUtility.UnpackPrefabInstance(burner, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            Transform emberTf = burner.transform.Find("Incense_EmberTip");
            Renderer emberRend = emberTf != null ? emberTf.GetComponent<Renderer>() : null;
            if (emberTf != null) GameObjectUtility.SetStaticEditorFlags(emberTf.gameObject, 0);

            // Delicate rising bluish-silver sandalwood incense wisp (reuses VFX_CoffeeSteam_Wisp.png -> 0 new textures!)
            // Parent to upright burner root at ember tip localPos so Cone (-90,0,0) rises strictly vertically!
            GameObject smokeGo = new GameObject("Incense_SmokeCurl");
            smokeGo.transform.SetParent(burner.transform, false);
            smokeGo.transform.localPosition = emberTf != null
                ? emberTf.localPosition + new Vector3(0f, 0.004f, 0f)
                : new Vector3(-0.041f, 0.125f, 0f);
            smokeGo.transform.localRotation = Quaternion.identity;

            ParticleSystem smokePs = smokeGo.AddComponent<ParticleSystem>();
            var smMain = smokePs.main;
            smMain.loop = true;
            smMain.playOnAwake = true;
            smMain.duration = 4.0f;
            smMain.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 2.8f);
            smMain.startSpeed = new ParticleSystem.MinMaxCurve(0.036f, 0.054f);
            smMain.startSize = new ParticleSystem.MinMaxCurve(0.030f, 0.048f);
            smMain.startColor = new Color(0.82f, 0.89f, 0.98f, 0.44f);
            smMain.gravityModifier = -0.006f;
            smMain.maxParticles = 18;
            smMain.simulationSpace = ParticleSystemSimulationSpace.World;

            var smEm = smokePs.emission;
            smEm.rateOverTime = 6.2f;

            var smShape = smokePs.shape;
            smShape.shapeType = ParticleSystemShapeType.Cone;
            smShape.angle = 4.5f;
            smShape.radius = 0.0018f;
            smShape.rotation = new Vector3(-90f, 0f, 0f);

            var smSize = smokePs.sizeOverLifetime;
            smSize.enabled = true;
            AnimationCurve sizeCurve = new AnimationCurve();
            sizeCurve.AddKey(0f, 0.62f);
            sizeCurve.AddKey(0.45f, 1.18f);
            sizeCurve.AddKey(1f, 1.88f);
            smSize.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

            var smCol = smokePs.colorOverLifetime;
            smCol.enabled = true;
            Gradient sg = new Gradient();
            sg.SetKeys(
                new[] { new GradientColorKey(new Color(0.86f, 0.92f, 1.00f), 0f), new GradientColorKey(new Color(0.70f, 0.80f, 0.94f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.56f, 0.14f), new GradientAlphaKey(0.30f, 0.65f), new GradientAlphaKey(0f, 1f) });
            smCol.color = sg;

            var smNoise = smokePs.noise;
            smNoise.enabled = true;
            smNoise.separateAxes = true;
            smNoise.strengthX = 0.026f;
            smNoise.strengthY = 0f;
            smNoise.strengthZ = 0.026f;
            smNoise.frequency = 0.45f;
            smNoise.scrollSpeed = 0.22f;

            ParticleSystemRenderer smPsr = smokeGo.GetComponent<ParticleSystemRenderer>();
            smPsr.renderMode = ParticleSystemRenderMode.Billboard;
            smPsr.allowRoll = false;
            smPsr.sharedMaterial = CreateAdditiveTexMat("Mat_IncenseSmokeWisp",
                "Assets/_HachimiWorld/Textures/VFX/VFX_CoffeeSteam_Wisp.png", new Color(0.76f, 0.85f, 0.96f, 0.36f));
            smPsr.shadowCastingMode = ShadowCastingMode.Off;
            smPsr.receiveShadows = false;

            BoxCollider col = burner.AddComponent<BoxCollider>();
            col.center = new Vector3(0.01f, 0.065f, 0f);
            col.size = new Vector3(0.115f, 0.135f, 0.115f);

            AudioSource chimeSrc = CreateOneShotAudioSource(burner, "Assets/_HachimiWorld/Audio/SFX/Sfx_WishBell.wav", 0.42f, 5.5f);

            HachimiIncenseBurner ctrl = burner.AddUdonSharpComponent<HachimiIncenseBurner>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("emberTipRenderer").objectReferenceValue = emberRend;
            so.FindProperty("incenseSmokeParticles").objectReferenceValue = smokePs;
            so.FindProperty("toggleAudio").objectReferenceValue = chimeSrc;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
        }

        private static void SetupLoftBrassTelescope(Transform loftParent, Dictionary<string, Material> mats)
        {
            // Sprint 16 S16.3: Bespoke Walnut & Brushed-Brass Vintage Stargazing Telescope on bare flat walnut Loft_Deck!
            // Pos = (2.260, 2.830, -2.950), Euler(0, -82, 0) aiming West-Northwest straight through the 7.2m panoramic window!
            // Clearances: +27.5cm E of Loft_WestRailTop, +28cm W of Loft_Rug edge, +58cm W of Loft_FloorPouf, +1.42m N of Loft_StandingArchedMirror!
            GameObject tele = SpawnHero("Hero_BrassTelescope", "Loft_BrassTelescope", loftParent,
                new Vector3(2.260f, 2.830f, -2.950f), Quaternion.Euler(0f, -82f, 0f), Vector3.one * 0.94f, mats, false);
            if (tele == null) return;

            if (PrefabUtility.IsPartOfPrefabInstance(tele))
                PrefabUtility.UnpackPrefabInstance(tele, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            Transform tubePivot = tele.transform.Find("Telescope_TubePivot");
            if (tubePivot != null) GameObjectUtility.SetStaticEditorFlags(tubePivot.gameObject, 0);

            BoxCollider col = tele.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.68f, 0f);
            col.size = new Vector3(0.46f, 1.36f, 0.46f);

            AudioSource gearSrc = CreateOneShotAudioSource(tele, "Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav", 0.48f, 7.0f);

            HachimiTelescope ctrl = tele.AddUdonSharpComponent<HachimiTelescope>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("tubePivot").objectReferenceValue = tubePivot;
            so.FindProperty("gearClickAudio").objectReferenceValue = gearSrc;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);

            BuildAndWireTelescopeViewfinder(ctrl);
        }

        private static void BuildAndWireTelescopeViewfinder(HachimiTelescope ctrl)
        {
            if (ctrl == null) return;

            string[] texPaths =
            {
                "Assets/_HachimiWorld/Textures/Telescope/TelescopePeek_CommunityTeio.jpg"
            };

            var loadedTex = new List<Texture2D>();
            foreach (string tp in texPaths)
            {
                TextureImporter ti = AssetImporter.GetAtPath(tp) as TextureImporter;
                if (ti != null)
                {
                    ti.textureType = TextureImporterType.Default;
                    ti.sRGBTexture = true;
                    ti.wrapMode = TextureWrapMode.Clamp;
                    ti.filterMode = FilterMode.Trilinear;
                    ti.mipmapEnabled = false;
                    ti.maxTextureSize = 1024;
                    ti.textureCompression = TextureImporterCompression.Compressed;
                    ti.crunchedCompression = true;
                    ti.compressionQuality = 80;
                    var androidSettings = ti.GetPlatformTextureSettings("Android");
                    androidSettings.overridden = true;
                    androidSettings.maxTextureSize = 1024;
                    androidSettings.format = TextureImporterFormat.ASTC_6x6;
                    ti.SetPlatformTextureSettings(androidSettings);
                    ti.SaveAndReimport();
                }
                Texture2D t2 = AssetDatabase.LoadAssetAtPath<Texture2D>(tp);
                if (t2 != null) loadedTex.Add(t2);
            }

            Material matView = CreateCustomShaderMat("Mat_Telescope_Viewfinder", "HachimiWorld/TelescopeViewfinder");
            if (loadedTex.Count > 0) matView.SetTexture("_MainTex", loadedTex[0]);
            matView.SetFloat("_Opacity", 1.0f);
            matView.SetFloat("_Zoom", 1.10f);
            matView.SetFloat("_Tilt", -0.122f);
            matView.SetFloat("_PanX", 0.0f);
            matView.SetFloat("_PanY", 0.0f);
            matView.SetFloat("_Aspect", 1.5f);
            matView.SetFloat("_LensRadius", 0.112f);
            matView.SetFloat("_RimWidth", 0.0075f);
            matView.SetFloat("_Fisheye", 0.80f);
            matView.SetFloat("_FocusX", 0.24f);
            matView.SetFloat("_FocusY", -0.15f);
            matView.SetFloat("_BaseOffsetX", 0.06f);
            matView.SetFloat("_BaseOffsetY", -0.07f);
            EditorUtility.SetDirty(matView);

            GameObject oldRig = GameObject.Find("Telescope_ViewfinderRig");
            if (oldRig != null) UnityEngine.Object.DestroyImmediate(oldRig);

            GameObject sysRoot = GameObject.Find("06_VRChat_Systems");
            GameObject rig = new GameObject("Telescope_ViewfinderRig");
            if (sysRoot != null) rig.transform.SetParent(sysRoot.transform, false);
            rig.transform.position = new Vector3(0f, 10f, 0f);
            rig.transform.rotation = Quaternion.identity;

            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Telescope_ViewfinderQuad";
            quad.transform.SetParent(rig.transform, false);
            quad.transform.localPosition = Vector3.zero;
            quad.transform.localRotation = Quaternion.identity;
            // Wide 2.4m x 1.6m (aspect 1.5) quad at 0.36m from eyes fills both Desktop 16:9 and wide-FOV VR headsets!
            quad.transform.localScale = new Vector3(2.4f, 1.6f, 1f);
            UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());
            GameObjectUtility.SetStaticEditorFlags(quad, 0);

            MeshRenderer mr = quad.GetComponent<MeshRenderer>();
            mr.sharedMaterial = matView;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            // Subtle museum-style artist credit badge in lower-right black margin (插画 · W溶于水W)
            string badgePath = "Assets/_HachimiWorld/Textures/Telescope/TelescopeCredit_Artist.png";
            TextureImporter bti = AssetImporter.GetAtPath(badgePath) as TextureImporter;
            if (bti != null)
            {
                bti.textureType = TextureImporterType.Default;
                bti.sRGBTexture = true;
                bti.alphaIsTransparency = true;
                bti.wrapMode = TextureWrapMode.Clamp;
                bti.filterMode = FilterMode.Bilinear;
                bti.mipmapEnabled = false;
                bti.maxTextureSize = 512;
                bti.textureCompression = TextureImporterCompression.Uncompressed;
                bti.SaveAndReimport();
            }
            Material matBadge = CreateCustomShaderMat("Mat_Telescope_CreditBadge", "HachimiWorld/TelescopeOverlayBadge");
            Texture2D badgeTex = AssetDatabase.LoadAssetAtPath<Texture2D>(badgePath);
            if (badgeTex != null) matBadge.SetTexture("_MainTex", badgeTex);
            matBadge.SetFloat("_Opacity", 1.0f);
            EditorUtility.SetDirty(matBadge);

            GameObject badgeQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            badgeQuad.name = "Telescope_CreditBadgeQuad";
            badgeQuad.transform.SetParent(rig.transform, false);
            badgeQuad.transform.localPosition = new Vector3(0.265f, -0.172f, -0.002f);
            badgeQuad.transform.localRotation = Quaternion.identity;
            badgeQuad.transform.localScale = new Vector3(0.155f, 0.029f, 1f);
            UnityEngine.Object.DestroyImmediate(badgeQuad.GetComponent<Collider>());
            GameObjectUtility.SetStaticEditorFlags(badgeQuad, 0);
            MeshRenderer badgeMr = badgeQuad.GetComponent<MeshRenderer>();
            badgeMr.sharedMaterial = matBadge;
            badgeMr.shadowCastingMode = ShadowCastingMode.Off;
            badgeMr.receiveShadows = false;

            rig.SetActive(false);

            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("viewfinderRoot").objectReferenceValue = rig;
            so.FindProperty("viewfinderRenderer").objectReferenceValue = mr;
            so.FindProperty("creditBadgeRenderer").objectReferenceValue = badgeMr;
            so.FindProperty("exitDistance").floatValue = 1.75f;
            so.FindProperty("eyeDistance").floatValue = 0.36f;
            SerializedProperty arr = so.FindProperty("peekTextures");
            arr.arraySize = loadedTex.Count;
            for (int i = 0; i < loadedTex.Count; i++)
                arr.GetArrayElementAtIndex(i).objectReferenceValue = loadedTex[i];
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
            EditorUtility.SetDirty(ctrl);
        }

        public static void ApplyTelescopePeekUpgradeBatch()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            EnsureAllUdonSharpProgramAssets();

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            HachimiTelescope ctrl = Object.FindObjectOfType<HachimiTelescope>(true);
            if (ctrl == null)
            {
                Debug.LogError("[TelescopePeek] HachimiTelescope not found in MainLounge.unity!");
                return;
            }

            BuildAndWireTelescopeViewfinder(ctrl);

            // Render live Unity preview screenshots of all 3 telescope eyepiece views!
            GameObject rig = GameObject.Find("Telescope_ViewfinderRig");
            if (rig == null)
            {
                foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
                {
                    if (go.scene.IsValid() && go.name == "Telescope_ViewfinderRig") { rig = go; break; }
                }
            }
            string outDir = Path.Combine(Path.GetTempPath(), "HachimiWorld_TelescopePreview");
            Directory.CreateDirectory(outDir);
            if (rig != null)
            {
                rig.SetActive(true);
                rig.transform.position = new Vector3(0f, 8.0f, 0.36f);
                rig.transform.rotation = Quaternion.identity;
                MeshRenderer mr = rig.GetComponentInChildren<MeshRenderer>(true);
                string[] previewTex =
                {
                    "Assets/_HachimiWorld/Textures/Telescope/TelescopePeek_CommunityTeio.jpg"
                };
                for (int i = 0; i < previewTex.Length; i++)
                {
                    Texture2D t = AssetDatabase.LoadAssetAtPath<Texture2D>(previewTex[i]);
                    if (t != null && mr != null)
                    {
                        mr.sharedMaterial.SetTexture("_MainTex", t);
                        mr.sharedMaterial.SetFloat("_Opacity", 1f);
                        mr.sharedMaterial.SetFloat("_Zoom", 1.10f);
                        mr.sharedMaterial.SetFloat("_Tilt", -0.122f);
                    }
                    CaptureReviewShot(Path.Combine(outDir, "telescope_view_community.png"),
                        new Vector3(0f, 8.0f, 0f), new Vector3(0f, 8.0f, 1.0f), 60f);
                }
                // Reset default texture to #1 and deactivate rig at spawn!
                Texture2D t0 = AssetDatabase.LoadAssetAtPath<Texture2D>(previewTex[0]);
                if (t0 != null && mr != null)
                {
                    mr.sharedMaterial.SetTexture("_MainTex", t0);
                    mr.sharedMaterial.SetFloat("_Tilt", 0f);
                }
                rig.transform.position = new Vector3(0f, 10f, 0f);
                rig.SetActive(false);
            }

            PipelineManager pm = Object.FindObjectOfType<PipelineManager>();
            if (pm != null && !string.IsNullOrEmpty(pm.blueprintId))
            {
                pm.blueprintId = "";
                EditorUtility.SetDirty(pm);
                PrefabUtility.RecordPrefabInstancePropertyModifications(pm);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            var gate = SceneGeometryAuditor.RunFullSceneAudit(true);
            Debug.Log($"[TelescopePeek] DONE: HARD_GATE_STATUS={(gate.Passed ? "PASS" : "BLOCKED")} | Previews -> {outDir}");
        }

        private static void SetupBarServiceBell(Transform decorParent, Dictionary<string, Material> mats)
        {
            // Sprint 17 S17.1: Synced Boutique Brass Countertop Service Bell at SW Bar guest lip (4.020, 1.075, 0.440)
            // +16cm clear of Bar_WebsiteQrCard & +12cm clear of Hero_SoundboardPad!
            GameObject bell = SpawnHero("Hero_ServiceBell", "Bar_BrassServiceBell", decorParent,
                new Vector3(4.020f, 1.075f, 0.440f), Quaternion.identity, Vector3.one, mats, false);
            if (bell == null) return;

            if (PrefabUtility.IsPartOfPrefabInstance(bell))
                PrefabUtility.UnpackPrefabInstance(bell, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            Transform plungerTf = bell.transform.Find("ServiceBell_Plunger");
            if (plungerTf != null) GameObjectUtility.SetStaticEditorFlags(plungerTf.gameObject, 0);

            ParticleSystem shimmer = CreateBurstSparkleParticles(bell.transform, "ServiceBell_Shimmer",
                new Vector3(0f, 0.068f, 0f), HexColor("#FFE084"), 10, 0.22f);
            var shMain = shimmer.main;
            shMain.maxParticles = 10;
            shMain.startSize = new ParticleSystem.MinMaxCurve(0.020f, 0.038f);
            shMain.gravityModifier = -0.05f;
            var shPsr = shimmer.GetComponent<ParticleSystemRenderer>();
            if (shPsr != null)
            {
                shPsr.sharedMaterial = CreateAdditiveTexMat("Mat_ChampagneSparkleMote",
                    "Assets/_HachimiWorld/Textures/VFX/VFX_SoftBokeh.png", new Color(1.0f, 0.84f, 0.36f, 0.92f));
                shPsr.allowRoll = false;
            }

            BoxCollider col = bell.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.036f, 0f);
            col.size = new Vector3(0.095f, 0.074f, 0.095f);

            AudioSource bellSrc = CreateOneShotAudioSource(bell, "Assets/_HachimiWorld/Audio/SFX/Sfx_WishBell.wav", 0.68f, 10.0f);

            HachimiServiceBell ctrl = bell.AddUdonSharpComponent<HachimiServiceBell>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("plungerTransform").objectReferenceValue = plungerTf;
            so.FindProperty("bellAudio").objectReferenceValue = bellSrc;
            so.FindProperty("ringShimmerParticles").objectReferenceValue = shimmer;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
        }

        private static void ApplyPlushMatteFabric(Material mat, float glossiness = 0.06f)
        {
            if (mat == null) return;
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Glossiness", glossiness);
            mat.SetFloat("_GlossyReflections", 0f);
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            EditorUtility.SetDirty(mat);
        }

        private static void SetupBarVinylBrush(Transform decorParent, Dictionary<string, Material> mats)
        {
            // Sprint 21 S21.3: Interactive Carbon-Fiber Anti-Static Vinyl Cleaning Brush dead-flush on BarCounter_Hero (4.008, 1.075, 1.800)
            // +7.7cm South of Bar_VinylWeightPuck, +5.0cm West of BarCounter_HiFiControlDeck, 100% clear of Turntable_DustCover swing!
            GameObject wrapper = new GameObject("Bar_VinylCleaningBrush");
            wrapper.transform.SetParent(decorParent, false);
            wrapper.transform.position = new Vector3(4.008f, 1.075f, 1.800f);
            wrapper.transform.rotation = Quaternion.identity;
            GameObjectUtility.SetStaticEditorFlags(wrapper, 0);

            GameObject pivotGo = new GameObject("Brush_BodyPivot");
            pivotGo.transform.SetParent(wrapper.transform, false);
            pivotGo.transform.localPosition = Vector3.zero;
            pivotGo.transform.localRotation = Quaternion.identity;
            GameObjectUtility.SetStaticEditorFlags(pivotGo, 0);

            GameObject brushMesh = SpawnHero("Hero_VinylCleaningBrush", "Brush_MeshRoot", pivotGo.transform,
                wrapper.transform.position, wrapper.transform.rotation, Vector3.one, mats, false);
            if (brushMesh == null) return;

            if (PrefabUtility.IsPartOfPrefabInstance(brushMesh))
                PrefabUtility.UnpackPrefabInstance(brushMesh, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            brushMesh.transform.localPosition = Vector3.zero;
            brushMesh.transform.localRotation = Quaternion.identity;
            GameObjectUtility.SetStaticEditorFlags(brushMesh, 0);

            ParticleSystem sparkles = CreateBurstSparkleParticles(wrapper.transform, "Brush_AntiStaticSparkles",
                new Vector3(0f, 0.022f, 0f), HexColor("#FFD978"), 10, 0.16f);
            var spMain = sparkles.main;
            spMain.maxParticles = 10;
            spMain.startSize = new ParticleSystem.MinMaxCurve(0.014f, 0.028f);
            spMain.gravityModifier = -0.04f;
            var spPsr = sparkles.GetComponent<ParticleSystemRenderer>();
            if (spPsr != null)
            {
                spPsr.sharedMaterial = CreateAdditiveTexMat("Mat_ChampagneSparkleMote",
                    "Assets/_HachimiWorld/Textures/VFX/VFX_SoftBokeh.png", new Color(1.0f, 0.84f, 0.36f, 0.92f));
                spPsr.allowRoll = false;
            }

            BoxCollider col = wrapper.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.018f, 0f);
            col.size = new Vector3(0.048f, 0.042f, 0.128f);

            AudioSource brushSrc = CreateOneShotAudioSource(wrapper, "Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav", 0.55f, 6.0f);

            HachimiVinylBrush ctrl = wrapper.AddUdonSharpComponent<HachimiVinylBrush>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("brushPivot").objectReferenceValue = pivotGo.transform;
            so.FindProperty("antiStaticSparkles").objectReferenceValue = sparkles;
            so.FindProperty("brushAudio").objectReferenceValue = brushSrc;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
        }

        private static void SetupLoftBrassHourglass(Transform loftParent, Dictionary<string, Material> mats)
        {
            // Sprint 17 S17.2: Interactive Flippable Golden-Sand Brass Hourglass dead-flush on Loft_LowTable (4.680, 3.258, -2.630)
            // Centered cleanly in open pocket between LoftDrink_Latte_01, Loft_TableBooks, Loft_StarProjector & Loft_TableHeadphones!
            GameObject wrapper = new GameObject("Loft_BrassHourglass");
            wrapper.transform.SetParent(loftParent, false);
            wrapper.transform.position = new Vector3(4.680f, 3.258f, -2.630f);
            wrapper.transform.rotation = Quaternion.Euler(0f, 22f, 0f);
            GameObjectUtility.SetStaticEditorFlags(wrapper, 0);

            // Runtime flip pivot centered at exact mid-height (Y = +0.085m) so 180° flip turns hourglass cleanly in place!
            GameObject pivotGo = new GameObject("Hourglass_BodyPivot");
            pivotGo.transform.SetParent(wrapper.transform, false);
            pivotGo.transform.localPosition = new Vector3(0f, 0.085f, 0f);
            pivotGo.transform.localRotation = Quaternion.identity;
            GameObjectUtility.SetStaticEditorFlags(pivotGo, 0);

            GameObject hgMesh = SpawnHero("Hero_BrassHourglass", "Hourglass_MeshRoot", wrapper.transform,
                wrapper.transform.position, wrapper.transform.rotation, Vector3.one, mats, false);
            if (hgMesh == null) return;

            if (PrefabUtility.IsPartOfPrefabInstance(hgMesh))
                PrefabUtility.UnpackPrefabInstance(hgMesh, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            hgMesh.transform.SetParent(pivotGo.transform, true);
            GameObjectUtility.SetStaticEditorFlags(hgMesh, 0);

            Transform sandTopTf = hgMesh.transform.Find("Hourglass_SandTop");
            Transform sandBotTf = hgMesh.transform.Find("Hourglass_SandBottom");
            Transform sandStreamTf = hgMesh.transform.Find("Hourglass_SandStream");
            if (sandTopTf != null) GameObjectUtility.SetStaticEditorFlags(sandTopTf.gameObject, 0);
            if (sandBotTf != null) GameObjectUtility.SetStaticEditorFlags(sandBotTf.gameObject, 0);
            if (sandStreamTf != null) GameObjectUtility.SetStaticEditorFlags(sandStreamTf.gameObject, 0);

            BoxCollider col = wrapper.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.085f, 0f);
            col.size = new Vector3(0.092f, 0.172f, 0.092f);

            AudioSource flipSrc = CreateOneShotAudioSource(wrapper, "Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav", 0.38f, 6.0f);

            HachimiHourglass ctrl = wrapper.AddUdonSharpComponent<HachimiHourglass>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("bodyPivot").objectReferenceValue = pivotGo.transform;
            so.FindProperty("sandTop").objectReferenceValue = sandTopTf;
            so.FindProperty("sandBottom").objectReferenceValue = sandBotTf;
            so.FindProperty("sandStreamObject").objectReferenceValue = sandStreamTf != null ? sandStreamTf.gameObject : null;
            so.FindProperty("flipAudio").objectReferenceValue = flipSrc;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
        }

        private static void SetupSecret404CassetteDeck(GameObject cassetteObj)
        {
            if (cassetteObj == null) return;
            BoxCollider col = cassetteObj.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.07f, 0f);
            col.size = new Vector3(0.24f, 0.16f, 0.16f);

            AudioSource musicBoxSrc = CreateOneShotAudioSource(cassetteObj, "Assets/_HachimiWorld/Audio/SFX/Sfx_Secret404_MusicBox.wav", 0.78f, 6.5f);
            ParticleSystem notes = CreateBurstSparkleParticles(cassetteObj.transform, "Secret404_MusicBoxSparkles", new Vector3(0f, 0.12f, 0f), HexColor("#FFAA58"), 10, 0.30f);

            Secret404CassettePlayer ctrl = cassetteObj.AddUdonSharpComponent<Secret404CassettePlayer>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("musicBoxAudio").objectReferenceValue = musicBoxSrc;
            so.FindProperty("cassetteTransform").objectReferenceValue = cassetteObj.transform;
            so.FindProperty("noteParticles").objectReferenceValue = notes;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
        }

        private static ParticleSystem CreateTurntableMusicMotes(Transform turntableTransform)
        {
            GameObject go = new GameObject("Turntable_MusicMotes");
            go.transform.SetParent(turntableTransform, false);
            go.transform.localPosition = new Vector3(-0.04f, 0.12f, 0.0f);
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.8f, 2.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.06f, 0.14f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.016f, 0.032f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.72f, 0.30f, 0.80f), new Color(1.0f, 0.90f, 0.58f, 0.65f));
            main.maxParticles = 24;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var em = ps.emission;
            em.rateOverTime = 5.5f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = 0.14f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            Gradient g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(HexColor("#FFB85C"), 0f), new GradientColorKey(HexColor("#FFE7A0"), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.25f), new GradientAlphaKey(0f, 1f) }
            );
            colLife.color = g;

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = CreateAdditiveTexMat("Mat_WarmSparkleMote", "Assets/_HachimiWorld/Textures/VFX/VFX_SoftBokeh.png", new Color(0.48f, 0.40f, 0.24f, 0.44f));
            psr.allowRoll = false;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
            return ps;
        }

        private static ParticleSystem CreateBurstSparkleParticles(Transform parent, string name, Vector3 localPos, Color tint, int burstCount, float spreadSpeed)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.duration = 0.65f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(spreadSpeed * 0.45f, spreadSpeed);
            main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.036f);
            main.startColor = tint;
            main.gravityModifier = 0.12f;
            main.maxParticles = Mathf.Max(burstCount, 12);
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)burstCount) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.045f;

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            Gradient g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(tint, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0f, 1f) }
            );
            colLife.color = g;

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = CreateAdditiveTexMat("Mat_WarmSparkleMote", "Assets/_HachimiWorld/Textures/VFX/VFX_SoftBokeh.png", new Color(0.48f, 0.40f, 0.24f, 0.44f));
            psr.allowRoll = false;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
            return ps;
        }

        private static void SetupChristmasSnowglobe(Transform parent, Vector3 pos, Dictionary<string, Material> mats)
        {
            GameObject globe = SpawnHero("Hero_Snowglobe", "Lounge_ChristmasSnowglobe", parent,
                pos, Quaternion.Euler(0f, 125f, 0f), Vector3.one * 1.15f, mats, false);
            if (globe == null) return;

            BoxCollider col = globe.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.085f, 0f);
            col.size = new Vector3(0.135f, 0.175f, 0.135f);
            Rigidbody rb = globe.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.isKinematic = true;
            VRCPickup pickup = globe.AddComponent<VRCPickup>();
            pickup.AutoHold = VRC_Pickup.AutoHoldMode.Yes;
            pickup.orientation = VRC_Pickup.PickupOrientation.Grip;
            pickup.UseText = "使用";
            globe.AddComponent<VRCObjectSync>();

            // Tiny swirling soft white snowflakes inside the crystal glass dome!
            GameObject snowGo = new GameObject("Snowglobe_InnerSnow");
            snowGo.transform.SetParent(globe.transform, false);
            snowGo.transform.localPosition = new Vector3(0f, 0.100f, 0f);
            ParticleSystem ps = snowGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.duration = 2.6f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.015f, 0.045f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.0045f, 0.0085f);
            main.startColor = new Color(1f, 0.98f, 0.96f, 0.92f);
            main.gravityModifier = 0.018f;
            main.maxParticles = 45;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;

            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 34) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.042f;

            var psr = snowGo.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = CreateAdditiveTexMat("Mat_Snowglobe_InnerSnow",
                "Assets/_HachimiWorld/Textures/VFX/Tex_SnowflakeSoft.png", new Color(0.48f, 0.47f, 0.46f, 0.46f));
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;

            AudioSource chimeSrc = CreateOneShotAudioSource(globe, "Assets/_HachimiWorld/Audio/SFX/Sfx_ChristmasBells.wav", 0.82f, 9.0f);

            HachimiSnowglobe ctrl = globe.AddUdonSharpComponent<HachimiSnowglobe>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("chimeAudio").objectReferenceValue = chimeSrc;
            so.FindProperty("innerSnowParticles").objectReferenceValue = ps;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
        }

        private static void SetupInteractiveChristmasTree(Transform parent, Vector3 pos, Dictionary<string, Material> mats)
        {
            GameObject tree = SpawnHero("Hero_ChristmasTree", "Lounge_ChristmasTree", parent,
                pos, Quaternion.Euler(0f, 145f, 0f), Vector3.one * 0.84f, mats, false);
            if (tree == null) return;

            BoxCollider treeCol = tree.AddComponent<BoxCollider>();
            treeCol.center = new Vector3(0f, 1.05f, 0f);
            treeCol.size = new Vector3(1.05f, 2.15f, 1.05f);

            ParticleSystem sparkles = CreateBurstSparkleParticles(tree.transform, "ChristmasTree_GiftSparkles",
                new Vector3(0f, 1.15f, 0f), HexColor("#FFD878"), 28, 0.72f);
            AudioSource chimeSrc = CreateOneShotAudioSource(tree, "Assets/_HachimiWorld/Audio/SFX/Sfx_ChristmasBells.wav", 0.76f, 11.0f);

            Transform fairyTf = tree.transform.Find("Tree_FairyLights");
            Transform starTf = tree.transform.Find("Tree_StarTopper");
            Transform[] gifts = new Transform[]
            {
                tree.transform.Find("GiftBox_Orange"),
                tree.transform.Find("GiftBox_Cream"),
                tree.transform.Find("GiftBox_Green"),
            };

            HachimiChristmasTree ctrl = tree.AddUdonSharpComponent<HachimiChristmasTree>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("fairyLightsRenderer").objectReferenceValue = fairyTf != null ? fairyTf.GetComponent<Renderer>() : null;
            so.FindProperty("starTopperRenderer").objectReferenceValue = starTf != null ? starTf.GetComponent<Renderer>() : null;
            SerializedProperty gArr = so.FindProperty("giftBoxes");
            gArr.arraySize = gifts.Length;
            for (int i = 0; i < gifts.Length; i++)
            {
                gArr.GetArrayElementAtIndex(i).objectReferenceValue = gifts[i];
            }
            so.FindProperty("chimeAudio").objectReferenceValue = chimeSrc;
            so.FindProperty("celebrationParticles").objectReferenceValue = sparkles;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);

            VRC.Udon.UdonBehaviour ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(ctrl);
            if (ub != null)
            {
                ub.interactText = "切换圣诞树灯效";
                EditorUtility.SetDirty(ub);
            }
        }

        private static void SetupBackBarHiFiTubeAmp(Transform parent, Vector3 pos, HiFiSpectrumVisualizer specVis,
            TurntableController ttCtrl, Dictionary<string, Material> mats)
        {
            GameObject amp = SpawnHero("Hero_HiFiAmp", "BackBar_HiFiTubeAmp", parent,
                pos, Quaternion.Euler(0f, -90f, 0f), Vector3.one * 0.96f, mats, false);
            if (amp == null) return;

            Transform needleL = amp.transform.Find("Amp_VuNeedle_L");
            Transform needleR = amp.transform.Find("Amp_VuNeedle_R");

            // Sprint 4: Collect all vacuum-tube filament material slots inside BackBar_HiFiTubeAmp for live AudioLink MPB breathing!
            List<Renderer> tubeRends = new List<Renderer>();
            List<int> tubeMatIdx = new List<int>();
            foreach (Renderer r in amp.GetComponentsInChildren<Renderer>(true))
            {
                Material[] sms = r.sharedMaterials;
                if (sms == null) continue;
                for (int mi = 0; mi < sms.Length; mi++)
                {
                    Material sm = sms[mi];
                    if (sm == null) continue;
                    string mn = sm.name ?? "";
                    if (mn.IndexOf("TubeFilament", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("VacuumTube", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        tubeRends.Add(r);
                        tubeMatIdx.Add(mi);
                    }
                }
            }

            HachimiVuMeter vu = amp.AddUdonSharpComponent<HachimiVuMeter>();
            SerializedObject so = new SerializedObject(vu);
            so.FindProperty("needleLeft").objectReferenceValue = needleL;
            so.FindProperty("needleRight").objectReferenceValue = needleR;
            SerializedProperty trProp = so.FindProperty("tubeFilamentRenderers");
            SerializedProperty tmProp = so.FindProperty("tubeMaterialIndices");
            trProp.arraySize = tubeRends.Count;
            tmProp.arraySize = tubeMatIdx.Count;
            for (int i = 0; i < tubeRends.Count; i++)
            {
                trProp.GetArrayElementAtIndex(i).objectReferenceValue = tubeRends[i];
                tmProp.GetArrayElementAtIndex(i).intValue = tubeMatIdx[i];
            }
            so.FindProperty("spectrumVisualizer").objectReferenceValue = specVis;
            so.FindProperty("turntableController").objectReferenceValue = ttCtrl;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(vu);
        }

        private static Material CreateEmissiveTexMat(string name, string texPath, string emitHex, float emitIntensity, float smoothness)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Standard");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            mat.SetTexture("_MainTex", tex);
            mat.SetTexture("_BumpMap", null);
            mat.DisableKeyword("_NORMALMAP");
            mat.SetColor("_Color", Color.white);
            mat.SetFloat("_Metallic", 0.0f);
            mat.SetFloat("_Glossiness", smoothness);
            if (tex != null && emitIntensity > 0f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetTexture("_EmissionMap", tex);
                mat.SetColor("_EmissionColor", HexColor(emitHex) * emitIntensity);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void SetupCoffeeSteam(GameObject coffeeObj, Dictionary<string, Material> mats)
        {
            if (coffeeObj == null) return;
            BoxCollider col = coffeeObj.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.115f, 0f);
            col.size = new Vector3(0.20f, 0.23f, 0.20f);

            GameObject steamGo = new GameObject("Coffee_AromaticSteam");
            steamGo.transform.SetParent(coffeeObj.transform, false);
            steamGo.transform.localPosition = new Vector3(0.02f, 0.21f, 0f);
            ParticleSystem ps = steamGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            // Sprint 19 S19.1: Silky continuous gossamer coffee steam ribbon matching Sprint 16 404 sandalwood incense recipe!
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.0f, 2.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.042f, 0.062f);
            main.gravityModifier = -0.008f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.036f, 0.056f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.97f, 0.95f, 0.92f, 0.48f),
                new Color(0.94f, 0.92f, 0.88f, 0.34f));
            main.maxParticles = 18;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var em = ps.emission;
            em.rateOverTime = 5.8f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 5.5f;
            shape.radius = 0.016f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.62f), new Keyframe(0.45f, 1.18f), new Keyframe(1f, 1.85f)));

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            Gradient sg = new Gradient();
            sg.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.62f, 0.14f), new GradientAlphaKey(0.32f, 0.65f), new GradientAlphaKey(0f, 1f) }
            );
            colLife.color = sg;

            var noise = ps.noise;
            noise.enabled = true;
            noise.separateAxes = true;
            noise.strengthX = 0.024f;
            noise.strengthY = 0.0f;
            noise.strengthZ = 0.024f;
            noise.frequency = 0.45f;
            noise.scrollSpeed = 0.22f;

            var psr = steamGo.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = CreateAlphaBlendParticleMat("Mat_VFX_CoffeeSteam",
                "Assets/_HachimiWorld/Textures/VFX/VFX_CoffeeSteam_Wisp.png", new Color(0.97f, 0.95f, 0.92f, 0.16f));
            psr.allowRoll = false;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;

            AudioSource pourSrc = CreateOneShotAudioSource(coffeeObj, "Assets/_HachimiWorld/Audio/SFX/Sfx_DrinkSip.wav", 0.42f, 5.5f);
            HachimiCoffeeSteam comp = coffeeObj.AddUdonSharpComponent<HachimiCoffeeSteam>();
            SerializedObject so = new SerializedObject(comp);
            so.FindProperty("steamParticles").objectReferenceValue = ps;
            so.FindProperty("pourAudio").objectReferenceValue = pourSrc;
            so.FindProperty("autoBrewDuration").floatValue = 22f;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(comp);
        }

        private static void SetupToggleLamp(GameObject lampObj)
        {
            if (lampObj == null) return;
            BoxCollider col = lampObj.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.145f, 0f);
            col.size = new Vector3(0.19f, 0.29f, 0.19f);

            List<Renderer> glowRends = new List<Renderer>();
            List<int> glowMatIdx = new List<int>();
            foreach (Renderer r in lampObj.GetComponentsInChildren<Renderer>(true))
            {
                Material[] sms = r.sharedMaterials;
                if (sms == null) continue;
                for (int mi = 0; mi < sms.Length; mi++)
                {
                    Material sm = sms[mi];
                    if (sm == null) continue;
                    string mn = sm.name ?? "";
                    if (sm.IsKeywordEnabled("_EMISSION") ||
                        mn.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("Amber", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("Glow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("Bulb", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        glowRends.Add(r);
                        glowMatIdx.Add(mi);
                    }
                }
            }
            if (glowRends.Count == 0)
            {
                foreach (Renderer r in lampObj.GetComponentsInChildren<Renderer>(true))
                {
                    glowRends.Add(r);
                    glowMatIdx.Add(0);
                }
            }

            AudioSource clickSrc = CreateOneShotAudioSource(lampObj, "Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav", 0.36f, 5.5f);
            HachimiToggleLamp comp = lampObj.AddUdonSharpComponent<HachimiToggleLamp>();
            SerializedObject so = new SerializedObject(comp);
            SerializedProperty rProp = so.FindProperty("emissiveRenderers");
            SerializedProperty idxProp = so.FindProperty("emissiveMaterialIndices");
            rProp.arraySize = glowRends.Count;
            idxProp.arraySize = glowMatIdx.Count;
            for (int i = 0; i < glowRends.Count; i++)
            {
                rProp.GetArrayElementAtIndex(i).objectReferenceValue = glowRends[i];
                idxProp.GetArrayElementAtIndex(i).intValue = glowMatIdx[i];
            }
            so.FindProperty("clickAudio").objectReferenceValue = clickSrc;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(comp);
        }

        private static void SetupBarCallButton(Transform parent, Vector3 barTopPos, Dictionary<string, Material> mats)
        {
            // Strictly flat horizontal walnut plinth (rotX=0, rotZ=0, minY=barTopPos.y) + brass collar + glowing Hachimi-orange "♪ 打Call" cap!
            GameObject root = new GameObject("Bar_CallReactionButton");
            root.transform.SetParent(parent, false);
            root.transform.position = barTopPos;
            root.transform.rotation = Quaternion.identity;

            CreatePbBox("CallBtn_WalnutPlinth", root.transform, new Vector3(0f, 0.010f, 0f), new Vector3(0.104f, 0.020f, 0.132f), mats["DarkWood"], true, false);
            CreatePbBox("CallBtn_BrassCollar", root.transform, new Vector3(0f, 0.022f, 0f), new Vector3(0.088f, 0.008f, 0.116f), mats["Brass"], true, false);

            GameObject cap = CreatePbBox("CallBtn_Keycap", root.transform, new Vector3(0f, 0.032f, 0f), new Vector3(0.076f, 0.014f, 0.104f), mats["BtnOrange"], false, false);
            CreateWorldSign("CallBtn_Label", cap.transform, new Vector3(0f, 0.009f, 0f), new Vector3(90f, 90f, 0f),
                "喝彩", 0.096f, 0.068f, HexColor("#FFF8EE"), Color.clear);

            BoxCollider col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.024f, 0f);
            col.size = new Vector3(0.11f, 0.052f, 0.14f);

            // Warm golden-orange floating music sparkle fountain (maxParticles=24, allowRoll=false, VR-safe!)
            GameObject fxGo = new GameObject("BarCall_GoldenNotesFx");
            fxGo.transform.SetParent(root.transform, false);
            fxGo.transform.localPosition = new Vector3(0f, 0.06f, 0f);
            ParticleSystem ps = fxGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.duration = 2.4f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.16f, 0.32f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.062f, 0.118f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.56f, 0.16f, 1.0f),
                new Color(1.0f, 0.88f, 0.42f, 0.96f));
            main.maxParticles = 24;
            main.gravityModifier = -0.02f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission;
            em.enabled = false;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 30f;
            shape.radius = 0.055f;
            shape.rotation = new Vector3(-90f, 0f, 0f);
            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            Gradient cg = new Gradient();
            cg.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.78f, 0.35f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.14f), new GradientAlphaKey(0.85f, 0.72f), new GradientAlphaKey(0f, 1f) }
            );
            colLife.color = cg;
            var psr = fxGo.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = CreateAdditiveTexMat("Mat_VFX_BarCallNotes",
                "Assets/_HachimiWorld/Textures/VFX/Tex_BokehGlow.png", new Color(1.0f, 0.68f, 0.28f, 0.95f));
            psr.allowRoll = false;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;

            AudioSource chimeSrc = CreateOneShotAudioSource(root, "Assets/_HachimiWorld/Audio/SFX/Sfx_WishStarChime.wav", 0.55f, 12.0f);
            HachimiBarCallButton comp = root.AddUdonSharpComponent<HachimiBarCallButton>();
            SerializedObject so = new SerializedObject(comp);
            so.FindProperty("callSparkles").objectReferenceValue = ps;
            so.FindProperty("chimeAudio").objectReferenceValue = chimeSrc;
            so.FindProperty("buttonCap").objectReferenceValue = cap.transform;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(comp);
        }

        private static void SetupTurntableDustCover(Transform parent, Vector3 rearHingeWorldPos, Dictionary<string, Material> mats)
        {
            // Dedicated lightly smoked optical acrylic material (VR Single-Pass & Quest safe, crisp specular rim!)
            Material matAcrylic = CreateColorMat("Mat_DustCoverAcrylic", "#2A2622", 0.14f, 0.96f);
            matAcrylic.SetFloat("_Mode", 3f);
            matAcrylic.SetColor("_Color", new Color(0.18f, 0.16f, 0.14f, 0.17f));
            matAcrylic.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            matAcrylic.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            matAcrylic.SetInt("_ZWrite", 0);
            matAcrylic.DisableKeyword("_ALPHATEST_ON");
            matAcrylic.EnableKeyword("_ALPHABLEND_ON");
            matAcrylic.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            matAcrylic.renderQueue = 3005;
            EditorUtility.SetDirty(matAcrylic);

            GameObject coverRoot = new GameObject("Turntable_DustCover");
            coverRoot.transform.SetParent(parent, false);
            coverRoot.transform.position = rearHingeWorldPos;
            coverRoot.transform.rotation = Quaternion.identity;

            // Dual brushed-brass rear hinge blocks bolted onto rear top edge of Hero_Turntable plinth
            CreatePbBox("DustCover_HingeL", coverRoot.transform, new Vector3(0.004f, 0.011f, -0.190f), new Vector3(0.022f, 0.022f, 0.044f), mats["Brass"], false, false);
            CreatePbBox("DustCover_HingeR", coverRoot.transform, new Vector3(0.004f, 0.011f,  0.190f), new Vector3(0.022f, 0.022f, 0.044f), mats["Brass"], false, false);

            // Hinged pivot rotating around local Z: -62 deg = OPEN (tilted cleanly back toward Back Bar), 0 deg = CLOSED!
            GameObject pivot = new GameObject("Turntable_DustCoverPivot");
            pivot.transform.SetParent(coverRoot.transform, false);
            pivot.transform.localPosition = new Vector3(0f, 0.012f, 0f);
            pivot.transform.localRotation = Quaternion.Euler(0f, 0f, -62f);

            float d = 0.472f; // depth along -X
            float w = 0.594f; // width along Z
            float h = 0.082f; // internal height clearing tonearm & platter cleanly!
            float t = 0.005f; // 5mm cast acrylic wall thickness

            // 5 crisp non-overlapping smoked acrylic panels (top, front, back, left, right) + sleek brushed-brass front pull-lip!
            CreatePbBox("Cover_Top",   pivot.transform, new Vector3(-d * 0.5f, h, 0f),           new Vector3(d, t, w),               matAcrylic, false, false);
            CreatePbBox("Cover_Front", pivot.transform, new Vector3(-d + t * 0.5f, h * 0.5f, 0f), new Vector3(t, h - t, w - 2 * t), matAcrylic, false, false);
            CreatePbBox("Cover_Back",  pivot.transform, new Vector3(-t * 0.5f, h * 0.5f, 0f),     new Vector3(t, h - t, w - 2 * t), matAcrylic, false, false);
            CreatePbBox("Cover_Left",  pivot.transform, new Vector3(-d * 0.5f, h * 0.5f, -w * 0.5f + t * 0.5f), new Vector3(d, h - t, t), matAcrylic, false, false);
            CreatePbBox("Cover_Right", pivot.transform, new Vector3(-d * 0.5f, h * 0.5f,  w * 0.5f - t * 0.5f), new Vector3(d, h - t, t), matAcrylic, false, false);

            // Brushed-brass front pull tab carrying the sole interact BoxCollider (ZERO overlap with turntable vinyl drop zone!)
            GameObject handle = CreatePbBox("DustCover_BrassPullLip", pivot.transform, new Vector3(-d - 0.006f, 0.014f, 0f), new Vector3(0.014f, 0.014f, 0.140f), mats["Brass"], false, false);
            BoxCollider col = handle.AddComponent<BoxCollider>();
            col.size = new Vector3(0.045f, 0.045f, 0.18f);

            AudioSource clickSrc = CreateOneShotAudioSource(handle, "Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav", 0.38f, 6.0f);
            TurntableDustCover comp = handle.AddUdonSharpComponent<TurntableDustCover>();
            SerializedObject so = new SerializedObject(comp);
            so.FindProperty("coverPivot").objectReferenceValue = pivot.transform;
            so.FindProperty("openAngleZ").floatValue = -62f;
            so.FindProperty("closedAngleZ").floatValue = 0f;
            so.FindProperty("hingeClickAudio").objectReferenceValue = clickSrc;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(comp);
        }

        private static void SetupLoftMoodDimmer(Transform loftParent, EnvironmentController envCtrl,
            HachimiStarProjector starProj, GameObject loftHaloObj, Dictionary<string, Material> mats)
        {
            GameObject holder = new GameObject("Btn_Loft_LightsOff");
            holder.transform.SetParent(loftParent, false);
            holder.transform.localPosition = new Vector3(6.87f, 4.02f, -3.82f);
            holder.transform.localEulerAngles = new Vector3(0f, 90f, 0f);

            GameObject btn = GameObject.CreatePrimitive(PrimitiveType.Cube);
            btn.name = "Btn_Loft_LightsOff_Collider";
            btn.transform.SetParent(holder.transform, false);
            btn.transform.localPosition = Vector3.zero;
            btn.transform.localScale = new Vector3(0.50f, 0.22f, 0.04f);
            btn.GetComponent<MeshRenderer>().sharedMaterial = mats["Brass"];

            Text btnLabel = CreateEditorialText("Btn_Loft_LightsOff_Label", holder.transform,
                new Vector3(0f, 0f, -0.025f), Vector3.zero,
                "阁楼灯光：明亮阅读", 0.46f, 0.16f, HexColor("#1B1713"), Color.clear,
                TextAnchor.MiddleCenter, 12, 22, FontStyle.Bold, 520f);

            List<Renderer> haloRends = new List<Renderer>();
            List<int> haloMatIdx = new List<int>();
            if (loftHaloObj != null)
            {
                foreach (Renderer r in loftHaloObj.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] sms = r.sharedMaterials;
                    if (sms == null) continue;
                    for (int mi = 0; mi < sms.Length; mi++)
                    {
                        Material sm = sms[mi];
                        if (sm == null) continue;
                        string mn = sm.name ?? "";
                        if (sm.IsKeywordEnabled("_EMISSION") || mn.IndexOf("Diffuser", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            haloRends.Add(r);
                            haloMatIdx.Add(mi);
                        }
                    }
                }
            }

            AudioSource clickSrc = CreateOneShotAudioSource(btn, "Assets/_HachimiWorld/Audio/SFX/Sfx_ButtonClick.wav", 0.40f, 6.0f);
            LoftMoodDimmer dimmer = btn.AddUdonSharpComponent<LoftMoodDimmer>();
            SerializedObject so = new SerializedObject(dimmer);
            so.FindProperty("environmentController").objectReferenceValue = envCtrl;
            so.FindProperty("starProjector").objectReferenceValue = starProj;
            SerializedProperty hrProp = so.FindProperty("loftHaloRenderers");
            SerializedProperty hiProp = so.FindProperty("loftHaloMaterialIndices");
            hrProp.arraySize = haloRends.Count;
            hiProp.arraySize = haloMatIdx.Count;
            for (int i = 0; i < haloRends.Count; i++)
            {
                hrProp.GetArrayElementAtIndex(i).objectReferenceValue = haloRends[i];
                hiProp.GetArrayElementAtIndex(i).intValue = haloMatIdx[i];
            }
            so.FindProperty("buttonLabel").objectReferenceValue = btnLabel;
            so.FindProperty("clickAudio").objectReferenceValue = clickSrc;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(dimmer);
        }

        private static GameObject SetupLoftStarProjector(Transform parent, Vector3 pos, Dictionary<string, Material> mats)
        {
            GameObject proj = SpawnHero("Hero_StarProjector", "Loft_StarProjector", parent,
                pos, Quaternion.Euler(0f, -20f, 0f), Vector3.one * 1.08f, mats, false);
            if (proj == null) return null;

            BoxCollider col = proj.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.085f, 0f);
            col.size = new Vector3(0.18f, 0.19f, 0.18f);

            // Real Planetarium SpotLight Cookie Projection onto the actual Loft Ceiling, Beams & Walls!
            // Zero floating paper quads — projects crisp rotating constellations directly onto real 3D surfaces!
            GameObject domeGo = new GameObject("Loft_ConstellationDome");
            domeGo.transform.SetParent(parent, false);
            domeGo.transform.position = pos + new Vector3(0f, 0.22f, 0f);
            domeGo.transform.rotation = Quaternion.Euler(-90f, 0f, 0f); // Straight UP toward loft ceiling & beams
            Light projSpot = domeGo.AddComponent<Light>();
            projSpot.type = LightType.Spot;
            projSpot.lightmapBakeType = LightmapBakeType.Realtime;
            projSpot.spotAngle = 136f;
            projSpot.range = 7.4f;
            projSpot.color = HexColor("#FFE09B");
            projSpot.intensity = 5.2f;
            projSpot.shadows = LightShadows.None;
            projSpot.renderMode = LightRenderMode.ForcePixel;
            projSpot.cookie = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/VFX/Tex_ConstellationCookie.png");
            domeGo.SetActive(false);

            // Delicate 3D Volumetric Starlight Motes drifting gently under the loft ceiling
            GameObject starGo = new GameObject("Loft_StarfieldCanopy");
            starGo.transform.SetParent(parent, false);
            starGo.transform.position = new Vector3(4.65f, 4.68f, -3.15f);
            ParticleSystem ps = starGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(6.5f, 11.0f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.044f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.88f, 0.56f, 0.78f),
                new Color(0.74f, 0.88f, 1.0f, 0.65f));
            main.maxParticles = 90;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;

            var em = ps.emission;
            em.rateOverTime = 11f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(4.2f, 1.35f, 3.3f);

            var starVel = ps.velocityOverLifetime;
            starVel.enabled = true;
            starVel.x = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f);
            starVel.y = new ParticleSystem.MinMaxCurve(0.01f, 0.035f);
            starVel.z = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f);

            var starNoise = ps.noise;
            starNoise.enabled = true;
            starNoise.strength = 0.08f;
            starNoise.frequency = 0.35f;
            starNoise.scrollSpeed = 0.12f;

            var colOver = ps.colorOverLifetime;
            colOver.enabled = true;
            Gradient g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.90f, 0.28f), new GradientAlphaKey(0.90f, 0.72f), new GradientAlphaKey(0f, 1f) }
            );
            colOver.color = g;

            var psr = starGo.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = mats["BokehGlow"];
            psr.allowRoll = false;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;

            AudioSource chimeSrc = CreateOneShotAudioSource(proj, "Assets/_HachimiWorld/Audio/SFX/Sfx_WishStarChime.wav", 0.45f, 8.0f);
            Transform ringA = proj.transform.Find("StarProj_MeridianRingA");
            Transform ringB = proj.transform.Find("StarProj_MeridianRingB");
            Transform coreTf = proj.transform.Find("StarProj_GlowStars");

            HachimiStarProjector ctrl = proj.AddUdonSharpComponent<HachimiStarProjector>();
            SerializedObject so = new SerializedObject(ctrl);
            so.FindProperty("starfieldParticles").objectReferenceValue = ps;
            so.FindProperty("constellationCanopy").objectReferenceValue = domeGo;
            so.FindProperty("meridianRingA").objectReferenceValue = ringA;
            so.FindProperty("meridianRingB").objectReferenceValue = ringB;
            so.FindProperty("starCoreRenderer").objectReferenceValue = coreTf != null ? coreTf.GetComponent<Renderer>() : null;
            so.FindProperty("toggleChimeAudio").objectReferenceValue = chimeSrc;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);

            VRC.Udon.UdonBehaviour ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(ctrl);
            if (ub != null)
            {
                ub.interactText = "开关星空投影";
                EditorUtility.SetDirty(ub);
            }
            return domeGo;
        }

        private static void CollectEmissiveSlots(GameObject root, string nameKeyword, List<Renderer> outRends, List<int> outMatIdx)
        {
            if (root == null) return;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] sms = r.sharedMaterials;
                if (sms == null) continue;
                for (int mi = 0; mi < sms.Length; mi++)
                {
                    Material sm = sms[mi];
                    if (sm == null) continue;
                    string mn = sm.name ?? "";
                    if (mn.IndexOf(nameKeyword, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (nameKeyword == "flame" && (sm.IsKeywordEnabled("_EMISSION") || mn.IndexOf("wick", StringComparison.OrdinalIgnoreCase) >= 0)))
                    {
                        GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0);
                        outRends.Add(r);
                        outMatIdx.Add(mi);
                    }
                }
            }
        }

        private static void SetupAmbientLifeAnimations(Transform parent, GameObject secretCassette, GameObject constellationDome,
            TurntableController ttCtrl, Renderer[] cityBeaconRenderers,
            Renderer[] candleFlameRenderers, int[] candleFlameMatIndices,
            Renderer[] fairyTwinkleRenderers, int[] fairyTwinkleMatIndices)
        {
            GameObject lifeRoot = new GameObject("Hachimi_AmbientLifeController");
            lifeRoot.transform.SetParent(parent, false);

            // 1. Ultra-delicate drifting warm golden floating dust motes across the lounge & bar light pools!
            GameObject dustGo = new GameObject("Lounge_AmbientDustMotes");
            dustGo.transform.SetParent(lifeRoot.transform, false);
            dustGo.transform.position = new Vector3(0.2f, 2.35f, 0.8f);
            ParticleSystem dustPs = dustGo.AddComponent<ParticleSystem>();
            var dm = dustPs.main;
            dm.loop = true;
            dm.playOnAwake = true;
            dm.prewarm = true;
            dm.startLifetime = new ParticleSystem.MinMaxCurve(8f, 14f);
            dm.startSpeed = new ParticleSystem.MinMaxCurve(0.012f, 0.035f);
            dm.startSize = new ParticleSystem.MinMaxCurve(0.016f, 0.036f);
            dm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.85f, 0.56f, 0.24f),
                new Color(1.0f, 0.92f, 0.72f, 0.16f));
            dm.maxParticles = 65;
            var dem = dustPs.emission;
            dem.rateOverTime = 5.5f;
            var dsh = dustPs.shape;
            dsh.shapeType = ParticleSystemShapeType.Box;
            dsh.scale = new Vector3(10.5f, 2.8f, 7.2f);
            var dcol = dustPs.colorOverLifetime;
            dcol.enabled = true;
            Gradient dg = new Gradient();
            dg.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.30f), new GradientAlphaKey(1f, 0.70f), new GradientAlphaKey(0f, 1f) }
            );
            dcol.color = dg;
            var dpr = dustGo.GetComponent<ParticleSystemRenderer>();
            dpr.sharedMaterial = CreateAdditiveTexMat("Mat_Lounge_GoldenDustMotes",
                "Assets/_HachimiWorld/Textures/VFX/Tex_BokehGlow.png", new Color(0.48f, 0.42f, 0.28f, 0.32f));
            dpr.shadowCastingMode = ShadowCastingMode.Off;
            dpr.receiveShadows = false;

            // 2. Soft twinkling warm golden bokeh halos around the Christmas Tree (Concept B fairy magic!)
            GameObject treeBokehGo = new GameObject("ChristmasTree_BokehHalos");
            treeBokehGo.transform.SetParent(lifeRoot.transform, false);
            treeBokehGo.transform.position = new Vector3(-5.84f, 1.15f, 3.45f);
            ParticleSystem tbPs = treeBokehGo.AddComponent<ParticleSystem>();
            var tbm = tbPs.main;
            tbm.loop = true;
            tbm.playOnAwake = true;
            tbm.prewarm = true;
            tbm.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 4.2f);
            tbm.startSpeed = new ParticleSystem.MinMaxCurve(0.002f, 0.008f);
            tbm.startSize = new ParticleSystem.MinMaxCurve(0.065f, 0.135f);
            tbm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.82f, 0.42f, 0.48f),
                new Color(1.0f, 0.90f, 0.60f, 0.32f));
            tbm.maxParticles = 42;
            var tbem = tbPs.emission;
            tbem.rateOverTime = 12f;
            var tbsh = tbPs.shape;
            tbsh.shapeType = ParticleSystemShapeType.ConeVolume;
            tbsh.angle = 19f;
            tbsh.radius = 0.08f;
            tbsh.length = 1.65f;
            tbsh.rotation = new Vector3(90f, 0f, 0f);
            tbsh.position = new Vector3(0f, 0.85f, 0f);
            var tbcol = tbPs.colorOverLifetime;
            tbcol.enabled = true;
            tbcol.color = dg;
            var tbpr = treeBokehGo.GetComponent<ParticleSystemRenderer>();
            tbpr.sharedMaterial = CreateAdditiveTexMat("Mat_Tree_FairyBokehHalo",
                "Assets/_HachimiWorld/Textures/VFX/Tex_BokehGlow.png", new Color(0.48f, 0.40f, 0.24f, 0.38f));
            tbpr.shadowCastingMode = ShadowCastingMode.Off;
            tbpr.receiveShadows = false;

            // 3. Wire HachimiAmbientLife (404 spinning cassette reels + rotating 2F constellation dome!)
            Transform reelL = secretCassette != null ? secretCassette.transform.Find("Cassette_Reel_L") : null;
            Transform reelR = secretCassette != null ? secretCassette.transform.Find("Cassette_Reel_R") : null;
            HachimiAmbientLife life = lifeRoot.AddUdonSharpComponent<HachimiAmbientLife>();
            SerializedObject so = new SerializedObject(life);
            so.FindProperty("cassetteReelLeft").objectReferenceValue = reelL;
            so.FindProperty("cassetteReelRight").objectReferenceValue = reelR;
            so.FindProperty("constellationDome").objectReferenceValue = constellationDome != null ? constellationDome.transform : null;
            so.FindProperty("turntableController").objectReferenceValue = ttCtrl;
            SerializedProperty beaconsProp = so.FindProperty("cityBeaconRenderers");
            if (beaconsProp != null && cityBeaconRenderers != null)
            {
                beaconsProp.arraySize = cityBeaconRenderers.Length;
                for (int bi = 0; bi < cityBeaconRenderers.Length; bi++)
                    beaconsProp.GetArrayElementAtIndex(bi).objectReferenceValue = cityBeaconRenderers[bi];
            }
            SerializedProperty cfRProp = so.FindProperty("candleFlameRenderers");
            SerializedProperty cfIProp = so.FindProperty("candleFlameMatIndices");
            if (cfRProp != null && candleFlameRenderers != null)
            {
                cfRProp.arraySize = candleFlameRenderers.Length;
                cfIProp.arraySize = candleFlameMatIndices.Length;
                for (int ci = 0; ci < candleFlameRenderers.Length; ci++)
                {
                    cfRProp.GetArrayElementAtIndex(ci).objectReferenceValue = candleFlameRenderers[ci];
                    cfIProp.GetArrayElementAtIndex(ci).intValue = candleFlameMatIndices[ci];
                }
            }
            SerializedProperty ftRProp = so.FindProperty("fairyTwinkleRenderers");
            SerializedProperty ftIProp = so.FindProperty("fairyTwinkleMatIndices");
            if (ftRProp != null && fairyTwinkleRenderers != null)
            {
                ftRProp.arraySize = fairyTwinkleRenderers.Length;
                ftIProp.arraySize = fairyTwinkleMatIndices.Length;
                for (int fi = 0; fi < fairyTwinkleRenderers.Length; fi++)
                {
                    ftRProp.GetArrayElementAtIndex(fi).objectReferenceValue = fairyTwinkleRenderers[fi];
                    ftIProp.GetArrayElementAtIndex(fi).intValue = fairyTwinkleMatIndices[fi];
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(life);
        }

        private static GameObject CreateExteriorWinterSnowfall(Transform exteriorParent)
        {
            GameObject group = new GameObject("Exterior_WinterSnowfall");
            group.transform.SetParent(exteriorParent, false);

            // Dedicated silky Alpha-Blended circular Gaussian snowflake (2.0x * 0.50 = 1.00 exact 1:1 soft alpha, reads crisply against BOTH dark night sky AND bright city windows!)
            Material snowMat = CreateAlphaBlendParticleMat("Mat_Exterior_Snowflake3D",
                "Assets/_HachimiWorld/Textures/VFX/Tex_SnowflakeSoft.png", new Color(0.50f, 0.50f, 0.50f, 0.50f));

            // Layer 1 (Near): Deep 8m 3D volume right outside West balcony glass (X: -7.8..-15.8m, Y: -0.25..9.25m, Z: -9..+9m)
            CreateVolumetricSnowLayer(group.transform, "Exterior_Snow_Near",
                pos: new Vector3(-11.8f, 4.5f, 0.0f),
                boxScale: new Vector3(8.0f, 9.5f, 18.0f),
                sizeMin: 0.060f, sizeMax: 0.125f,
                lifeMin: 9f, lifeMax: 15f,
                rate: 85f, maxParticles: 700,
                velX: new Vector2(-0.20f, -0.02f),
                velY: new Vector2(-0.68f, -0.34f),
                velZ: new Vector2(-0.34f, -0.08f),
                noiseStrength: 0.38f, noiseFreq: 0.26f,
                alphaPeak: 0.92f, mat: snowMat);

            // Layer 2 (Mid-Far): Deep 18m atmospheric snowfall across the city skyline (X: -16.0..-34.0m, Y: 0.0..15.0m, Z: -18..+18m)
            CreateVolumetricSnowLayer(group.transform, "Exterior_Snow_Far",
                pos: new Vector3(-25.0f, 7.5f, 0.0f),
                boxScale: new Vector3(18.0f, 15.0f, 36.0f),
                sizeMin: 0.110f, sizeMax: 0.230f,
                lifeMin: 13f, lifeMax: 21f,
                rate: 95f, maxParticles: 850,
                velX: new Vector2(-0.24f, 0.14f),
                velY: new Vector2(-0.58f, -0.28f),
                velZ: new Vector2(-0.44f, -0.12f),
                noiseStrength: 0.58f, noiseFreq: 0.20f,
                alphaPeak: 0.72f, mat: snowMat);

            return group;
        }

        private static void CreateVolumetricSnowLayer(Transform parent, string name, Vector3 pos, Vector3 boxScale,
            float sizeMin, float sizeMax, float lifeMin, float lifeMax, float rate, int maxParticles,
            Vector2 velX, Vector2 velY, Vector2 velZ, float noiseStrength, float noiseFreq, float alphaPeak, Material mat)
        {
            GameObject snowGo = new GameObject(name);
            snowGo.transform.SetParent(parent, false);
            snowGo.transform.position = pos;

            ParticleSystem ps = snowGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = 0f; // VelocityOverLifetime + 3D curl noise drives organic floating snow!
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.99f, 0.97f, 0.92f),
                new Color(0.84f, 0.92f, 1.0f, 0.72f));
            main.maxParticles = maxParticles;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var em = ps.emission;
            em.rateOverTime = rate;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = boxScale;
            shape.rotation = Vector3.zero; // Full 3D depth volume — NEVER rotated into a flat 2D plane!

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(velX.x, velX.y);
            vel.y = new ParticleSystem.MinMaxCurve(velY.x, velY.y);
            vel.z = new ParticleSystem.MinMaxCurve(velZ.x, velZ.y);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = noiseStrength;
            noise.frequency = noiseFreq;
            noise.scrollSpeed = 0.20f;
            noise.octaveCount = 2;

            var colOver = ps.colorOverLifetime;
            colOver.enabled = true;
            Gradient g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(alphaPeak, 0.16f),
                    new GradientAlphaKey(alphaPeak, 0.80f),
                    new GradientAlphaKey(0f, 1f)
                });
            colOver.color = g;

            var psr = snowGo.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Billboard;
            psr.allowRoll = false;
            psr.sharedMaterial = mat;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;
        }

        private static Material CreateAlphaBlendParticleMat(string name, string texPath, Color tint)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Legacy Shaders/Particles/Alpha Blended") ?? Shader.Find("Mobile/Particles/Alpha Blended") ?? Shader.Find("Sprites/Default");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", tint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static AudioSource CreateOneShotAudioSource(GameObject target, string clipPath, float volume, float maxDist)
        {
            AudioSource src = target.AddComponent<AudioSource>();
            src.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(clipPath);
            src.loop = false;
            src.playOnAwake = false;
            src.volume = volume;
            src.spatialBlend = 0.90f;
            src.minDistance = 0.8f;
            src.maxDistance = maxDist;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            return src;
        }

        private static Material CreateTransparentMat(string name, Color col)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;
            mat.SetColor("_Color", col);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateAdditiveMat(string name, Color col)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Legacy Shaders/Particles/Additive") ?? Shader.Find("Sprites/Default");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;
            mat.SetColor("_TintColor", col);
            mat.SetColor("_Color", col);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateAdditiveTexMat(string name, string texPath, Color tint)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Legacy Shaders/Particles/Additive") ?? Shader.Find("Mobile/Particles/Additive") ?? Shader.Find("Sprites/Default");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = sh;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", tint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void RegisterSceneAsPrimary(string scenePath)
        {
            var scenes = new List<EditorBuildSettingsScene>();
            scenes.Add(new EditorBuildSettingsScene(scenePath, true));
            foreach (var s in EditorBuildSettings.scenes)
            {
                if (s.path != scenePath) scenes.Add(s);
            }
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        private static void EnsureDir(string relPath)
        {
            if (string.IsNullOrEmpty(relPath)) return;
            string full = Path.GetFullPath(relPath);
            if (!Directory.Exists(full)) Directory.CreateDirectory(full);
        }

        private static Color HexColor(string hex)
        {
            return ColorUtility.TryParseHtmlString(hex, out Color c) ? c : Color.magenta;
        }

        [MenuItem("HachimiWorld/Patch 4x4 Soundboard + Bar Tilts + Petite Step")]
        public static void PatchSoundboard4x4AndBarStepInScene()
        {
            EnsureAllUdonSharpProgramAssets();

            string[] clipPaths =
            {
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_00_Hachimi.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_01_Onameruto.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_02_Hayaku.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_03_Axiga.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_04_Manbo.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_05_Omajiri.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_06_HuaxiaManbo.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_07_Zafu.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_08_DingDongJi.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_09_DaGouJiao.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_10_DaiShuJi.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_11_Youla.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_12_Hachimi3x.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_13_Manbo2x.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_14_NaiLong.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_MPC_15_Yue.wav",
            };
            AssetDatabase.Refresh();
            foreach (string path in clipPaths)
            {
                var importer = AssetImporter.GetAtPath(path) as AudioImporter;
                if (importer != null)
                {
                    importer.forceToMono = true;
                    importer.loadInBackground = false;
                    var sample = importer.defaultSampleSettings;
                    sample.loadType = AudioClipLoadType.DecompressOnLoad;
                    sample.compressionFormat = AudioCompressionFormat.Vorbis;
                    sample.quality = 0.70f;
                    importer.defaultSampleSettings = sample;
                    importer.SaveAndReimport();
                }
            }

            // Reimport rebuilt 4x4 Hero_SoundboardPad.fbx cleanly
            AssetDatabase.ImportAsset("Assets/_HachimiWorld/Models/Hero/Hero_SoundboardPad.fbx", ImportAssetOptions.ForceUpdate);

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var mats = new Dictionary<string, Material>
            {
                { "DarkWood", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_PBR_DarkTrim.mat") },
                { "Walnut", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_PBR_WalnutWood.mat") },
                { "Brass", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_PBR_BrushedBrass.mat") },
                { "Steel", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_PBR_BlackSteel.mat") },
                { "Felt", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_AcousticFelt.mat") },
                { "OrangeGlow", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_HachimiOrangeGlow.mat") },
                { "GreenGlow", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_MungGreenGlow.mat") },
                { "OrangeSleeve", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_Sleeve_Orange.mat") },
                { "BtnOrange", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_Btn_HachimiOrange.mat") },
                { "GreenSleeve", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_Sleeve_Green.mat") },
            };

            // 1. Rebuild Hero_SoundboardPad in-place as 4x4 MPC deck at exact same world transform!
            GameObject oldSb = GameObject.Find("Hero_SoundboardPad");
            Vector3 sbPos = new Vector3(4.30f, 1.075f, 0.72f);
            Quaternion sbRot = Quaternion.Euler(0f, -90f, 0f);
            Transform sbParent = null;
            if (oldSb != null)
            {
                sbPos = oldSb.transform.position;
                sbRot = oldSb.transform.rotation;
                sbParent = oldSb.transform.parent;
                Object.DestroyImmediate(oldSb);
            }
            if (sbParent == null)
            {
                GameObject vr = GameObject.Find("VinylSystem");
                sbParent = vr != null ? vr.transform : null;
            }
            GameObject sbObj = SpawnHero("Hero_SoundboardPad", "Hero_SoundboardPad", sbParent, sbPos, sbRot, Vector3.one, mats, false);
            SetupSoundboardPad(sbObj, sbParent, mats);

            // 2. Fix all 2 remaining bar tabletop sign tilt angles to lean cleanly UPWARD (+16° / +14°)!
            int tiltFixes = 0;
            GameObject kioskHead = GameObject.Find("Bar_FreeUrlKiosk/Kiosk_TiltHead");
            if (kioskHead != null)
            {
                kioskHead.transform.localRotation = Quaternion.Euler(16f, 0f, 0f);
                EditorUtility.SetDirty(kioskHead);
                tiltFixes++;
            }
            GameObject qrHead = GameObject.Find("Bar_WebsiteQrCard/BarQr_TiltHead");
            if (qrHead != null)
            {
                qrHead.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);
                EditorUtility.SetDirty(qrHead);
                tiltFixes++;
            }
            GameObject omikujiHead = GameObject.Find("Omikuji_TiltHead");
            if (omikujiHead != null)
            {
                omikujiHead.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);
                EditorUtility.SetDirty(omikujiHead);
                tiltFixes++;
            }

            // 3b. Ensure Lounge_ChristmasTree fairy lights & star topper are non-static & wired (including GiftBox_Orange!)
            GameObject xmasTree = GameObject.Find("Lounge_ChristmasTree");
            if (xmasTree != null)
            {
                Transform fTf = xmasTree.transform.Find("Tree_FairyLights");
                Transform sTf = xmasTree.transform.Find("Tree_StarTopper");
                if (fTf != null) GameObjectUtility.SetStaticEditorFlags(fTf.gameObject, 0);
                if (sTf != null) GameObjectUtility.SetStaticEditorFlags(sTf.gameObject, 0);
                HachimiChristmasTree xCtrl = xmasTree.GetUdonSharpComponent<HachimiChristmasTree>();
                if (xCtrl != null)
                {
                    SerializedObject soX = new SerializedObject(xCtrl);
                    soX.FindProperty("fairyLightsRenderer").objectReferenceValue = fTf != null ? fTf.GetComponent<Renderer>() : null;
                    soX.FindProperty("starTopperRenderer").objectReferenceValue = sTf != null ? sTf.GetComponent<Renderer>() : null;
                    Transform[] gArr = { xmasTree.transform.Find("GiftBox_Orange"), xmasTree.transform.Find("GiftBox_Cream"), xmasTree.transform.Find("GiftBox_Green") };
                    SerializedProperty gProp = soX.FindProperty("giftBoxes");
                    gProp.arraySize = 3;
                    for (int gi = 0; gi < 3; gi++) gProp.GetArrayElementAtIndex(gi).objectReferenceValue = gArr[gi];
                    soX.ApplyModifiedPropertiesWithoutUndo();
                    UdonSharpEditorUtility.CopyProxyToUdon(xCtrl);
                    EditorUtility.SetDirty(xmasTree);
                }
            }

            // 3. Build / replace local Petite Avatar Step Platform on Bar Front Wall!
            GameObject oldStep = GameObject.Find("Bar_PetiteStepSystem");
            if (oldStep != null) Object.DestroyImmediate(oldStep);
            BuildBarPetiteStepPlatform(sbParent, mats);

            ApplyVrcSdkComplianceFixes(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            // 4. Final Review Gate: Math Geometry Clip Audit + 4-Angle Visual Review Captures!
            SceneGeometryAuditor.AuditCurrentScene();

            string shotDir = Path.Combine(Path.GetTempPath(), "HachimiWorld_ReviewShots");
            Directory.CreateDirectory(shotDir);
            CaptureReviewShot(Path.Combine(shotDir, "review_01_4x4_mpc_closeup.png"), new Vector3(3.48f, 1.48f, 0.72f), new Vector3(4.32f, 1.15f, 0.72f), 44f);
            CaptureReviewShot(Path.Combine(shotDir, "review_02_bar_signs_upward_tilt.png"), new Vector3(2.85f, 1.56f, 2.15f), new Vector3(4.25f, 1.24f, 2.15f), 58f);
            CaptureReviewShot(Path.Combine(shotDir, "review_03_bar_step_switch_off.png"), new Vector3(2.55f, 0.85f, 1.52f), new Vector3(3.93f, 0.62f, 1.52f), 50f);

            GameObject stepSys = GameObject.Find("Bar_PetiteStepSystem");
            Transform lowStepTf = stepSys != null ? stepSys.transform.Find("Bar_PetiteStep_Low35") : null;
            var hiddenStools = new List<GameObject>();
            for (int i = 0; i < 3; i++)
            {
                GameObject st = GameObject.Find($"BarStool_{i:00}");
                if (st != null) { st.SetActive(false); hiddenStools.Add(st); }
            }
            if (lowStepTf != null) lowStepTf.gameObject.SetActive(true);
            CaptureReviewShot(Path.Combine(shotDir, "review_04_bar_step_low35_on.png"), new Vector3(1.85f, 1.35f, 3.15f), new Vector3(3.45f, 0.32f, 1.75f), 54f);
            if (lowStepTf != null) lowStepTf.gameObject.SetActive(false);
            foreach (var st in hiddenStools) st.SetActive(true);
            CaptureReviewShot(Path.Combine(shotDir, "review_05_freeurl_kiosk_tilt.png"), new Vector3(3.35f, 1.48f, 3.65f), new Vector3(4.25f, 1.24f, 3.65f), 46f);

            Debug.Log($"[HachimiUpgrade] PATCH_4X4_DONE tiltFixes={tiltFixes} soundboard=4x4(16) barStep=installed");
        }

        private static void CaptureReviewShot(string fullPath, Vector3 camPos, Vector3 lookAt, float fov)
        {
            GameObject camObj = new GameObject("__TempReviewCam");
            Camera cam = camObj.AddComponent<Camera>();
            cam.transform.position = camPos;
            cam.transform.LookAt(lookAt);
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 120f;
            RenderTexture rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(camObj);
        }

        [MenuItem("HachimiWorld/Patch Hachimi Soundboard Clips In Scene")]
        public static void PatchSoundboardClipsInScene()
        {
            string[] clipPaths =
            {
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_Hachimi_00_Hachimi3x.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_Hachimi_01_Onameruto.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_Hachimi_02_Hayakunaru.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_Hachimi_03_ManboManbo.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_Hachimi_04_OmajiriManbo.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_Hachimi_05_HuaxiaManbo.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_Hachimi_06_Axiga.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_Hachimi_07_ZafuZafu.wav",
                "Assets/_HachimiWorld/Audio/Soundboard/Pad_Hachimi_08_DingDongJi.wav",
            };
            string[] labels =
            {
                "哈基米三连", "哈基米哦那咩路多", "哈压库那路",
                "曼波，曼波", "哦马吉里曼波", "华夏，曼波",
                "阿西噶阿西噶", "杂服杂服", "叮咚鸡",
            };

            AssetDatabase.Refresh();
            foreach (string path in clipPaths)
            {
                var importer = AssetImporter.GetAtPath(path) as AudioImporter;
                if (importer != null)
                {
                    importer.forceToMono = true;
                    importer.loadInBackground = false;
                    var sample = importer.defaultSampleSettings;
                    sample.loadType = AudioClipLoadType.DecompressOnLoad;
                    sample.compressionFormat = AudioCompressionFormat.Vorbis;
                    sample.quality = 0.70f;
                    importer.defaultSampleSettings = sample;
                    importer.SaveAndReimport();
                }
            }

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject sbObj = GameObject.Find("Hero_SoundboardPad");
            if (sbObj == null)
            {
                foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
                {
                    if (go != null && go.scene == scene && go.name == "Hero_SoundboardPad")
                    {
                        sbObj = go;
                        break;
                    }
                }
            }

            if (sbObj == null)
            {
                Debug.LogError("[HachimiSoundboard] PATCH_FAIL: Hero_SoundboardPad not found!");
                return;
            }

            SoundboardPad padCtrl = sbObj.GetUdonSharpComponent<SoundboardPad>();
            if (padCtrl == null)
            {
                Debug.LogError("[HachimiSoundboard] PATCH_FAIL: SoundboardPad UdonSharp component missing!");
                return;
            }

            int wiredClips = 0;
            int wiredPads = 0;
            SerializedObject soPad = new SerializedObject(padCtrl);
            SerializedProperty clipsProp = soPad.FindProperty("padClips");
            SerializedProperty labelsProp = soPad.FindProperty("padLabels");
            clipsProp.arraySize = 9;
            labelsProp.arraySize = 9;
            for (int i = 0; i < 9; i++)
            {
                AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(clipPaths[i]);
                if (clip != null) wiredClips++;
                clipsProp.GetArrayElementAtIndex(i).objectReferenceValue = clip;
                labelsProp.GetArrayElementAtIndex(i).stringValue = labels[i];

                Transform pad = sbObj.transform.Find($"Soundboard_Pad_{i:00}");
                if (pad != null)
                {
                    SimpleInteractButton btn = pad.gameObject.GetUdonSharpComponent<SimpleInteractButton>();
                    if (btn != null)
                    {
                        UdonBehaviour ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(btn);
                        if (ub != null)
                        {
                            ub.interactText = labels[i];
                            EditorUtility.SetDirty(ub);
                            wiredPads++;
                        }
                    }
                }
            }
            soPad.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(padCtrl);
            EditorUtility.SetDirty(sbObj);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"[HachimiSoundboard] PATCH_DONE wiredClips={wiredClips}/9 wiredPads={wiredPads}/9");
        }

        [MenuItem("HachimiWorld/Patch UI Copywriting In Scene")]
        public static void PatchCopywritingInScene()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            int textChanges = 0;
            int interactChanges = 0;

            var textMap = new Dictionary<string, string>
            {
                { "点击黑胶下方 ▶ 点播   ·   或抓起放上吧台唱机", "点击封面下方播放键点播，或拿起黑胶放置于吧台唱机" },
                { "⏸ 就绪 · 等待播放", "等待播放" },
                { "阁楼立镜 · 已关闭", "阁楼立镜：已关闭" },
                { "关灯模式 / 开灯  Lights Off", "开灯 / 关灯" },
                { "当前频道: 本周热榜 (A区)", "当前频道：本周热榜（A 区）" },
                { "♪ 随机抽一首", "随机抽一首" },
                { "3×3 音效打击垫  |  🔊 开启", "音效打击垫 · 已开启" },
                { "🔇 本地静音开关", "本地静音" },
                { "点击粘贴链接后回车...", "粘贴链接后按回车……" },
                { "粘贴音频/视频链接后回车，或点右侧播放", "输入音频或视频链接后按回车，或点击「播放」" },
                { "点击左侧签筒摇一签\n看看今晚的一句话", "摇动左侧签筒\n抽取今日一签" },
                { "摇铃 · 流星", "许愿铃" },
                { "当前到店 · 1 位乐迷", "当前在店 · 1 位访客" },
                { "氛围 · 深夜小酒馆  |  欢迎光临", "当前氛围：深夜小酒馆" },
                { "100万播放纪念", "100 万播放纪念" },
                { "♪ 打Call", "喝彩" },
                { "阁楼 · 明亮阅读", "阁楼灯光：明亮阅读" },
                { "正在同步本周热榜...", "正在同步本周热榜……" },
                { "社区贡献者  <color=#8C8275>·</color>  <color=#E8DFD2>加载中...</color>", "社区贡献者 · 加载中……" }
            };

            foreach (var txt in Resources.FindObjectsOfTypeAll<Text>())
            {
                if (txt == null || txt.gameObject.scene != scene) continue;
                string cur = txt.text ?? "";
                if (textMap.TryGetValue(cur, out string next))
                {
                    txt.text = next;
                    EditorUtility.SetDirty(txt);
                    textChanges++;
                }
                else if (cur.StartsWith("#") && cur.EndsWith(" 加载中..."))
                {
                    txt.text = cur.Substring(0, cur.Length - 3) + "……";
                    EditorUtility.SetDirty(txt);
                    textChanges++;
                }
            }

            foreach (var ub in Resources.FindObjectsOfTypeAll<UdonBehaviour>())
            {
                if (ub == null || ub.gameObject.scene != scene) continue;
                string cur = ub.interactText ?? "";
                string next = cur;
                if (cur == "坐下休息 / Sit") next = "入座";
                else if (cur == "开关阁楼星空灯") next = "开关星空投影";
                else if (cur.StartsWith("♪ ")) next = cur.Substring(2);
                if (next != cur)
                {
                    ub.interactText = next;
                    EditorUtility.SetDirty(ub);
                    interactChanges++;
                }
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"[HachimiCopywriting] PATCH_DONE textChanges={textChanges} interactChanges={interactChanges}");
        }

        [MenuItem("HachimiWorld/Patch Playback Reliability In Scene")]
        public static void ApplyPlaybackReliabilityPatch()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            TVManager tv = Object.FindObjectOfType<TVManager>(true);
            if (tv == null)
            {
                Debug.LogError("[HachimiPlaybackPatch] TVManager not found in MainLounge.unity!");
                return;
            }
            SerializedObject so = new SerializedObject(tv);
            SetFloatIfFound(so, "bufferDelayAfterLoad", 0.0f);
            SetFloatIfFound(so, "maxAllowedLoadingTime", 30.0f);
            SetBoolIfFound(so, "retryUsingAlternateUrl", false);
            SetBoolIfFound(so, "preferAlternateUrlForQuest", false);
            SerializedProperty retryProp = so.FindProperty("defaultRetryCount");
            if (retryProp != null) retryProp.intValue = 0;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(tv);
            EditorUtility.SetDirty(tv);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[HachimiPlaybackPatch] PATCH_DONE maxAllowedLoadingTime=30 bufferDelayAfterLoad=0 retryUsingAlternateUrl=false preferAlternateUrlForQuest=false defaultRetryCount=0");
        }

        private static void SetupPlayerToastSystem(Transform systemsRoot)
        {
            if (systemsRoot == null)
            {
                GameObject found = GameObject.Find("06_VRChat_Systems");
                if (found != null) systemsRoot = found.transform;
            }
            if (systemsRoot == null) return;

            // Remove any prior instance cleanly
            Transform existingSys = systemsRoot.Find("PlayerToast_System");
            if (existingSys != null) UnityEngine.Object.DestroyImmediate(existingSys.gameObject);
            Transform existingRig = systemsRoot.Find("PlayerToast_HudRig");
            if (existingRig != null) UnityEngine.Object.DestroyImmediate(existingRig.gameObject);

            // Configure crisp Sprite importers for Style B feathered backdrop + 4-point sparkle diamond
            string backdropPath = "Assets/_HachimiWorld/Textures/UI/ToastBackdrop_MinimalB.png";
            string diamondPath = "Assets/_HachimiWorld/Textures/UI/ToastDiamond_Glyph.png";
            foreach (string texPath in new[] { backdropPath, diamondPath })
            {
                TextureImporter ti = AssetImporter.GetAtPath(texPath) as TextureImporter;
                if (ti != null)
                {
                    ti.textureType = TextureImporterType.Sprite;
                    ti.spriteImportMode = SpriteImportMode.Single;
                    ti.sRGBTexture = true;
                    ti.alphaIsTransparency = true;
                    ti.wrapMode = TextureWrapMode.Clamp;
                    ti.filterMode = FilterMode.Bilinear;
                    ti.mipmapEnabled = false;
                    ti.maxTextureSize = 1024;
                    ti.textureCompression = TextureImporterCompression.Uncompressed;
                    ti.SaveAndReimport();
                }
            }

            // Configure low-latency mono PCM importer for Sfx_PlayerToast_Ding.wav (24 KB)
            string dingPath = "Assets/_HachimiWorld/Audio/SFX/Sfx_PlayerToast_Ding.wav";
            AudioImporter ai = AssetImporter.GetAtPath(dingPath) as AudioImporter;
            if (ai != null)
            {
                ai.forceToMono = true;
                ai.loadInBackground = false;
                AudioImporterSampleSettings ss = ai.defaultSampleSettings;
                ss.loadType = AudioClipLoadType.DecompressOnLoad;
                ss.compressionFormat = AudioCompressionFormat.PCM;
                ai.defaultSampleSettings = ss;
                ai.SaveAndReimport();
            }

            Sprite backdropSprite = AssetDatabase.LoadAssetAtPath<Sprite>(backdropPath);
            Sprite diamondSprite = AssetDatabase.LoadAssetAtPath<Sprite>(diamondPath);
            AudioClip dingClip = AssetDatabase.LoadAssetAtPath<AudioClip>(dingPath);
            Font chineseFont = AssetDatabase.LoadAssetAtPath<Font>("Assets/_HachimiWorld/Fonts/LXGWWenKaiLite-Medium.ttf");
            if (chineseFont == null) chineseFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            Material matToastCard = CreateCustomShaderMat("Mat_PlayerToast_Card", "HachimiWorld/OverlayUIToast");
            matToastCard.SetColor("_Color", Color.white);
            EditorUtility.SetDirty(matToastCard);

            Material matToastText = CreateCustomShaderMat("Mat_PlayerToast_Text", "HachimiWorld/OverlayUIText");
            matToastText.SetColor("_Color", Color.white);
            EditorUtility.SetDirty(matToastText);

            // 1. Always-active controller + 2D local AudioSource
            GameObject sysObj = new GameObject("PlayerToast_System");
            sysObj.transform.SetParent(systemsRoot, false);
            sysObj.transform.localPosition = Vector3.zero;
            sysObj.transform.localRotation = Quaternion.identity;

            AudioSource chimeSrc = sysObj.AddComponent<AudioSource>();
            chimeSrc.playOnAwake = false;
            chimeSrc.loop = false;
            chimeSrc.spatialBlend = 0f; // 2D local chime audible everywhere in lounge, loft & 404 room
            chimeSrc.volume = 1.0f;
            chimeSrc.clip = dingClip;

            // 2. Style B: Borderless Minimal Floating Subtitle HUD Rig (inactive at rest)
            GameObject hudRig = new GameObject("PlayerToast_HudRig");
            hudRig.transform.SetParent(systemsRoot, false);
            hudRig.transform.position = new Vector3(0f, 10f, 0f);
            hudRig.transform.rotation = Quaternion.identity;

            GameObject canvasObj = new GameObject("Toast_Canvas");
            canvasObj.transform.SetParent(hudRig.transform, false);
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            RectTransform cRt = canvasObj.GetComponent<RectTransform>();
            cRt.sizeDelta = new Vector2(460f, 76f);
            cRt.localPosition = Vector3.zero;
            cRt.localRotation = Quaternion.identity;
            cRt.localScale = new Vector3(0.00068f, 0.00068f, 0.00068f);

            // Borderless feathered warm mist + fading champagne hairline divider
            GameObject bgObj = new GameObject("Toast_CardBg");
            bgObj.transform.SetParent(canvasObj.transform, false);
            Image bgImg = bgObj.AddComponent<Image>();
            bgImg.sprite = backdropSprite;
            bgImg.type = Image.Type.Simple;
            bgImg.material = matToastCard;
            bgImg.color = Color.white;
            bgImg.raycastTarget = false;
            RectTransform bgRt = bgObj.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;

            // Centered horizontal row: [4-point diamond] + [Main subtitle line]
            GameObject rowObj = new GameObject("Toast_MainRow");
            rowObj.transform.SetParent(canvasObj.transform, false);
            RectTransform rowRt = rowObj.AddComponent<RectTransform>();
            rowRt.anchorMin = new Vector2(0.5f, 0.5f);
            rowRt.anchorMax = new Vector2(0.5f, 0.5f);
            rowRt.anchoredPosition = new Vector2(0f, 13f);
            rowRt.sizeDelta = new Vector2(440f, 30f);
            HorizontalLayoutGroup hlg = rowObj.AddComponent<HorizontalLayoutGroup>();
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.spacing = 9f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = false;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            // 4-point sparkle diamond (warm orange on join, fresh green on leave)
            GameObject barObj = new GameObject("Toast_DiamondIcon");
            barObj.transform.SetParent(rowObj.transform, false);
            Image barImg = barObj.AddComponent<Image>();
            barImg.sprite = diamondSprite;
            barImg.type = Image.Type.Simple;
            barImg.material = matToastCard;
            barImg.color = new Color(1.0f, 0.494f, 0.196f, 1.0f);
            barImg.raycastTarget = false;
            RectTransform barRt = barObj.GetComponent<RectTransform>();
            barRt.sizeDelta = new Vector2(13f, 13f);
            LayoutElement barLe = barObj.AddComponent<LayoutElement>();
            barLe.minWidth = 13f;
            barLe.preferredWidth = 13f;
            barLe.minHeight = 13f;
            barLe.preferredHeight = 13f;

            // Main broadcast line (auto-width inside centered row)
            GameObject mainObj = new GameObject("Toast_MainLine");
            mainObj.transform.SetParent(rowObj.transform, false);
            Text mainTxt = mainObj.AddComponent<Text>();
            mainTxt.font = chineseFont;
            mainTxt.fontSize = 20;
            mainTxt.fontStyle = FontStyle.Normal;
            mainTxt.alignment = TextAnchor.MiddleCenter;
            mainTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            mainTxt.verticalOverflow = VerticalWrapMode.Overflow;
            mainTxt.material = matToastText;
            mainTxt.color = new Color(0.988f, 0.965f, 0.925f, 1.0f);
            mainTxt.text = "呀扣Yaco 加入了房间";
            mainTxt.raycastTarget = false;
            RectTransform mainRt = mainObj.GetComponent<RectTransform>();
            mainRt.sizeDelta = new Vector2(240f, 28f);

            // Sub line cleanly centered below fading champagne hairline
            GameObject subObj = new GameObject("Toast_SubLine");
            subObj.transform.SetParent(canvasObj.transform, false);
            Text subTxt = subObj.AddComponent<Text>();
            subTxt.font = chineseFont;
            subTxt.fontSize = 13;
            subTxt.fontStyle = FontStyle.Normal;
            subTxt.alignment = TextAnchor.MiddleCenter;
            subTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            subTxt.verticalOverflow = VerticalWrapMode.Overflow;
            subTxt.material = matToastText;
            subTxt.color = new Color(0.855f, 0.800f, 0.729f, 0.92f);
            subTxt.text = "当前在线 6 人";
            subTxt.raycastTarget = false;
            RectTransform subRt = subObj.GetComponent<RectTransform>();
            subRt.anchorMin = new Vector2(0.5f, 0.5f);
            subRt.anchorMax = new Vector2(0.5f, 0.5f);
            subRt.anchoredPosition = new Vector2(0f, -18f);
            subRt.sizeDelta = new Vector2(360f, 22f);

            hudRig.SetActive(false);

            HachimiPlayerToast toast = sysObj.AddUdonSharpComponent<HachimiPlayerToast>();
            SerializedObject so = new SerializedObject(toast);
            so.FindProperty("hudRoot").objectReferenceValue = hudRig;
            so.FindProperty("cardBackgroundImage").objectReferenceValue = bgImg;
            so.FindProperty("accentBarImage").objectReferenceValue = barImg;
            so.FindProperty("iconGlyphText").objectReferenceValue = null;
            so.FindProperty("mainLineText").objectReferenceValue = mainTxt;
            so.FindProperty("subLineText").objectReferenceValue = subTxt;
            so.FindProperty("chimeAudio").objectReferenceValue = chimeSrc;
            so.FindProperty("dingClip").objectReferenceValue = dingClip;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(toast);
            EditorUtility.SetDirty(toast);
            EditorUtility.SetDirty(sysObj);
            EditorUtility.SetDirty(hudRig);
        }

        [MenuItem("HachimiWorld/Patch Player Join-Leave Toast In Scene")]
        public static void ApplyPlayerToastPatchBatch()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            EnsureAllUdonSharpProgramAssets();

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject sysRoot = GameObject.Find("06_VRChat_Systems");
            if (sysRoot == null)
            {
                Debug.LogError("[HachimiToastPatch] 06_VRChat_Systems not found in MainLounge.unity!");
                return;
            }

            SetupPlayerToastSystem(sysRoot.transform);

            // Capture a real 1280x720 desktop-FOV preview of the floating Toast in the lounge!
            Transform hudRig = sysRoot.transform.Find("PlayerToast_HudRig");
            if (hudRig != null)
            {
                Vector3 camPos = new Vector3(0.0f, 1.58f, -1.65f);
                Quaternion camRot = Quaternion.LookRotation((new Vector3(0.0f, 1.55f, 3.6f) - camPos).normalized, Vector3.up);
                hudRig.gameObject.SetActive(true);
                hudRig.position = camPos + camRot * new Vector3(0f, 0.335f, 0.72f);
                hudRig.rotation = camRot;
                Canvas.ForceUpdateCanvases();

                GameObject camObj = new GameObject("TempToastPreviewCam");
                Camera cam = camObj.AddComponent<Camera>();
                cam.transform.position = camPos;
                cam.transform.rotation = camRot;
                cam.fieldOfView = 60f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 120f;
                RenderTexture rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                Texture2D shot = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                shot.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                shot.Apply();
                RenderTexture.active = null;
                cam.targetTexture = null;
                string previewOut = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".local", "player_toast_preview.png"));
                Directory.CreateDirectory(Path.GetDirectoryName(previewOut));
                File.WriteAllBytes(previewOut, shot.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(shot);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(camObj);

                // Restore inactive resting state before saving scene
                hudRig.position = new Vector3(0f, 10f, 0f);
                hudRig.rotation = Quaternion.identity;
                hudRig.gameObject.SetActive(false);
                Debug.Log($"[HachimiToastPatch] PREVIEW_SAVED={previewOut}");
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            var gate = SceneGeometryAuditor.RunFullSceneAudit(true);
            Debug.Log($"[HachimiToastPatch] PATCH_DONE HARD_GATE={(gate.Passed ? "PASS" : "FAIL")} Props={gate.PropsAudited} Clips={gate.Clips} Floats={gate.Floats} Overhangs={gate.Overhangs} Sunks={gate.Sunks} BadTilts={gate.BadTilts}");
        }

        [MenuItem("HachimiWorld/Patch Guest Log Board In Scene")]
        public static void ApplyGuestLogBoardPatchBatch()
        {
            // NOTE: Do NOT call AssetDatabase.Refresh(ForceSynchronousImport) here — Unity already imported and
            // compiled UdonSharp cleanly on batchmode startup; calling Refresh triggers an off-main-thread
            // ResetAssemblyCaches -> GetAllRegisteredPackages crash inside UdonSharpCompilerV1.
            EnsureAllUdonSharpProgramAssets();

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject decorRoot = GameObject.Find("02_Decor_And_Furniture");
            EnvironmentController envCtrl = Object.FindObjectOfType<EnvironmentController>(true);
            if (decorRoot == null)
            {
                Debug.LogError("[HachimiGuestLog] 02_Decor_And_Furniture not found!");
                return;
            }

            GameObject oldPlaque = GameObject.Find("Entrance_GuestCounterPlaque");
            if (oldPlaque != null) UnityEngine.Object.DestroyImmediate(oldPlaque);

            var mats = new Dictionary<string, Material>
            {
                { "DarkWood", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_DarkWood.mat") },
                { "Brass", AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_Brass.mat") },
            };
            if (mats["DarkWood"] == null) mats["DarkWood"] = CreateColorMat("Mat_DarkWood", "#2B221A", 0.04f, 0.34f);
            if (mats["Brass"] == null) mats["Brass"] = CreateColorMat("Mat_Brass", "#C8A055", 0.84f, 0.72f);

            HachimiGuestCounter counter = SetupGuestCounterPlaque(decorRoot.transform, envCtrl, mats);
            if (envCtrl != null && counter != null)
            {
                SerializedObject soEnv = new SerializedObject(envCtrl);
                SerializedProperty gcProp = soEnv.FindProperty("guestCounter");
                if (gcProp != null)
                {
                    gcProp.objectReferenceValue = counter;
                    soEnv.ApplyModifiedPropertiesWithoutUndo();
                    UdonSharpEditorUtility.CopyProxyToUdon(envCtrl);
                    EditorUtility.SetDirty(envCtrl);
                }
            }

            // Temporarily populate ALL 10 full sample rows (including max-width truncated CJK/Latin names)
            // ONLY for visual QA verification screenshots to prove row 10 sits cleanly above the bottom brass rule!
            Text bodyTxt = counter != null ? counter.transform.Find("GuestCounter_LogBody")?.GetComponentInChildren<Text>(true) : null;
            Text countTxt = counter != null ? counter.transform.Find("GuestCounter_CountText")?.GetComponentInChildren<Text>(true) : null;
            Text footTxt = counter != null ? counter.transform.Find("GuestCounter_FooterStats")?.GetComponentInChildren<Text>(true) : null;
            if (bodyTxt != null)
            {
                bodyTxt.text =
                    "<color=#8C8275>21:38</color>  <color=#FF7E32>◆</color>  <color=#F6F0E6>呀扣Yaco</color>  <color=#A89E92>加入了房间</color>\n" +
                    "<color=#8C8275>21:35</color>  <color=#94C33E>◆</color>  <color=#D4CBBF>W溶于水W</color>  <color=#857B70>离开了房间</color>\n" +
                    "<color=#8C8275>21:31</color>  <color=#FF7E32>◆</color>  <color=#F6F0E6>曼波小黑胶店长…</color>  <color=#A89E92>加入了房间</color>\n" +
                    "<color=#8C8275>21:24</color>  <color=#FF7E32>◆</color>  <color=#F6F0E6>HachimiFan_99</color>  <color=#A89E92>加入了房间</color>\n" +
                    "<color=#8C8275>21:18</color>  <color=#94C33E>◆</color>  <color=#D4CBBF>深夜听歌人</color>  <color=#857B70>离开了房间</color>\n" +
                    "<color=#8C8275>21:12</color>  <color=#FF7E32>◆</color>  <color=#F6F0E6>东海帝王</color>  <color=#A89E92>加入了房间</color>\n" +
                    "<color=#8C8275>21:08</color>  <color=#94C33E>◆</color>  <color=#D4CBBF>基米黑胶收藏家…</color>  <color=#857B70>离开了房间</color>\n" +
                    "<color=#8C8275>21:04</color>  <color=#FF7E32>◆</color>  <color=#F6F0E6>Vinyl_Lover07</color>  <color=#A89E92>加入了房间</color>\n" +
                    "<color=#8C8275>20:59</color>  <color=#FF7E32>◆</color>  <color=#F6F0E6>叮咚鸡一号</color>  <color=#A89E92>加入了房间</color>\n" +
                    "<color=#8C8275>20:51</color>  <color=#94C33E>◆</color>  <color=#D4CBBF>雨夜小酒馆常客…</color>  <color=#857B70>离开了房间</color>";
            }
            if (countTxt != null) countTxt.text = "当前在线 5 人  ·  深夜小酒馆";
            if (footTxt != null) footTxt.text = "本场累计到访 10 人次  ·  保留最近 10 条";
            Canvas.ForceUpdateCanvases();

            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".local", "guestlog_qa"));
            Directory.CreateDirectory(outDir);

            // Capture front hero shot + full South Entrance wall context + explicit wall-parallel grazing side shot + 3-angle forensic triplet!
            CaptureReviewShot(Path.Combine(outDir, "guestlog_front_hero.png"),
                new Vector3(-2.78f, 1.66f, -3.55f), new Vector3(-2.78f, 1.66f, -4.95f), 42f);
            CaptureReviewShot(Path.Combine(outDir, "guestlog_south_wall_context.png"),
                new Vector3(-2.90f, 1.62f, -2.55f), new Vector3(-2.90f, 1.60f, -4.95f), 58f);
            CaptureReviewShot(Path.Combine(outDir, "guestlog_wall_grazing_side.png"),
                new Vector3(-1.96f, 1.66f, -4.83f), new Vector3(-2.78f, 1.66f, -4.97f), 42f);
            SceneGeometryAuditor.CaptureForensicTriplet("Entrance_GuestCounterPlaque", outDir, 1280, 720);

            // Restore clean default runtime text before saving scene
            if (bodyTxt != null) bodyTxt.text = "<color=#7E756B>暂无进出记录……</color>";
            if (countTxt != null) countTxt.text = "当前在线 1 人  ·  深夜小酒馆";
            if (footTxt != null) footTxt.text = "本场累计到访 1 人次  ·  保留最近 10 条";

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            var gate = SceneGeometryAuditor.RunFullSceneAudit(true);
            Debug.Log($"[HachimiGuestLog] PATCH_DONE HARD_GATE={(gate.Passed ? "PASS" : "FAIL")} Props={gate.PropsAudited} Clips={gate.Clips} Floats={gate.Floats} Overhangs={gate.Overhangs} Sunks={gate.Sunks} BadTilts={gate.BadTilts} OutDir={outDir}");
            if (!gate.Passed)
            {
                foreach (string fl in gate.FailureLines) Debug.LogError($"[HachimiGuestLog] FAIL: {fl}");
            }
        }

        private static void WriteResult(string text)
        {
            try
            {
                File.AppendAllText(ResultPath, $"[{DateTime.Now:HH:mm:ss}] {text}\n");
            }
            catch { }
        }
    }
}
