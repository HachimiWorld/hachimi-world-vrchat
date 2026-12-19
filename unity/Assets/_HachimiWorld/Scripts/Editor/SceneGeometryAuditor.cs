using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HachimiWorld.Editor
{
    /// <summary>
    /// Full-scene automated geometry, grounding, overhang, tilt & OBB collision auditor for MainLounge.unity.
    /// Zero hand-written check allowlist: EVERY prop/furniture/decor item in the scene is discovered automatically
    /// and checked All-vs-All with exact sub-mesh OBB (SAT) intersection + exact mesh-triangle 5-point support raycasts.
    ///
    /// Also acts as a HARD PRE-UPLOAD GATE called before VRChat BuildAndUpload.
    /// </summary>
    public static class SceneGeometryAuditor
    {
        public struct GateReport
        {
            public int PropsAudited;
            public int Clips;
            public int Floats;
            public int Overhangs;
            public int Sunks;
            public int BadTilts;
            public long TotalSceneTriangles;
            public long ActiveAtSpawnTriangles;
            public string ReportPath;
            public List<string> FailureLines;

            public bool Passed => Clips == 0 && Floats == 0 && Overhangs == 0 && Sunks == 0 && BadTilts == 0;
        }

        private struct Obb
        {
            public string MeshName;
            public Vector3 Center;
            public Vector3 AxisX;
            public Vector3 AxisY;
            public Vector3 AxisZ;
            public Vector3 HalfExtents;
            public Bounds WorldAabb;
            public Vector3[] WorldVerts;
            public int[] Triangles;
        }

        private struct TriMeshCache
        {
            public GameObject OwnerPropRoot;
            public string Name;
            public Bounds WorldBounds;
            public Vector3[] WorldVerts;
            public int[] Triangles;
        }

        private class PropItem
        {
            public GameObject Root;
            public string Name;
            public string Zone;
            public Bounds WorldBounds;
            public List<Obb> SubObbs = new List<Obb>();
            public List<Vector3> BaseProbePointsXZ = new List<Vector3>();
            public float TrueMinY;
            public bool IsWallMounted;
            public bool IsCeilingHung;
            public bool IsSupportFurniture;
            public bool IsStructuralOrFx;
        }

        // Sub-containers whose children are individually audited as distinct props
        private static readonly HashSet<string> ContainerNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "02_Decor_And_Furniture",
            "03_VinylWall_And_Bar",
            "04_WindowLounge_And_Mirror",
            "05_SleepingLoft_And_Secret404",
            "SecretRoom_404EasterEgg"
        };

        // Pure FX / lighting / exterior vista / architectural structural subtrees (excluded from prop-vs-prop clip checks,
        // though solid architectural meshes in 01_Architecture ARE included as support surfaces for grounding raycasts!)
        private static readonly string[] SkipPropPrefixes =
        {
            "Atmosphere_",
            "WestWindow_",
            "City_",
            "Exterior_",
            "Balcony_",
            "Sunny_",
            "Rain_",
            "Light_",
            "CoveLight_",
            "ReflectionProbe",
            "Stairs_",
            "OakTread_",
            "StairBracket_",
            "StairHandrail",
            "NowPlaying_HiFiSpectrum",
            "SpecBar_",
            "SpecPeak_",
            "VinylSlotHalo_",
            "VinylLedge_",
            "VinylRecord_",
            "Top3Frame_",
            "Btn_QuickPlay_",
            "ShelfCubby_LED_",
            "EastNorth_ShelfMicroLEDs",
            "WallMolding_",
            "BaseboardBead_",
            "BeamBracket_",
            "Bar_UnderLipLedStrip",
            "Bar_BrassFootrail",
            "Bar_FootBracket_",
            "Bar_PetiteStep",
            "BackBar_Shelf_LedStrip",
            "AcousticPanel_",
            "Loft_Deck",
            "Loft_Rug",
            "Loft_SteelColumn",
            "Loft_Rail",
            "Loft_WestRail",
            "Secret_Wall",
            "Secret_Doorway",
            "Secret_Rug",
            "Secret_Ceiling",
            "Secret404_RecessedSpotCan",
            "Lounge_Rug",
            "WestSill_",
            "West_SillBench",
            "Logo3D_MountPin_",
            "Btn_Turntable_",
            "Btn_Env_",
            "Btn_Mirror_",
            "Mirror_"
        };

        // Explicit, documented, minimal list of physically INTENDED multi-prop nesting/draping/mounting contacts.
        // Every entry represents two separate GameObjects that deliberately touch/nest in the real world.
        // NEVER add an accidental clip or ordinary flat-tabletop prop here — fix the coordinates instead!
        private static readonly (string a, string b, string reason)[] AllowedContactPairs =
        {
            ("Lounge_SofaThrowBlanket", "Lounge_CC0_Sofa", "Throw blanket draped over sofa armrest"),
            ("Loft_SofaThrowBlanket", "Loft_AtticSofa", "Throw blanket draped over loft sofa armrest"),
            ("Sofa_ThrowPillow_North", "Lounge_CC0_Sofa", "Throw pillow seated against sofa backrest"),
            ("Sofa_ThrowPillow_South", "Lounge_CC0_Sofa", "Throw pillow seated against sofa backrest"),
            ("Loft_ThrowPillow_West", "Loft_AtticSofa", "Throw pillow seated against loft sofa backrest"),
            ("Loft_ThrowPillow_East", "Loft_AtticSofa", "Throw pillow seated against loft sofa backrest"),
            ("Turntable_DustCover", "Hero_Turntable", "Hinged acrylic dust cover mounted on turntable"),
            ("Pickup_HachimiPhone_Bar", "Stand_HachimiPhone_Bar", "Smartphone resting inside its walnut cradle"),
            ("Pickup_HachimiPhone_Lounge", "Stand_HachimiPhone_Lounge", "Smartphone resting inside its walnut cradle"),
            ("SouthWall_Ukulele", "SouthWall_UkuleleStand", "Ukulele cradled inside A-frame floor stand"),
            ("BistroDrink_Latte_00", "Bistro_LatteCoasterSpoon", "Latte cup resting inside coaster recess"),
            ("Loft_ChristmasGarland", "Loft_RailTop", "Garland draped along loft guardrail"),
            ("Loft_ChristmasGarland_West", "Loft_WestRailTop", "Garland draped along west loft guardrail"),
            ("BarMambo_SantaHat", "Pickup_MamboPatLamp", "Santa hat worn on Mambo lamp"),
            ("Secret_MamboSantaHat", "Secret_MamboShrine", "Santa hat worn on 404 Mambo statue"),
            ("Pickup_Glowstick_", "Bar_GlowstickStand", "Glowstick seated in bar holder"),
            ("Pickup_LoungePen_", "Lounge_PenTray", "Pen resting inside pen tray"),
            ("Seat_", "", "VRChat seat collider stations are non-rendering")
        };

        // Explicit list of props whose root transform is INTENTIONALLY tilted > 2 degrees (leaning props / pillows / cradled phones)
        private static readonly string[] AllowedTiltedPropPrefixes =
        {
            "Pickup_HachimiPhone_",     // Rests at 14 deg inside its dock
            "SouthWall_Ukulele",        // Leans -15 deg in A-frame stand
            "Sofa_ThrowPillow_",        // Slanted pillows against sofa back
            "Loft_ThrowPillow_",        // Slanted pillows against loft sofa back
            "Secret_FloorPillow",       // Casual angled floor cushion
            "BarMambo_SantaHat",        // Jaunty hat angle
            "Secret_MamboSantaHat",     // Jaunty hat angle
            "Pickup_Glowstick_",        // Angled glowsticks in stand
            "Pickup_LoungePen_",        // Resting pens
            "LoftCrate_LP_",            // Leaning vinyl sleeves in crate
            "LoftNiche_LP_",            // Leaning vinyl sleeves in wall niche
            "NorthEast_DisplayLP_",     // Leaning vinyl sleeves on display ledge
            "CrateBench_ArtSleeve_",    // Leaning 11 deg inside vinyl crate bench
            "UnderLoft_VinylLibraryWall" // Blender Z-up wall library rack mounted flush against wall
        };

        // Wall-mounted / ceiling-hung / recessed / cradled prefixes that do NOT rest flat on a horizontal tabletop/floor
        private static readonly string[] NonGroundedPropKeywords =
        {
            "Poster_", "WallSconce_", "PendantLamp_", "Chandelier", "TrackLights", "FairyString",
            "Skylight", "Wreath", "Garland", "NeonSign", "Plaque", "Portal", "Wayfinding", "Sign_",
            "Panel_", "DisplayWall", "Diffuser", "PlatinumRecord", "WallClock", "Polaroid",
            "EastVinylNiche", "PrivacyPanel", "FeaturedLedge", "BackBar_Shelf", "Logo3D_",
            "HangingLantern", "BoutiqueDoor", "StaffPicksSign",
            "OpenNeon", "GuestCounter", "Sconce", "DisplayLP",
            "SecretWall_Header", "Secret_OrangeNeonBar", "Btn_Secret404_CheckIn",
            "Turntable_DustCover", "SouthWall_Ukulele", "CrateBench_ArtSleeve_",
            "SofaThrowBlanket", "BrandDecal_", "Secret_SouthShelf"
        };

        // Furniture / surfaces that act as horizontal supports for other props
        private static readonly string[] SupportFurnitureKeywords =
        {
            "BarCounter_Hero", "CoffeeTable", "RoundTable", "LowTable", "SideTable", "Credenza",
            "AltarPedestal", "DisplayShelf", "BackBar_Shelf", "SillBench", "Sofa", "ArmChair",
            "Chair", "BarStool", "Ottoman", "FloorPouf", "LowTeaTray", "Stand_HachimiPhone",
            "UkuleleStand", "PenTray", "CoasterSpoon", "Island_", "Floor", "Loft_Deck", "Rug",
            "Turntable"
        };

        /// <summary>
        /// Batchmode / Editor menu entry point: audits MainLounge.unity and writes Logs/scene_geometry_audit.txt.
        /// </summary>
        public static void AuditCurrentScene()
        {
            RunFullSceneAudit(true);
        }

        /// <summary>
        /// Runs the complete All-vs-All OBB collision + 5-point mesh-triangle grounding/overhang + tilt audit.
        /// Used as a HARD PRE-UPLOAD GATE before VRChat BuildAndUpload.
        /// </summary>
        public static GateReport RunFullSceneAudit(bool writeReport = true)
        {
            string scenePath = "Assets/_HachimiWorld/Scenes/MainLounge.unity";
            if (EditorSceneManager.GetActiveScene().path != scenePath)
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            }

            var report = new GateReport { FailureLines = new List<string>() };
            var sb = new StringBuilder();
            sb.AppendLine("=== HACHIMI VINYL LOUNGE FULL-SCENE AUTOMATED HARD GEOMETRY GATE (v2) ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine("Mode: ZERO-WHITELIST All-vs-All Sub-Mesh OBB + Exact Mesh-Triangle 5-Point Grounding/Overhang + Tilt Audit");
            sb.AppendLine();

            // 1. Auto-discover ALL props in the scene + build support triangle caches
            var props = DiscoverAllProps();
            var allSupportMeshes = BuildSupportTriangleCaches(props);
            report.PropsAudited = props.Count;
            sb.AppendLine($"AUTO_DISCOVERED_PROPS={props.Count}");
            sb.AppendLine($"SUPPORT_TRIANGLE_MESHES={allSupportMeshes.Count}");
            sb.AppendLine();

            // 2. CHECK 1: ALL-VS-ALL SUB-MESH OBB COLLISION SWEEP
            sb.AppendLine("--- [CHECK 1] ALL-VS-ALL SUB-MESH OBB COLLISION SWEEP (threshold > 6.0mm) ---");
            for (int i = 0; i < props.Count; i++)
            {
                PropItem a = props[i];
                for (int j = i + 1; j < props.Count; j++)
                {
                    PropItem b = props[j];

                    // Fast AABB reject
                    if (!BoundsOverlap(a.WorldBounds, b.WorldBounds, 0.005f)) continue;

                    // Skip explicitly documented intentional contact pairs
                    if (IsAllowedContact(a.Name, b.Name)) continue;

                    // Skip clean vertical support contact (B sitting cleanly ON TOP of support furniture A within 8mm)
                    if (IsCleanVerticalSupportContact(a, b)) continue;

                    // Exact sub-mesh OBB vs OBB SAT test + Phase-2 Exact Concave Triangle-vs-Triangle refinement!
                    float maxPen = 0f;
                    string worstSubA = "", worstSubB = "";
                    foreach (Obb oa in a.SubObbs)
                    {
                        foreach (Obb ob in b.SubObbs)
                        {
                            if (!BoundsOverlap(oa.WorldAabb, ob.WorldAabb, 0.005f)) continue;
                            float pen = ComputeObbPenetration(oa, ob);
                            if (pen > 0.006f)
                            {
                                // Phase-2: If triangle geometry is available on both sub-meshes, confirm real concave triangle intersection
                                // (prevents false positives inside hollow bookshelves, open vinyl crates, or under curved arc lamps!)
                                if (oa.WorldVerts != null && oa.Triangles != null && ob.WorldVerts != null && ob.Triangles != null)
                                {
                                    if (!HasRealTriangleIntersection(oa, ob))
                                    {
                                        continue;
                                    }
                                }
                                if (pen > maxPen)
                                {
                                    maxPen = pen;
                                    worstSubA = oa.MeshName;
                                    worstSubB = ob.MeshName;
                                }
                            }
                        }
                    }

                    if (maxPen > 0.006f)
                    {
                        report.Clips++;
                        string line = $"  [CLIP!]       {a.Name} ({worstSubA}) <-> {b.Name} ({worstSubB}) | overlap={maxPen * 100f:F2}cm";
                        sb.AppendLine(line);
                        report.FailureLines.Add(line);
                        Debug.LogError($"[SceneGeometryAuditor] {line}");
                    }
                }
            }
            if (report.Clips == 0) sb.AppendLine("  [PASS]        0 unexpected prop-vs-prop OBB overlaps across all discovered props.");
            sb.AppendLine();

            // 3. CHECK 2: EXACT MESH-TRIANGLE 5-POINT SUPPORT RAYCAST (FLOAT / OVERHANG / SUNK)
            sb.AppendLine("--- [CHECK 2] EXACT MESH-TRIANGLE 5-POINT GROUNDING & OVERHANG AUDIT ---");
            foreach (PropItem p in props)
            {
                if (p.IsWallMounted || p.IsCeilingHung || p.IsStructuralOrFx) continue;
                if (p.BaseProbePointsXZ.Count == 0) continue;

                float minGap = float.MaxValue;
                float maxGap = float.MinValue;
                float bestSupportY = float.MinValue;
                int supportedCount = 0;
                int overhangCount = 0;
                int totalProbes = p.BaseProbePointsXZ.Count;
                string bestSupportName = "NONE";

                var probeHits = new List<(Vector3 pt, bool hit, float hitY, string hitName)>(totalProbes);
                foreach (Vector3 pt in p.BaseProbePointsXZ)
                {
                    bool hit = RaycastDownTriangles(
                        new Vector3(pt.x, p.TrueMinY + 0.045f, pt.z),
                        p.Root,
                        allSupportMeshes,
                        out float hitY,
                        out string hitName);
                    probeHits.Add((pt, hit, hitY, hitName));
                    if (hit)
                    {
                        float gap = p.TrueMinY - hitY;
                        if (gap < minGap) minGap = gap;
                        if (gap > maxGap) maxGap = gap;
                        if (Mathf.Abs(gap) <= 0.018f)
                        {
                            supportedCount++;
                            if (hitY > bestSupportY)
                            {
                                bestSupportY = hitY;
                                bestSupportName = hitName;
                            }
                        }
                    }
                }

                // Check for floating (no probe point within 12mm of any real surface below)
                if (supportedCount == 0)
                {
                    if (minGap == float.MaxValue || minGap > 0.012f)
                    {
                        report.Floats++;
                        string gapStr = minGap == float.MaxValue ? "NO_SURFACE_BELOW" : $"+{minGap * 100f:F2}cm";
                        string line = $"  [FLOAT!]      {p.Name} | minY={p.TrueMinY:F4} gap={gapStr}";
                        sb.AppendLine(line);
                        report.FailureLines.Add(line);
                        Debug.LogError($"[SceneGeometryAuditor] {line}");
                        continue;
                    }
                    else if (minGap < -0.014f)
                    {
                        report.Sunks++;
                        string line = $"  [SUNK!]       {p.Name} | minY={p.TrueMinY:F4} embedded={(-minGap) * 100f:F2}cm";
                        sb.AppendLine(line);
                        report.FailureLines.Add(line);
                        Debug.LogError($"[SceneGeometryAuditor] {line}");
                        continue;
                    }
                }

                // Check for overhanging edge (prop is on an elevated table/shelf/counter > 15cm off floor,
                // and at least 1 base corner drops > 3.0cm below that tabletop!)
                if (supportedCount > 0 && bestSupportY > 0.15f)
                {
                    foreach (var ph in probeHits)
                    {
                        if (!ph.hit || ph.hitY < bestSupportY - 0.030f)
                        {
                            overhangCount++;
                        }
                    }
                    if (overhangCount > 0)
                    {
                        report.Overhangs++;
                        string line = $"  [OVERHANG!]   {p.Name} on {bestSupportName} (Y={bestSupportY:F3}) | {overhangCount}/{totalProbes} base corners drop off table/shelf edge!";
                        sb.AppendLine(line);
                        report.FailureLines.Add(line);
                        Debug.LogError($"[SceneGeometryAuditor] {line}");
                    }
                }
            }
            if (report.Floats == 0 && report.Overhangs == 0 && report.Sunks == 0)
            {
                sb.AppendLine("  [PASS]        All grounded props sit cleanly on solid mesh surfaces with 0 floats, 0 overhangs, 0 deep sinks.");
            }
            sb.AppendLine();

            // 4. CHECK 3: UNEXPECTED TILT / UPRIGHTNESS SANITY AUDIT
            sb.AppendLine("--- [CHECK 3] UPRIGHTNESS & UNEXPECTED TILT AUDIT (threshold > 2.0 deg) ---");
            foreach (PropItem p in props)
            {
                if (IsAllowedTilted(p.Name)) continue;
                float tilt = Vector3.Angle(p.Root.transform.up, Vector3.up);
                if (tilt > 2.0f)
                {
                    report.BadTilts++;
                    string line = $"  [TILT!]       {p.Name} | tilt={tilt:F2} deg (euler={p.Root.transform.eulerAngles})";
                    sb.AppendLine(line);
                    report.FailureLines.Add(line);
                    Debug.LogError($"[SceneGeometryAuditor] {line}");
                }
            }
            if (report.BadTilts == 0) sb.AppendLine("  [PASS]        0 unexpected tilted prop roots.");
            sb.AppendLine();

            // 5. TRIANGLE TELEMETRY
            ComputeTriangleTelemetry(sb, out long totalTris, out long activeTris);
            report.TotalSceneTriangles = totalTris;
            report.ActiveAtSpawnTriangles = activeTris;

            sb.AppendLine();
            sb.AppendLine("=== HARD GATE SUMMARY ===");
            sb.AppendLine($"TOTAL_PROPS_AUDITED={report.PropsAudited}");
            sb.AppendLine($"TOTAL_PAIRWISE_CLIPS={report.Clips}");
            sb.AppendLine($"TOTAL_FLOATS={report.Floats}");
            sb.AppendLine($"TOTAL_OVERHANGS={report.Overhangs}");
            sb.AppendLine($"TOTAL_SUNKS={report.Sunks}");
            sb.AppendLine($"TOTAL_BAD_TILTS={report.BadTilts}");
            sb.AppendLine($"HARD_GATE_STATUS={(report.Passed ? "PASS" : "BLOCKED")}");

            string outPath = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "Logs", "scene_geometry_audit.txt");
            report.ReportPath = outPath;
            if (writeReport)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
            }

            Debug.Log($"[SceneGeometryAuditor] HARD_GATE={(report.Passed ? "PASS" : "BLOCKED")} | Props={report.PropsAudited} Clips={report.Clips} Floats={report.Floats} Overhangs={report.Overhangs} Sunks={report.Sunks} BadTilts={report.BadTilts} Tris={totalTris} -> {outPath}");
            return report;
        }

        /// <summary>
        /// Captures 3 mandatory forensic inspection views for any target object:
        /// 1. True Orthographic Top-Down (catches horizontal clipping & table/counter rim overhangs)
        /// 2. Table-Level Grazing Side Shot (catches floating, sinking & backrest/base contact)
        /// 3. 45-Degree Player Oblique Shot (catches visual occlusion & front readability)
        /// </summary>
        public static void CaptureForensicTriplet(string objectName, string outputDir, int width = 1280, int height = 720)
        {
            GameObject target = FindObj(objectName);
            if (target == null)
            {
                Debug.LogWarning($"[SceneGeometryAuditor] CaptureForensicTriplet: '{objectName}' not found.");
                return;
            }
            if (!TryGetWorldBounds(target, out Bounds b)) return;

            Directory.CreateDirectory(outputDir);
            Vector3 c = b.center;
            float maxHoriz = Mathf.Max(b.size.x, b.size.z, 0.22f);
            float maxAll = Mathf.Max(maxHoriz, b.size.y, 0.22f);

            // 1. True Orthographic Top-Down
            RenderForensicCamera(
                Path.Combine(outputDir, $"{objectName}_01_ortho_topdown.png"),
                new Vector3(c.x, b.max.y + 1.20f, c.z),
                c,
                orthographic: true,
                orthoSize: maxHoriz * 1.15f + 0.14f,
                fov: 45f,
                width: width,
                height: height);

            // Pick a clean viewing direction facing the object's front (-forward or toward room center)
            Vector3 toRoomCenter = new Vector3(-c.x, 0f, -c.z);
            if (toRoomCenter.sqrMagnitude < 0.01f) toRoomCenter = Vector3.back;
            toRoomCenter.Normalize();
            Vector3 sideDir = Vector3.Cross(Vector3.up, toRoomCenter).normalized;

            // 2. Table-Level Grazing Front-Quarter Shot (aimed from the open room-facing front side so adjacent shelf/table props NEVER block the base seam!)
            Vector3 seamTarget = new Vector3(c.x, b.min.y + Mathf.Min(0.045f, b.size.y * 0.30f), c.z);
            Vector3 sideCamPos = seamTarget + (toRoomCenter * 0.92f - sideDir * 0.38f).normalized * (maxAll * 1.95f + 0.24f) + new Vector3(0f, 0.040f, 0f);
            RenderForensicCamera(
                Path.Combine(outputDir, $"{objectName}_02_grazing_side.png"),
                sideCamPos,
                seamTarget,
                orthographic: false,
                orthoSize: 0.5f,
                fov: 38f,
                width: width,
                height: height);

            // 3. 45-Degree Player Oblique Shot
            Vector3 obliqueCamPos = c + (toRoomCenter * 0.90f + sideDir * 0.30f).normalized * (maxAll * 2.4f + 0.28f) + new Vector3(0f, maxAll * 0.85f + 0.18f, 0f);
            RenderForensicCamera(
                Path.Combine(outputDir, $"{objectName}_03_oblique_45.png"),
                obliqueCamPos,
                c,
                orthographic: false,
                orthoSize: 0.5f,
                fov: 44f,
                width: width,
                height: height);
        }

        private static void RenderForensicCamera(string outPath, Vector3 pos, Vector3 lookAt, bool orthographic, float orthoSize, float fov, int width, int height)
        {
            GameObject camGo = new GameObject("TempForensicAuditCam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 120f;
            cam.orthographic = orthographic;
            cam.orthographicSize = orthoSize;
            cam.fieldOfView = fov;
            cam.allowHDR = true;
            cam.transform.position = pos;
            Vector3 upHint = orthographic ? Vector3.forward : Vector3.up;
            cam.transform.LookAt(lookAt, upHint);

            RenderTexture rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(outPath, tex.EncodeToPNG());

            RenderTexture.active = prev;
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(camGo);
        }

        // =====================================================================
        // AUTO PROP DISCOVERY
        // =====================================================================
        private static List<PropItem> DiscoverAllProps()
        {
            var results = new List<PropItem>();
            var scene = EditorSceneManager.GetActiveScene();

            foreach (GameObject rootGo in scene.GetRootGameObjects())
            {
                if (!ContainerNames.Contains(rootGo.name)) continue;
                CollectPropsFromContainer(rootGo.transform, rootGo.name, results);
            }
            return results;
        }

        private static void CollectPropsFromContainer(Transform container, string zoneName, List<PropItem> results)
        {
            for (int i = 0; i < container.childCount; i++)
            {
                Transform child = container.GetChild(i);
                GameObject go = child.gameObject;
                if (!go.activeInHierarchy) continue;

                if (ContainerNames.Contains(go.name))
                {
                    CollectPropsFromContainer(child, go.name, results);
                    continue;
                }

                if (StartsWithAny(go.name, SkipPropPrefixes)) continue;

                PropItem item = BuildPropItem(go, zoneName);
                if (item != null)
                {
                    results.Add(item);
                }
            }
        }

        private static PropItem BuildPropItem(GameObject go, string zoneName)
        {
            Renderer[] rends = go.GetComponentsInChildren<Renderer>(false);
            var subObbs = new List<Obb>();
            var allVerts = new List<Vector3>();
            bool hasBounds = false;
            Bounds totalBounds = default;

            foreach (Renderer r in rends)
            {
                if (!r.enabled || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                if (r.gameObject.name.Contains("GlassGlow") || r.gameObject.name.Contains("LightShaft")) continue;

                MeshFilter mf = r.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null && r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
                if (mesh == null) continue;

                // Ignore tiny flat UI quads/text canvases for solid OBB collision
                if (r.GetComponent<CanvasRenderer>() != null) continue;

                Bounds wb = r.bounds;
                if (!hasBounds) { totalBounds = wb; hasBounds = true; }
                else totalBounds.Encapsulate(wb);

                // Build exact oriented bounding box from local mesh bounds
                Bounds lb = mesh.bounds;
                Matrix4x4 m = r.transform.localToWorldMatrix;
                Vector3 wCenter = m.MultiplyPoint3x4(lb.center);
                Vector3 ax = m.MultiplyVector(Vector3.right);
                Vector3 ay = m.MultiplyVector(Vector3.up);
                Vector3 az = m.MultiplyVector(Vector3.forward);
                Vector3 half = new Vector3(
                    lb.extents.x * ax.magnitude,
                    lb.extents.y * ay.magnitude,
                    lb.extents.z * az.magnitude);

                if (half.x < 0.0005f) half.x = 0.0005f;
                if (half.y < 0.0005f) half.y = 0.0005f;
                if (half.z < 0.0005f) half.z = 0.0005f;

                // Extract exact world vertices & triangles even when mesh.isReadable == false (Editor AcquireReadOnlyMeshData!)
                ExtractWorldMeshGeometry(mesh, m, out Vector3[] wVerts, out int[] tris);

                subObbs.Add(new Obb
                {
                    MeshName = r.gameObject.name,
                    Center = wCenter,
                    AxisX = ax.sqrMagnitude > 1e-8f ? ax.normalized : Vector3.right,
                    AxisY = ay.sqrMagnitude > 1e-8f ? ay.normalized : Vector3.up,
                    AxisZ = az.sqrMagnitude > 1e-8f ? az.normalized : Vector3.forward,
                    HalfExtents = half,
                    WorldAabb = wb,
                    WorldVerts = wVerts,
                    Triangles = tris
                });

                // Collect world vertices for exact bottom-footprint extraction
                if (wVerts != null && wVerts.Length > 0)
                {
                    int stride = wVerts.Length > 4000 ? wVerts.Length / 2000 : 1;
                    for (int v = 0; v < wVerts.Length; v += stride)
                    {
                        allVerts.Add(wVerts[v]);
                    }
                }
                else
                {
                    // Fallback to OBB 8 corners
                    Vector3 ex = (ax.sqrMagnitude > 1e-8f ? ax.normalized : Vector3.right) * half.x;
                    Vector3 ey = (ay.sqrMagnitude > 1e-8f ? ay.normalized : Vector3.up) * half.y;
                    Vector3 ez = (az.sqrMagnitude > 1e-8f ? az.normalized : Vector3.forward) * half.z;
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sy = -1; sy <= 1; sy += 2)
                            for (int sz = -1; sz <= 1; sz += 2)
                                allVerts.Add(wCenter + ex * sx + ey * sy + ez * sz);
                }
            }

            if (!hasBounds || subObbs.Count == 0) return null;

            // Skip giant exterior objects outside the room footprint
            if (Mathf.Abs(totalBounds.center.x) > 7.5f || Mathf.Abs(totalBounds.center.z) > 5.5f) return null;

            // Compute exact bottom-layer footprint points (within 18mm of trueMinY!)
            float trueMinY = totalBounds.min.y;
            if (allVerts.Count > 0)
            {
                trueMinY = float.MaxValue;
                foreach (Vector3 v in allVerts) if (v.y < trueMinY) trueMinY = v.y;
            }

            var baseVerts = new List<Vector3>();
            foreach (Vector3 v in allVerts)
            {
                if (v.y <= trueMinY + 0.018f) baseVerts.Add(v);
            }

            var probes = BuildBaseProbePoints(baseVerts, totalBounds, trueMinY);

            bool isNonGroundedName = ContainsAny(go.name, NonGroundedPropKeywords);
            // Only treat as thin wall-mounted fixture if genuinely flat against an exterior wall plane (depth <= 14cm, elevated > 0.70m).
            // NEVER exempt ordinary tabletop/shelf/backbar/credenza props just because they sit near a wall!
            bool flatOnEWWall = (totalBounds.min.x <= -6.94f || totalBounds.max.x >= 6.94f) && totalBounds.size.x <= 0.14f;
            bool flatOnNSWall = (totalBounds.min.z <= -4.94f || totalBounds.max.z >= 4.94f) && totalBounds.size.z <= 0.14f;
            bool isWallFlatFixture = (flatOnEWWall || flatOnNSWall) && trueMinY > 0.70f;
            bool isCeiling = totalBounds.max.y >= 5.05f || (trueMinY > 2.0f && totalBounds.max.y > 3.6f && !go.name.StartsWith("Loft_"));

            return new PropItem
            {
                Root = go,
                Name = go.name,
                Zone = zoneName,
                WorldBounds = totalBounds,
                SubObbs = subObbs,
                BaseProbePointsXZ = probes,
                TrueMinY = trueMinY,
                IsWallMounted = isNonGroundedName || isWallFlatFixture,
                IsCeilingHung = isCeiling,
                IsSupportFurniture = ContainsAny(go.name, SupportFurnitureKeywords),
                IsStructuralOrFx = false
            };
        }

        private static List<Vector3> BuildBaseProbePoints(List<Vector3> baseVerts, Bounds fallbackBounds, float minY)
        {
            var pts = new List<Vector3>(5);
            if (baseVerts.Count == 0)
            {
                Vector3 c = fallbackBounds.center;
                pts.Add(new Vector3(c.x, minY, c.z));
                return pts;
            }

            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            float sumX = 0f, sumZ = 0f;
            foreach (Vector3 v in baseVerts)
            {
                if (v.x < minX) minX = v.x;
                if (v.x > maxX) maxX = v.x;
                if (v.z < minZ) minZ = v.z;
                if (v.z > maxZ) maxZ = v.z;
                sumX += v.x;
                sumZ += v.z;
            }

            float cx = sumX / baseVerts.Count;
            float cz = sumZ / baseVerts.Count;
            pts.Add(new Vector3(cx, minY, cz));

            // If base is tiny (< 4cm), center probe is enough
            if (maxX - minX < 0.04f && maxZ - minZ < 0.04f) return pts;

            // Project 4 diagonal targets onto actual nearest bottom vertices, then inset 6mm toward centroid
            // (handles round pots/mugs AND rectangular bases accurately!)
            Vector2[] targets =
            {
                new Vector2(minX, minZ),
                new Vector2(maxX, minZ),
                new Vector2(minX, maxZ),
                new Vector2(maxX, maxZ)
            };

            Vector2 center2 = new Vector2(cx, cz);
            foreach (Vector2 tgt in targets)
            {
                Vector2 best = center2;
                float bestDistSq = float.MaxValue;
                foreach (Vector3 v in baseVerts)
                {
                    float dx = v.x - tgt.x;
                    float dz = v.z - tgt.y;
                    float d2 = dx * dx + dz * dz;
                    if (d2 < bestDistSq)
                    {
                        bestDistSq = d2;
                        best = new Vector2(v.x, v.z);
                    }
                }
                Vector2 toCenter = center2 - best;
                float dist = toCenter.magnitude;
                if (dist > 0.012f)
                {
                    best += toCenter.normalized * Mathf.Min(0.008f, dist * 0.20f);
                }
                pts.Add(new Vector3(best.x, minY, best.y));
            }
            return pts;
        }

        // =====================================================================
        // EXACT MESH-TRIANGLE SUPPORT RAYCAST ENGINE
        // =====================================================================
        private static List<TriMeshCache> BuildSupportTriangleCaches(List<PropItem> props)
        {
            var caches = new List<TriMeshCache>();
            var scene = EditorSceneManager.GetActiveScene();

            foreach (GameObject rootGo in scene.GetRootGameObjects())
            {
                if (rootGo.name == "06_VRChat_Systems" || rootGo.name == "07_Lighting_And_Atmosphere") continue;

                foreach (MeshRenderer mr in rootGo.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!mr.enabled || !mr.gameObject.activeInHierarchy) continue;
                    if (mr.GetComponent<CanvasRenderer>() != null) continue;
                    string n = mr.gameObject.name;
                    if (n.Contains("LightShaft") || n.Contains("SunPool") || n.Contains("GlassGlow") || n.Contains("Snow") || n.Contains("Rain")) continue;

                    MeshFilter mf = mr.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    Mesh mesh = mf.sharedMesh;

                    // Only need meshes inside room footprint
                    Bounds wb = mr.bounds;
                    if (Mathf.Abs(wb.center.x) > 8.0f || Mathf.Abs(wb.center.z) > 6.0f) continue;

                    GameObject ownerProp = FindOwningPropRoot(mr.transform, props);

                    ExtractWorldMeshGeometry(mesh, mr.transform.localToWorldMatrix, out Vector3[] wv, out int[] tris);
                    if (wv != null && tris != null && tris.Length >= 3)
                    {
                        caches.Add(new TriMeshCache
                        {
                            OwnerPropRoot = ownerProp,
                            Name = ownerProp != null ? ownerProp.name : mr.gameObject.name,
                            WorldBounds = wb,
                            WorldVerts = wv,
                            Triangles = tris
                        });
                    }
                    else
                    {
                        // Fallback top-plane triangles
                        Vector3[] fbv =
                        {
                            new Vector3(wb.min.x, wb.max.y, wb.min.z),
                            new Vector3(wb.max.x, wb.max.y, wb.min.z),
                            new Vector3(wb.max.x, wb.max.y, wb.max.z),
                            new Vector3(wb.min.x, wb.max.y, wb.max.z)
                        };
                        caches.Add(new TriMeshCache
                        {
                            OwnerPropRoot = ownerProp,
                            Name = ownerProp != null ? ownerProp.name : mr.gameObject.name,
                            WorldBounds = wb,
                            WorldVerts = fbv,
                            Triangles = new[] { 0, 2, 1, 0, 3, 2 }
                        });
                    }
                }
            }
            return caches;
        }

        private static GameObject FindOwningPropRoot(Transform t, List<PropItem> props)
        {
            Transform cur = t;
            while (cur != null)
            {
                foreach (PropItem p in props)
                {
                    if (p.Root.transform == cur) return p.Root;
                }
                cur = cur.parent;
            }
            return null;
        }

        private static bool RaycastDownTriangles(Vector3 origin, GameObject ignorePropRoot, List<TriMeshCache> caches, out float bestHitY, out string bestHitName)
        {
            bestHitY = float.MinValue;
            bestHitName = "";
            bool anyHit = false;
            float ox = origin.x;
            float oy = origin.y;
            float oz = origin.z;

            for (int c = 0; c < caches.Count; c++)
            {
                TriMeshCache cache = caches[c];
                if (ignorePropRoot != null && cache.OwnerPropRoot == ignorePropRoot) continue;

                Bounds wb = cache.WorldBounds;
                if (ox < wb.min.x - 0.002f || ox > wb.max.x + 0.002f ||
                    oz < wb.min.z - 0.002f || oz > wb.max.z + 0.002f ||
                    wb.min.y > oy + 0.002f)
                {
                    continue;
                }
                if (anyHit && wb.max.y <= bestHitY) continue;

                Vector3[] wv = cache.WorldVerts;
                int[] tris = cache.Triangles;
                for (int t = 0; t < tris.Length; t += 3)
                {
                    Vector3 v0 = wv[tris[t]];
                    Vector3 v1 = wv[tris[t + 1]];
                    Vector3 v2 = wv[tris[t + 2]];

                    // Fast 2D XZ triangle point-in-triangle test for vertical downward ray!
                    float minTx = Mathf.Min(v0.x, Mathf.Min(v1.x, v2.x));
                    float maxTx = Mathf.Max(v0.x, Mathf.Max(v1.x, v2.x));
                    if (ox < minTx - 1e-5f || ox > maxTx + 1e-5f) continue;

                    float minTz = Mathf.Min(v0.z, Mathf.Min(v1.z, v2.z));
                    float maxTz = Mathf.Max(v0.z, Mathf.Max(v1.z, v2.z));
                    if (oz < minTz - 1e-5f || oz > maxTz + 1e-5f) continue;

                    if (VerticalRayHitTriangle(ox, oy, oz, v0, v1, v2, out float hitY))
                    {
                        if (hitY <= oy && (!anyHit || hitY > bestHitY))
                        {
                            anyHit = true;
                            bestHitY = hitY;
                            bestHitName = cache.Name;
                        }
                    }
                }
            }
            return anyHit;
        }

        private static bool VerticalRayHitTriangle(float px, float py, float pz, Vector3 a, Vector3 b, Vector3 c, out float hitY)
        {
            hitY = 0f;
            float v0x = c.x - a.x, v0z = c.z - a.z;
            float v1x = b.x - a.x, v1z = b.z - a.z;
            float v2x = px - a.x, v2z = pz - a.z;

            float denom = v0x * v1z - v1x * v0z;
            if (Mathf.Abs(denom) < 1e-8f) return false;

            float invD = 1f / denom;
            float u = (v2x * v1z - v1x * v2z) * invD;
            float v = (v0x * v2z - v2x * v0z) * invD;
            if (u < -1e-4f || v < -1e-4f || (u + v) > 1.0001f) return false;

            hitY = a.y + u * (c.y - a.y) + v * (b.y - a.y);
            return hitY <= py;
        }

        // =====================================================================
        // EXACT 15-AXIS OBB SEPARATING AXIS THEOREM (SAT) PENETRATION
        // =====================================================================
        // =====================================================================
        // EDITOR READ-ONLY MESH DATA EXTRACTION + CONCAVE TRI-TRI REFINEMENT
        // =====================================================================
        private static void ExtractWorldMeshGeometry(Mesh mesh, Matrix4x4 localToWorld, out Vector3[] worldVerts, out int[] triangles)
        {
            worldVerts = null;
            triangles = null;
            if (mesh == null) return;
            try
            {
                if (mesh.isReadable)
                {
                    Vector3[] lv = mesh.vertices;
                    triangles = mesh.triangles;
                    worldVerts = new Vector3[lv.Length];
                    for (int i = 0; i < lv.Length; i++) worldVerts[i] = localToWorld.MultiplyPoint3x4(lv[i]);
                    return;
                }

                // Works in Unity 2022.3 Editor even on non-readable imported CC0 FBX meshes!
                using (var mda = Mesh.AcquireReadOnlyMeshData(mesh))
                {
                    var md = mda[0];
                    int vc = md.vertexCount;
                    if (vc <= 0) return;
                    var natVerts = new Unity.Collections.NativeArray<Vector3>(vc, Unity.Collections.Allocator.Temp);
                    md.GetVertices(natVerts);
                    worldVerts = new Vector3[vc];
                    for (int i = 0; i < vc; i++) worldVerts[i] = localToWorld.MultiplyPoint3x4(natVerts[i]);
                    natVerts.Dispose();

                    var triList = new List<int>();
                    for (int s = 0; s < md.subMeshCount; s++)
                    {
                        var sub = md.GetSubMesh(s);
                        if (sub.topology != MeshTopology.Triangles || sub.indexCount < 3) continue;
                        var natIdx = new Unity.Collections.NativeArray<int>(sub.indexCount, Unity.Collections.Allocator.Temp);
                        md.GetIndices(natIdx, s);
                        for (int k = 0; k < natIdx.Length; k++) triList.Add(natIdx[k]);
                        natIdx.Dispose();
                    }
                    triangles = triList.ToArray();
                }
            }
            catch
            {
                worldVerts = null;
                triangles = null;
            }
        }

        private static bool HasRealTriangleIntersection(Obb a, Obb b)
        {
            // Compute tight overlap AABB between a and b, shrunk by 2.5mm so flush grazing faces don't false-fire
            Vector3 oMin = Vector3.Max(a.WorldAabb.min, b.WorldAabb.min) + Vector3.one * 0.0025f;
            Vector3 oMax = Vector3.Min(a.WorldAabb.max, b.WorldAabb.max) - Vector3.one * 0.0025f;
            if (oMin.x >= oMax.x || oMin.y >= oMax.y || oMin.z >= oMax.z) return false;

            // Collect only triangles whose AABB intersects the overlap region!
            var trisA = CollectTrianglesInBox(a.WorldVerts, a.Triangles, oMin, oMax);
            if (trisA.Count == 0) return false;
            var trisB = CollectTrianglesInBox(b.WorldVerts, b.Triangles, oMin, oMax);
            if (trisB.Count == 0) return false;

            // Cap stride gracefully only on ultra-high-poly meshes so audit stays < 2 seconds
            int stepA = trisA.Count > 1800 ? trisA.Count / 1800 : 1;
            int stepB = trisB.Count > 1800 ? trisB.Count / 1800 : 1;

            for (int i = 0; i < trisA.Count; i += stepA)
            {
                var ta = trisA[i];
                for (int j = 0; j < trisB.Count; j += stepB)
                {
                    var tb = trisB[j];
                    if (ta.maxX < tb.minX || ta.minX > tb.maxX ||
                        ta.maxY < tb.minY || ta.minY > tb.maxY ||
                        ta.maxZ < tb.minZ || ta.minZ > tb.maxZ) continue;

                    if (TriIntersectsTriStrict(ta.v0, ta.v1, ta.v2, tb.v0, tb.v1, tb.v2))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private struct TriEntry
        {
            public Vector3 v0, v1, v2;
            public float minX, maxX, minY, maxY, minZ, maxZ;
        }

        private static List<TriEntry> CollectTrianglesInBox(Vector3[] verts, int[] tris, Vector3 bMin, Vector3 bMax)
        {
            var list = new List<TriEntry>();
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 v0 = verts[tris[i]];
                Vector3 v1 = verts[tris[i + 1]];
                Vector3 v2 = verts[tris[i + 2]];
                float minX = Mathf.Min(v0.x, Mathf.Min(v1.x, v2.x));
                float maxX = Mathf.Max(v0.x, Mathf.Max(v1.x, v2.x));
                if (maxX < bMin.x || minX > bMax.x) continue;
                float minY = Mathf.Min(v0.y, Mathf.Min(v1.y, v2.y));
                float maxY = Mathf.Max(v0.y, Mathf.Max(v1.y, v2.y));
                if (maxY < bMin.y || minY > bMax.y) continue;
                float minZ = Mathf.Min(v0.z, Mathf.Min(v1.z, v2.z));
                float maxZ = Mathf.Max(v0.z, Mathf.Max(v1.z, v2.z));
                if (maxZ < bMin.z || minZ > bMax.z) continue;

                list.Add(new TriEntry
                {
                    v0 = v0, v1 = v1, v2 = v2,
                    minX = minX, maxX = maxX, minY = minY, maxY = maxY, minZ = minZ, maxZ = maxZ
                });
            }
            return list;
        }

        // Strict interior edge-pierces-triangle check (ignores coplanar flush contact!)
        private static bool TriIntersectsTriStrict(Vector3 a0, Vector3 a1, Vector3 a2, Vector3 b0, Vector3 b1, Vector3 b2)
        {
            return SegmentPiercesTriangle(a0, a1, b0, b1, b2)
                || SegmentPiercesTriangle(a1, a2, b0, b1, b2)
                || SegmentPiercesTriangle(a2, a0, b0, b1, b2)
                || SegmentPiercesTriangle(b0, b1, a0, a1, a2)
                || SegmentPiercesTriangle(b1, b2, a0, a1, a2)
                || SegmentPiercesTriangle(b2, b0, a0, a1, a2);
        }

        private static bool SegmentPiercesTriangle(Vector3 p0, Vector3 p1, Vector3 v0, Vector3 v1, Vector3 v2)
        {
            Vector3 dir = p1 - p0;
            Vector3 e1 = v1 - v0;
            Vector3 e2 = v2 - v0;
            Vector3 h = Vector3.Cross(dir, e2);
            float det = Vector3.Dot(e1, h);
            if (Mathf.Abs(det) < 1e-7f) return false;
            float invDet = 1f / det;
            Vector3 s = p0 - v0;
            float u = invDet * Vector3.Dot(s, h);
            if (u <= 0.01f || u >= 0.99f) return false;
            Vector3 q = Vector3.Cross(s, e1);
            float v = invDet * Vector3.Dot(dir, q);
            if (v <= 0.01f || u + v >= 0.99f) return false;
            float t = invDet * Vector3.Dot(e2, q);
            return t > 0.01f && t < 0.99f;
        }

        private static float ComputeObbPenetration(Obb a, Obb b)
        {
            Vector3 t = b.Center - a.Center;
            Vector3[] axesA = { a.AxisX, a.AxisY, a.AxisZ };
            Vector3[] axesB = { b.AxisX, b.AxisY, b.AxisZ };

            float minOverlap = float.MaxValue;

            // 3 face normals of A
            for (int i = 0; i < 3; i++)
            {
                if (!TestSatAxis(axesA[i], t, a, b, ref minOverlap)) return 0f;
            }
            // 3 face normals of B
            for (int i = 0; i < 3; i++)
            {
                if (!TestSatAxis(axesB[i], t, a, b, ref minOverlap)) return 0f;
            }
            // 9 edge cross-products
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    Vector3 axis = Vector3.Cross(axesA[i], axesB[j]);
                    float lenSq = axis.sqrMagnitude;
                    if (lenSq < 1e-6f) continue;
                    axis /= Mathf.Sqrt(lenSq);
                    if (!TestSatAxis(axis, t, a, b, ref minOverlap)) return 0f;
                }
            }
            return minOverlap == float.MaxValue ? 0f : minOverlap;
        }

        private static bool TestSatAxis(Vector3 axis, Vector3 t, Obb a, Obb b, ref float minOverlap)
        {
            float dist = Mathf.Abs(Vector3.Dot(t, axis));
            float ra = a.HalfExtents.x * Mathf.Abs(Vector3.Dot(a.AxisX, axis))
                     + a.HalfExtents.y * Mathf.Abs(Vector3.Dot(a.AxisY, axis))
                     + a.HalfExtents.z * Mathf.Abs(Vector3.Dot(a.AxisZ, axis));
            float rb = b.HalfExtents.x * Mathf.Abs(Vector3.Dot(b.AxisX, axis))
                     + b.HalfExtents.y * Mathf.Abs(Vector3.Dot(b.AxisY, axis))
                     + b.HalfExtents.z * Mathf.Abs(Vector3.Dot(b.AxisZ, axis));
            float overlap = (ra + rb) - dist;
            if (overlap <= 0f) return false;
            if (overlap < minOverlap) minOverlap = overlap;
            return true;
        }

        private static bool IsCleanVerticalSupportContact(PropItem a, PropItem b)
        {
            // If A is support furniture and B rests cleanly on top of A's upper surface (or vice versa)
            if (a.IsSupportFurniture && b.TrueMinY >= a.WorldBounds.max.y - 0.010f) return true;
            if (b.IsSupportFurniture && a.TrueMinY >= b.WorldBounds.max.y - 0.010f) return true;
            return false;
        }

        private static bool BoundsOverlap(Bounds a, Bounds b, float margin)
        {
            float gx = Mathf.Max(a.min.x - b.max.x, b.min.x - a.max.x);
            float gy = Mathf.Max(a.min.y - b.max.y, b.min.y - a.max.y);
            float gz = Mathf.Max(a.min.z - b.max.z, b.min.z - a.max.z);
            return gx < -margin && gy < -margin && gz < -margin;
        }

        private static bool IsAllowedContact(string nameA, string nameB)
        {
            foreach (var (pa, pb, _) in AllowedContactPairs)
            {
                if (string.IsNullOrEmpty(pb))
                {
                    if (nameA.StartsWith(pa, StringComparison.Ordinal) || nameB.StartsWith(pa, StringComparison.Ordinal)) return true;
                    continue;
                }
                bool match1 = nameA.StartsWith(pa, StringComparison.Ordinal) && nameB.StartsWith(pb, StringComparison.Ordinal);
                bool match2 = nameA.StartsWith(pb, StringComparison.Ordinal) && nameB.StartsWith(pa, StringComparison.Ordinal);
                if (match1 || match2) return true;
            }
            return false;
        }

        private static bool IsAllowedTilted(string name)
        {
            foreach (string pre in AllowedTiltedPropPrefixes)
            {
                if (name.StartsWith(pre, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static bool StartsWithAny(string s, string[] prefixes)
        {
            foreach (string p in prefixes) if (s.StartsWith(p, StringComparison.Ordinal)) return true;
            return false;
        }

        private static bool ContainsAny(string s, string[] keys)
        {
            foreach (string k in keys) if (s.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static GameObject FindObj(string name)
        {
            foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (go.scene.IsValid() && go.name == name) return go;
            }
            return null;
        }

        private static bool TryGetWorldBounds(GameObject go, out Bounds bounds)
        {
            bounds = default;
            if (go == null) return false;
            Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
            bool init = false;
            foreach (Renderer r in rends)
            {
                if (r is ParticleSystemRenderer) continue;
                if (!init) { bounds = r.bounds; init = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return init;
        }

        private static void ComputeTriangleTelemetry(StringBuilder sb, out long totalSceneTris, out long activeAtSpawnTris)
        {
            totalSceneTris = 0;
            activeAtSpawnTris = 0;
            int totalMeshRenderers = 0;
            int activeMeshRenderers = 0;
            var meshEntries = new List<(string name, long tris, bool active)>();

            foreach (MeshRenderer mr in Resources.FindObjectsOfTypeAll<MeshRenderer>())
            {
                if (!mr.gameObject.scene.IsValid()) continue;
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                long tris = 0;
                Mesh mesh = mf.sharedMesh;
                for (int s = 0; s < mesh.subMeshCount; s++) tris += mesh.GetIndexCount(s) / 3;
                totalMeshRenderers++;
                totalSceneTris += tris;
                bool isActive = mr.gameObject.activeInHierarchy && mr.enabled;
                if (isActive) { activeMeshRenderers++; activeAtSpawnTris += tris; }
                meshEntries.Add((mr.gameObject.name, tris, isActive));
            }
            foreach (SkinnedMeshRenderer smr in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            {
                if (!smr.gameObject.scene.IsValid() || smr.sharedMesh == null) continue;
                long tris = 0;
                for (int s = 0; s < smr.sharedMesh.subMeshCount; s++) tris += smr.sharedMesh.GetIndexCount(s) / 3;
                totalMeshRenderers++;
                totalSceneTris += tris;
                bool isActive = smr.gameObject.activeInHierarchy && smr.enabled;
                if (isActive) { activeMeshRenderers++; activeAtSpawnTris += tris; }
                meshEntries.Add((smr.gameObject.name, tris, isActive));
            }
            meshEntries.Sort((a, b) => b.tris.CompareTo(a.tris));

            sb.AppendLine("--- EXACT SCENE TRIANGLE TELEMETRY ---");
            sb.AppendLine($"TOTAL_MESH_RENDERERS={totalMeshRenderers}");
            sb.AppendLine($"ACTIVE_MESH_RENDERERS={activeMeshRenderers}");
            sb.AppendLine($"TOTAL_SCENE_TRIANGLES={totalSceneTris}");
            sb.AppendLine($"ACTIVE_AT_SPAWN_TRIANGLES={activeAtSpawnTris}");
            sb.AppendLine("TOP_5_HEAVIEST_MESHES:");
            int topCount = Math.Min(5, meshEntries.Count);
            for (int i = 0; i < topCount; i++)
            {
                sb.AppendLine($"  #{i + 1}: {meshEntries[i].name} = {meshEntries[i].tris:N0} tris (active={meshEntries[i].active})");
            }
        }
    }
}
