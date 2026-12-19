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
    /// Mathematical bounding-box & pairwise clearance auditor for MainLounge.unity.
    /// Callable via batchmode (-executeMethod HachimiWorld.Editor.SceneGeometryAuditor.AuditCurrentScene)
    /// or directly after scene generation. Writes Temp/scene_geometry_audit.txt with TOTAL_PAIRWISE_CLIPS=N.
    /// </summary>
    public static class SceneGeometryAuditor
    {
        public static void AuditCurrentScene()
        {
            string scenePath = "Assets/_HachimiWorld/Scenes/MainLounge.unity";
            if (EditorSceneManager.GetActiveScene().path != scenePath)
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            }

            var sb = new StringBuilder();
            sb.AppendLine("=== HACHIMI VINYL LOUNGE MATHEMATICAL GEOMETRY AUDIT ===");

            string[] probeNames =
            {
                "VinylWall_TrackLights", "SouthWall_TrackLights", "BackBar_TrackLights",
                "MainHall_FairyStringLights", "MainHall_FairyStringLights_West",
                "Loft_FairyStringLights", "Loft_FairyStringLights_East",
                "PendantLamp_00", "PendantLamp_03", "PendantLamp_StairOverhead",
                "Lounge_AngelHaloChandelier", "Loft_AngelHaloChandelier", "Secret_HangingLantern",
                "WallSconce_NorthEast", "WallSconce_SouthL", "Secret_SouthSconce",
                "BarCounter_HiFiControlDeck", "Hero_SoundboardPad", "Bar_FreeUrlKiosk",
                "Bar_WebsiteQrCard", "Bar_NowSpinningEasel", "Credenza_OmikujiPlaque",
                "StaffPick_CardBase", "WindowSill_WishBellStand", "Island_StaffPicksSignHolder",
                "SouthWall_UkuleleStand", "SouthWall_Ukulele", "Lounge_BrassArcFloorLamp",
                "Loft_SideTable", "Loft_PottedPlant", "Lounge_ChristmasTree",
                "Sofa_ThrowPillow_North", "Sofa_ThrowPillow_South",
                "Loft_ThrowPillow_West", "Loft_ThrowPillow_East", "Secret_FloorPillow",
                // Sprint 1 Architectural Millwork, Micro-LEDs & Penthouse Balcony
                "BaseboardBead_North", "BaseboardBead_South", "BaseboardBead_East",
                "WestSill_BrassBullnose", "WestWindow_PleatedCurtains", "Exterior_BalconyTerrace",
                "OakTread_LED_01", "OakTread_LED_11", "StairBracket_Bot", "StairBracket_Mid", "StairBracket_Top",
                "ShelfCubby_LED_0_0", "ShelfCubby_LED_1_1", "ShelfCubby_LED_2_2",
                "WallMolding_North_Gallery", "WallMolding_North_LedgeBay",
                "WallMolding_South_PosterBay", "WallMolding_South_ContribBay",
                "WallMolding_Loft_SouthBay", "WallMolding_Loft_EastBay",
                // Sprint 2 Hero Lounge Textiles & Penthouse Terrace
                "Lounge_SofaThrowBlanket", "Loft_SofaThrowBlanket",
                "Balcony_Planter_North", "Balcony_Planter_South",
                "Balcony_Lantern_North", "Balcony_Lantern_South", "City_RooftopBeacons",
                // Sprint 3 Tactile Interactive Surprises
                "Bar_CallReactionButton", "Turntable_DustCover", "Bistro_PourOverCoffee",
                // Sprint 8 Entrance & Architectural Storytelling Masterpieces
                "Entrance_BoutiqueDoor", "Entrance_OpenNeonSign", "Entrance_OpenNeonSign_Glow", "WindowSill_BrassMetronome",
                // Sprint 9 Living City Traffic Trails, 2F Loft Skylight Coffer, Guest Counter & Polaroids
                "Loft_SkylightCoffer", "Entrance_GuestCounterPlaque", "Loft_PolaroidMemories", "City_TrafficLane_Northbound",
                // Sprint 12 Micro-Craft & Storytelling Finishing Touches
                "Bistro_GooseneckKettle", "Entrance_WelcomeDoormat", "Credenza_VinylMenuBook",
                "Sign_Wayfinding_LoftStairs", "Sign_Wayfinding_HiFiBar", "EastWall_QrdDiffuser",
                // Sprint 13 Living Fire Warmth Tabletop Hearth
                "WindowSill_TabletopHearth",
                // Sprint 14 Timber Joinery Brackets & Collector Platinum Record Award
                "BeamBracket_N_00", "BeamBracket_N_02", "BeamBracket_N_04",
                "BeamBracket_S_00", "BeamBracket_S_02", "BeamBracket_S_04",
                "EastWall_PlatinumRecordAward",
                // Sprint 15 Vinyl Wall Active-Slot Halos, 404 Ceramic Incense Burner & Bar Machined-Brass Vinyl Weight Puck
                "VinylSlotHalo_00", "VinylSlotHalo_19", "Secret_IncenseBurner", "Bar_VinylWeightPuck",
                // Sprint 16 2F Loft Vintage Brass Stargazing Telescope
                "Loft_BrassTelescope",
                // Sprint 17 Bar Brass Service Bell, 2F Loft Brass Hourglass & Bistro Coaster+Spoon
                "Bar_BrassServiceBell", "Loft_BrassHourglass", "Bistro_LatteCoasterSpoon",
                // Sprint 21 Elevated Channel Panel, Bar Vinyl Cleaning Brush & Window Sill Omega Headphone Stand
                "Panel_VinylChannelSelector", "Bar_VinylCleaningBrush", "WindowSill_HeadphoneStand",
                // Promo Showcase & 404 Privacy Room + Supporting Tables
                "BarCounter_Hero", "Entrance_WebsitePortal", "Secret404_PrivacyPanel",
                "Stand_HachimiPhone_Bar", "Pickup_HachimiPhone_Bar",
                "Stand_HachimiPhone_Lounge", "Pickup_HachimiPhone_Lounge",
                "Lounge_CC0_CoffeeTable", "Hero_VintageRadio_1603", "Lounge_ChristmasSnowglobe",
                "Secret_AltarPedestal"
            };

            foreach (string nm in probeNames)
            {
                if (TryGetWorldBounds(nm, out Bounds b))
                {
                    sb.AppendLine($"  {nm,-34} | X[{b.min.x:F3},{b.max.x:F3}] Y[{b.min.y:F4},{b.max.y:F4}] Z[{b.min.z:F3},{b.max.z:F3}]");
                }
            }

            sb.AppendLine();
            sb.AppendLine("--- PAIRWISE CLEARANCE CHECKS ---");

            var pairs = new List<(string a, string b)>
            {
                ("BackBar_WineBottles_L", "BackBar_StudioTapeReel"),
                ("AcousticPanel_EastBar_01", "Poster_BackBar_RainyVinyl"),
                ("VinylLedge_Row_03", "HiFiSpeaker_NorthLeft"),
                ("Lounge_ChristmasTree", "HiFiSpeaker_NorthLeft"),
                ("Lounge_ChristmasTree", "West_SillBench"),
                ("Lounge_ChristmasTree", "WestSill_BrassBullnose"),
                ("Lounge_ChristmasTree", "Lounge_RugBorder"),
                ("Lounge_CC0_ArmChair", "Lounge_OttomanPouf"),
                ("BarCounter_HiFiControlDeck", "Hero_SoundboardPad"),
                ("BarCounter_HiFiControlDeck", "Hero_Turntable"),
                ("Bar_NowSpinningEasel", "Hero_Turntable"),
                ("Bar_NowSpinningEasel", "BarDrink_Whiskey_00"),
                ("Bar_NowSpinningEasel", "Pickup_OfficialHachimiTrophy"),
                ("Loft_PottedPlant", "Loft_ChristmasGarland"),
                ("Secret_LowTeaTray", "Secret_FloorPillow"),
                ("Lounge_PenTray", "Btn_ClearLoungePens"),
                ("VinylLedge_Row_00", "Btn_QuickPlay_00"),
                ("VinylLedge_Row_00", "Top3Frame_00"),
                ("Lounge_AngelHaloChandelier", "CeilingBeam_01"),
                ("Loft_AngelHaloChandelier", "CeilingBeam_04"),
                ("PendantLamp_StairOverhead", "CeilingBeam_03"),
                // Sprint 1 Clearance Pairs (Wall Moldings vs Sconces/Wreath, Bullnose vs WishBell, Cubby LEDs vs Props)
                ("WallMolding_North_Gallery", "WallSconce_NorthL"),
                ("WallMolding_North_Gallery", "WallSconce_NorthR"),
                ("WallMolding_North_LedgeBay", "WallSconce_NorthR"),
                ("WallMolding_North_LedgeBay", "NorthEast_ChristmasWreath"),
                ("WallMolding_South_ContribBay", "WallSconce_SouthR"),
                ("WallMolding_South_PosterBay", "WallMolding_South_ContribBay"),
                ("WestSill_BrassBullnose", "WindowSill_WishBellStand"),
                ("ShelfCubby_LED_0_0", "Shelf_Tier1_CassetteStack"),
                ("ShelfCubby_LED_0_1", "Shelf_Tier1_Books"),
                ("ShelfCubby_LED_1_0", "Shelf_Tier2_ReelToReel"),
                ("ShelfCubby_LED_1_2", "Shelf_Tier2_MantelClock"),
                ("ShelfCubby_LED_2_0", "Shelf_Tier3_VinylCareKit"),
                ("ShelfCubby_LED_2_1", "Shelf_Tier3_Succulent"),
                ("ShelfCubby_LED_2_2", "Shelf_Tier3_Cassette"),
                // Sprint 2 Clearance Pairs (Blankets vs Pillows/SideTable, Terrace Planters vs Hurricane Lanterns)
                ("Lounge_SofaThrowBlanket", "Sofa_ThrowPillow_South"),
                ("Loft_SofaThrowBlanket", "Loft_ThrowPillow_East"),
                ("Loft_SofaThrowBlanket", "Loft_SideTable"),
                ("Balcony_Planter_North", "Balcony_Lantern_North"),
                ("Balcony_Planter_South", "Balcony_Lantern_South"),
                // Sprint 3 Clearance Pairs (Bar Call Button vs Drinks/Kiosk/Turntable, DustCover vs ControlDeck/Glowsticks)
                ("Bar_CallReactionButton", "BarDrink_Whiskey_01"),
                ("Bar_CallReactionButton", "Bar_FreeUrlKiosk"),
                ("Bar_CallReactionButton", "Hero_Turntable"),
                ("Turntable_DustCover", "BarCounter_HiFiControlDeck"),
                ("Turntable_DustCover", "Bar_NowSpinningEasel"),
                // Sprint 4 Clearance Pairs (20-Band VFD Bars vs 20 Falling Peak-Hold Caps — ZERO Z-fighting/clip!)
                ("SpecBar_00", "SpecPeak_00"),
                ("SpecBar_10", "SpecPeak_10"),
                ("SpecBar_19", "SpecPeak_19"),
                // Sprint 5 Clearance Pairs (Loft Floor Pouf, East Wall Vinyl Niche, 404 Golden Cloche & 404 Neon Badge)
                ("Loft_FloorPouf", "Loft_LowTable"),
                ("Loft_FloorPouf", "Loft_FloorVinylCrate"),
                ("Loft_FloorPouf", "Loft_StandingArchedMirror"),
                ("Loft_EastVinylNiche", "WallMolding_Loft_EastBay"),
                ("Loft_EastVinylNiche", "Poster_Loft_EastWall"),
                ("Loft_EastVinylNiche", "Loft_PottedPlant"),
                ("Secret_GoldenVinylCloche", "Secret_SouthVase"),
                ("Secret_GoldenVinylCloche", "Secret_AltarSucculent"),
                ("Secret404_MiniNeonBadge", "Secret_AltarCassette"),
                ("Secret404_MiniNeonBadge", "Secret_AltarCandles"),
                ("Secret404_MiniNeonBadge", "Secret_MamboShrine"),
                // Sprint 8 Clearance Pairs (Boutique Entry Door, Hanging OPEN Neon Sign, Brass Metronome)
                ("Entrance_BoutiqueDoor", "HiFiSpeaker_SouthWest"),
                ("Entrance_BoutiqueDoor", "Entrance_WebsitePortal"),
                ("Entrance_BoutiqueDoor", "WallSconce_SouthL"),
                ("Entrance_BoutiqueDoor", "Sign_EntranceTagline"),
                ("Entrance_OpenNeonSign", "WestWindow_PleatedCurtains"),
                ("Entrance_OpenNeonSign", "Mullion_V1"),
                ("Entrance_OpenNeonSign", "Mullion_H1"),
                ("WindowSill_BrassMetronome", "WindowSill_Books"),
                ("WindowSill_BrassMetronome", "PottedPlant_WindowSouth"),
                ("WindowSill_BrassMetronome", "WestSill_BrassBullnose"),
                // Sprint 9 Clearance Pairs (2F Loft Skylight Coffer, South Guest Counter Plaque, 2F Loft Polaroid Memories)
                ("Loft_SkylightCoffer", "CeilingBeam_03"),
                ("Loft_SkylightCoffer", "Loft_AngelHaloChandelier"),
                ("Loft_SkylightCoffer", "Loft_FairyStringLights"),
                ("Entrance_GuestCounterPlaque", "Entrance_WebsitePortal"),
                ("Entrance_GuestCounterPlaque", "WallMolding_South_PosterBay"),
                ("Entrance_GuestCounterPlaque", "Entrance_CafeChalkboard"),
                ("Loft_PolaroidMemories", "WallMolding_Loft_SouthBay"),
                ("Loft_PolaroidMemories", "Loft_StandingArchedMirror"),
                ("Loft_PolaroidMemories", "Panel_LoftMirrorSwitch"),
                // Sprint 12 Clearance Pairs (Gooseneck Kettle, Entrance Doormat, Vinyl Menu Book, Wayfinding Plaques & QRD Diffuser)
                ("Bistro_GooseneckKettle", "Bistro_PourOverCoffee"),
                ("Bistro_GooseneckKettle", "Bistro_CheesecakePlate"),
                ("Bistro_GooseneckKettle", "Bistro_TableCandles"),
                ("Bistro_GooseneckKettle", "BistroDrink_Latte_00"),
                ("Entrance_WelcomeDoormat", "Entrance_BoutiqueDoor"),
                ("Entrance_WelcomeDoormat", "HiFiSpeaker_SouthWest"),
                ("Credenza_VinylMenuBook", "Credenza_CassetteDeck"),
                ("Credenza_VinylMenuBook", "Credenza_OmikujiPlaque"),
                ("Credenza_Books", "Credenza_CassetteDeck"),
                ("Sign_Wayfinding_HiFiBar", "WallMolding_North_LedgeBay"),
                ("EastWall_QrdDiffuser", "Loft_Deck"),
                ("EastWall_QrdDiffuser", "BackBar_Shelf_Lower"),
                ("EastWall_QrdDiffuser", "HiFiSpeaker_BarSouth"),
                // Sprint 13 Clearance Pairs (Tabletop Glass-Walled Ethanol Hearth on West_SillBench)
                ("WindowSill_TabletopHearth", "WindowSill_BrassCandles"),
                ("WindowSill_TabletopHearth", "WindowSill_Succulent"),
                ("WindowSill_TabletopHearth", "WestSill_BrassBullnose"),
                ("WindowSill_TabletopHearth", "Lounge_BrassArcFloorLamp"),
                // Sprint 14 Clearance Pairs (Beam Joinery Brackets vs CoveLight_North & Platinum Record Award vs East Wall Neighbors)
                ("BeamBracket_N_00", "CoveLight_North"),
                ("BeamBracket_N_02", "CoveLight_North"),
                ("BeamBracket_N_04", "CoveLight_North"),
                ("EastWall_PlatinumRecordAward", "EastWall_QrdDiffuser"),
                ("EastWall_PlatinumRecordAward", "Loft_Deck"),
                ("EastWall_PlatinumRecordAward", "BackBar_Shelf_Upper"),
                ("EastWall_PlatinumRecordAward", "Bar_StudioWallClock"),
                // Sprint 15 Clearance Pairs (Vinyl Slot Halos, 404 Ceramic Incense Burner & Bar Machined-Brass Weight Puck)
                ("VinylSlotHalo_00", "VinylRecord_00"),
                ("VinylSlotHalo_00", "VinylLedge_Row_00"),
                ("VinylSlotHalo_19", "VinylRecord_19"),
                ("Secret_IncenseBurner", "Secret_AltarSucculent"),
                ("Secret_IncenseBurner", "Secret_GoldenVinylCloche"),
                ("Secret_IncenseBurner", "Secret_SouthSconce"),
                ("Bar_VinylWeightPuck", "Hero_Turntable"),
                ("Bar_VinylWeightPuck", "BarCounter_HiFiControlDeck"),
                ("Bar_VinylWeightPuck", "Turntable_DustCover"),
                // Sprint 16 Clearance Pairs (2F Loft Brass Telescope vs Railing, Garland, Floor Pouf, Mirror & Rug)
                ("Loft_BrassTelescope", "Loft_WestRailTop"),
                ("Loft_BrassTelescope", "Loft_FloorPouf"),
                ("Loft_BrassTelescope", "Loft_StandingArchedMirror"),
                ("Loft_BrassTelescope", "Loft_LowTable"),
                // Sprint 17 Clearance Pairs (Bar Service Bell, Loft Hourglass & Bistro Coaster+Spoon)
                ("Bar_BrassServiceBell", "Bar_WebsiteQrCard"),
                ("Bar_BrassServiceBell", "Hero_SoundboardPad"),
                ("Loft_BrassHourglass", "Loft_TableBooks"),
                ("Loft_BrassHourglass", "LoftDrink_Latte_01"),
                ("Loft_BrassHourglass", "Loft_StarProjector"),
                ("Loft_BrassHourglass", "Loft_TableHeadphones"),
                ("Bistro_LatteCoasterSpoon", "Bistro_GooseneckKettle"),
                ("Bistro_LatteCoasterSpoon", "Bistro_PourOverCoffee"),
                ("Bistro_LatteCoasterSpoon", "Bistro_TableCandles"),
                ("Bistro_LatteCoasterSpoon", "Bistro_CheesecakePlate"),
                // Sprint 21 Clearance Pairs (Elevated Channel Panel, Bar Vinyl Brush & Window Sill Headphone Stand)
                ("Panel_VinylChannelSelector", "Lounge_ChristmasTree"),
                ("Panel_VinylChannelSelector", "Lounge_BrassArcFloorLamp"),
                ("Bar_VinylCleaningBrush", "Bar_VinylWeightPuck"),
                ("Bar_VinylCleaningBrush", "BarCounter_HiFiControlDeck"),
                ("Bar_VinylCleaningBrush", "Hero_Turntable"),
                ("Bar_VinylCleaningBrush", "Turntable_DustCover"),
                ("WindowSill_HeadphoneStand", "WindowSill_BrassMetronome"),
                ("WindowSill_HeadphoneStand", "Pickup_MungBeanBag"),
                ("WindowSill_HeadphoneStand", "PottedPlant_WindowSouth"),
                ("WindowSill_HeadphoneStand", "WindowSill_Books"),
                ("WindowSill_HeadphoneStand", "WestSill_BrassBullnose"),
                // Promo Showcase Phones, Stands & 404 Privacy Panel Clearance Pairs
                ("Stand_HachimiPhone_Bar", "BarCounter_HiFiControlDeck"),
                ("Stand_HachimiPhone_Bar", "Hero_SoundboardPad"),
                ("Stand_HachimiPhone_Bar", "Bar_WebsiteQrCard"),
                ("Stand_HachimiPhone_Bar", "Bar_BrassServiceBell"),
                ("Pickup_HachimiPhone_Bar", "BarCounter_HiFiControlDeck"),
                ("Pickup_HachimiPhone_Bar", "Hero_SoundboardPad"),
                ("Pickup_HachimiPhone_Bar", "Bar_WebsiteQrCard"),
                ("Pickup_HachimiPhone_Bar", "Bar_BrassServiceBell"),
                ("Stand_HachimiPhone_Lounge", "Hero_VintageRadio_1603"),
                ("Stand_HachimiPhone_Lounge", "Lounge_ChristmasSnowglobe"),
                ("Pickup_HachimiPhone_Lounge", "Hero_VintageRadio_1603"),
                ("Pickup_HachimiPhone_Lounge", "Lounge_ChristmasSnowglobe"),
                ("Secret404_PrivacyPanel", "Poster_Secret404_Shrine"),
                ("Secret404_PrivacyPanel", "Secret_AltarPedestal")
            };

            int clipCount = 0;
            foreach (var (a, b) in pairs)
            {
                if (!TryGetWorldBounds(a, out Bounds ba) || !TryGetWorldBounds(b, out Bounds bb))
                {
                    sb.AppendLine($"  [SKIP]        {a} <-> {b} (not found)");
                    continue;
                }
                float gx = Mathf.Max(ba.min.x - bb.max.x, bb.min.x - ba.max.x);
                float gy = Mathf.Max(ba.min.y - bb.max.y, bb.min.y - ba.max.y);
                float gz = Mathf.Max(ba.min.z - bb.max.z, bb.min.z - ba.max.z);
                bool clips = gx < -0.005f && gy < -0.005f && gz < -0.005f;
                if (clips)
                {
                    clipCount++;
                    Debug.LogWarning($"[SceneGeometryAuditor] [CLIP!] {a} <-> {b} | gap=({gx * 100f:F1}cm, {gy * 100f:F1}cm, {gz * 100f:F1}cm)");
                }
                string tag = clips ? "[CLIP!]" : "[CLEAR]";
                sb.AppendLine($"  {tag,-13} {a} <-> {b} | gap=({gx * 100f:F1}cm, {gy * 100f:F1}cm, {gz * 100f:F1}cm)");
            }

            // Check hollow molding rails individually against the framed posters/ledges/plaques inside them (0 rail overlap!)
            var framedPairs = new (string frame, string poster)[]
            {
                ("WallMolding_North_Gallery", "Poster_NorthGallery_MidnightSpin"),
                ("WallMolding_North_LedgeBay", "NorthEast_FeaturedLedge"),
                ("WallMolding_North_LedgeBay", "WallSconce_NorthEast"),
                ("WallMolding_South_PosterBay", "Poster_SouthWall_HachimiLounge"),
                ("WallMolding_South_ContribBay", "Contributors_GalleryPlaque"),
                ("WallMolding_Loft_SouthBay", "Poster_Loft_SouthWall"),
                ("WallMolding_Loft_EastBay", "Poster_Loft_EastWall")
            };
            foreach (var (frameName, posterName) in framedPairs)
            {
                GameObject frameGo = FindObj(frameName);
                if (frameGo == null || !TryGetWorldBounds(posterName, out Bounds bp)) continue;
                bool anyRailClip = false;
                foreach (Renderer r in frameGo.GetComponentsInChildren<Renderer>(true))
                {
                    Bounds rb = r.bounds;
                    float gx = Mathf.Max(rb.min.x - bp.max.x, bp.min.x - rb.max.x);
                    float gy = Mathf.Max(rb.min.y - bp.max.y, bp.min.y - rb.max.y);
                    float gz = Mathf.Max(rb.min.z - bp.max.z, bp.min.z - rb.max.z);
                    if (gx < -0.005f && gy < -0.005f && gz < -0.005f)
                    {
                        anyRailClip = true;
                        clipCount++;
                        sb.AppendLine($"  [CLIP!]       {frameName}/{r.name} <-> {posterName} | gap=({gx * 100f:F1}cm, {gy * 100f:F1}cm, {gz * 100f:F1}cm)");
                    }
                }
                if (!anyRailClip)
                {
                    sb.AppendLine($"  [CLEAR]       {frameName} (4 rails) <-> {posterName}");
                }
            }

            sb.AppendLine();
            sb.AppendLine($"TOTAL_PAIRWISE_CLIPS={clipCount}");

            // Sprint 23 S23.2: Exact Scene Triangle Count & Top-5 Heaviest Mesh Telemetry for Quest/PC Budget Verification!
            long totalSceneTris = 0;
            long activeAtSpawnTris = 0;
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
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    tris += mesh.GetIndexCount(s) / 3;
                }
                totalMeshRenderers++;
                totalSceneTris += tris;
                bool isActive = mr.gameObject.activeInHierarchy && mr.enabled;
                if (isActive)
                {
                    activeMeshRenderers++;
                    activeAtSpawnTris += tris;
                }
                meshEntries.Add((mr.gameObject.name, tris, isActive));
            }
            foreach (SkinnedMeshRenderer smr in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            {
                if (!smr.gameObject.scene.IsValid() || smr.sharedMesh == null) continue;
                long tris = 0;
                for (int s = 0; s < smr.sharedMesh.subMeshCount; s++)
                {
                    tris += smr.sharedMesh.GetIndexCount(s) / 3;
                }
                totalMeshRenderers++;
                totalSceneTris += tris;
                bool isActive = smr.gameObject.activeInHierarchy && smr.enabled;
                if (isActive)
                {
                    activeMeshRenderers++;
                    activeAtSpawnTris += tris;
                }
                meshEntries.Add((smr.gameObject.name, tris, isActive));
            }
            meshEntries.Sort((a, b) => b.tris.CompareTo(a.tris));

            sb.AppendLine();
            sb.AppendLine("--- EXACT SCENE TRIANGLE TELEMETRY (S23.2) ---");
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

            string outPath = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "Logs", "scene_geometry_audit.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
            Debug.Log($"[SceneGeometryAuditor] Completed: TOTAL_PAIRWISE_CLIPS={clipCount}, TOTAL_SCENE_TRIANGLES={totalSceneTris}, ACTIVE_AT_SPAWN_TRIANGLES={activeAtSpawnTris} -> {outPath}");
        }

        private static GameObject FindObj(string name)
        {
            foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (go.scene.IsValid() && go.name == name) return go;
            }
            return null;
        }

        private static bool TryGetWorldBounds(string name, out Bounds bounds)
        {
            bounds = default;
            GameObject go = FindObj(name);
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
    }
}
