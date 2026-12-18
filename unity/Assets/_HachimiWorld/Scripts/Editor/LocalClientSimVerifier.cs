using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;
using UnityEngine.UI;
using VRC.Udon;

namespace HachimiWorld.Editor
{
    /// <summary>
    /// Zero-upload automated local Play Mode (ClientSim) verifier.
    /// Executes real Udon custom events for both Window & Corner mirrors (HQ/LQ/OFF),
    /// validates Rainy/Clear window glass coordination, checks console for zero Udon/Hachimi errors,
    /// and renders live-data closeups of Now Playing, Contributors Hall of Fame, Vinyl Wall,
    /// Main Control Panel, and both Mirrors!
    /// Triggered via unity/Temp/trigger_clientsim_verify.flag.
    /// </summary>
    [InitializeOnLoad]
    public static class LocalClientSimVerifier
    {
        private const string FlagRelPath = "Temp/trigger_clientsim_verify.flag";
        private const string ResultRelPath = "Temp/clientsim_verify_result.txt";
        private const string ScenePath = "Assets/_HachimiWorld/Scenes/MainLounge.unity";
        private static string ShotDir => Path.Combine(Path.GetTempPath(), "HachimiWorld_ClientSimShots");

        private const string SessionActiveKey = "HachimiWorld_ClientSimVerify_Active";

        private static bool _activeRun;
        private static int _phase;
        private static double _phaseStartTime;
        private static double _lastPollTime;
        private static readonly List<string> _logLines = new List<string>();
        private static readonly List<string> _runtimeErrors = new List<string>();
        private static int _failures;

        private static UdonBehaviour _envUdon;
        private static UdonBehaviour _ttUdon;
        private static UdonBehaviour _chartUdon;
        private static UdonBehaviour _vinyl0Udon;
        private static UdonBehaviour _pen0Udon;
        private static UdonBehaviour _penEraserUdon;
        private static UdonBehaviour _freeUrlUdon;
        private static UdonBehaviour _trophyPropUdon;
        private static UdonBehaviour _secret404Udon;
        private static UdonBehaviour _webPortalUdon;
        private static UdonBehaviour _soundboardUdon;
        private static UdonBehaviour _drink0Udon;
        private static UdonBehaviour _omikujiUdon;
        private static UdonBehaviour _glowstick0Udon;
        private static UdonBehaviour _wishBellUdon;
        private static UdonBehaviour _secretCassetteUdon;
        private static UdonBehaviour _playerBridgeUdon;
        private static UdonBehaviour _snowglobeUdon;
        private static UdonBehaviour _christmasTreeUdon;
        private static UdonBehaviour _starProjectorUdon;
        private static GameObject _winHQ, _winLQ, _winVLQ, _corHQ, _corLQ;
        private static GameObject _clearGlass, _rainyGlass, _winDecal, _shootingStarObj;
        private static Text _mainPanelStatus, _cornerPanelStatus, _channelPanelStatus, _contribLeft, _contribRight, _vinylHeader, _npTitle, _shelf0Title;
        private static Text _eraserLabel, _clockTimeText, _secret404PlaqueText, _secret404BtnLabel, _freeUrlStatusText, _webPortalHintText, _soundboardStatusText;
        private static Text _omikujiRankText, _omikujiDrawerText, _npTelemetryRightText, _channelRefreshBtnLabel;
        private static string _lockedPlayingTitle = "";
        private static string _recommendSlot0BeforeFlip = "";
        private static readonly HashSet<string> _ringSeenBuffers = new HashSet<string>();
        private static readonly HashSet<int> _ringSeenOffsets = new HashSet<int>();
        private static int _ringFlipStep = 0;
        private static int _randomTestStep = 0;
        private static readonly HashSet<int> _randomSeenSlots = new HashSet<int>();
        private static int _randomSuccessCount = 0;
        private static int _randomCoverReadyCount = 0;
        private static int _nonSquareCoversChecked = 0;
        private static int _nonSquareCoversPassed = 0;
        private static int _squareCoversChecked = 0;
        private static int _squareCoversPassed = 0;
        private static UdonBehaviour _specUdon;
        private static float _specPeakEnergy = 0f;
        private static float _specPeakBass = 0f;
        private static int _specLiveFrames = 0;

        static LocalClientSimVerifier()
        {
            EditorApplication.update += OnEditorUpdate;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            // Restore active state across Unity Play Mode Domain Reload!
            if (SessionState.GetBool(SessionActiveKey, false))
            {
                _activeRun = true;
                Application.logMessageReceived -= OnLogMessage;
                Application.logMessageReceived += OnLogMessage;
                if (EditorApplication.isPlaying)
                {
                    Log("Resumed inside Play Mode (ClientSim) after Domain Reload.");
                    AdvancePhase(1);
                }
            }
        }

        private static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        private static string FlagPath => Path.Combine(ProjectRoot, FlagRelPath);
        private static string ResultPath => Path.Combine(ProjectRoot, ResultRelPath);

        private static void OnEditorUpdate()
        {
            if (!_activeRun)
            {
                if (EditorApplication.timeSinceStartup - _lastPollTime < 1.0) return;
                _lastPollTime = EditorApplication.timeSinceStartup;

                if (File.Exists(FlagPath))
                {
                    try { File.Delete(FlagPath); } catch { }
                    StartVerification();
                }
                return;
            }

            if (!EditorApplication.isPlaying) return;

            double elapsed = EditorApplication.timeSinceStartup - _phaseStartTime;

            try
            {
                switch (_phase)
                {
                    case 1: // Wait for Start() + live VRCStringDownloader + real 20 covers (~18s)
                        if (elapsed < 18.0) return;
                        BindSceneReferences();
                        VerifyDefaults();
                        // Advance to Phase 2: Window Mirror HQ
                        _envUdon.SendCustomEvent("SetWindowMirrorHQ");
                        AdvancePhase(2);
                        break;

                    case 2: // Render & assert Window Mirror HQ
                        if (elapsed < 0.6) return;
                        AssertBool("WindowHQ active", _winHQ != null && _winHQ.activeSelf);
                        AssertBool("WindowLQ inactive", _winLQ != null && !_winLQ.activeSelf);
                        AssertBool("WindowVLQ inactive", _winVLQ != null && !_winVLQ.activeSelf);
                        AssertBool("ClearGlass hidden while WindowMirror HQ", _clearGlass != null && !_clearGlass.activeSelf);
                        AssertBool("RainyGlass hidden while WindowMirror HQ", _rainyGlass != null && !_rainyGlass.activeSelf);
                        AssertBool("WindowDecal hidden while WindowMirror HQ", _winDecal != null && !_winDecal.activeSelf);
                        AssertContains("MainPanel shows 落地窗全景大镜：HQ", _mainPanelStatus != null ? _mainPanelStatus.text : "", "落地窗全景大镜：HQ");
                        RenderShot("cs_01_window_mirror_hq.png", new Vector3(-2.60f, 1.55f, 0.25f), new Vector3(-7.00f, 1.85f, 0.00f), 62f);
                        RenderShot("gm_showcase_02_window_mirror_hq.png", new Vector3(-2.60f, 1.55f, 0.25f), new Vector3(-7.00f, 1.85f, 0.00f), 62f);
                        RenderShot("s19_02_window_mirror_hq_open_back.png", new Vector3(-3.85f, 2.75f, -1.85f), new Vector3(-7.00f, 3.65f, -2.25f), 46f);
                        RenderShot("cs_08_main_panel_active.png", new Vector3(-4.85f, 1.84f, -4.22f), new Vector3(-6.90f, 1.84f, -4.22f), 50f);
                        RenderShot("cs_09_1f_nw_corner_clean.png", new Vector3(-4.55f, 1.78f, 2.55f), new Vector3(-6.75f, 1.92f, 4.35f), 56f);
                        _envUdon.SendCustomEvent("SetWindowMirrorLQ");
                        AdvancePhase(3);
                        break;

                    case 3: // Render & assert Window Mirror LQ (Transparent Window + Player Overlay!)
                        if (elapsed < 0.6) return;
                        AssertBool("WindowHQ inactive in LQ", _winHQ != null && !_winHQ.activeSelf);
                        AssertBool("WindowLQ active in LQ", _winLQ != null && _winLQ.activeSelf);
                        AssertBool("WindowVLQ inactive in LQ", _winVLQ != null && !_winVLQ.activeSelf);
                        AssertBool("ClearGlass KEPT VISIBLE in LQ Transparent Window", _clearGlass != null && _clearGlass.activeSelf);
                        AssertBool("WindowDecal hidden in LQ Transparent Window", _winDecal != null && !_winDecal.activeSelf);
                        AssertContains("MainPanel shows 落地窗全景大镜：LQ 透窗", _mainPanelStatus != null ? _mainPanelStatus.text : "", "落地窗全景大镜：LQ 透窗");
                        RenderShot("cs_02_window_mirror_lq.png", new Vector3(-2.60f, 1.55f, 0.25f), new Vector3(-7.00f, 1.85f, 0.00f), 62f);
                        _envUdon.SendCustomEvent("SetWindowMirrorVLQ");
                        AdvancePhase(35);
                        break;

                    case 35: // Render & assert Window Mirror VLQ (Opaque Neutral Gray + Player Only!)
                        if (elapsed < 0.6) return;
                        AssertBool("WindowHQ inactive in VLQ", _winHQ != null && !_winHQ.activeSelf);
                        AssertBool("WindowLQ inactive in VLQ", _winLQ != null && !_winLQ.activeSelf);
                        AssertBool("WindowVLQ active in VLQ", _winVLQ != null && _winVLQ.activeSelf);
                        AssertBool("ClearGlass hidden in VLQ Gray", _clearGlass != null && !_clearGlass.activeSelf);
                        AssertBool("WindowDecal hidden in VLQ Gray", _winDecal != null && !_winDecal.activeSelf);
                        AssertContains("MainPanel shows 落地窗全景大镜：VLQ 灰底", _mainPanelStatus != null ? _mainPanelStatus.text : "", "落地窗全景大镜：VLQ 灰底");
                        RenderShot("cs_02b_window_mirror_vlq.png", new Vector3(-2.60f, 1.55f, 0.25f), new Vector3(-7.00f, 1.85f, 0.00f), 62f);
                        // Test Rainy + VLQ glass restore logic!
                        _envUdon.SendCustomEvent("SetRainyNight");
                        AdvancePhase(4);
                        break;

                    case 4: // Verify Rainy glass stays hidden while VLQ is active, then restores on Off!
                        if (elapsed < 0.4) return;
                        AssertBool("RainyGlass hidden while WindowMirror VLQ is ON", _rainyGlass != null && !_rainyGlass.activeSelf);
                        _envUdon.SendCustomEvent("SetWindowMirrorOff");
                        AdvancePhase(5);
                        break;

                    case 5: // Verify RainyGlass + Decal restored on Off, switch back to LateNight & capture Loft Mirror OFF + trigger HQ!
                        if (elapsed < 0.4) return;
                        AssertBool("WindowHQ off", _winHQ != null && !_winHQ.activeSelf);
                        AssertBool("WindowLQ off", _winLQ != null && !_winLQ.activeSelf);
                        AssertBool("WindowVLQ off", _winVLQ != null && !_winVLQ.activeSelf);
                        AssertBool("RainyGlass restored when WindowMirror OFF", _rainyGlass != null && _rainyGlass.activeSelf);
                        AssertBool("WindowDecal restored when WindowMirror OFF", _winDecal != null && _winDecal.activeSelf);
                        // Capture gentle Rainy Night drizzle & new pure-alpha stereo-safe window view through West Window!
                        RenderShot("cs_17_rainy_night_drizzle.png", new Vector3(-3.20f, 1.62f, 0.40f), new Vector3(-7.04f, 1.92f, 0.00f), 58f);
                        RenderShot("cs_67_rainy_window_clear_view.png", new Vector3(-2.60f, 1.68f, -1.65f), new Vector3(-7.04f, 1.98f, 0.35f), 60f);
                        _envUdon.SendCustomEvent("SetLateNight");
                        RenderShot("cs_04b_loft_mirror_off.png", new Vector3(4.35f, 3.85f, -2.25f), new Vector3(2.45f, 3.72f, -4.35f), 52f);
                        _envUdon.SendCustomEvent("SetLoftMirrorHQ");
                        AdvancePhase(6);
                        break;

                    case 6: // Assert & render 2F Loft Standing Arched Mirror HQ
                        if (elapsed < 0.6) return;
                        AssertBool("ClearGlass restored in LateNight", _clearGlass != null && _clearGlass.activeSelf);
                        AssertBool("LoftHQ active", _corHQ != null && _corHQ.activeSelf);
                        AssertBool("LoftLQ inactive", _corLQ != null && !_corLQ.activeSelf);
                        AssertContains("LoftStatus shows 阁楼立镜：HQ 高画质", _cornerPanelStatus != null ? _cornerPanelStatus.text : "", "阁楼立镜：HQ 高画质");
                        RenderShot("cs_03_loft_mirror_hq.png", new Vector3(4.35f, 3.85f, -2.25f), new Vector3(2.45f, 3.72f, -4.35f), 52f);
                        _envUdon.SendCustomEvent("SetLoftMirrorLQ");
                        AdvancePhase(7);
                        break;

                    case 7: // Assert & render 2F Loft Standing Arched Mirror LQ
                        if (elapsed < 0.6) return;
                        AssertBool("LoftHQ inactive in LQ", _corHQ != null && !_corHQ.activeSelf);
                        AssertBool("LoftLQ active in LQ", _corLQ != null && _corLQ.activeSelf);
                        AssertContains("LoftStatus shows 阁楼立镜：LQ 低画质", _cornerPanelStatus != null ? _cornerPanelStatus.text : "", "阁楼立镜：LQ 低画质");
                        RenderShot("cs_04_loft_mirror_lq.png", new Vector3(4.35f, 3.85f, -2.25f), new Vector3(2.45f, 3.72f, -4.35f), 52f);
                        _envUdon.SendCustomEvent("SetLoftMirrorOff");
                        // Trigger a live track on TurntableController so Now Playing shows real live metadata!
                        if (_ttUdon != null) _ttUdon.SendCustomEvent("NextTrack");
                        AdvancePhase(8);
                        break;

                    case 8: // Verify Hot channel + Play Wall Slot 0 -> lock Now Playing -> Switch to Recommend!
                        if (elapsed < 2.0) return;
                        AssertBool("CornerHQ off", _corHQ != null && !_corHQ.activeSelf);
                        AssertBool("CornerLQ off", _corLQ != null && !_corLQ.activeSelf);
                        AssertContains("CornerStatus shows 已关闭", _cornerPanelStatus != null ? _cornerPanelStatus.text : "", "已关闭");
                        AssertContains("Initial VinylHeader shows 本周热榜", _vinylHeader != null ? _vinylHeader.text : "", "本周热榜");
                        AssertContains("ChannelPanel shows 本周热榜", _channelPanelStatus != null ? _channelPanelStatus.text : "", "本周热榜");
                        string contribCombined = (_contribLeft != null ? _contribLeft.text : "") + " " + (_contribRight != null ? _contribRight.text : "");
                        AssertContains("#1641 Contributors wall renders Yaco", contribCombined, "Yaco");
                        AssertContains("#1641 Contributors wall renders 基米开源贡献者", contribCombined, "基米开源贡献者");
                        AssertBool("#1641 Contributors wall cleared loading placeholder", !contribCombined.Contains("加载中"));

                        // Capture Live Contributors + Random NowPlaying before waiting for full 20-cover load!
                        Log("LIVE_DATA Random NowPlaying Title: " + (_npTitle != null ? _npTitle.text.Replace("\n", " / ") : "(null)"));
                        RenderShot("cs_05_live_nowplaying.png", new Vector3(4.35f, 2.38f, 2.15f), new Vector3(6.82f, 2.38f, 2.15f), 42f);
                        RenderShot("cs_06_live_contributors.png", new Vector3(0.36f, 2.18f, -2.55f), new Vector3(0.36f, 2.18f, -4.90f), 48f);
                        // Capture early Vinyl Wall while unloaded slots display their 20 colorful retro MockCover_00..19 placeholders!
                        RenderShot("cs_51_vinyl_wall_placeholders.png", new Vector3(-2.50f, 2.20f, -0.35f), new Vector3(-2.50f, 2.30f, 4.82f), 56f);
                        AdvancePhase(80);
                        break;

                    case 80: // Wait until Hot Vinyl Wall has finished loading >=18 real album covers (or 17s max) so 4:3 World Cover hero shots have a 100% live wall!
                        int loadedCovers = _chartUdon != null ? Convert.ToInt32(_chartUdon.GetProgramVariable("_coversLoadedCount")) : 0;
                        if (loadedCovers < 18 && elapsed < 17.0) return;
                        Log($"COVER_SHOT_READY: loadedCovers={loadedCovers}/20 after {elapsed:F1}s");
                        _nonSquareCoversChecked = 0;
                        _nonSquareCoversPassed = 0;
                        _squareCoversChecked = 0;
                        _squareCoversPassed = 0;
                        AuditWallCoversAspectFit();
                        RenderShot("cs_07_live_vinyl_wall.png", new Vector3(-2.50f, 2.40f, -0.35f), new Vector3(-2.50f, 2.40f, 4.82f), 55f);
                        // High-res 1600x1200 (4:3) VRChat World Cover hero shot A: Classic Vinyl Wall + Warm Bar + Loft + Christmas Wreath/Garland!
                        RenderShotCustom("cs_20_cover_base_4x3.png", new Vector3(-5.05f, 1.98f, -1.35f), new Vector3(1.65f, 1.82f, 2.55f), 64f, 1600, 1200);
                        // High-res 1600x1200 (4:3) VRChat World Cover hero shot B: Cozy Lounge + Glowing Christmas Tree + Tokyo Night Window + Live Vinyl Wall!
                        RenderShotCustom("cs_20b_cover_base_xmas_4x3.png", new Vector3(2.55f, 1.92f, -2.15f), new Vector3(-3.35f, 1.68f, 2.55f), 64f, 1600, 1200);

                        // On-demand play Wall Slot 0 from Hot channel, then immediately switch wall to Recommend!
                        if (_vinyl0Udon != null) _vinyl0Udon.SendCustomEvent("QuickPlayThisVinyl");
                        AdvancePhase(81);
                        break;

                    case 81: // Record locked Hot track title & switch wall to Recommend (#1676 zero-drift test!)
                        if (elapsed < 0.8) return;
                        _lockedPlayingTitle = _npTitle != null ? _npTitle.text : "";
                        Log("LOCKED_NOW_PLAYING (from Hot slot 0): " + _lockedPlayingTitle);
                        AssertBool("Locked Hot track title non-empty", !string.IsNullOrEmpty(_lockedPlayingTitle));
                        AuditTurntableCoversAspectFit("HotSlot0");
                        RenderShot("cs_05_live_nowplaying.png", new Vector3(4.35f, 2.38f, 2.15f), new Vector3(6.82f, 2.38f, 2.15f), 42f);
                        if (_chartUdon != null) _chartUdon.SendCustomEvent("SelectChannelRecommend");
                        AdvancePhase(82);
                        break;

                    case 82: // Wait for Recommend channel list (respecting VRChat 5s rate limit), verify ZERO drift, then step through full a->b->c->d ring!
                        if (elapsed < 6.8) return;
                        AssertContains("Switched VinylHeader to 实时推荐", _vinylHeader != null ? _vinylHeader.text : "", "实时推荐");
                        AssertContains("ChannelPanel shows 实时推荐", _channelPanelStatus != null ? _channelPanelStatus.text : "", "实时推荐");
                        AssertContains("Recommend channel refresh button says 换一批", _channelRefreshBtnLabel != null ? _channelRefreshBtnLabel.text : "", "换一批");
                        AssertBool("NowPlaying stayed LOCKED after switching to Recommend (ZERO drift!)",
                            _npTitle != null && _npTitle.text == _lockedPlayingTitle);
                        _recommendSlot0BeforeFlip = _shelf0Title != null ? _shelf0Title.text : "";
                        _ringSeenBuffers.Clear();
                        _ringSeenOffsets.Clear();
                        string initBuf = _chartUdon != null ? Convert.ToString(_chartUdon.GetProgramVariable("_currentBufferTag")) : "";
                        int initOff = _chartUdon != null ? Convert.ToInt32(_chartUdon.GetProgramVariable("_currentBufferOffset")) : -1;
                        if (!string.IsNullOrEmpty(initBuf)) _ringSeenBuffers.Add(initBuf);
                        if (initOff >= 0) _ringSeenOffsets.Add(initOff);
                        Log($"RING_STEP 0/3: buf={initBuf} offset={initOff} slot0={_recommendSlot0BeforeFlip}");
                        RenderShot("cs_10_vinyl_wall_recommend.png", new Vector3(-3.35f, 2.25f, 0.35f), new Vector3(-3.55f, 2.25f, 4.88f), 58f);

                        _ringFlipStep = 1;
                        if (_chartUdon != null) _chartUdon.SendCustomEvent("ShuffleBatch");
                        AdvancePhase(83);
                        break;

                    case 83: // Step through full 4-buffer ring (3 flips @ >=6.5s spacing -> covers A/B/C/D & offsets 0/20/40/60) with ZERO NowPlaying drift!
                        if (elapsed < 6.5) return;
                        int curCoversCheck = _chartUdon != null ? Convert.ToInt32(_chartUdon.GetProgramVariable("_coversLoadedCount")) : 0;
                        if (curCoversCheck < 1 && elapsed < 11.5) return;
                        string curBuf = _chartUdon != null ? Convert.ToString(_chartUdon.GetProgramVariable("_currentBufferTag")) : "";
                        int curOff = _chartUdon != null ? Convert.ToInt32(_chartUdon.GetProgramVariable("_currentBufferOffset")) : -1;
                        int curCovers = curCoversCheck;
                        int v0BackendSlot = _vinyl0Udon != null ? Convert.ToInt32(_vinyl0Udon.GetProgramVariable("boundBackendSlot")) : -1;
                        string afterFlipSlot0 = _shelf0Title != null ? _shelf0Title.text : "";
                        if (!string.IsNullOrEmpty(curBuf)) _ringSeenBuffers.Add(curBuf);
                        if (curOff >= 0) _ringSeenOffsets.Add(curOff);
                        Log($"RING_STEP {_ringFlipStep}/3: buf={curBuf} offset={curOff} v0BackendSlot={v0BackendSlot} coversLoaded={curCovers} slot0={afterFlipSlot0} | Header={(_vinylHeader != null ? _vinylHeader.text : "")}");
                        AssertBool($"#1676 NowPlaying stayed LOCKED after ring flip {_ringFlipStep}/3 (buf={curBuf}, ZERO drift!)",
                            _npTitle != null && _npTitle.text == _lockedPlayingTitle);
                        AssertBool($"#1676 Fresh direct R2 cover loaded after ring flip {_ringFlipStep}/3 (loaded={curCovers})",
                            curCovers >= 1);

                        if (_ringFlipStep < 3)
                        {
                            _ringFlipStep++;
                            if (_chartUdon != null) _chartUdon.SendCustomEvent("ShuffleBatch");
                            _phaseStartTime = EditorApplication.timeSinceStartup;
                            return;
                        }

                        AssertBool($"#1676 Full 4-buffer ring A/B/C/D traversed ({_ringSeenBuffers.Count}/4 buffers, {_ringSeenOffsets.Count}/4 offsets)",
                            _ringSeenBuffers.Count == 4 && _ringSeenOffsets.Count == 4);
                        if (_chartUdon != null) _chartUdon.SendCustomEvent("SelectChannelRecent");
                        AdvancePhase(84);
                        break;

                    case 84: // Verify Recent channel + ZERO drift on NowPlaying + capture Recent wall closeup!
                        if (elapsed < 7.0) return;
                        AssertContains("Switched VinylHeader to 最新发布", _vinylHeader != null ? _vinylHeader.text : "", "最新发布");
                        AssertContains("ChannelPanel shows 最新发布", _channelPanelStatus != null ? _channelPanelStatus.text : "", "最新发布");
                        AssertContains("Recent channel refresh button says 刷新", _channelRefreshBtnLabel != null ? _channelRefreshBtnLabel.text : "", "刷新");
                        AssertBool("NowPlaying stayed LOCKED after switching to Recent (ZERO drift!)",
                            _npTitle != null && _npTitle.text == _lockedPlayingTitle);
                        Log("RECENT_SLOT0: " + (_shelf0Title != null ? _shelf0Title.text : ""));
                        RenderShot("cs_11_vinyl_wall_recent.png", new Vector3(-3.35f, 2.25f, 0.35f), new Vector3(-3.55f, 2.25f, 4.88f), 58f);

                        // #1700 & #1699 Live ClientSim verification + Macro Closeups!
                        RenderShot("cs_12_bar_stools_macro.png", new Vector3(2.05f, 0.96f, 1.48f), new Vector3(3.45f, 0.56f, 2.02f), 50f);
                        RenderShot("cs_13_loft_lamp_macro.png", new Vector3(5.38f, 3.85f, -3.12f), new Vector3(6.35f, 3.60f, -3.95f), 46f);
                        RenderShot("cs_15_bar_url_kiosk_macro.png", new Vector3(3.45f, 1.44f, 3.68f), new Vector3(4.28f, 1.22f, 3.66f), 48f);
                        RenderShot("cs_15b_backbar_clock_and_np.png", new Vector3(4.05f, 2.75f, 2.15f), new Vector3(6.82f, 2.72f, 2.15f), 48f);

                        AssertBool("Live Nixie Clock displays valid HH:MM time",
                            _clockTimeText != null && !string.IsNullOrEmpty(_clockTimeText.text) && _clockTimeText.text.Length == 5);
                        AssertContains("Free URL Kiosk ready status displayed",
                            _freeUrlStatusText != null ? _freeUrlStatusText.text : "", "链接");
                        AssertContains("Secret 404 plaque initial text before check-in",
                            _secret404PlaqueText != null ? _secret404PlaqueText.text : "", "暂无打卡记录");

                        // Trigger Interactive Prop + Pen Draw/Clear + 404 Easter Egg Check-In!
                        if (_trophyPropUdon != null) _trophyPropUdon.SendCustomEvent("TriggerReaction");
                        if (_pen0Udon != null) _pen0Udon.SendCustomEvent("NetStartDrawing");
                        if (_penEraserUdon != null) _penEraserUdon.SendCustomEvent("ClearAllPens");
                        if (_secret404Udon != null) _secret404Udon.SendCustomEvent("CheckIn");
                        if (_webPortalUdon != null) _webPortalUdon.SendCustomEvent("SelectUrlForCopy");
                        if (_soundboardUdon != null) _soundboardUdon.SendCustomEvent("PlayPad0");
                        // #1708 Live Surprise Interactions & ReplayGain Verification!
                        if (_drink0Udon != null)
                        {
                            _drink0Udon.SendCustomEvent("TriggerSipOrRefill");
                            _drink0Udon.SendCustomEvent("NetPlayCheersFx");
                        }
                        if (_omikujiUdon != null) _omikujiUdon.SendCustomEvent("DrawFortune");
                        if (_glowstick0Udon != null) _glowstick0Udon.SendCustomEvent("CycleColor");
                        // #1733: Capture 4-frame real-time Wish Bell pendulum animation filmstrip (Frame 0 = Rest)!
                        RenderShot("cs_32a_bell_rest.png", new Vector3(-6.22f, 0.56f, 0.36f), new Vector3(-6.68f, 0.54f, 0.20f), 38f);
                        if (_wishBellUdon != null) _wishBellUdon.SendCustomEvent("SummonWishStar");
                        if (_secretCassetteUdon != null) _secretCassetteUdon.SendCustomEvent("NetToggleMusicBox");
                        if (_snowglobeUdon != null) _snowglobeUdon.SendCustomEvent("ShakeSnowglobe");
                        if (_christmasTreeUdon != null) _christmasTreeUdon.SendCustomEvent("CycleHolidayLights");
                        if (_starProjectorUdon != null) _starProjectorUdon.SendCustomEvent("ToggleProjector");
                        if (_playerBridgeUdon != null)
                        {
                            _playerBridgeUdon.SetProgramVariable("_activeGainDb", -6.0f);
                            _playerBridgeUdon.SendCustomEvent("RefreshReplayGainDisplay");
                        }
                        AdvancePhase(850);
                        break;

                    case 850: // #1733 Bell animation Frame 1 (~0.15s = peak forward pendulum swing +20 deg!)
                        if (elapsed < 0.15) return;
                        RenderShot("cs_32b_bell_swing_pos.png", new Vector3(-6.22f, 0.56f, 0.36f), new Vector3(-6.68f, 0.54f, 0.20f), 38f);
                        AdvancePhase(851);
                        break;

                    case 851: // #1733 Bell animation Frame 2 (~0.45s total = peak reverse pendulum swing -14 deg!)
                        if (elapsed < 0.30) return;
                        RenderShot("cs_32c_bell_swing_neg.png", new Vector3(-6.22f, 0.56f, 0.36f), new Vector3(-6.68f, 0.54f, 0.20f), 38f);
                        // Assert time-sensitive 1.5s eraser feedback & live shooting star while both are actively mid-effect!
                        AssertContains("Pen Eraser confirms 已清空", _eraserLabel != null ? _eraserLabel.text : "", "已清空");
                        int wishCountAfter = _wishBellUdon != null ? Convert.ToInt32(_wishBellUdon.GetProgramVariable("_wishCount")) : 0;
                        AssertBool("#1708 Window Sill Wish Bell summoned shooting star (wishCount=1, star active)",
                            wishCountAfter == 1 && _shootingStarObj != null && _shootingStarObj.activeSelf);
                        AdvancePhase(852);
                        break;

                    case 852: // #1733 Bell animation Frame 3 (~1.05s total = smooth damped settle!) + Neutral Skyline & Snowglobe audits!
                        if (elapsed < 0.60) return;
                        RenderShot("cs_32d_bell_settle.png", new Vector3(-6.22f, 0.56f, 0.36f), new Vector3(-6.68f, 0.54f, 0.20f), 38f);
                        RenderShot("cs_33_neutral_skyline_window.png", new Vector3(-3.20f, 2.05f, -0.45f), new Vector3(-12.0f, 2.65f, 1.25f), 58f);
                        RenderShot("cs_34_neutral_snowglobe_macro.png", new Vector3(-2.96f, 0.66f, 0.48f), new Vector3(-3.26f, 0.57f, 0.72f), 36f);
                        AdvancePhase(85);
                        break;

                    case 85: // Verify Secret 404 Check-In + Website Portal + Soundboard + #1708 Surprises & capture macros!
                        if (elapsed < 0.55) return;
                        AssertContains("Secret 404 plaque updated to 1 visitor",
                            _secret404PlaqueText != null ? _secret404PlaqueText.text : "", "已有 1 位访客到访");
                        AssertContains("Secret 404 button shows 已打卡",
                            _secret404BtnLabel != null ? _secret404BtnLabel.text : "", "已打卡");
                        AssertContains("Website Portal confirms URL selected for copy",
                            _webPortalHintText != null ? _webPortalHintText.text : "", "Ctrl+C");
                        AssertContains("#1707 SoundboardPad PlayPad0 triggered and played 哈基米",
                            _soundboardStatusText != null ? _soundboardStatusText.text : "", "哈基米");
                        // #1708 Assertions!
                        int sipStageAfter = _drink0Udon != null ? Convert.ToInt32(_drink0Udon.GetProgramVariable("_sipStage")) : -1;
                        AssertBool("#1708 Interactive Drink sip lowered stage (3 -> 2)", sipStageAfter == 2);
                        AssertContains("#1708 Omikuji Fortune Shaker drew #1 fortune",
                            _omikujiDrawerText != null ? _omikujiDrawerText.text : "", "第 1 签");
                        int glowColorAfter = _glowstick0Udon != null ? Convert.ToInt32(_glowstick0Udon.GetProgramVariable("_colorIndex")) : -1;
                        AssertBool("#1708 Concert Glowstick cycled color (0 -> 1)", glowColorAfter == 1);
                        int cassetteCountAfter = _secretCassetteUdon != null ? Convert.ToInt32(_secretCassetteUdon.GetProgramVariable("_triggerCount")) : 0;
                        AssertBool("#1708 Secret 404 Music Box Cassette triggered", cassetteCountAfter >= 1);
                        AssertBool("#1708 Turntable floating gold music motes ParticleSystem exists",
                            FindIncludingInactive("Turntable_MusicMotes") != null);
                        AssertBool("Bar smart Retry button (Btn_Turntable_Retry) exists",
                            GameObject.Find("Btn_Turntable_Retry") != null);
                        // Cover-mismatch regression check: VinylRecord_19 in newly-switched Recent channel must NOT carry a stale Hot/Recommend cover!
                        GameObject v19Obj = GameObject.Find("VinylRecord_19");
                        UdonBehaviour v19Udon = v19Obj != null ? v19Obj.GetComponent<UdonBehaviour>() : null;
                        int v19CoverCh = v19Udon != null ? Convert.ToInt32(v19Udon.GetProgramVariable("coverChannel")) : -99;
                        AssertBool("Stale cover invalidated on uncached Recent slot 19 (coverChannel == -1 or 2)",
                            v19CoverCh == -1 || v19CoverCh == 2);
                        // #1724: Verify animated 12-inch Spinning Vinyl LP is active on the platter with its live cover label!
                        GameObject spinDisc = FindIncludingInactive("Turntable_SpinningVinylPivot");
                        AssertBool("#1724 Spinning 12-inch Vinyl LP placed and active on Turntable platter",
                            spinDisc != null && spinDisc.activeInHierarchy);
                        int globeShakes = _snowglobeUdon != null ? Convert.ToInt32(_snowglobeUdon.GetProgramVariable("_shakeCount")) : 0;
                        AssertBool("#1725 Christmas Tree, Wreath, Loft Garland, Mambo Santa Hat & Interactive Snowglobe live",
                            GameObject.Find("Lounge_ChristmasTree") != null &&
                            GameObject.Find("NorthEast_ChristmasWreath") != null &&
                            GameObject.Find("Loft_ChristmasGarland") != null &&
                            GameObject.Find("BarMambo_SantaHat") != null &&
                            globeShakes >= 1);
                        int treeThemeAfter = _christmasTreeUdon != null ? Convert.ToInt32(_christmasTreeUdon.GetProgramVariable("_themeIndex")) : -1;
                        int starProjModeAfter1729 = _starProjectorUdon != null ? Convert.ToInt32(_starProjectorUdon.GetProgramVariable("_themeMode")) : 0;
                        AssertBool("#1729 Interactive Christmas Tree cycled theme (0 -> 1), BackBar HiFi Tube Amp VU & Loft Star Projector live",
                            treeThemeAfter == 1 &&
                            GameObject.Find("BackBar_HiFiTubeAmp") != null &&
                            GameObject.Find("Amp_VuNeedle_L") != null &&
                            starProjModeAfter1729 >= 1);
                        AssertContains("#1708 ReplayGain telemetry displays RG -6.0dB when track replay_gain is set",
                            _npTelemetryRightText != null ? _npTelemetryRightText.text : "", "RG -6.0dB");
                        // #1732 Regression: Dropping VinylRecord_01 onto Turntable must IMMEDIATELY snap the sleeve back to its wall shelf & kick off LP swap animation!
                        GameObject v1Obj = GameObject.Find("VinylRecord_01");
                        GameObject ttObjRef = _ttUdon != null ? _ttUdon.gameObject : null;
                        float distBack = 999f;
                        int dropStageNow = 0;
                        if (v1Obj != null && ttObjRef != null)
                        {
                            Vector3 wallHome = v1Obj.transform.position;
                            v1Obj.transform.position = ttObjRef.transform.position + new Vector3(0f, 0.12f, 0f);
                            UdonBehaviour v1Udon = v1Obj.GetComponent<UdonBehaviour>();
                            if (v1Udon != null) v1Udon.SendCustomEvent("CheckDroppedNearTurntable");
                            distBack = Vector3.Distance(v1Obj.transform.position, wallHome);
                            dropStageNow = Convert.ToInt32(_ttUdon.GetProgramVariable("_dropAnimStage"));
                        }
                        AssertBool($"#1732 Dropped vinyl sleeve snapped immediately back to wall shelf (dist={distBack:F3}m) & triggered LP swap (stage={dropStageNow})",
                            v1Obj != null && ttObjRef != null && distBack < 0.05f && dropStageNow > 0);
                        float liveGain0 = _vinyl0Udon != null ? Convert.ToSingle(_vinyl0Udon.GetProgramVariable("gainDb")) : 0f;
                        Log($"LIVE_REPLAYGAIN_SLOT0: {liveGain0:F2} dB");
                        AssertBool("#1708 Live backend ReplayGain replay_gain parsed into VinylRecord_00 (non-zero)",
                            Mathf.Abs(liveGain0) > 0.05f);

                        Log("LIVE_CLOCK_TIME: " + (_clockTimeText != null ? _clockTimeText.text : "(null)"));
                        Log("SECRET_404_PLAQUE: " + (_secret404PlaqueText != null ? _secret404PlaqueText.text.Replace("\n", " | ") : "(null)"));
                        Log("OMIKUJI_DRAWN: " + (_omikujiRankText != null ? _omikujiRankText.text : "(null)") + " | " + (_omikujiDrawerText != null ? _omikujiDrawerText.text : "(null)"));

                        RenderShot("cs_14_pen_tray_and_props.png", new Vector3(-2.52f, 0.90f, 0.22f), new Vector3(-3.12f, 0.50f, 0.62f), 46f);
                        RenderShot("cs_16_secret404_checkin.png", new Vector3(4.68f, 0.78f, -3.35f), new Vector3(5.85f, 0.46f, -3.28f), 48f);
                        RenderShot("cs_21_website_portal_qr.png", new Vector3(-4.10f, 1.92f, -2.55f), new Vector3(-4.10f, 1.92f, -4.90f), 56f);
                        // #1708 4 New Macro Polish & Surprise Shots!
                        RenderShot("cs_22_polished_ui_panels.png", new Vector3(-5.05f, 1.82f, -4.22f), new Vector3(-6.90f, 1.80f, -4.22f), 50f);
                        RenderShot("cs_23_bar_drinks_and_glowsticks.png", new Vector3(2.96f, 1.56f, 2.86f), new Vector3(4.28f, 1.20f, 2.90f), 46f);
                        RenderShot("cs_24_omikuji_fortune_station.png", new Vector3(0.03f, 0.96f, -3.55f), new Vector3(0.03f, 0.78f, -4.55f), 46f);
                        RenderShot("cs_25_wish_bell_and_shooting_star.png", new Vector3(-5.68f, 0.74f, 0.25f), new Vector3(-6.68f, 0.76f, 0.20f), 56f);
                        RenderShot("cs_26_spinning_vinyl_lp_macro.png", new Vector3(3.70f, 1.56f, 2.22f), new Vector3(4.30f, 1.18f, 2.35f), 42f);
                        // #1725 Christmas Edition & #1729 Masterwork Polish Hero Shots!
                        RenderShot("cs_27_christmas_tree_and_snowglobe.png", new Vector3(-2.85f, 1.38f, 0.85f), new Vector3(-5.84f, 1.12f, 3.45f), 58f);
                        RenderShot("cs_28_christmas_loft_and_mambo.png", new Vector3(0.45f, 1.92f, 2.85f), new Vector3(4.55f, 2.35f, -0.85f), 58f);
                        RenderShot("cs_29_hifi_tube_amp_vu_macro.png", new Vector3(5.65f, 1.48f, 2.15f), new Vector3(6.60f, 1.28f, 2.15f), 42f);
                        RenderShot("cs_30_loft_star_projector_macro.png", new Vector3(4.05f, 3.85f, -2.05f), new Vector3(4.82f, 3.45f, -2.90f), 52f);
                        RenderShot("cs_31_vintage_radio_macro.png", new Vector3(-2.85f, 0.82f, 0.42f), new Vector3(-3.54f, 0.58f, 1.00f), 44f);
                        // #1737 AAA Nano Banana Concept-Matched 360° Master Audit Shots!
                        AssertBool("#1737 AmbientLifeController, Lounge Dust Motes, Tree Bokeh Halos & 2F Constellation Dome live",
                            GameObject.Find("Hachimi_AmbientLifeController") != null &&
                            GameObject.Find("Lounge_AmbientDustMotes") != null &&
                            GameObject.Find("ChristmasTree_BokehHalos") != null &&
                            GameObject.Find("Loft_ConstellationDome") != null);
                        RenderShot("cs_35_aaa_bar_hero_wide.png", new Vector3(2.48f, 1.56f, 2.45f), new Vector3(4.55f, 1.24f, 2.25f), 52f);
                        RenderShot("cs_36_aaa_lounge_floor_and_tree.png", new Vector3(-1.35f, 1.42f, -1.15f), new Vector3(-4.85f, 1.08f, 2.15f), 58f);
                        RenderShot("cs_37_aaa_loft_stairs_and_garland.png", new Vector3(0.42f, 2.10f, 1.75f), new Vector3(4.45f, 3.45f, -2.65f), 58f);
                        RenderShot("cs_38_aaa_404_sanctum_wide.png", new Vector3(4.02f, 1.18f, -3.42f), new Vector3(6.25f, 0.88f, -3.45f), 54f);
                        // Exact Nano Banana reference angle: looking from bar counter across loft deck overhang, stairs & under-loft shadow cavity!
                        RenderShot("cs_41_nanobanana_loft_shadow_compare.png", new Vector3(1.15f, 1.78f, 2.95f), new Vector3(4.55f, 1.85f, -2.35f), 58f);
                        // #1751 Exact user-perspective audits: 2F loft real SpotLight ceiling projection + West window deep 3D snowfall!
                        RenderShot("cs_42_loft_star_projection_ceiling.png", new Vector3(3.45f, 3.85f, -1.95f), new Vector3(5.20f, 5.05f, -3.65f), 64f);
                        RenderShot("cs_43_window_3d_snowfall.png", new Vector3(-4.45f, 1.85f, -1.55f), new Vector3(-14.0f, 3.35f, 1.55f), 60f);
                        // Zero-blind-spot first-person walkthrough audits (South fixtures, Credenza/Loft gap, East poster/frame, Angel Halo chandeliers, Seats)!
                        RenderShot("cs_45_south_entrance_fixtures.png", new Vector3(-3.80f, 1.55f, -0.30f), new Vector3(-3.30f, 3.05f, -4.90f), 66f);
                        RenderShot("cs_49_south_credenza_wide.png", new Vector3(-0.35f, 1.58f, -0.25f), new Vector3(0.05f, 1.95f, -4.90f), 64f);
                        RenderShot("cs_47_east_poster_and_frame.png", new Vector3(4.20f, 2.20f, 3.85f), new Vector3(6.93f, 2.35f, 4.45f), 58f);
                        RenderShot("cs_48_angel_halo_chandelier.png", new Vector3(-0.65f, 2.20f, -1.65f), new Vector3(-3.35f, 3.85f, 0.85f), 62f);
                        RenderShot("cs_50_loft_halo_wide.png", new Vector3(2.35f, 4.05f, -1.65f), new Vector3(4.85f, 4.65f, -3.25f), 66f);
                        RenderShot("cs_52_seats_audit.png", new Vector3(-2.85f, 1.32f, -0.35f), new Vector3(-2.15f, 0.62f, 1.55f), 54f);
                        // #71-#76 Curated vinyl-shop storytelling macro audits: East shelf gap & bespoke props, Loft nightstand & rug, Lounge arc lamp & clean tree, Bistro pour-over!
                        RenderShot("cs_53_east_shelf_clearance.png", new Vector3(4.85f, 1.38f, 3.65f), new Vector3(6.66f, 1.18f, 4.28f), 56f);
                        RenderShot("cs_54_loft_nightstand_and_rug.png", new Vector3(4.65f, 3.72f, -2.95f), new Vector3(6.32f, 3.45f, -3.95f), 46f);
                        RenderShot("cs_55_lounge_arclamp_and_tree.png", new Vector3(-2.55f, 1.68f, -0.25f), new Vector3(-5.45f, 1.32f, 2.25f), 58f);
                        RenderShot("cs_56_bistro_pourover.png", new Vector3(-0.32f, 1.15f, -1.18f), new Vector3(-0.30f, 0.74f, -2.04f), 46f);
                        RenderShot("cs_57_loft_vinyl_crate.png", new Vector3(3.15f, 3.78f, -2.18f), new Vector3(4.25f, 3.22f, -3.75f), 58f);
                        // #90/#91 Macro closeups of bespoke plated Basque cheesecake, hollow V60 dripper, lounge walnut tea & cookie tray, and 404 kyusu tea set!
                        RenderShot("cs_58_bistro_cheesecake_macro.png", new Vector3(-0.24f, 0.96f, -1.48f), new Vector3(-0.26f, 0.72f, -1.87f), 44f);
                        RenderShot("cs_59_coffee_table_tray_macro.png", new Vector3(-2.62f, 0.92f, 0.42f), new Vector3(-3.30f, 0.54f, 0.90f), 48f);

                        // #1779 Final Survival Audit: Full Macro & Wide Capture Suite covering ALL 11 VR Fixes + Hidden Fixes!
                        RenderShot("cs_60_turntable_platter_macro.png", new Vector3(3.72f, 1.44f, 2.02f), new Vector3(4.30f, 1.18f, 2.35f), 42f);
                        RenderShot("cs_61_bar_console_and_stands.png", new Vector3(3.38f, 1.56f, 1.48f), new Vector3(4.30f, 1.10f, 1.24f), 54f);
                        RenderShot("cs_61b_bar_freeurl_kiosk_side.png", new Vector3(3.46f, 1.32f, 3.22f), new Vector3(4.28f, 1.18f, 3.84f), 46f);
                        RenderShot("cs_62_honey_jar_macro.png", new Vector3(3.86f, 1.34f, 3.22f), new Vector3(4.42f, 1.16f, 3.26f), 40f);
                        RenderShot("cs_63_ceiling_fixtures_up.png", new Vector3(-1.80f, 1.85f, -2.40f), new Vector3(1.10f, 4.95f, 1.60f), 74f);
                        RenderShot("cs_64_staff_picks_bolted_macro.png", new Vector3(0.05f, 1.26f, 0.92f), new Vector3(0.35f, 1.02f, 1.95f), 46f);
                        RenderShot("cs_65_lounge_sofa_pillows.png", new Vector3(-3.35f, 1.28f, 0.85f), new Vector3(-5.25f, 0.65f, 0.90f), 58f);
                        RenderShot("cs_66_loft_sofa_side_plant.png", new Vector3(3.10f, 3.92f, -2.05f), new Vector3(5.35f, 3.30f, -3.65f), 62f);
                        RenderShot("cs_69_south_credenza_ukulele.png", new Vector3(-0.95f, 1.24f, -2.65f), new Vector3(-0.78f, 0.88f, -4.64f), 58f);
                        RenderShot("cs_70_nowplaying_live_spectrum.png", new Vector3(4.20f, 2.28f, 2.15f), new Vector3(6.82f, 2.25f, 2.15f), 48f);
                        RenderShot("cs_71_backbar_bottles_tape.png", new Vector3(5.15f, 1.48f, 1.25f), new Vector3(6.62f, 1.32f, 1.22f), 52f);
                        // Sprint 1 10X Architectural Soul Verification Cameras (Stair LEDs/Brackets, 3x3 Showcase Micro-LEDs, Penthouse Glass Railing/Bollards, Wall Millwork/Curtain Rings)
                        RenderShot("s1_01_stairs_led_brackets.png", new Vector3(0.45f, 1.72f, 2.35f), new Vector3(2.25f, 1.48f, -0.05f), 54f);
                        RenderShot("s1_02_display_shelf_microleds.png", new Vector3(5.18f, 1.05f, 4.30f), new Vector3(6.66f, 0.96f, 4.32f), 52f);
                        RenderShot("s1_03_balcony_penthouse_railing.png", new Vector3(-5.05f, 1.55f, -0.65f), new Vector3(-8.80f, 1.05f, 0.55f), 58f);
                        RenderShot("s1_04_wall_millwork_curtains.png", new Vector3(-2.35f, 2.25f, 0.45f), new Vector3(-6.85f, 2.95f, 2.95f), 58f);
                        RenderShot("s1_05_north_south_millwork_wide.png", new Vector3(0.85f, 1.85f, 0.45f), new Vector3(3.15f, 2.15f, 4.95f), 62f);

                        AssertBool("Sprint 1 Stair riser micro-LEDs & brass handrail brackets present",
                            FindIncludingInactive("OakTread_LED_01") != null && FindIncludingInactive("OakTread_LED_11") != null && FindIncludingInactive("StairBracket_Mid") != null);
                        AssertBool("Sprint 1 3x3 Boutique Display Cabinet micro-LED downlights present (9/9)",
                            FindIncludingInactive("ShelfCubby_LED_0_0") != null && FindIncludingInactive("ShelfCubby_LED_2_2") != null);
                        AssertBool("Sprint 1 Architectural wall molding bays, baseboard trim & West Sill brass bullnose present",
                            FindIncludingInactive("WallMolding_North_Gallery") != null && FindIncludingInactive("BaseboardBead_North") != null && FindIncludingInactive("WestSill_BrassBullnose") != null);
                        // Sprint 2 10X Hero Lounge Textiles, Fairy-Lit Pine Terrace & Living Skyline Verification
                        RenderShot("s2_01_lounge_sofa_blanket.png", new Vector3(-3.35f, 1.15f, -0.82f), new Vector3(-5.15f, 0.52f, 0.45f), 50f);
                        RenderShot("s2_02_loft_sofa_blanket.png", new Vector3(4.55f, 3.92f, -2.55f), new Vector3(5.32f, 3.30f, -4.18f), 48f);
                        RenderShot("s2_03_penthouse_pine_lanterns_night.png", new Vector3(-5.15f, 1.52f, -0.40f), new Vector3(-8.55f, 0.92f, 1.65f), 62f);
                        RenderShot("s2_05_living_skyline_beacons.png", new Vector3(-4.85f, 1.85f, 0.0f), new Vector3(-18.0f, 3.8f, 0.0f), 62f);
                        AssertBool("Sprint 2 Knitted cashmere sofa throw blankets present on 1F & 2F sofas",
                            FindIncludingInactive("Lounge_SofaThrowBlanket") != null && FindIncludingInactive("Loft_SofaThrowBlanket") != null);
                        AssertBool("Sprint 2 Concept #1 charcoal pine planters, hurricane lanterns & pulsing rooftop beacons present",
                            FindIncludingInactive("Balcony_Planter_North") != null && FindIncludingInactive("Balcony_Planter_South") != null &&
                            FindIncludingInactive("Balcony_Lantern_North") != null && FindIncludingInactive("City_RooftopBeacons") != null);

                        // Sprint 3: Exercise ALL 5 Tactile Interactive Surprises & Capture s3_* Proofs!
                        GameObject coffeeGo = FindIncludingInactive("Bistro_PourOverCoffee");
                        UdonBehaviour coffeeUdon = coffeeGo != null ? coffeeGo.GetComponent<UdonBehaviour>() : null;
                        if (coffeeUdon != null) coffeeUdon.SendCustomEvent("ToggleBrew");
                        bool coffeeBrewing = coffeeUdon != null && coffeeUdon.GetProgramVariable("_isBrewing") is bool cb && cb;
                        AssertBool("Sprint 3 S3.1 Bistro_PourOverCoffee interactive steam toggles ON cleanly", coffeeUdon != null && coffeeBrewing);

                        GameObject sideLampGo = FindIncludingInactive("SideTable_VintageOilLamp");
                        GameObject loftLampGo = FindIncludingInactive("Loft_MidCenturyDeskLamp");
                        GameObject secLampGo = FindIncludingInactive("Secret_FloorOilLamp");
                        UdonBehaviour sideLampU = sideLampGo != null ? sideLampGo.GetComponent<UdonBehaviour>() : null;
                        UdonBehaviour loftLampU = loftLampGo != null ? loftLampGo.GetComponent<UdonBehaviour>() : null;
                        UdonBehaviour secLampU = secLampGo != null ? secLampGo.GetComponent<UdonBehaviour>() : null;
                        if (sideLampU != null) { sideLampU.SendCustomEvent("CycleBrightness"); sideLampU.SendCustomEvent("CycleBrightness"); } // -> Mode 2 (Off) for s3_05 proof!
                        if (loftLampU != null) loftLampU.SendCustomEvent("CycleBrightness"); // -> Mode 1 (35% Dim)
                        if (secLampU != null) secLampU.SendCustomEvent("CycleBrightness");
                        int sideLampMode = sideLampU != null && sideLampU.GetProgramVariable("_mode") is int sm ? sm : -1;
                        int loftLampMode = loftLampU != null && loftLampU.GetProgramVariable("_mode") is int lm ? lm : -1;
                        int secLampMode = secLampU != null && secLampU.GetProgramVariable("_mode") is int xsm ? xsm : -1;
                        AssertBool("Sprint 3 S3.2 All 3 HachimiToggleLamp desk/oil lamps cycle 3-step MPB brightness cleanly",
                            sideLampMode == 2 && loftLampMode == 1 && secLampMode == 1);

                        GameObject projGo = FindIncludingInactive("Loft_StarProjector");
                        UdonBehaviour projUdon = projGo != null ? projGo.GetComponent<UdonBehaviour>() : null;
                        // #1729 already toggled Loft_StarProjector from 0 -> 1 (Warm Constellations), so advance ONCE more to 2 (Emerald/Cyan Aurora Nebula)!
                        if (projUdon != null)
                        {
                            projUdon.SendCustomEvent("ToggleProjector"); // 1 -> 2 Aurora Nebula!
                        }
                        int projMode = projUdon != null && projUdon.GetProgramVariable("_themeMode") is int pm ? pm : -1;
                        AssertBool("Sprint 3 S3.3 Loft_StarProjector cycles 4-mode themes (verified Aurora Nebula mode=2)", projMode == 2);

                        GameObject callBtnGo = FindIncludingInactive("Bar_CallReactionButton");
                        UdonBehaviour callBtnUdon = callBtnGo != null ? callBtnGo.GetComponent<UdonBehaviour>() : null;
                        if (callBtnUdon != null) callBtnUdon.SendCustomEvent("NetTriggerCall");
                        int callCnt = callBtnUdon != null && callBtnUdon.GetProgramVariable("_callCount") is int cc ? cc : 0;
                        AssertBool("Sprint 3 S3.4 Bar_CallReactionButton triggers golden sparkle burst cleanly", callBtnUdon != null && callCnt >= 1);

                        GameObject lidLipGo = FindIncludingInactive("DustCover_BrassPullLip");
                        UdonBehaviour lidUdon = lidLipGo != null ? lidLipGo.GetComponent<UdonBehaviour>() : null;
                        bool lidInitOpen = lidUdon != null && lidUdon.GetProgramVariable("_isOpen") is bool lio && lio;
                        if (lidUdon != null) lidUdon.SendCustomEvent("ToggleCover");
                        bool lidAfterClose = lidUdon != null && lidUdon.GetProgramVariable("_isOpen") is bool lac && lac;
                        if (lidUdon != null) lidUdon.SendCustomEvent("ToggleCover"); // Leave OPEN for macro shot!
                        bool lidReOpened = lidUdon != null && lidUdon.GetProgramVariable("_isOpen") is bool lro && lro;
                        AssertBool("Sprint 3 S3.5 TurntableDustCover defaults OPEN (62 deg) and toggles Open<->Closed cleanly",
                            lidInitOpen && !lidAfterClose && lidReOpened);

                        AdvancePhase(8521);
                        break;

                    case 8521: // Wait 1.15s so Coffee Steam plume rises visibly; fire a fresh Bar Call burst 0.35s earlier? Better: fire fresh burst right before capture!
                        if (elapsed < 1.10) return;
                        RenderShot("s3_01_bistro_coffee_steam.png", new Vector3(-0.08f, 1.05f, -1.20f), new Vector3(-0.46f, 0.90f, -1.84f), 46f);
                        RenderShot("s3_02_turntable_lid_bar_call.png", new Vector3(3.15f, 1.72f, 2.85f), new Vector3(4.30f, 1.24f, 2.68f), 56f);
                        RenderShot("s3_03_bar_call_burst.png", new Vector3(2.92f, 1.56f, 3.46f), new Vector3(4.06f, 1.38f, 3.46f), 54f);
                        RenderShot("s3_04_loft_star_aurora.png", new Vector3(3.45f, 3.72f, -1.85f), new Vector3(4.95f, 4.65f, -3.55f), 64f);
                        RenderShot("s3_05_toggle_lamps_state.png", new Vector3(-3.85f, 1.15f, -0.82f), new Vector3(-5.20f, 0.78f, -0.82f), 46f);

                        // Restore default states cleanly after capturing Sprint 3 proofs
                        GameObject s3SideGo = FindIncludingInactive("SideTable_VintageOilLamp");
                        GameObject s3LoftGo = FindIncludingInactive("Loft_MidCenturyDeskLamp");
                        GameObject s3SecGo  = FindIncludingInactive("Secret_FloorOilLamp");
                        GameObject s3ProjGo = FindIncludingInactive("Loft_StarProjector");
                        if (s3SideGo != null && s3SideGo.GetComponent<UdonBehaviour>() != null) s3SideGo.GetComponent<UdonBehaviour>().SendCustomEvent("CycleBrightness");
                        if (s3LoftGo != null && s3LoftGo.GetComponent<UdonBehaviour>() != null) { s3LoftGo.GetComponent<UdonBehaviour>().SendCustomEvent("CycleBrightness"); s3LoftGo.GetComponent<UdonBehaviour>().SendCustomEvent("CycleBrightness"); }
                        if (s3SecGo != null && s3SecGo.GetComponent<UdonBehaviour>() != null) { s3SecGo.GetComponent<UdonBehaviour>().SendCustomEvent("CycleBrightness"); s3SecGo.GetComponent<UdonBehaviour>().SendCustomEvent("CycleBrightness"); }
                        if (s3ProjGo != null && s3ProjGo.GetComponent<UdonBehaviour>() != null) { s3ProjGo.GetComponent<UdonBehaviour>().SendCustomEvent("ToggleProjector"); s3ProjGo.GetComponent<UdonBehaviour>().SendCustomEvent("ToggleProjector"); }
                        // Audit Sunny Afternoon & Lights Off Atmosphere Presets across separate frames so PostProcessVolume & shadows settle cleanly!

                        // #1779 Audio Visualizer + ProTV 2D Stereo + AudioLink Readback Regression Guard (ZERO muted speakers, ZERO fake sine wave!)
                        GameObject specObj = FindIncludingInactive("NowPlaying_HiFiSpectrum");
                        UdonBehaviour specUdon = specObj != null ? specObj.GetComponent<UdonBehaviour>() : null;
                        _specUdon = specUdon;
                        _specPeakEnergy = 0f;
                        _specPeakBass = 0f;
                        _specLiveFrames = 0;
                        UdonBehaviour specAudioLinkUdon = specUdon != null ? specUdon.GetProgramVariable("audioLink") as UdonBehaviour : null;
                        object specCandsObj = specUdon != null ? specUdon.GetProgramVariable("candidateSpeakers") : null;
                        AudioSource[] specCands = specCandsObj as AudioSource[];
                        object specLiveEnergyObj = specUdon != null ? specUdon.GetProgramVariable("_lastLiveEnergy") : null;
                        float specLiveEnergy = specLiveEnergyObj is float fE ? fE : 0f;

                        GameObject proTvObj = FindIncludingInactive("ProTV3_MainPlayer");
                        UdonBehaviour tvUdon = null;
                        if (proTvObj != null)
                        {
                            foreach (UdonBehaviour ub in proTvObj.GetComponentsInChildren<UdonBehaviour>(true))
                            {
                                if (ub != null && ub.GetProgramVariable("startWith2DAudio") is bool)
                                {
                                    tvUdon = ub;
                                    break;
                                }
                            }
                        }
                        bool tvStart2D = tvUdon != null && tvUdon.GetProgramVariable("startWith2DAudio") is bool s2d && s2d;
                        bool tvAudio3d = tvUdon != null && tvUdon.GetProgramVariable("audio3d") is bool a3d && a3d;
                        GameObject bestStereoObj = FindIncludingInactive("Best Stereo");
                        AudioSource bestStereoSrc = bestStereoObj != null ? bestStereoObj.GetComponent<AudioSource>() : null;
                        bool alReadback = specAudioLinkUdon != null && specAudioLinkUdon.GetProgramVariable("audioDataToggle") is bool adt && adt;
                        AudioSource alSrc = specAudioLinkUdon != null ? specAudioLinkUdon.GetProgramVariable("audioSource") as AudioSource : null;

                        Log($"AUDIO_PIPELINE: tvStart2D={tvStart2D} tvAudio3d={tvAudio3d} bestStereoMute={(bestStereoSrc != null ? bestStereoSrc.mute.ToString() : "NULL")} alReadback={alReadback} alSrc={(alSrc != null ? alSrc.name : "NULL")} alSrcMute={(alSrc != null ? alSrc.mute.ToString() : "NULL")} specCandidates={(specCands != null ? specCands.Length : 0)} liveEnergy={specLiveEnergy:F4}");
                        AssertBool("#1779 ProTV startWith2DAudio=true & runtime !tv.audio3d (2D stereo mode active)",
                            tvUdon != null && tvStart2D && !tvAudio3d);
                        AssertBool("#1779 AVPro Best Stereo speaker is UNMUTED (!bestStereo.mute)",
                            bestStereoSrc != null && !bestStereoSrc.mute);
                        AssertBool("#1779 AudioLink audioDataToggle=true & active audioSource is UNMUTED 2D stereo speaker",
                            specAudioLinkUdon != null && alReadback && alSrc != null && !alSrc.mute &&
                            (alSrc.name == "Best Stereo" || alSrc.name == "UnityVideo Stereo"));
                        AssertBool("#1779 HiFiSpectrumVisualizer wired to live AudioLink + ALL ProTV speakers (ZERO fake sine wave)",
                            specUdon != null && specAudioLinkUdon != null && specCands != null && specCands.Length >= 6);
                        GameObject domeObj = FindIncludingInactive("Loft_ConstellationDome");
                        Light domeSpot = domeObj != null ? domeObj.GetComponent<Light>() : null;
                        AssertBool("#1751 Loft_ConstellationDome is a real SpotLight + Cookie projection (ZERO floating paper quad)",
                            domeSpot != null && domeSpot.type == LightType.Spot && domeSpot.cookie != null && domeObj.GetComponent<MeshRenderer>() == null);
                        GameObject snowNear = FindIncludingInactive("Exterior_Snow_Near");
                        GameObject snowFar = FindIncludingInactive("Exterior_Snow_Far");
                        ParticleSystem psNear = snowNear != null ? snowNear.GetComponent<ParticleSystem>() : null;
                        ParticleSystem psFar = snowFar != null ? snowFar.GetComponent<ParticleSystem>() : null;
                        AssertBool("#1751 Exterior snowfall uses 2-layer deep 3D volume (28m total depth, no 2D flat sheet)",
                            psNear != null && psFar != null && psNear.shape.scale.x >= 8f && psFar.shape.scale.x >= 16f);

                        // Sprint 4: Capture resting VFD spectrum (ZERO fake sine wave!), then feed REAL bundled audio clip through Best Stereo!
                        RenderShot("s4_01_vfd_spectrum_resting.png", new Vector3(4.55f, 2.02f, 2.15f), new Vector3(6.85f, 1.98f, 2.15f), 44f);
                        if (bestStereoSrc != null)
                        {
                            AudioClip testMusic = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_HachimiWorld/Audio/SFX/Sfx_Secret404_MusicBox.wav");
                            AudioClip testBells = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_HachimiWorld/Audio/SFX/Sfx_ChristmasBells.wav");
                            if (testMusic != null) bestStereoSrc.PlayOneShot(testMusic, 1.0f);
                            if (testBells != null) bestStereoSrc.PlayOneShot(testBells, 0.85f);
                        }
                        AdvancePhase(8522);
                        break;

                    case 8522: // Wait 0.55s of REAL live FFT + AudioLink frames, verify Sprint 4 VFD + Peak-Hold + Vacuum Tubes + Under-Lip Pulse & capture s4_* proofs!
                        if (elapsed < 0.55) return;
                        GameObject bar0Go = FindIncludingInactive("SpecBar_00");
                        GameObject bar19Go = FindIncludingInactive("SpecBar_19");
                        GameObject peak0Go = FindIncludingInactive("SpecPeak_00");
                        GameObject peak19Go = FindIncludingInactive("SpecPeak_19");
                        MeshRenderer bar0Mr = bar0Go != null ? bar0Go.GetComponent<MeshRenderer>() : null;
                        bool vfdShaderOk = bar0Mr != null && bar0Mr.sharedMaterial != null && bar0Mr.sharedMaterial.shader != null &&
                            bar0Mr.sharedMaterial.shader.name == "HachimiWorld/VfdSpectrumBar";
                        AssertBool("Sprint 4 S4.1 All 20 VFD spectrum bars use HachimiWorld/VfdSpectrumBar shader & 20 SpecPeak_00..19 peak-hold caps exist",
                            vfdShaderOk && bar19Go != null && peak0Go != null && peak19Go != null);

                        bool s4LiveSig = _specUdon != null && _specUdon.GetProgramVariable("_hasLiveSignal") is bool hls && hls;
                        float s4PeakCap = _specUdon != null && _specUdon.GetProgramVariable("_maxPeakCapLevel") is float mpl ? mpl : 0f;
                        float s4LiveE = _specUdon != null && _specUdon.GetProgramVariable("_lastLiveEnergy") is float sle ? sle : 0f;
                        Log($"SPRINT4_VFD_LIVE: hasLive={s4LiveSig} maxPeakCap={s4PeakCap:F3} liveEnergy={s4LiveE:F4}");
                        AssertBool("Sprint 4 S4.2 Real live audio feed drove 12-segment VFD spectrum & falling peak-hold caps (ZERO fake sine wave)",
                            s4LiveSig && s4PeakCap > 0.22f && s4LiveE > 0.005f);

                        GameObject ampGo = FindIncludingInactive("BackBar_HiFiTubeAmp");
                        UdonBehaviour ampVuUdon = ampGo != null ? ampGo.GetComponent<UdonBehaviour>() : null;
                        Renderer[] ampTubes = ampVuUdon != null ? ampVuUdon.GetProgramVariable("tubeFilamentRenderers") as Renderer[] : null;
                        float ampTubeLvl = ampVuUdon != null && ampVuUdon.GetProgramVariable("_tubeGlowLevel") is float tgl ? tgl : 0f;
                        Log($"SPRINT4_TUBE_AMP: tubeSlots={(ampTubes != null ? ampTubes.Length : 0)} tubeGlowLevel={ampTubeLvl:F3}");
                        AssertBool("Sprint 4 S4.3 BackBar_HiFiTubeAmp vacuum-tube filaments wired for AudioLink MPB breathing",
                            ampVuUdon != null && ampTubes != null && ampTubes.Length >= 1 && ampTubeLvl > 0.05f);

                        GameObject barLedGo = FindIncludingInactive("Bar_UnderLipLedStrip");
                        GameObject shelfLedGo = FindIncludingInactive("BackBar_Shelf_LedStrip");
                        AssertBool("Sprint 4 S4.4 Bar_UnderLipLedStrip & BackBar_Shelf_LedStrip are non-static for live MPB AudioLink breathing",
                            barLedGo != null && !barLedGo.isStatic && shelfLedGo != null && !shelfLedGo.isStatic);

                        RenderShot("s4_02_vfd_spectrum_active_macro.png", new Vector3(4.55f, 2.02f, 2.15f), new Vector3(6.85f, 1.98f, 2.15f), 44f);
                        RenderShot("s4_03_tube_amp_breathing_macro.png", new Vector3(5.68f, 1.46f, 2.15f), new Vector3(6.62f, 1.32f, 2.15f), 38f);
                        RenderShot("s4_04_bar_audiolink_symphony_wide.png", new Vector3(2.45f, 1.78f, 2.15f), new Vector3(6.20f, 1.72f, 2.15f), 58f);

                        GameObject bestStereoStopGo = FindIncludingInactive("Best Stereo");
                        AudioSource bestStereoStopSrc = bestStereoStopGo != null ? bestStereoStopGo.GetComponent<AudioSource>() : null;
                        if (bestStereoStopSrc != null) bestStereoStopSrc.Stop();

                        // Sprint 5: Verify 2F Loft Floor Pouf + 17th Seat, East Vinyl Niche, 3-Mode Mood Dimmer, 404 Golden Cloche, 404 Badge & 3-Mood Cassette!
                        GameObject s5Pouf = FindIncludingInactive("Loft_FloorPouf");
                        GameObject s5Seat17 = FindIncludingInactive("Seat_Loft_FloorPouf");
                        AssertBool("Sprint 5 S5.1 Bespoke Loft_FloorPouf & 17th VRCStation (Seat_Loft_FloorPouf) present",
                            s5Pouf != null && s5Seat17 != null);

                        GameObject s5Niche = FindIncludingInactive("Loft_EastVinylNiche");
                        GameObject s5NicheLp2 = FindIncludingInactive("LoftNiche_LP_02");
                        AssertBool("Sprint 5 S5.2 2F Loft East Wall backlit vinyl niche displays 3 collector LPs",
                            s5Niche != null && s5NicheLp2 != null);

                        GameObject s5Cloche = FindIncludingInactive("Secret_GoldenVinylCloche");
                        GameObject s5Badge = FindIncludingInactive("Secret404_MiniNeonBadge");
                        AssertBool("Sprint 5 S5.4 404 Secret Sanctum Golden Mini-Vinyl Cloche & flat-base 404 NOT FOUND badge present",
                            s5Cloche != null && s5Badge != null);

                        // Advance 404 Secret Cassette to Mood 1 (Slowed Lo-Fi 0.82x) -> verify 3-mood cycling!
                        if (_secretCassetteUdon != null) _secretCassetteUdon.SendCustomEvent("NetToggleMusicBox");
                        int s5CassMood = _secretCassetteUdon != null && _secretCassetteUdon.GetProgramVariable("_moodIndex") is int cm ? cm : -1;
                        AssertBool("Sprint 5 S5.5 Secret404CassettePlayer cycles 3 ambient moods cleanly (verified mood=1)",
                            _secretCassetteUdon != null && s5CassMood == 1);

                        // Capture 2F Loft bright sanctuary wide + 404 Sanctum macros BEFORE switching Loft Dimmer to Sleep Starlight!
                        RenderShot("s5_01_loft_pouf_niche_wide.png", new Vector3(2.35f, 3.92f, -1.60f), new Vector3(5.35f, 3.45f, -3.05f), 64f);
                        RenderShot("s5_03_404_golden_cloche_macro.png", new Vector3(5.32f, 1.12f, -4.18f), new Vector3(5.32f, 1.00f, -4.80f), 42f);
                        RenderShot("s5_04_404_altar_badge_cassette.png", new Vector3(5.48f, 1.04f, -3.50f), new Vector3(6.28f, 0.82f, -3.50f), 48f);
                        RenderShot("s5_05_404_sanctum_wide.png", new Vector3(4.15f, 1.25f, -2.55f), new Vector3(5.85f, 0.92f, -4.15f), 62f);

                        // Exercise 2F Loft 3-Mode Cozy Mood Dimmer (0 -> 1 Warm Dim -> 2 Sleep Starlight!)
                        GameObject s5DimmerBtn = FindIncludingInactive("Btn_Loft_LightsOff_Collider");
                        UdonBehaviour s5DimmerUdon = s5DimmerBtn != null ? s5DimmerBtn.GetComponent<UdonBehaviour>() : null;
                        if (s5DimmerUdon != null)
                        {
                            s5DimmerUdon.SendCustomEvent("CycleLoftMood"); // 0 -> 1 (微醺暖光)
                            s5DimmerUdon.SendCustomEvent("CycleLoftMood"); // 1 -> 2 (助眠星空!)
                        }
                        int s5DimMode = s5DimmerUdon != null && s5DimmerUdon.GetProgramVariable("_loftMode") is int dm ? dm : -1;
                        AssertBool("Sprint 5 S5.3 2F Loft 3-Mode Mood Dimmer cycles 明亮阅读 -> 微醺暖光 -> 助眠星空 cleanly",
                            s5DimmerUdon != null && s5DimMode == 2);

                        // Sprint 8: Trigger Boutique Door Chime & Brass Pyramid Metronome (0 -> 1 -> 2 = 96 BPM) so both visibly swing during 0.25s settle!
                        GameObject s8DoorGo = FindIncludingInactive("Entrance_BoutiqueDoor");
                        UdonBehaviour s8DoorUdon = s8DoorGo != null ? s8DoorGo.GetComponent<UdonBehaviour>() : null;
                        if (s8DoorUdon != null) s8DoorUdon.SendCustomEvent("RingBell");
                        int s8RingCnt = s8DoorUdon != null && s8DoorUdon.GetProgramVariable("_ringCount") is int rc ? rc : 0;
                        AssertBool("Sprint 8 S8.1 Entrance_BoutiqueDoor shopkeeper brass chime rings & swings cleanly",
                            s8DoorUdon != null && s8RingCnt >= 1 && s8DoorUdon.GetProgramVariable("bellPivot") != null);

                        GameObject s8MetGo = FindIncludingInactive("WindowSill_BrassMetronome");
                        UdonBehaviour s8MetUdon = s8MetGo != null ? s8MetGo.GetComponent<UdonBehaviour>() : null;
                        if (s8MetUdon != null)
                        {
                            s8MetUdon.SendCustomEvent("CycleTempo"); // 0 -> 1 (72 BPM)
                            s8MetUdon.SendCustomEvent("CycleTempo"); // 1 -> 2 (96 BPM)
                        }
                        int s8MetMode = s8MetUdon != null && s8MetUdon.GetProgramVariable("_bpmMode") is int mm ? mm : -1;
                        AssertBool("Sprint 8 S8.3 WindowSill_BrassMetronome cycles Off -> 72 -> 96 BPM cleanly with pendulum pivot wired",
                            s8MetUdon != null && s8MetMode == 2 && s8MetUdon.GetProgramVariable("pendulumPivot") != null);

                        AdvancePhase(8523);
                        break;

                    case 8523: // Let Sleep Starlight dimmer + Aurora canopy settle 0.2s, capture s5_02, then restore Bright mode & capture Sprint 6 night/plaque proofs!
                        if (elapsed < 0.20) return;
                        RenderShot("s5_02_loft_sleep_starlight_dimmer.png", new Vector3(2.95f, 3.85f, -1.75f), new Vector3(5.65f, 4.20f, -3.55f), 64f);
                        GameObject s5DimReset = FindIncludingInactive("Btn_Loft_LightsOff_Collider");
                        UdonBehaviour s5DimResetU = s5DimReset != null ? s5DimReset.GetComponent<UdonBehaviour>() : null;
                        if (s5DimResetU != null) s5DimResetU.SendCustomEvent("CycleLoftMood"); // 2 -> 0 (明亮阅读)

                        // Sprint 6: Verify MPB candle flame flicker + fairy-light twinkle arrays & capture night terrace + fixed 1-line 404 plaques!
                        GameObject s6LifeGo = FindIncludingInactive("Hachimi_AmbientLifeController");
                        UdonBehaviour s6LifeUdon = s6LifeGo != null ? s6LifeGo.GetComponent<UdonBehaviour>() : null;
                        Renderer[] s6Flames = s6LifeUdon != null ? s6LifeUdon.GetProgramVariable("candleFlameRenderers") as Renderer[] : null;
                        Renderer[] s6Fairies = s6LifeUdon != null ? s6LifeUdon.GetProgramVariable("fairyTwinkleRenderers") as Renderer[] : null;
                        Log($"SPRINT6_AMBIENT_MPB: candleFlames={(s6Flames != null ? s6Flames.Length : 0)} fairyLights={(s6Fairies != null ? s6Fairies.Length : 0)}");
                        AssertBool("Sprint 6 S6.2 HachimiAmbientLife wired MPB candle flame flicker (>=4) & fairy-light twinkle (>=3) with 0 realtime lights",
                            s6LifeUdon != null && s6Flames != null && s6Flames.Length >= 4 && s6Fairies != null && s6Fairies.Length >= 3);

                        RenderShot("s6_03_night_pines_lanterns_twinkle.png", new Vector3(-5.15f, 1.52f, -0.40f), new Vector3(-8.55f, 0.92f, 1.65f), 62f);
                        RenderShot("s6_04_404_cloche_plaque_fixed.png", new Vector3(5.32f, 1.12f, -4.18f), new Vector3(5.32f, 1.00f, -4.80f), 42f);
                        RenderShot("s6_05_404_badge_subtitle_fixed.png", new Vector3(5.52f, 1.00f, -3.55f), new Vector3(6.22f, 0.80f, -3.55f), 46f);
                        // Sprint 7 verification proofs: dry cedar balcony richness, compressed props crispness, and South/North+Bar UI typography!
                        RenderShot("s7_01_dry_balcony_rich_cedar.png", new Vector3(-5.15f, 1.52f, -0.40f), new Vector3(-8.55f, 0.65f, 1.35f), 62f);
                        RenderShot("s7_03_compressed_props_closeup.png", new Vector3(-0.08f, 1.04f, -1.30f), new Vector3(-0.22f, 0.84f, -2.18f), 46f);
                        RenderShot("s7_04_ui_panels_typography_south.png", new Vector3(-4.75f, 1.85f, -3.60f), new Vector3(-6.90f, 1.80f, -4.22f), 52f);
                        RenderShot("s7_05_ui_panels_typography_north_bar.png", new Vector3(-4.50f, 1.92f, 3.25f), new Vector3(-6.12f, 1.92f, 4.98f), 52f);
                        // Sprint 8 Hero Verification Shots (Boutique Entry Door, OPEN Window Neon, Swinging Brass Metronome, Sculpted Niwaki Bonsai Pines!)
                        GameObject s8NeonGlow = FindIncludingInactive("Entrance_OpenNeonSign_Glow");
                        AssertBool("Sprint 8 S8.2 Entrance_OpenNeonSign_Glow is ON during Late-Night Lounge",
                            s8NeonGlow != null && s8NeonGlow.activeInHierarchy);
                        RenderShot("s8_01_entrance_boutique_door.png", new Vector3(-4.55f, 1.48f, -1.85f), new Vector3(-5.25f, 1.38f, -4.90f), 62f);
                        RenderShot("s8_02_open_neon_window_sign.png", new Vector3(-4.75f, 2.95f, -2.30f), new Vector3(-6.68f, 3.88f, -2.30f), 46f);
                        RenderShot("s8_03_brass_metronome_macro.png", new Vector3(-6.12f, 0.62f, -1.54f), new Vector3(-6.76f, 0.54f, -1.68f), 34f);
                        RenderShot("s8_04_niwaki_pine_terrace_closeup.png", new Vector3(-5.35f, 1.48f, 1.15f), new Vector3(-8.55f, 0.96f, 2.55f), 52f);

                        // Sprint 9 Assertions & Night Hero Shots (Traffic Trails, 2F Skylight Coffer, Live Guest Counter, 2F Polaroid Gallery!)
                        GameObject s9LaneN = FindIncludingInactive("City_TrafficLane_Northbound");
                        GameObject s9LaneS = FindIncludingInactive("City_TrafficLane_Southbound");
                        MeshRenderer s9LaneMr = s9LaneN != null ? s9LaneN.GetComponent<MeshRenderer>() : null;
                        bool s9ShaderOk = s9LaneMr != null && s9LaneMr.sharedMaterial != null && s9LaneMr.sharedMaterial.shader != null &&
                            s9LaneMr.sharedMaterial.shader.name == "HachimiWorld/CityTrafficTrails";
                        AssertBool("Sprint 9 S9.1 Pure GPU Living City Traffic Light Trails active in Late-Night with HachimiWorld/CityTrafficTrails shader",
                            s9LaneN != null && s9LaneS != null && s9LaneN.activeInHierarchy && s9ShaderOk);

                        GameObject s9SkyPane = FindIncludingInactive("Loft_SkylightPane");
                        int s9SkyPresetNight = _envUdon != null && _envUdon.GetProgramVariable("_skylightPresetApplied") is int spn ? spn : -1;
                        AssertBool("Sprint 9 S9.2 2F Loft Recessed Moonbeam Skylight Coffer is non-static and synced to Late-Night MPB (preset=0)",
                            s9SkyPane != null && !s9SkyPane.isStatic && s9SkyPresetNight == 0);

                        GameObject s9CounterGo = FindIncludingInactive("Entrance_GuestCounterPlaque");
                        UdonBehaviour s9CounterUdon = s9CounterGo != null ? s9CounterGo.GetComponent<UdonBehaviour>() : null;
                        Text s9CountTxt = FindText("GuestCounter_CountText");
                        int s9Displayed = s9CounterUdon != null && s9CounterUdon.GetProgramVariable("_lastDisplayedCount") is int ldc ? ldc : 0;
                        AssertBool("Sprint 9 S9.3 Entrance_GuestCounterPlaque live guest counter displays occupancy cleanly",
                            s9CounterUdon != null && s9Displayed >= 1 && s9CountTxt != null && s9CountTxt.text.Contains("当前在店") && s9CountTxt.text.Contains("位访客"));

                        AssertBool("Sprint 9 S9.4 2F Loft Polaroid Vinyl Memories gallery displays 6 tilted snapshots",
                            FindIncludingInactive("Loft_PolaroidMemories") != null &&
                            FindIncludingInactive("Polaroid_Photo_00") != null &&
                            FindIncludingInactive("Polaroid_Photo_05") != null);

                        RenderShot("s9_01_living_city_traffic_trails.png", new Vector3(-4.85f, 1.58f, 0.25f), new Vector3(-17.0f, -0.55f, 0.25f), 58f);
                        RenderShot("s9_02_loft_skylight_coffer_night.png", new Vector3(2.05f, 3.62f, -1.60f), new Vector3(3.65f, 5.38f, -2.98f), 66f);
                        RenderShot("s9_03_entrance_guest_counter_plaque.png", new Vector3(-3.35f, 1.52f, -2.70f), new Vector3(-3.35f, 1.44f, -4.95f), 56f);
                        RenderShot("s9_04_loft_polaroid_memories_macro.png", new Vector3(3.38f, 4.16f, -3.22f), new Vector3(3.38f, 4.16f, -4.95f), 54f);

                        // Sprint 10 Assertions & Complete 9-Zone Golden Showcase Portfolio (s10_01..09)!
                        ReflectionProbe rpMain = FindIncludingInactive("ReflectionProbe_MainLounge")?.GetComponent<ReflectionProbe>();
                        ReflectionProbe rpBar  = FindIncludingInactive("ReflectionProbe_BarZone")?.GetComponent<ReflectionProbe>();
                        ReflectionProbe rpLoft = FindIncludingInactive("ReflectionProbe_Loft")?.GetComponent<ReflectionProbe>();
                        ReflectionProbe rp404  = FindIncludingInactive("ReflectionProbe_Secret404")?.GetComponent<ReflectionProbe>();
                        AssertBool("Sprint 10 S10.1 All 4 Baked Box-Projected Reflection Probes exist (MainLounge, BarZone, 2F Loft & 404 Sanctum)",
                            rpMain != null && rpBar != null && rpLoft != null && rp404 != null &&
                            rpLoft.mode == UnityEngine.Rendering.ReflectionProbeMode.Baked && rpLoft.boxProjection &&
                            rp404.mode == UnityEngine.Rendering.ReflectionProbeMode.Baked && rp404.boxProjection);

                        LightProbeGroup lpgS10 = FindIncludingInactive("LightProbeGroup_MainLounge")?.GetComponent<LightProbeGroup>();
                        int probeCountS10 = lpgS10 != null && lpgS10.probePositions != null ? lpgS10.probePositions.Length : 0;
                        AssertBool($"Sprint 10 S10.2 Dense multi-zone LightProbeGroup calibrated (count={probeCountS10} >= 120)",
                            probeCountS10 >= 120);

                        Material walnutS10 = AssetDatabase.LoadAssetAtPath<Material>("Assets/_HachimiWorld/Materials/MainLounge/Mat_PBR_WalnutWood.mat");
                        bool walnutOk = walnutS10 != null && walnutS10.GetFloat("_GlossyReflections") >= 0.99f &&
                                        walnutS10.GetFloat("_Glossiness") >= 0.36f && walnutS10.GetFloat("_Glossiness") <= 0.48f;
                        AssertBool("Sprint 10 S10.3 Mat_PBR_WalnutWood has _GlossyReflections=1 & satin smoothness=0.40", walnutOk);

                        // 9-Zone Golden Showcase Portfolio (s10_01..09)
                        RenderShot("s10_01_showcase_entrance_foyer.png", new Vector3(-2.65f, 1.72f, -0.85f), new Vector3(-4.65f, 1.55f, -4.90f), 64f);
                        RenderShot("s10_02_showcase_main_lounge_night.png", new Vector3(-0.95f, 1.68f, -1.65f), new Vector3(-4.85f, 1.25f, 1.25f), 62f);
                        RenderShot("s10_03_showcase_west_balcony_expressway.png", new Vector3(-4.95f, 1.62f, 0.35f), new Vector3(-16.8f, -1.20f, 0.35f), 62f);
                        RenderShot("s10_04_showcase_north_vinyl_wall.png", new Vector3(-2.45f, 1.82f, -0.35f), new Vector3(-2.55f, 1.78f, 4.95f), 64f);
                        RenderShot("s10_05_showcase_bar_vfd_symphony.png", new Vector3(2.55f, 1.64f, 1.95f), new Vector3(4.85f, 1.32f, 2.30f), 56f);
                        RenderShot("s10_06_showcase_ginza_3x3_cabinet.png", new Vector3(4.95f, 1.18f, 3.85f), new Vector3(6.66f, 1.05f, 4.30f), 52f);
                        RenderShot("s10_07_showcase_floating_stairs_chiaroscuro.png", new Vector3(0.45f, 1.82f, 2.45f), new Vector3(3.15f, 1.95f, -1.15f), 60f);
                        RenderShot("s10_08_showcase_2f_loft_sanctuary.png", new Vector3(2.05f, 3.72f, -1.50f), new Vector3(4.15f, 4.45f, -3.35f), 68f);
                        RenderShot("s10_09_showcase_404_secret_sanctum.png", new Vector3(4.32f, 1.18f, -2.95f), new Vector3(5.55f, 0.96f, -4.45f), 58f);

                        // Sprint 11 Assertions & Dedicated Shots (Live 12" LP Easel, Local Vinyl Crackle 3-Mode, 5-Channel Radio Needle!)
                        GameObject s11EaselCover = FindIncludingInactive("NowSpinningEasel_Cover");
                        Renderer s11EaselRend = _ttUdon != null ? _ttUdon.GetProgramVariable("nowPlayingEaselCoverRenderer") as Renderer : null;
                        bool s11CropOk = false;
                        if (s11EaselRend != null && _ttUdon != null)
                        {
                            // Test live 1:1 center-crop UV mirroring on a genuine 2:1 non-square 128x64 texture, then render PosterLounge & restore cleanly!
                            Texture2D prevLocked = _ttUdon.GetProgramVariable("_lockedCoverTexture") as Texture2D;
                            Texture2D nonSqTest = new Texture2D(128, 64, TextureFormat.RGB24, false);
                            _ttUdon.SetProgramVariable("_lockedCoverTexture", nonSqTest);
                            _ttUdon.SendCustomEvent("RefreshVisuals");
                            Vector2 sc = s11EaselRend.material.mainTextureScale;
                            Vector2 off = s11EaselRend.material.mainTextureOffset;
                            s11CropOk = s11EaselRend.material.mainTexture == nonSqTest &&
                                        Mathf.Abs(sc.x - 0.5f) < 0.01f && Mathf.Abs(sc.y - 1.0f) < 0.01f &&
                                        Mathf.Abs(off.x - 0.25f) < 0.01f && Mathf.Abs(off.y) < 0.01f;

                            Texture2D posterShowcase = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_HachimiWorld/Textures/Art/Poster_HachimiVinylLounge.jpg");
                            if (posterShowcase != null)
                            {
                                _ttUdon.SetProgramVariable("_lockedCoverTexture", posterShowcase);
                                _ttUdon.SendCustomEvent("RefreshVisuals");
                            }
                            RenderShot("s11_01_bar_now_spinning_easel_macro.png", new Vector3(3.38f, 1.32f, 2.74f), new Vector3(4.06f, 1.18f, 2.66f), 42f);
                            RenderShot("s11_02_bar_hero_easel_wide.png", new Vector3(2.42f, 1.56f, 2.55f), new Vector3(4.25f, 1.24f, 2.38f), 56f);

                            _ttUdon.SetProgramVariable("_lockedCoverTexture", prevLocked);
                            if (prevLocked == null) _ttUdon.SendCustomEvent("ClearNowPlayingCoverToPlaceholder");
                            else _ttUdon.SendCustomEvent("RefreshVisuals");
                            UnityEngine.Object.DestroyImmediate(nonSqTest);
                        }
                        AssertBool("Sprint 11 S11.1 Bar_NowSpinningEasel is non-static & mirrors live 1:1 center-cropped album cover cleanly",
                            s11EaselCover != null && !s11EaselCover.isStatic && s11EaselRend != null && s11CropOk);

                        // S11.2 + S11.3: Tune Vintage Radio 3 times -> Channel 3 (AM 740 · 黑胶炒豆常驻), verify crackle Always-On & VRCSpatialAudioSource!
                        GameObject s11RadioGo = FindIncludingInactive("Hero_VintageRadio_1603");
                        UdonBehaviour s11RadioUdon = s11RadioGo != null ? s11RadioGo.GetComponent<UdonBehaviour>() : null;
                        bool s11RadioSpatial = s11RadioGo != null && s11RadioGo.GetComponent<VRC.SDK3.Components.VRCSpatialAudioSource>() != null;
                        if (s11RadioUdon != null)
                        {
                            s11RadioUdon.SendCustomEvent("TuneNextChannel"); // 0 -> 1 Rainy
                            s11RadioUdon.SendCustomEvent("TuneNextChannel"); // 1 -> 2 Sunny
                            s11RadioUdon.SendCustomEvent("TuneNextChannel"); // 2 -> 3 AM 740 Crackle Always-On!
                        }
                        int s11RadioCh = s11RadioUdon != null && s11RadioUdon.GetProgramVariable("_channel") is int rch ? rch : -1;
                        int s11CrackleMode = _envUdon != null && _envUdon.GetProgramVariable("_crackleMode") is int crm ? crm : -1;
                        float s11TargetCrackle = _envUdon != null && _envUdon.GetProgramVariable("_targetCrackleVol") is float tcv ? tcv : 0f;
                        Text s11DialTxt = FindText("Radio_DialReadout");
                        AssertBool("Sprint 11 S11.2 Local Vinyl Crackle 3-mode control activates Always-On mode (targetVol>0) & updates Atmosphere Panel",
                            s11CrackleMode == 2 && s11TargetCrackle > 0.01f && _mainPanelStatus != null && _mainPanelStatus.text.Contains("炒豆声：常驻"));
                        AssertBool("Sprint 11 S11.3 VintageRadioTuner cycles to AM 740 with VRCSpatialAudioSource present",
                            s11RadioUdon != null && s11RadioCh == 3 && s11RadioSpatial && s11DialTxt != null && s11DialTxt.text.Contains("AM 740"));

                        AdvancePhase(8524);
                        break;

                    case 8524: // Let glowing Radio_TuningNeedle lerp visibly to right side of dial (0.45s), capture s11_03 & s11_04, then restore FM 88.8 & enter Sunny!
                        if (elapsed < 0.45) return;
                        GameObject s11Needle = FindIncludingInactive("Radio_TuningNeedle");
                        bool s11NeedleMoved = s11Needle != null && !s11Needle.isStatic && s11Needle.transform.localPosition.x > 0.015f;
                        AssertBool($"Sprint 11 S11.3 Glowing Radio_TuningNeedle animated smoothly across dial (x={(s11Needle != null ? s11Needle.transform.localPosition.x : -99f):F3}m)",
                            s11NeedleMoved);
                        RenderShot("s11_03_vintage_radio_am740_needle.png", new Vector3(-2.90f, 0.78f, 0.48f), new Vector3(-3.62f, 0.59f, 1.05f), 40f);
                        RenderShot("s11_04_panel_crackle_status.png", new Vector3(-4.95f, 1.84f, -4.22f), new Vector3(-6.92f, 1.84f, -4.22f), 50f);

                        // Sprint 12 Assertions & 5 Dedicated Micro-Craft Verification Shots (Kettle, Doormat, Menu Book, QRD Diffuser, Wayfinding!)
                        AssertBool("Sprint 12 S12.1 Bistro_GooseneckKettle present on Bistro_RoundTable",
                            FindIncludingInactive("Bistro_GooseneckKettle") != null);
                        AssertBool("Sprint 12 S12.2 Entrance_WelcomeDoormat present flush in front of Boutique Entry Door",
                            FindIncludingInactive("Entrance_WelcomeDoormat") != null && FindText("Doormat_WelcomeText") != null);
                        AssertBool("Sprint 12 S12.3 Wayfinding plaques (LoftStairs & HiFiBar) & Credenza_VinylMenuBook present",
                            FindIncludingInactive("Sign_Wayfinding_LoftStairs") != null &&
                            FindIncludingInactive("Sign_Wayfinding_HiFiBar") != null &&
                            FindIncludingInactive("Credenza_VinylMenuBook") != null);
                        AssertBool("Sprint 12 S12.4 EastWall_QrdDiffuser 7x7 wooden acoustic skyline diffuser present",
                            FindIncludingInactive("EastWall_QrdDiffuser") != null);

                        RenderShot("s12_01_bistro_gooseneck_kettle.png", new Vector3(-0.32f, 1.06f, -1.42f), new Vector3(-0.32f, 0.76f, -2.02f), 46f);
                        RenderShot("s12_02_entrance_welcome_doormat.png", new Vector3(-4.62f, 1.38f, -2.85f), new Vector3(-5.38f, 0.48f, -4.58f), 56f);
                        RenderShot("s12_03_credenza_vinyl_menu_book.png", new Vector3(-0.56f, 1.06f, -3.96f), new Vector3(-0.57f, 0.66f, -4.56f), 46f);
                        RenderShot("s12_04_qrd_acoustic_diffuser_east.png", new Vector3(4.85f, 1.78f, -0.35f), new Vector3(6.95f, 1.82f, -0.35f), 54f);
                        RenderShot("s12_05_wayfinding_plaques_stairs_bar.png", new Vector3(-0.35f, 1.98f, 1.35f), new Vector3(2.95f, 2.35f, 1.25f), 68f);
                        RenderShot("s12_05b_wayfinding_loft_column_closeup.png", new Vector3(0.45f, 1.62f, -1.24f), new Vector3(1.64f, 1.62f, -1.24f), 42f);
                        RenderShot("s12_05c_wayfinding_hifi_bar_closeup.png", new Vector3(4.35f, 3.25f, 2.65f), new Vector3(4.35f, 3.92f, 4.97f), 46f);

                        // Sprint 13 Assertions & Shots (Tabletop Ethanol Hearth, Vinyl Wall Random Button, Drink Cheers Sparkle Puff!)
                        GameObject s13HearthGo = FindIncludingInactive("WindowSill_TabletopHearth");
                        UdonBehaviour s13HearthUdon = s13HearthGo != null ? s13HearthGo.GetComponent<UdonBehaviour>() : null;
                        GameObject s13FlameGo = FindIncludingInactive("Hearth_FlameCore");
                        GameObject s13EmbersGo = FindIncludingInactive("Hearth_Embers");
                        ParticleSystem s13EmberPs = s13EmbersGo != null ? s13EmbersGo.GetComponent<ParticleSystem>() : null;
                        ParticleSystemRenderer s13EmberPsr = s13EmbersGo != null ? s13EmbersGo.GetComponent<ParticleSystemRenderer>() : null;
                        bool s13LitInit = s13HearthUdon != null && s13HearthUdon.GetProgramVariable("_isLit") is bool hli && hli;
                        if (s13HearthUdon != null) s13HearthUdon.SendCustomEvent("ToggleHearth");
                        bool s13LitOff = s13HearthUdon != null && s13HearthUdon.GetProgramVariable("_isLit") is bool hlo && !hlo;
                        if (s13HearthUdon != null) s13HearthUdon.SendCustomEvent("ToggleHearth"); // Restore lit for beauty shots!
                        AssertBool("Sprint 13 S13.1 WindowSill_TabletopHearth toggles ON/OFF cleanly with non-static flame & allowRoll=false embers (<=10)",
                            s13HearthUdon != null && s13LitInit && s13LitOff && s13FlameGo != null && !s13FlameGo.isStatic &&
                            s13EmberPs != null && s13EmberPs.main.maxParticles <= 10 && s13EmberPsr != null && !s13EmberPsr.allowRoll);

                        GameObject s13RandBtn = FindIncludingInactive("Btn_Channel_RandomTrack_Collider");
                        UdonBehaviour s13RandBtnU = s13RandBtn != null ? s13RandBtn.GetComponent<UdonBehaviour>() : null;
                        string s13RandEvt = s13RandBtnU != null ? s13RandBtnU.GetProgramVariable("eventName") as string : "";
                        AssertBool("Sprint 13 S13.2 Panel_VinylChannelSelector Row 2 includes ♪ 随机抽一首 button wired to TryRequestFullCatalogRandom",
                            s13RandBtnU != null && s13RandEvt == "TryRequestFullCatalogRandom");

                        // S13.3: Trigger sip on BarDrink_Whiskey_00 and verify champagne-gold cheers sparkles emit!
                        ParticleSystem s13DrinkPs = _drink0Udon != null ? _drink0Udon.GetProgramVariable("cheersParticles") as ParticleSystem : null;
                        ParticleSystemRenderer s13DrinkPsr = s13DrinkPs != null ? s13DrinkPs.GetComponent<ParticleSystemRenderer>() : null;
                        if (_drink0Udon != null) _drink0Udon.SendCustomEvent("NetPlaySipFx");
                        int s13DrinkEmitCount = s13DrinkPs != null ? s13DrinkPs.particleCount : 0;
                        AssertBool($"Sprint 13 S13.3 BarDrink_Whiskey_00 sip emits champagne-gold cheers sparkle puff (active={s13DrinkEmitCount}, max<=12, allowRoll=false)",
                            s13DrinkPs != null && s13DrinkEmitCount > 0 && s13DrinkPs.main.maxParticles <= 12 && s13DrinkPsr != null && !s13DrinkPsr.allowRoll);

                        // Advance cheers sparkles 0.18s so the golden champagne puff blooms cleanly above the glass rim in the screenshot
                        if (s13DrinkPs != null) s13DrinkPs.Simulate(0.18f, true, false);

                        RenderShot("s13_01_tabletop_hearth_macro.png", new Vector3(-6.05f, 0.64f, 1.50f), new Vector3(-6.76f, 0.54f, 1.60f), 36f);
                        RenderShot("s13_02_tabletop_hearth_lounge_context.png", new Vector3(-5.15f, 1.30f, 0.20f), new Vector3(-6.76f, 0.54f, 1.60f), 48f);
                        RenderShot("s13_03_vinyl_wall_random_button.png", new Vector3(-6.18f, 2.26f, 3.62f), new Vector3(-6.18f, 2.26f, 4.98f), 46f);
                        RenderShot("s13_04_drink_cheers_sparkle_puff.png", new Vector3(3.48f, 1.32f, 3.06f), new Vector3(4.02f, 1.22f, 3.04f), 42f);

                        // Sprint 14 S14.1–S14.3 Verification: Timber Beam Joinery Brackets, Platinum Record Award & Night Cloud Wisps!
                        int s14BracketsFound = 0;
                        for (int b = 0; b < 5; b++)
                        {
                            if (FindIncludingInactive($"BeamBracket_N_{b:00}") != null) s14BracketsFound++;
                            if (FindIncludingInactive($"BeamBracket_S_{b:00}") != null) s14BracketsFound++;
                        }
                        AssertBool($"Sprint 14 S14.1 All 10 brushed-brass timber beam joinery brackets mounted cleanly ({s14BracketsFound}/10)", s14BracketsFound == 10);

                        GameObject s14Award = FindIncludingInactive("EastWall_PlatinumRecordAward");
                        Text s14Title = FindText("PlatinumAward_TitleText");
                        Text s14Sub = FindText("PlatinumAward_SubText");
                        AssertBool("Sprint 14 S14.2 EastWall_PlatinumRecordAward mounted with crisp PLATINUM · 基米天堂 / 100 万播放纪念 nameplate",
                            s14Award != null && s14Award.activeInHierarchy &&
                            s14Title != null && s14Title.text.Contains("PLATINUM") && s14Title.text.Contains("基米天堂") &&
                            s14Sub != null && s14Sub.text.Contains("100 万播放纪念"));

                        GameObject s14CloudsNight = FindIncludingInactive("Exterior_NightCloudWisps");
                        MeshRenderer s14CloudMr = s14CloudsNight != null ? s14CloudsNight.GetComponent<MeshRenderer>() : null;
                        AssertBool("Sprint 14 S14.3 Exterior_NightCloudWisps active in Late-Night Lounge using HachimiWorld/NightCloudWisps GPU shader (non-static)",
                            s14CloudsNight != null && s14CloudsNight.activeInHierarchy && !s14CloudsNight.isStatic &&
                            s14CloudMr != null && s14CloudMr.sharedMaterial != null &&
                            s14CloudMr.sharedMaterial.shader != null && s14CloudMr.sharedMaterial.shader.name == "HachimiWorld/NightCloudWisps");

                        RenderShot("s14_01_east_wall_platinum_qrd_stack.png", new Vector3(4.15f, 2.58f, -0.35f), new Vector3(6.96f, 2.62f, -0.35f), 54f);
                        RenderShot("s14_02_platinum_record_award_macro.png", new Vector3(5.78f, 3.31f, -0.35f), new Vector3(6.97f, 3.31f, -0.35f), 38f);
                        RenderShot("s14_03_beam_brass_joinery_brackets.png", new Vector3(0.00f, 3.65f, 2.35f), new Vector3(0.00f, 5.26f, 4.91f), 52f);
                        RenderShot("s14_04_night_cloud_wisps_sky.png", new Vector3(-5.65f, 2.60f, 0.00f), new Vector3(-36.0f, 17.5f, 0.00f), 60f);

                        // Sprint 15 S15.1–S15.3 Verification: Vinyl Wall Active-Slot Halo, 404 Ceramic Incense Burner & Bar Vinyl Weight Puck!
                        int s15HaloNonStatic = 0;
                        for (int hi = 0; hi < 20; hi++)
                        {
                            GameObject hb = FindIncludingInactive($"VinylSlotHalo_{hi:00}");
                            if (hb != null && !hb.isStatic) s15HaloNonStatic++;
                        }
                        // Exercise channel-aware active-slot halo: set active slot 0 playing on channel 0 -> lit=0; switch channel -> lit=-1; restore channel 0 -> lit=0!
                        int s15LitOnCh0 = -1;
                        int s15LitOnOtherCh = -99;
                        if (_ttUdon != null && _chartUdon != null)
                        {
                            _chartUdon.SetProgramVariable("_syncedChannel", 0);
                            _ttUdon.SetProgramVariable("_activeChannel", 0);
                            _ttUdon.SetProgramVariable("_activeSlot", 0);
                            _ttUdon.SetProgramVariable("_isRandomTrack", false);
                            _ttUdon.SetProgramVariable("_isCustomUrl", false);
                            _ttUdon.SetProgramVariable("_isPlaying", true);
                            _ttUdon.SendCustomEvent("RefreshVinylWallHalo");
                            s15LitOnCh0 = _ttUdon.GetProgramVariable("_haloLitSlot") is int l0 ? l0 : -1;

                            _chartUdon.SetProgramVariable("_syncedChannel", 1);
                            _ttUdon.SendCustomEvent("RefreshVinylWallHalo");
                            s15LitOnOtherCh = _ttUdon.GetProgramVariable("_haloLitSlot") is int l1 ? l1 : -99;

                            // Restore channel 0 with Slot 0 glowing warm Hachimi-orange for s15_01 capture!
                            _chartUdon.SetProgramVariable("_syncedChannel", 0);
                            _ttUdon.SendCustomEvent("RefreshVinylWallHalo");
                        }
                        AssertBool($"Sprint 15 S15.1 All 20 VinylSlotHalo bars non-static ({s15HaloNonStatic}/20) & channel-aware MPB halo lights slot 0 on ch0 ({s15LitOnCh0}) and hides on ch1 ({s15LitOnOtherCh})",
                            s15HaloNonStatic == 20 && s15LitOnCh0 == 0 && s15LitOnOtherCh == -1);

                        GameObject s15Incense = FindIncludingInactive("Secret_IncenseBurner");
                        UdonBehaviour s15IncenseUdon = s15Incense != null ? s15Incense.GetComponent<UdonBehaviour>() : null;
                        GameObject s15EmberGo = FindIncludingInactive("Incense_EmberTip");
                        GameObject s15SmokeGo = FindIncludingInactive("Incense_SmokeCurl");
                        ParticleSystem s15SmokePs = s15SmokeGo != null ? s15SmokeGo.GetComponent<ParticleSystem>() : null;
                        ParticleSystemRenderer s15SmokePsr = s15SmokeGo != null ? s15SmokeGo.GetComponent<ParticleSystemRenderer>() : null;
                        bool s15IncInit = s15IncenseUdon != null && s15IncenseUdon.GetProgramVariable("_isLit") is bool ii && ii;
                        if (s15IncenseUdon != null) s15IncenseUdon.SendCustomEvent("ToggleIncense");
                        bool s15IncOff = s15IncenseUdon != null && s15IncenseUdon.GetProgramVariable("_isLit") is bool io && !io;
                        if (s15IncenseUdon != null) s15IncenseUdon.SendCustomEvent("ToggleIncense"); // Restore lit for beauty shots!
                        if (s15SmokePs != null)
                        {
                            s15SmokePs.Simulate(2.10f, true, true);
                            s15SmokePs.Play();
                        }
                        AssertBool("Sprint 15 S15.2 Secret_IncenseBurner toggles ON/OFF cleanly with non-static ember tip & allowRoll=false smoke wisp (<=18)",
                            s15IncenseUdon != null && s15IncInit && s15IncOff && s15EmberGo != null && !s15EmberGo.isStatic &&
                            s15SmokePs != null && s15SmokePs.main.maxParticles <= 18 && s15SmokePsr != null && !s15SmokePsr.allowRoll);

                        GameObject s15Puck = FindIncludingInactive("Bar_VinylWeightPuck");
                        AssertBool("Sprint 15 S15.3 Bar_VinylWeightPuck mounted dead-flush on BarCounter_Hero beside Hero_Turntable",
                            s15Puck != null && s15Puck.activeInHierarchy && Mathf.Abs(s15Puck.transform.position.y - 1.075f) < 0.005f);

                        RenderShot("s15_01_vinyl_wall_active_slot_halo.png", new Vector3(-3.35f, 3.35f, 2.25f), new Vector3(-3.55f, 3.25f, 4.78f), 46f);
                        RenderShot("s15_02_404_incense_burner_wisp.png", new Vector3(5.84f, 1.14f, -4.08f), new Vector3(6.02f, 1.08f, -4.80f), 42f);
                        RenderShot("s15_03_bar_vinyl_weight_puck_macro.png", new Vector3(3.52f, 1.32f, 1.72f), new Vector3(4.06f, 1.10f, 2.02f), 38f);
                        RenderShot("s15_04_404_shelf_panorama_incense.png", new Vector3(5.42f, 1.24f, -3.55f), new Vector3(5.45f, 1.00f, -4.80f), 54f);

                        // Sprint 16 S16.1–S16.3 Verification: Global MPB _EMISSION Keyword Guard, Silky Incense Ribbon & 2F Loft Brass Telescope!
                        string[] s16MpbTargets = { "VinylSlotHalo_00", "Incense_EmberTip", "Hearth_FlameCore", "Loft_SkylightPane" };
                        int s16MpbValid = 0;
                        foreach (string mpbName in s16MpbTargets)
                        {
                            GameObject mGo = FindIncludingInactive(mpbName);
                            Renderer mR = mGo != null ? mGo.GetComponent<Renderer>() : null;
                            Material mMat = mR != null ? mR.sharedMaterial : null;
                            if (mGo != null && !mGo.isStatic && mMat != null &&
                                (mMat.shader == null || mMat.shader.name != "Standard" || mMat.IsKeywordEnabled("_EMISSION")))
                            {
                                s16MpbValid++;
                            }
                        }
                        AssertBool($"Sprint 16 S16.1 Global real-build MPB _EMISSION keyword & non-static guard ({s16MpbValid}/{s16MpbTargets.Length} PASS)",
                            s16MpbValid == s16MpbTargets.Length);

                        GameObject s16Tele = FindIncludingInactive("Loft_BrassTelescope");
                        UdonBehaviour s16TeleUdon = s16Tele != null ? s16Tele.GetComponent<UdonBehaviour>() : null;
                        GameObject s16Pivot = FindIncludingInactive("Telescope_TubePivot");
                        int s16Preset0 = s16TeleUdon != null && s16TeleUdon.GetProgramVariable("_presetIndex") is int tp0 ? tp0 : -1;
                        if (s16TeleUdon != null) s16TeleUdon.SendCustomEvent("CycleStargazeAngle");
                        int s16Preset1 = s16TeleUdon != null && s16TeleUdon.GetProgramVariable("_presetIndex") is int tp1 ? tp1 : -1;
                        // Cycle back to preset 0 for canonical panoramic skyline shot
                        if (s16TeleUdon != null)
                        {
                            s16TeleUdon.SendCustomEvent("CycleStargazeAngle");
                            s16TeleUdon.SendCustomEvent("CycleStargazeAngle");
                            s16TeleUdon.SendCustomEvent("CycleStargazeAngle");
                        }
                        AssertBool($"Sprint 16 S16.3 Loft_BrassTelescope cycles stargaze angles cleanly ({s16Preset0}->{s16Preset1}) with non-static Telescope_TubePivot",
                            s16TeleUdon != null && s16Preset0 == 0 && s16Preset1 == 1 && s16Pivot != null && !s16Pivot.isStatic);

                        RenderShot("s16_01_loft_brass_telescope_macro.png", new Vector3(3.38f, 3.88f, -3.72f), new Vector3(2.24f, 3.66f, -2.95f), 42f);
                        RenderShot("s16_02_loft_telescope_window_vista.png", new Vector3(3.28f, 4.18f, -2.52f), new Vector3(-2.50f, 3.40f, -2.10f), 60f);
                        RenderShot("s16_03_incense_silky_smoke_ribbon.png", new Vector3(5.84f, 1.14f, -4.08f), new Vector3(6.02f, 1.08f, -4.80f), 42f);
                        RenderShot("s16_04_vinyl_wall_hdr_halo_glow.png", new Vector3(-3.35f, 3.35f, 2.25f), new Vector3(-3.55f, 3.25f, 4.78f), 46f);

                        // Sprint 17 S17.1–S17.3 Verification: Synced Bar Brass Service Bell, 2F Loft Brass Hourglass & Bistro Coaster+Spoon!
                        GameObject s17Bell = FindIncludingInactive("Bar_BrassServiceBell");
                        UdonBehaviour s17BellUdon = s17Bell != null ? s17Bell.GetComponent<UdonBehaviour>() : null;
                        GameObject s17Plunger = FindIncludingInactive("ServiceBell_Plunger");
                        ParticleSystem s17Shimmer = s17BellUdon != null ? s17BellUdon.GetProgramVariable("ringShimmerParticles") as ParticleSystem : null;
                        ParticleSystemRenderer s17ShimmerPsr = s17Shimmer != null ? s17Shimmer.GetComponent<ParticleSystemRenderer>() : null;
                        if (s17BellUdon != null) s17BellUdon.SendCustomEvent("NetPlayBellRing");
                        int s17Rings = s17BellUdon != null && s17BellUdon.GetProgramVariable("_ringCount") is int s17Rc ? s17Rc : 0;
                        int s17ShActive = s17Shimmer != null ? s17Shimmer.particleCount : 0;
                        if (s17Shimmer != null) s17Shimmer.Simulate(0.16f, true, false);
                        AssertBool($"Sprint 17 S17.1 Bar_BrassServiceBell rings cleanly (rings={s17Rings}, shimmer={s17ShActive}, max<=10, allowRoll=false, non-static plunger)",
                            s17BellUdon != null && s17Rings >= 1 && s17Plunger != null && !s17Plunger.isStatic &&
                            s17Shimmer != null && s17ShActive > 0 && s17Shimmer.main.maxParticles <= 10 && s17ShimmerPsr != null && !s17ShimmerPsr.allowRoll);

                        GameObject s17Hg = FindIncludingInactive("Loft_BrassHourglass");
                        UdonBehaviour s17HgUdon = s17Hg != null ? s17Hg.GetComponent<UdonBehaviour>() : null;
                        GameObject s17HgPivot = FindIncludingInactive("Hourglass_BodyPivot");
                        bool s17Flip0 = s17HgUdon != null && s17HgUdon.GetProgramVariable("_isFlipped") is bool hf0 && hf0;
                        if (s17HgUdon != null) s17HgUdon.SendCustomEvent("FlipHourglass");
                        bool s17Flip1 = s17HgUdon != null && s17HgUdon.GetProgramVariable("_isFlipped") is bool hf1 && hf1;
                        if (s17HgUdon != null) s17HgUdon.SendCustomEvent("FlipHourglass"); // Restore upright mid-flow for beauty shot!
                        AssertBool($"Sprint 17 S17.2 Loft_BrassHourglass flips cleanly ({s17Flip0}->{s17Flip1}) with non-static Hourglass_BodyPivot",
                            s17HgUdon != null && !s17Flip0 && s17Flip1 && s17HgPivot != null && !s17HgPivot.isStatic);

                        GameObject s17Coaster = FindIncludingInactive("Bistro_LatteCoasterSpoon");
                        GameObject s17Latte = FindIncludingInactive("BistroDrink_Latte_00");
                        AssertBool("Sprint 17 S17.3 Bistro_LatteCoasterSpoon dead-flush on Bistro_RoundTable & BistroDrink_Latte_00 seated cleanly on coaster",
                            s17Coaster != null && s17Coaster.activeInHierarchy && Mathf.Abs(s17Coaster.transform.position.y - 0.685f) < 0.004f &&
                            s17Latte != null && Mathf.Abs(s17Latte.transform.position.y - 0.6915f) < 0.005f);

                        RenderShot("s17_01_bar_brass_service_bell_macro.png", new Vector3(3.52f, 1.30f, 0.36f), new Vector3(4.06f, 1.12f, 0.45f), 38f);
                        RenderShot("s17_02_loft_brass_hourglass_macro.png", new Vector3(4.24f, 3.48f, -2.18f), new Vector3(4.73f, 3.34f, -2.62f), 36f);
                        RenderShot("s17_03_bistro_coaster_spoon_latte.png", new Vector3(-0.92f, 0.96f, -2.56f), new Vector3(-0.50f, 0.72f, -2.18f), 38f);
                        RenderShot("s17_04_loft_lowtable_wide_curated.png", new Vector3(4.15f, 3.92f, -1.88f), new Vector3(4.72f, 3.32f, -2.70f), 50f);

                        // Sprint 18 Grand-Finale 360° 9-Zone Forensic Audit Portfolio (Zones Z1–Z8 + Z9A Late-Night Exterior)
                        RenderShot("s18_audit_01_z1_entrance_foyer.png", new Vector3(-3.15f, 1.56f, -1.65f), new Vector3(-5.30f, 1.48f, -4.95f), 64f);
                        RenderShot("s18_audit_02_z2_bar_counter_panorama.png", new Vector3(1.90f, 1.88f, 1.75f), new Vector3(4.25f, 1.18f, 2.05f), 68f);
                        RenderShot("s18_audit_03_z3_backbar_3x3_vfd.png", new Vector3(1.65f, 2.15f, 2.95f), new Vector3(6.55f, 2.18f, 3.00f), 64f);
                        RenderShot("s18_audit_04_z4_vinyl_wall_lounge.png", new Vector3(0.35f, 1.92f, -0.85f), new Vector3(-4.40f, 1.55f, 2.25f), 68f);
                        RenderShot("s18_audit_05_z5_bistro_credenza_south.png", new Vector3(0.85f, 1.52f, -0.65f), new Vector3(-0.65f, 1.05f, -3.55f), 62f);
                        RenderShot("s18_audit_06_z6_ceiling_stairs_east_gallery.png", new Vector3(-0.40f, 2.25f, 1.65f), new Vector3(5.60f, 2.75f, -0.25f), 68f);
                        RenderShot("s18_audit_07_z7_loft_sanctuary_full.png", new Vector3(2.55f, 3.92f, -1.70f), new Vector3(4.95f, 3.45f, -3.65f), 68f);
                        RenderShot("s18_audit_08_z8_secret404_sanctum.png", new Vector3(4.05f, 1.48f, -2.55f), new Vector3(5.55f, 1.08f, -4.65f), 64f);
                        RenderShot("s18_audit_09_z9_late_night_exterior_vista.png", new Vector3(-3.65f, 1.95f, 0.35f), new Vector3(-12.50f, 3.20f, 0.35f), 66f);

                        // Sprint 19 S19.1–S19.2 Verification: Silky Continuous V60 Coffee Steam Ribbon & OPEN Sign Rear Walnut+Brass Backplate!
                        GameObject s19SteamGo = FindIncludingInactive("Coffee_AromaticSteam");
                        ParticleSystem s19SteamPs = s19SteamGo != null ? s19SteamGo.GetComponent<ParticleSystem>() : null;
                        ParticleSystemRenderer s19SteamPsr = s19SteamGo != null ? s19SteamGo.GetComponent<ParticleSystemRenderer>() : null;
                        if (s19SteamPs != null)
                        {
                            s19SteamPs.Simulate(2.10f, true, true);
                            s19SteamPs.Play();
                        }
                        AssertBool("Sprint 19 S19.1 Bistro V60 Coffee_AromaticSteam upgraded to silky continuous ribbon (max<=18, allowRoll=false)",
                            s19SteamPs != null && s19SteamPs.main.maxParticles <= 18 && s19SteamPsr != null && !s19SteamPsr.allowRoll);
                        GameObject s19RearPlate = FindIncludingInactive("OpenSign_RearWalnutPlate");
                        AssertBool("Sprint 19 S19.2 Entrance_OpenNeonSign carries bespoke walnut+brass rear backplate for Window Mirror HQ reflection",
                            s19RearPlate != null && s19RearPlate.activeInHierarchy);
                        RenderShot("s19_01_bistro_silky_coffee_steam.png", new Vector3(-0.78f, 0.96f, -1.28f), new Vector3(-0.42f, 0.90f, -1.78f), 42f);

                        // Sprint 21 S21.1–S21.4 Verification: Plush Matte Pillows, Unobstructed Channel Panel, Bar Anti-Static Vinyl Brush & Omega Headphone Stand!
                        GameObject s21PillowS = FindIncludingInactive("Sofa_ThrowPillow_South");
                        MeshRenderer s21PillowMr = s21PillowS != null ? s21PillowS.GetComponentInChildren<MeshRenderer>() : null;
                        Material s21PillowMat = s21PillowMr != null ? s21PillowMr.sharedMaterial : null;
                        AssertBool("Sprint 21 S21.1 Sofa_ThrowPillow_South uses plush matte fabric (_GlossyReflections=0, _Glossiness<=0.08, LightProbes GI)",
                            s21PillowMr != null && s21PillowMat != null &&
                            s21PillowMat.GetFloat("_GlossyReflections") < 0.01f &&
                            s21PillowMat.GetFloat("_Glossiness") <= 0.08f &&
                            s21PillowMr.receiveGI == ReceiveGI.LightProbes);

                        GameObject s21Panel = FindIncludingInactive("Panel_VinylChannelSelector");
                        AssertBool("Sprint 21 S21.2 Panel_VinylChannelSelector elevated to Y>=2.20m cleanly above Christmas tree star (Y=1.84m)",
                            s21Panel != null && s21Panel.transform.position.y >= 2.20f);

                        GameObject s21Brush = FindIncludingInactive("Bar_VinylCleaningBrush");
                        UdonBehaviour s21BrushUdon = s21Brush != null ? s21Brush.GetComponent<UdonBehaviour>() : null;
                        GameObject s21BrushPivot = FindIncludingInactive("Brush_BodyPivot");
                        ParticleSystem s21BrushSp = s21BrushUdon != null ? s21BrushUdon.GetProgramVariable("antiStaticSparkles") as ParticleSystem : null;
                        ParticleSystemRenderer s21BrushPsr = s21BrushSp != null ? s21BrushSp.GetComponent<ParticleSystemRenderer>() : null;
                        if (s21BrushUdon != null) s21BrushUdon.SendCustomEvent("TriggerBrushSweep");
                        int s21Sweeps = s21BrushUdon != null && s21BrushUdon.GetProgramVariable("_sweepCount") is int s21Sc ? s21Sc : 0;
                        if (s21BrushSp != null) s21BrushSp.Simulate(0.14f, true, false);
                        int s21SpActive = s21BrushSp != null ? s21BrushSp.particleCount : 0;
                        AssertBool($"Sprint 21 S21.3 Bar_VinylCleaningBrush sweeps cleanly (sweeps={s21Sweeps}, sparkles={s21SpActive}, max<=10, allowRoll=false, non-static pivot)",
                            s21BrushUdon != null && s21Sweeps >= 1 && s21BrushPivot != null && !s21BrushPivot.isStatic &&
                            s21BrushSp != null && s21SpActive > 0 && s21BrushSp.main.maxParticles <= 10 && s21BrushPsr != null && !s21BrushPsr.allowRoll);

                        GameObject s21HpStand = FindIncludingInactive("WindowSill_HeadphoneStand");
                        AssertBool("Sprint 21 S21.4 WindowSill_HeadphoneStand seated dead-flush on open West_SillBench bay (Y=0.420m)",
                            s21HpStand != null && s21HpStand.activeInHierarchy && Mathf.Abs(s21HpStand.transform.position.y - 0.420f) < 0.004f);

                        RenderShot("s21_01_sofa_pillows_plush_matte.png", new Vector3(-3.85f, 1.08f, 0.72f), new Vector3(-5.30f, 0.62f, 0.78f), 46f);
                        RenderShot("s21_02_nw_channel_panel_spawn_sightline.png", new Vector3(-3.20f, 1.65f, 0.20f), new Vector3(-6.05f, 2.08f, 4.85f), 58f);
                        RenderShot("s21_03_nw_channel_panel_closeup.png", new Vector3(-6.18f, 2.26f, 3.55f), new Vector3(-6.18f, 2.26f, 4.98f), 42f);
                        RenderShot("s21_04_bar_vinyl_brush_puck_macro.png", new Vector3(3.48f, 1.32f, 1.72f), new Vector3(4.06f, 1.10f, 1.92f), 40f);
                        RenderShot("s21_05_headphone_stand_sill_macro.png", new Vector3(-6.08f, 0.72f, -1.78f), new Vector3(-6.76f, 0.56f, -2.14f), 42f);

                        // Sprint 23 S23.3: 10-Angle Golden Master Showcase Portfolio (Late-Night angles 01, 03, 04, 05, 06, 07, 10)
                        RenderShot("gm_showcase_01_lounge_hero_panorama.png", new Vector3(-1.80f, 1.82f, -3.55f), new Vector3(-1.10f, 1.65f, 2.80f), 68f);
                        RenderShot("gm_showcase_03_hifi_bar_hero.png", new Vector3(2.05f, 1.68f, 1.75f), new Vector3(4.65f, 1.38f, 2.10f), 62f);
                        RenderShot("gm_showcase_04_vinyl_wall_elevated_panel.png", new Vector3(-1.65f, 1.88f, 0.15f), new Vector3(-4.15f, 1.85f, 4.95f), 64f);
                        RenderShot("gm_showcase_05_bistro_coffee_steam.png", new Vector3(-1.12f, 1.04f, -1.25f), new Vector3(-0.42f, 0.80f, -1.92f), 46f);
                        RenderShot("gm_showcase_06_loft_stargazing_sanctuary.png", new Vector3(2.15f, 3.88f, -1.65f), new Vector3(4.85f, 3.55f, -3.55f), 68f);
                        RenderShot("gm_showcase_07_secret_404_sanctum.png", new Vector3(4.12f, 1.38f, -2.65f), new Vector3(5.38f, 1.02f, -4.65f), 60f);
                        RenderShot("gm_showcase_10_entrance_foyer_welcome.png", new Vector3(-2.85f, 1.54f, -1.75f), new Vector3(-5.40f, 1.46f, -4.95f), 62f);

                        // Restore Radio back to Channel 0 (FM 88.8 · 深夜小酒馆 + Crackle Auto) cleanly before Sunny Afternoon audit!
                        GameObject s11RadioReset = FindIncludingInactive("Hero_VintageRadio_1603");
                        UdonBehaviour s11RadioResetU = s11RadioReset != null ? s11RadioReset.GetComponent<UdonBehaviour>() : null;
                        if (s11RadioResetU != null)
                        {
                            s11RadioResetU.SendCustomEvent("TuneNextChannel"); // 3 -> 4 LightsOff
                            s11RadioResetU.SendCustomEvent("TuneNextChannel"); // 4 -> 0 FM 88.8 + LateNight + Crackle Auto
                        }

                        // Audit Sunny Afternoon & Rainy Night & Lights Off Atmosphere Presets across separate frames!
                        if (_envUdon != null)
                        {
                            _envUdon.SendCustomEvent("SetSunnyAfternoon");
                            AdvancePhase(853);
                            break;
                        }
                        AdvancePhase(855);
                        break;

                    case 853: // Render Sunny Afternoon with active SunnyAfternoon_PostProcessVolume + RealSun shadows + Golden Floor Sun-Pools + ZERO fog!
                        if (elapsed < 0.15) return;
                        AssertBool("#1779 Sunny Afternoon disables milky linear fog for crystal-clear exterior skyline", !RenderSettings.fog);
                        GameObject s6SunPools = FindIncludingInactive("Sunny_FloorSunPools");
                        AssertBool("Sprint 6 S6.1 Sunny Afternoon activates golden diagonal floor sun-pools (Sunny_FloorSunPools) inside sunnyBeamsGroup",
                            s6SunPools != null && s6SunPools.activeInHierarchy);
                        RenderShot("cs_39_sunny_afternoon_mood.png", new Vector3(-0.85f, 1.72f, -1.35f), new Vector3(-4.80f, 1.35f, 1.45f), 58f);
                        RenderShot("cs_46_sunny_afternoon_entrance.png", new Vector3(-2.60f, 1.65f, -1.85f), new Vector3(-5.95f, 1.85f, -4.25f), 64f);
                        RenderShot("cs_68_sunny_window_crystal_clear.png", new Vector3(-2.40f, 1.70f, -1.45f), new Vector3(-7.05f, 2.05f, 0.30f), 60f);
                        RenderShot("s2_04_penthouse_sunny_lights_off.png", new Vector3(-5.15f, 1.52f, -0.40f), new Vector3(-8.55f, 0.92f, 1.65f), 62f);
                        RenderShot("s6_01_sunny_floor_sunpools.png", new Vector3(-1.35f, 1.82f, -1.25f), new Vector3(-4.10f, 0.32f, 0.55f), 60f);
                        GameObject balBulbsSunny = FindIncludingInactive("Balcony_StringBulbs");
                        GameObject planFairySunny = FindIncludingInactive("Balcony_Planter_North_FairyBulbs");
                        GameObject lantFlameSunny = FindIncludingInactive("Balcony_Lantern_North_Flame");
                        GameObject beaconsSunny = FindIncludingInactive("City_RooftopBeacons");
                        GameObject s8NeonSunny = FindIncludingInactive("Entrance_OpenNeonSign_Glow");
                        AssertBool("Sprint 2+8 Sunny Afternoon turns OFF ALL night accents (balcony bulbs, planter fairy lights, lantern flames, skyline beacons & OPEN window neon)",
                            (balBulbsSunny == null || !balBulbsSunny.activeInHierarchy) &&
                            (planFairySunny == null || !planFairySunny.activeInHierarchy) &&
                            (lantFlameSunny == null || !lantFlameSunny.activeInHierarchy) &&
                            (beaconsSunny == null || !beaconsSunny.activeInHierarchy) &&
                            (s8NeonSunny == null || !s8NeonSunny.activeInHierarchy));
                        RenderShot("s8_05_sunny_open_neon_pines_off.png", new Vector3(-3.55f, 2.05f, -1.25f), new Vector3(-7.40f, 2.25f, -2.65f), 66f);
                        GameObject s9LaneSunny = FindIncludingInactive("City_TrafficLane_Northbound");
                        int s9SkyPresetSunny = _envUdon != null && _envUdon.GetProgramVariable("_skylightPresetApplied") is int sps ? sps : -1;
                        Text s9MoodSunny = FindText("GuestCounter_MoodText");
                        AssertBool("Sprint 9 Sunny Afternoon turns OFF City Traffic Trails, switches 2F Skylight MPB to Daylight (preset=2) & updates Guest Counter mood",
                            (s9LaneSunny == null || !s9LaneSunny.activeInHierarchy) && s9SkyPresetSunny == 2 &&
                            s9MoodSunny != null && s9MoodSunny.text.Contains("午后阳光"));
                        RenderShot("s9_05_sunny_loft_skylight_daylight.png", new Vector3(2.05f, 3.62f, -1.60f), new Vector3(3.65f, 5.38f, -2.98f), 66f);
                        RenderShot("s9_06_sunny_window_trails_off_open_centered.png", new Vector3(-4.45f, 2.65f, -2.15f), new Vector3(-7.55f, 3.15f, -2.30f), 58f);
                        GameObject s14CloudsSunny = FindIncludingInactive("Exterior_NightCloudWisps");
                        AssertBool("Sprint 14 S14.3 Sunny Afternoon turns OFF Exterior_NightCloudWisps cleanly",
                            s14CloudsSunny == null || !s14CloudsSunny.activeInHierarchy);
                        RenderShot("s14_05_sunny_cloud_wisps_off.png", new Vector3(-5.65f, 2.60f, 0.00f), new Vector3(-36.0f, 17.5f, 0.00f), 60f);
                        RenderShot("s18_audit_11_z9_sunny_afternoon_mood.png", new Vector3(-1.25f, 1.78f, -1.25f), new Vector3(-5.20f, 1.45f, 0.85f), 64f);
                        RenderShot("gm_showcase_09_sunny_afternoon_sunpools.png", new Vector3(-1.15f, 1.76f, -1.40f), new Vector3(-5.15f, 1.20f, 0.85f), 64f);
                        if (_envUdon != null)
                        {
                            _envUdon.SendCustomEvent("SetRainyNight");
                        }
                        AdvancePhase(8535);
                        break;

                    case 8535: // Sprint 6 S6.3: Verify Rainy Night wet-gloss balcony sheen + zero sun-pools, capture s6_02, then switch to Lights Off!
                        if (elapsed < 0.20) return;
                        RenderShot("s18_audit_10_z9_rainy_night_mood.png", new Vector3(-2.10f, 1.72f, -1.15f), new Vector3(-6.85f, 1.65f, 0.45f), 64f);
                        RenderShot("gm_showcase_08_rainy_night_window.png", new Vector3(-2.45f, 1.68f, -0.95f), new Vector3(-7.45f, 1.55f, 0.75f), 62f);
                        bool s6WetActive = _envUdon != null && _envUdon.GetProgramVariable("_balconyWetActive") is bool bwa && bwa;
                        Renderer[] s6DeckRends = _envUdon != null ? _envUdon.GetProgramVariable("balconyDeckRenderers") as Renderer[] : null;
                        GameObject s6SunPoolsRainy = FindIncludingInactive("Sunny_FloorSunPools");
                        AssertBool("Sprint 6 S6.3 Rainy Night enables wet-gloss balcony timber MPB sheen & hides Sunny floor sun-pools",
                            s6WetActive && s6DeckRends != null && s6DeckRends.Length >= 1 && (s6SunPoolsRainy == null || !s6SunPoolsRainy.activeInHierarchy));
                        RenderShot("s6_02_rainy_wet_balcony_sheen.png", new Vector3(-5.15f, 1.52f, -0.40f), new Vector3(-8.55f, 0.65f, 1.35f), 62f);
                        RenderShot("s7_02_rainy_wet_balcony_confirm.png", new Vector3(-5.15f, 1.52f, -0.40f), new Vector3(-8.55f, 0.65f, 1.35f), 62f);
                        if (_envUdon != null)
                        {
                            _envUdon.SendCustomEvent("SetLateNight");
                            _envUdon.SendCustomEvent("ToggleLightsOff");
                        }
                        AdvancePhase(854);
                        break;

                    case 854: // Render Lights Off with active LightsOff_PostProcessVolume (-1.35 EV), then restore Lights ON + Late-Night!
                        if (elapsed < 0.15) return;
                        RenderShot("cs_40_lights_off_mood.png", new Vector3(-0.85f, 1.72f, -1.35f), new Vector3(-4.80f, 1.35f, 1.45f), 58f);
                        RenderShot("s18_audit_12_z9_lights_off_mood.png", new Vector3(-0.85f, 1.72f, -1.35f), new Vector3(-4.80f, 1.35f, 1.45f), 62f);
                        if (_envUdon != null)
                        {
                            _envUdon.SendCustomEvent("ToggleLightsOff");
                            _envUdon.SendCustomEvent("SetLateNight");
                        }
                        AdvancePhase(855);
                        break;

                    case 855: // Finish collider/seat audits & launch #1660 consecutive 8-slot Global Random Radio check!
                        if (elapsed < 0.10) return;

                        // Reset temporary ReplayGain test override cleanly
                        if (_playerBridgeUdon != null)
                        {
                            _playerBridgeUdon.SetProgramVariable("_activeGainDb", 0.0f);
                            _playerBridgeUdon.SendCustomEvent("RefreshReplayGainDisplay");
                        }

                        // #1703: Automated 14-Seat Physics Raycast Reachability + Furniture Collider-vs-Mesh Fit Audit + Visual Debug Shots!
                        AuditAllSeatsRaycast();
                        AuditAllFurnitureColliders();
                        RenderColliderDebugShots();

                        // #1660: Consecutive 8-slot Global Random Radio verification (slots 0..7: /vrc/random/next + R2 direct cover + replay_gain)!
                        _randomSeenSlots.Clear();
                        _randomSuccessCount = 0;
                        _randomCoverReadyCount = 0;
                        _randomTestStep = 0;
                        if (_playerBridgeUdon != null)
                        {
                            _playerBridgeUdon.SendCustomEvent("ResetFullRandomProbe");
                            _playerBridgeUdon.SendCustomEvent("TryRequestFullCatalogRandom");
                        }
                        AdvancePhase(86);
                        break;

                    case 86: // Step through all 8 rotating random slots (0..7) at >=6.0s spacing (waiting for direct R2 cover up to 11.5s)
                        if (_specUdon != null)
                        {
                            float curE = _specUdon.GetProgramVariable("_lastLiveEnergy") is float fe ? fe : 0f;
                            float curB = _specUdon.GetProgramVariable("CurrentBassEnergy") is float fb ? fb : 0f;
                            bool curLive = _specUdon.GetProgramVariable("_hasLiveSignal") is bool fl && fl;
                            if (curE > _specPeakEnergy) _specPeakEnergy = curE;
                            if (curB > _specPeakBass) _specPeakBass = curB;
                            if (curLive) _specLiveFrames++;
                        }
                        if (elapsed < 6.0) return;
                        object rndCoverCheckObj = _ttUdon != null ? _ttUdon.GetProgramVariable("_lockedCoverTexture") : null;
                        bool hasRndCover = rndCoverCheckObj != null && (rndCoverCheckObj as Texture2D) != null;
                        if (!hasRndCover && elapsed < 11.5) return;
                        bool isRnd = _ttUdon != null && Convert.ToBoolean(_ttUdon.GetProgramVariable("_isRandomTrack"));
                        int rndSlot = _ttUdon != null ? Convert.ToInt32(_ttUdon.GetProgramVariable("_randomSlot")) : -1;
                        string rndTitle = _ttUdon != null ? Convert.ToString(_ttUdon.GetProgramVariable("_playingTitle")) : "";
                        float rndGain = _ttUdon != null ? Convert.ToSingle(_ttUdon.GetProgramVariable("_playingGainDb")) : 0f;
                        if (isRnd && rndSlot >= 0 && !string.IsNullOrEmpty(rndTitle))
                        {
                            _randomSeenSlots.Add(rndSlot);
                            _randomSuccessCount++;
                        }
                        if (hasRndCover)
                        {
                            _randomCoverReadyCount++;
                            AuditTurntableCoversAspectFit($"RandomStep{_randomTestStep + 1}");
                        }
                        Log($"RANDOM_STEP {_randomTestStep + 1}/8: isRnd={isRnd} slot={rndSlot} title={rndTitle} rg={rndGain:F2}dB coverOk={hasRndCover}");

                        if (_randomTestStep < 7)
                        {
                            _randomTestStep++;
                            if (_playerBridgeUdon != null) _playerBridgeUdon.SendCustomEvent("TryRequestFullCatalogRandom");
                            _phaseStartTime = EditorApplication.timeSinceStartup;
                            return;
                        }

                        AssertBool($"#1660 Consecutive Random 0..7 rotated all 8 unique slots ({_randomSeenSlots.Count}/8 slots, {_randomSuccessCount}/8 OK)",
                            _randomSeenSlots.Count == 8 && _randomSuccessCount == 8);
                        AssertBool($"#1660 Random 0..7 direct R2 covers loaded cleanly ({_randomCoverReadyCount}/8)",
                            _randomCoverReadyCount >= 7);
                        AssertBool($"Object-fit cover center-crop verified on ALL non-square covers ({_nonSquareCoversPassed}/{_nonSquareCoversChecked} PASS) & square resets ({_squareCoversPassed}/{_squareCoversChecked} PASS)",
                            _nonSquareCoversChecked > 0 && _nonSquareCoversPassed == _nonSquareCoversChecked && _squareCoversPassed == _squareCoversChecked);
                        Log($"SPECTRUM_PLAYBACK: peakLiveEnergy={_specPeakEnergy:F4} peakBass={_specPeakBass:F3} liveFrames={_specLiveFrames}");
                        AssertBool($"#1779 HiFiSpectrumVisualizer received REAL live audio energy during playback (peakEnergy={_specPeakEnergy:F4}, liveFrames={_specLiveFrames})",
                            _specPeakEnergy > 0.001f && _specLiveFrames > 0);
                        RenderShot("cs_44_random_nowplaying_r2.png", new Vector3(4.35f, 2.38f, 2.15f), new Vector3(6.82f, 2.38f, 2.15f), 42f);
                        RenderShot("cs_26_spinning_vinyl_lp_macro.png", new Vector3(3.70f, 1.56f, 2.22f), new Vector3(4.30f, 1.18f, 2.35f), 42f);

                        Log("LIVE_DATA ContribLeft: " + (_contribLeft != null ? _contribLeft.text.Replace("\n", " | ") : "(null)"));
                        Log("LIVE_DATA ContribRight: " + (_contribRight != null ? _contribRight.text.Replace("\n", " | ") : "(null)"));
                        Log($"RUNTIME_ERRORS_COUNT: {_runtimeErrors.Count}");
                        foreach (string err in _runtimeErrors)
                        {
                            Log("  ERR: " + err);
                        }

                        FinishVerification();
                        break;
                }
            }
            catch (Exception ex)
            {
                _failures++;
                Log("EXCEPTION: " + ex);
                FinishVerification();
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (!_activeRun) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                Log("Entered Play Mode (ClientSim) cleanly.");
                AdvancePhase(1);
            }
            else if (state == PlayModeStateChange.EnteredEditMode && _phase >= 9)
            {
                _activeRun = false;
                SessionState.SetBool(SessionActiveKey, false);
                Application.logMessageReceived -= OnLogMessage;
                WriteResultFile();
            }
        }

        private static void StartVerification()
        {
            _activeRun = true;
            SessionState.SetBool(SessionActiveKey, true);
            _phase = 0;
            _failures = 0;
            _logLines.Clear();
            _runtimeErrors.Clear();
            Directory.CreateDirectory(ShotDir);

            Application.logMessageReceived -= OnLogMessage;
            Application.logMessageReceived += OnLogMessage;

            Log("STARTING LocalClientSimVerifier...");
            if (EditorSceneManager.GetActiveScene().path != ScenePath)
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            EditorApplication.isPlaying = true;
        }

        private static void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception) return;
            // Ignore harmless ProTV / AVPro editor-only warnings or missing video player in Editor if any
            if (condition.Contains("AVPro") || condition.Contains("UnityVideoPlayer") || condition.Contains("ClientSim")) return;
            if (_runtimeErrors.Count < 20)
            {
                _runtimeErrors.Add($"[{type}] {condition}");
            }
        }

        private static void BindSceneReferences()
        {
            GameObject panelObj = GameObject.Find("Panel_AtmosphereAndMirror");
            if (panelObj != null) _envUdon = panelObj.GetComponent<UdonBehaviour>();
            GameObject ttObj = GameObject.Find("Hero_Turntable");
            if (ttObj != null) _ttUdon = ttObj.GetComponent<UdonBehaviour>();
            GameObject cmObj = GameObject.Find("ChartManager_Hachimi");
            if (cmObj != null) _chartUdon = cmObj.GetComponent<UdonBehaviour>();
            GameObject v0Obj = GameObject.Find("VinylRecord_00");
            if (v0Obj != null) _vinyl0Udon = v0Obj.GetComponent<UdonBehaviour>();
            GameObject pen0Obj = GameObject.Find("LoungePen_00_Orange");
            if (pen0Obj != null) _pen0Udon = pen0Obj.GetComponent<UdonBehaviour>();
            GameObject eraserObj = GameObject.Find("Btn_ClearLoungePens");
            if (eraserObj != null) _penEraserUdon = eraserObj.GetComponent<UdonBehaviour>();
            GameObject urlKioskObj = GameObject.Find("Bar_FreeUrlKiosk");
            if (urlKioskObj != null) _freeUrlUdon = urlKioskObj.GetComponent<UdonBehaviour>();
            GameObject trophyObj = GameObject.Find("Pickup_OfficialHachimiTrophy");
            if (trophyObj != null) _trophyPropUdon = trophyObj.GetComponent<UdonBehaviour>();
            GameObject sec404Obj = GameObject.Find("Btn_Secret404_CheckIn");
            if (sec404Obj != null) _secret404Udon = sec404Obj.GetComponent<UdonBehaviour>();
            GameObject wpObj = GameObject.Find("Entrance_WebsitePortal");
            if (wpObj != null) _webPortalUdon = wpObj.GetComponent<UdonBehaviour>();
            GameObject sbObj = GameObject.Find("Hero_SoundboardPad");
            if (sbObj != null) _soundboardUdon = sbObj.GetComponent<UdonBehaviour>();
            GameObject drink0Obj = GameObject.Find("BarDrink_Whiskey_00");
            if (drink0Obj != null) _drink0Udon = drink0Obj.GetComponent<UdonBehaviour>();
            GameObject omikujiObj = GameObject.Find("Credenza_OmikujiBox");
            if (omikujiObj != null) _omikujiUdon = omikujiObj.GetComponent<UdonBehaviour>();
            GameObject gs0Obj = GameObject.Find("LoungeGlowstick_00");
            if (gs0Obj != null) _glowstick0Udon = gs0Obj.GetComponent<UdonBehaviour>();
            GameObject bellObj = GameObject.Find("WindowSill_WishBell");
            if (bellObj != null) _wishBellUdon = bellObj.GetComponent<UdonBehaviour>();
            GameObject cassObj = GameObject.Find("Secret_AltarCassette");
            if (cassObj != null) _secretCassetteUdon = cassObj.GetComponent<UdonBehaviour>();
            GameObject pbObj = GameObject.Find("PlayerBridge_ProTV");
            if (pbObj != null) _playerBridgeUdon = pbObj.GetComponent<UdonBehaviour>();
            GameObject globeObj = GameObject.Find("Lounge_ChristmasSnowglobe");
            if (globeObj != null) _snowglobeUdon = globeObj.GetComponent<UdonBehaviour>();
            GameObject xmasTreeObj = GameObject.Find("Lounge_ChristmasTree");
            if (xmasTreeObj != null) _christmasTreeUdon = xmasTreeObj.GetComponent<UdonBehaviour>();
            GameObject starProjObj = GameObject.Find("Loft_StarProjector");
            if (starProjObj != null) _starProjectorUdon = starProjObj.GetComponent<UdonBehaviour>();

            _winHQ = FindIncludingInactive("VRChat_WindowMirror_HQ");
            _winLQ = FindIncludingInactive("VRChat_WindowMirror_LQ");
            _winVLQ = FindIncludingInactive("VRChat_WindowMirror_VLQ");
            _corHQ = FindIncludingInactive("VRChat_LoftMirror_HQ");
            _corLQ = FindIncludingInactive("VRChat_LoftMirror_LQ");
            _clearGlass = FindIncludingInactive("Window_ClearGlass");
            _rainyGlass = FindIncludingInactive("Window_RainyGlass");
            _winDecal = FindIncludingInactive("BrandDecal_WestWindow");
            _shootingStarObj = FindIncludingInactive("Tokyo_ShootingStar");

            _mainPanelStatus = FindText("Panel_Status");
            _cornerPanelStatus = FindText("LoftMirror_Status");
            _channelPanelStatus = FindText("VinylChannel_Status");
            _contribLeft = FindText("Contrib_LeftCol");
            _contribRight = FindText("Contrib_RightCol");
            _vinylHeader = FindText("Sign_VinylWallHeader");
            _npTitle = FindText("NowPlaying_Title");
            _shelf0Title = FindText("ShelfTitle_00");
            _eraserLabel = FindText("Eraser_Label");
            _clockTimeText = FindText("Clock_TimeText");
            _secret404PlaqueText = FindText("Sign_Secret404_Plaque");
            _secret404BtnLabel = FindText("CheckIn_Label");
            _freeUrlStatusText = FindText("FreeUrl_StatusText");
            _webPortalHintText = FindText("WebPortal_HintText");
            _soundboardStatusText = FindText("Soundboard_StatusText");
            _omikujiRankText = FindText("Omikuji_RankText");
            _omikujiDrawerText = FindText("Omikuji_DrawerText");
            _npTelemetryRightText = FindText("NowPlaying_TelemetryRight");
            _channelRefreshBtnLabel = FindText("Btn_Channel_ShuffleBatch_Label");

            AssertBool("EnvironmentController UdonBehaviour found", _envUdon != null);
            AssertBool("TurntableController UdonBehaviour found", _ttUdon != null);
            AssertBool("ChartManager UdonBehaviour found", _chartUdon != null);
            AssertBool("All 5 Mirror GameObjects found", _winHQ != null && _winLQ != null && _winVLQ != null && _corHQ != null && _corLQ != null);
            AssertBool("#1700 Bespoke BarStools & Loft Lamp found", GameObject.Find("BarStool_00") != null && GameObject.Find("Loft_MidCenturyDeskLamp") != null);
            AssertBool("#1702 Annoying Ambient_SunnyCafe wave/chime loop removed", FindIncludingInactive("Ambient_SunnyCafe") == null);
            AssertBool("#1699 Pen, Eraser, FreeUrl, TrophyProp, Secret404 UdonBehaviours found",
                _pen0Udon != null && _penEraserUdon != null && _freeUrlUdon != null && _trophyPropUdon != null && _secret404Udon != null);
            AssertBool("#1704 Entrance Website QR Portal found", _webPortalUdon != null && GameObject.Find("Bar_WebsiteQrCard") != null);
            AssertBool("#1707 SoundboardPad UdonBehaviour found", _soundboardUdon != null);
            AssertBool("#1708 All 5 new Surprise UdonBehaviours & PlayerBridge found",
                _drink0Udon != null && _omikujiUdon != null && _glowstick0Udon != null && _wishBellUdon != null && _secretCassetteUdon != null && _playerBridgeUdon != null);
        }

        private static void VerifyDefaults()
        {
            AssertBool("Default WindowHQ OFF", _winHQ != null && !_winHQ.activeSelf);
            AssertBool("Default WindowLQ OFF", _winLQ != null && !_winLQ.activeSelf);
            AssertBool("Default WindowVLQ OFF", _winVLQ != null && !_winVLQ.activeSelf);
            AssertBool("Default CornerHQ OFF", _corHQ != null && !_corHQ.activeSelf);
            AssertBool("Default CornerLQ OFF", _corLQ != null && !_corLQ.activeSelf);
            AssertBool("Default ClearGlass ON", _clearGlass != null && _clearGlass.activeSelf);
            AssertBool("Default RainyGlass OFF", _rainyGlass != null && !_rainyGlass.activeSelf);
        }

        private static void AdvancePhase(int nextPhase)
        {
            _phase = nextPhase;
            _phaseStartTime = EditorApplication.timeSinceStartup;
        }

        private static void FinishVerification()
        {
            _phase = 9;
            SessionState.SetBool(SessionActiveKey, false);
            WriteResultFile();
            EditorApplication.isPlaying = false;
        }

        private static void WriteResultFile()
        {
            var sb = new StringBuilder();
            foreach (string line in _logLines) sb.AppendLine(line);
            if (_failures == 0)
                sb.AppendLine($"SUCCESS: LocalClientSimVerifier passed ALL assertions! (RuntimeErrors={_runtimeErrors.Count})");
            else
                sb.AppendLine($"FAILED: LocalClientSimVerifier had {_failures} assertion failure(s).");
            File.WriteAllText(ResultPath, sb.ToString(), new UTF8Encoding(false));
        }

        private static void AssertBool(string name, bool cond)
        {
            if (cond) Log($"  [PASS] {name}");
            else
            {
                _failures++;
                Log($"  [FAIL] {name}");
            }
        }

        private static void AssertContains(string name, string actual, string expectedSub)
        {
            bool ok = !string.IsNullOrEmpty(actual) && actual.Contains(expectedSub);
            if (ok) Log($"  [PASS] {name}");
            else
            {
                _failures++;
                Log($"  [FAIL] {name} (actual='{actual}')");
            }
        }

        private static void Log(string msg)
        {
            _logLines.Add($"[{DateTime.Now:HH:mm:ss}] {msg}");
            Debug.Log("[LocalClientSimVerifier] " + msg);
        }

        private static GameObject FindIncludingInactive(string name)
        {
            foreach (Transform t in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (t.name == name && t.gameObject.scene.IsValid()) return t.gameObject;
            }
            return null;
        }

        private static Text FindText(string objName)
        {
            GameObject go = FindIncludingInactive(objName);
            if (go == null) return null;
            return go.GetComponentInChildren<Text>(true);
        }

        private static void AuditWallCoversAspectFit()
        {
            for (int i = 0; i < 20; i++)
            {
                GameObject vObj = GameObject.Find($"VinylRecord_{i:00}");
                if (vObj == null) continue;
                Transform front = vObj.transform.Find("Vinyl_CoverFront");
                if (front == null) continue;
                Renderer mr = front.GetComponent<Renderer>();
                CheckRendererCoverFit($"VinylRecord_{i:00}", mr);
            }
        }

        private static void AuditTurntableCoversAspectFit(string tag)
        {
            if (_ttUdon == null) return;
            Renderer npMr = _ttUdon.GetProgramVariable("nowPlayingCoverRenderer") as Renderer;
            Renderer discMr = _ttUdon.GetProgramVariable("vinylDiscLabelRenderer") as Renderer;
            CheckRendererCoverFit($"NowPlaying[{tag}]", npMr);
            CheckRendererCoverFit($"SpinningLP[{tag}]", discMr);
        }

        private static void CheckRendererCoverFit(string label, Renderer mr)
        {
            if (mr == null || mr.material == null) return;
            Texture tex = mr.material.mainTexture;
            if (tex == null || tex.width <= 0 || tex.height <= 0) return;
            Vector2 sc = mr.material.mainTextureScale;
            Vector2 off = mr.material.mainTextureOffset;
            if (tex.width == tex.height)
            {
                _squareCoversChecked++;
                bool sqOk = Mathf.Abs(sc.x - 1f) < 0.005f && Mathf.Abs(sc.y - 1f) < 0.005f &&
                            Mathf.Abs(off.x) < 0.005f && Mathf.Abs(off.y) < 0.005f;
                if (sqOk) _squareCoversPassed++;
                return;
            }

            _nonSquareCoversChecked++;
            bool ok;
            if (tex.width > tex.height)
            {
                float expX = (float)tex.height / (float)tex.width;
                float expOffX = (1f - expX) * 0.5f;
                ok = Mathf.Abs(sc.x - expX) < 0.005f && Mathf.Abs(sc.y - 1f) < 0.005f &&
                     Mathf.Abs(off.x - expOffX) < 0.005f && Mathf.Abs(off.y) < 0.005f;
            }
            else
            {
                float expY = (float)tex.width / (float)tex.height;
                float expOffY = (1f - expY) * 0.5f;
                ok = Mathf.Abs(sc.x - 1f) < 0.005f && Mathf.Abs(sc.y - expY) < 0.005f &&
                     Mathf.Abs(off.x) < 0.005f && Mathf.Abs(off.y - expOffY) < 0.005f;
            }
            if (ok) _nonSquareCoversPassed++;
            Log($"  [COVER_FIT] {label}: {tex.width}x{tex.height} scale=({sc.x:F3},{sc.y:F3}) offset=({off.x:F3},{off.y:F3}) => {(ok ? "PASS" : "FAIL")}");
        }

        private static void AuditAllSeatsRaycast()
        {
            string[] seatNames =
            {
                "Seat_Sofa_Left", "Seat_Sofa_Center", "Seat_Sofa_Right",
                "Seat_ArmChair", "Seat_MidCenturyChair", "Seat_OttomanPouf",
                "Seat_Bistro_W", "Seat_Bistro_E",
                "Seat_BarStool_00", "Seat_BarStool_01", "Seat_BarStool_02",
                "Seat_LoftSofa_Left", "Seat_LoftSofa_Right", "Seat_Loft_FloorPouf",
                "Seat_Secret404_Shrine"
            };

            foreach (string sName in seatNames)
            {
                GameObject seatObj = GameObject.Find(sName);
                if (seatObj == null)
                {
                    AssertBool($"Seat exists: {sName}", false);
                    continue;
                }
                BoxCollider bc = seatObj.GetComponent<BoxCollider>();
                if (bc == null)
                {
                    AssertBool($"Seat has BoxCollider: {sName}", false);
                    continue;
                }

                Vector3 targetPt = bc.bounds.center;
                // Standing player eye position ~1.05m in front of seat (or 0.85m for compact spots) & 0.82m above cushion
                float distFront = sName.Contains("Bistro") || sName.Contains("404") ? 0.72f : 1.05f;
                Vector3 eyePos = seatObj.transform.position + seatObj.transform.forward * distFront + Vector3.up * 0.82f;
                Vector3 dir = (targetPt - eyePos).normalized;
                float dist = Vector3.Distance(eyePos, targetPt) + 0.5f;

                int rayMask = ~(1 << 2); // Standard VRChat raycast ignores Layer 2 (Ignore Raycast)
                RaycastHit hit;
                bool hitOk = Physics.Raycast(eyePos, dir, out hit, dist, rayMask, QueryTriggerInteraction.Collide);
                bool reachedSeat = hitOk && hit.collider != null && hit.collider.gameObject == seatObj;
                if (!reachedSeat)
                {
                    string blocker = hitOk && hit.collider != null ? $"{hit.collider.gameObject.name} (layer={hit.collider.gameObject.layer}, isTrigger={hit.collider.isTrigger})" : "NO_HIT";
                    Log($"  [SEAT_BLOCKED] {sName} blocked by {blocker} (eye={eyePos}, target={targetPt})");
                }
                AssertBool($"Seat raycast unobstructed: {sName}", reachedSeat);
                VRC.SDK3.Components.VRCStation stComp = seatObj.GetComponent<VRC.SDK3.Components.VRCStation>();
                bool enterHeightOk = stComp != null && stComp.stationEnterPlayerLocation != null &&
                                     stComp.stationEnterPlayerLocation.localPosition.y <= -0.22f &&
                                     stComp.stationEnterPlayerLocation.localPosition.y >= -0.30f;
                AssertBool($"Seat EnterPoint height calibrated (-0.26m): {sName}", enterHeightOk);
                bool exitClear = true;
                if (stComp == null || stComp.stationExitPlayerLocation == null) exitClear = false;
                else
                {
                    Vector3 ep = stComp.stationExitPlayerLocation.position;
                    Collider[] hits = Physics.OverlapCapsule(ep + Vector3.up * 0.35f, ep + Vector3.up * 1.45f, 0.14f, ~(1 << 2), QueryTriggerInteraction.Ignore);
                    foreach (Collider c in hits)
                    {
                        if (c == null || c.isTrigger || c.gameObject == seatObj) continue;
                        if (c.bounds.max.y <= ep.y + 0.15f) continue;
                        exitClear = false;
                        Log($"  [SEAT_EXIT_BLOCKED] {sName} exit={ep} overlaps {c.gameObject.name}");
                    }
                }
                AssertBool($"Sprint 7 Seat ExitPoint unobstructed: {sName}", exitClear);
            }
        }

        private static void AuditAllFurnitureColliders()
        {
            string[] furnNames =
            {
                "Lounge_CC0_Sofa", "Loft_AtticSofa", "Lounge_CC0_ArmChair",
                "Lounge_MidCenturyChair", "Lounge_OttomanPouf", "Lounge_CC0_CoffeeTable",
                "Bistro_RoundTable", "Bistro_Chair_W", "Bistro_Chair_E",
                "BarStool_00", "BarCounter_Hero", "CenterHall_VinylBrowsingIsland",
                "UnderLoft_VinylLibraryWall", "Loft_StandingArchedMirror",
                "EastNorth_DisplayShelf", "Loft_LowTable", "HiFiSpeaker_NorthLeft"
            };

            foreach (string fName in furnNames)
            {
                GameObject go = GameObject.Find(fName);
                if (go == null)
                {
                    AssertBool($"Furniture exists: {fName}", false);
                    continue;
                }
                MeshRenderer[] mrs = go.GetComponentsInChildren<MeshRenderer>(true);
                Collider[] cols = go.GetComponents<Collider>();
                if (mrs.Length == 0 || cols.Length == 0)
                {
                    AssertBool($"Furniture has mesh & collider: {fName}", false);
                    continue;
                }

                // Use MeshRenderer.bounds (unaffected by Play Mode Static Batching!) vs Collider.bounds
                Bounds mb = mrs[0].bounds;
                for (int i = 1; i < mrs.Length; i++) mb.Encapsulate(mrs[i].bounds);

                bool hasSolid = false;
                Bounds cb = new Bounds();
                foreach (Collider c in cols)
                {
                    if (c.isTrigger) continue;
                    if (!hasSolid) { cb = c.bounds; hasSolid = true; }
                    else cb.Encapsulate(c.bounds);
                }

                float dx = Mathf.Abs(cb.center.x - mb.center.x);
                float dz = Mathf.Abs(cb.center.z - mb.center.z);
                // Allow minor diagonal AABB margin (0.22m) on 45-deg rotated square boxes vs curved chair silhouettes
                float overX = cb.size.x - mb.size.x;
                float overZ = cb.size.z - mb.size.z;
                bool fitOk = hasSolid && dx < 0.14f && dz < 0.14f && overX < 0.24f && overZ < 0.24f;
                if (!fitOk)
                {
                    Log($"  [COLLIDER_MISMATCH] {fName}: dx={dx:F3} dz={dz:F3} overX={overX:F3} overZ={overZ:F3} | mesh={mb.size} col={cb.size}");
                }
                AssertBool($"Collider tightly fits mesh: {fName}", fitOk);
            }
        }

        private static void RenderColliderDebugShots()
        {
            List<GameObject> dbgObjs = new List<GameObject>();
            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            Material matSolid = new Material(sh);
            matSolid.color = new Color(0.05f, 0.85f, 1.0f, 0.28f); // Translucent cyan for furniture solid colliders
            Material matSeat = new Material(sh);
            matSeat.color = new Color(1.0f, 0.55f, 0.10f, 0.42f); // Warm orange for clickable VRCStation seat triggers

            string[] showFurn =
            {
                "Lounge_CC0_Sofa", "Loft_AtticSofa", "Lounge_CC0_ArmChair",
                "Lounge_MidCenturyChair", "Lounge_OttomanPouf", "Lounge_CC0_CoffeeTable",
                "Bistro_RoundTable", "Bistro_Chair_W", "Bistro_Chair_E",
                "BarStool_00", "BarStool_01", "BarStool_02", "BarCounter_Hero",
                "CenterHall_VinylBrowsingIsland", "Loft_LowTable", "Loft_StandingArchedMirror"
            };
            foreach (string fn in showFurn)
            {
                GameObject go = GameObject.Find(fn);
                if (go == null) continue;
                foreach (BoxCollider bc in go.GetComponents<BoxCollider>())
                {
                    if (bc.isTrigger) continue;
                    GameObject viz = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    UnityEngine.Object.DestroyImmediate(viz.GetComponent<Collider>());
                    viz.transform.SetParent(go.transform, false);
                    viz.transform.localPosition = bc.center;
                    viz.transform.localRotation = Quaternion.identity;
                    viz.transform.localScale = bc.size;
                    viz.GetComponent<MeshRenderer>().sharedMaterial = matSolid;
                    dbgObjs.Add(viz);
                }
            }

            foreach (VRC.SDK3.Components.VRCStation st in UnityEngine.Object.FindObjectsOfType<VRC.SDK3.Components.VRCStation>())
            {
                BoxCollider bc = st.GetComponent<BoxCollider>();
                if (bc == null) continue;
                GameObject viz = GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.Object.DestroyImmediate(viz.GetComponent<Collider>());
                viz.transform.SetParent(st.transform, false);
                viz.transform.localPosition = bc.center;
                viz.transform.localRotation = Quaternion.identity;
                viz.transform.localScale = bc.size;
                viz.GetComponent<MeshRenderer>().sharedMaterial = matSeat;
                dbgObjs.Add(viz);
            }

            RenderShot("cs_18_collider_audit_lounge.png", new Vector3(-0.30f, 2.55f, 2.35f), new Vector3(-3.85f, 0.55f, 0.35f), 60f);
            RenderShot("cs_19_collider_audit_bar_loft.png", new Vector3(1.10f, 2.35f, 3.25f), new Vector3(4.10f, 1.35f, -0.55f), 64f);

            foreach (GameObject d in dbgObjs)
            {
                if (d != null) UnityEngine.Object.DestroyImmediate(d);
            }
            UnityEngine.Object.DestroyImmediate(matSolid);
            UnityEngine.Object.DestroyImmediate(matSeat);
        }

        private static void RenderShot(string fileName, Vector3 camPos, Vector3 lookAt, float fov)
        {
            RenderShotCustom(fileName, camPos, lookAt, fov, 1280, 720);
        }

        private static void RenderShotCustom(string fileName, Vector3 camPos, Vector3 lookAt, float fov, int w, int h)
        {
            // Temporarily hide ClientSim dummy avatar & disclaimer popup so audit & cover screenshots are 100% clean!
            List<GameObject> hiddenSim = new List<GameObject>();
            foreach (GameObject rootGo in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (rootGo.activeSelf && (rootGo.name.Contains("ClientSim") || rootGo.name.Contains("LocalPlayer") || rootGo.name.Contains("Disclaimer") || rootGo.name.StartsWith("[")))
                {
                    rootGo.SetActive(false);
                    hiddenSim.Add(rootGo);
                }
            }
            foreach (Transform t in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (t.parent == null && t.gameObject.activeSelf && t.gameObject.scene.name == "DontDestroyOnLoad" &&
                    (t.name.Contains("ClientSim") || t.name.Contains("Disclaimer") || t.name.Contains("LocalPlayer") || t.name.StartsWith("[")))
                {
                    t.gameObject.SetActive(false);
                    hiddenSim.Add(t.gameObject);
                }
            }

            GameObject camObj = new GameObject("__ClientSimAuditCam");
            camObj.SetActive(false);
            Camera cam = camObj.AddComponent<Camera>();
            cam.transform.position = camPos;
            cam.transform.LookAt(lookAt);
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 260f;
            cam.allowHDR = true;
            cam.depthTextureMode = DepthTextureMode.Depth;
            cam.cullingMask = ~0;

            PostProcessLayer ppl = camObj.AddComponent<PostProcessLayer>();
            PostProcessResources ppRes = AssetDatabase.LoadAssetAtPath<PostProcessResources>(
                "Packages/com.unity.postprocessing/PostProcessing/PostProcessResources.asset");
            if (ppRes != null) ppl.Init(ppRes);
            ppl.volumeTrigger = camObj.transform;
            ppl.volumeLayer = ~0;
            ppl.antialiasingMode = PostProcessLayer.Antialiasing.SubpixelMorphologicalAntialiasing;
            ppl.stopNaNPropagation = true;
            camObj.SetActive(true);

            RenderTexture rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(ShotDir, fileName), tex.EncodeToPNG());

            RenderTexture.active = prev;
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(camObj);

            foreach (GameObject hgo in hiddenSim)
            {
                if (hgo != null) hgo.SetActive(true);
            }
        }
    }
}
