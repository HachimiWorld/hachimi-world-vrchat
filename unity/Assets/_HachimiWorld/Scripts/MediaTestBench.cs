using ArchiTech.ProTV;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components.Video;
using VRC.SDK3.Data;
using VRC.SDK3.Image;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Production /vrc/* Media Verification Rig for Hachimi Vinyl Lounge (#1641).
    /// Tests live /vrc/channel/list, /vrc/contributors, direct R2 JPEG cover,
    /// /vrc/channel/audio (302 -> R2 MP3), and /vrc/random/next + /vrc/random/audio on ProTV 3.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MediaTestBench : TVPlugin
    {
        [Header("Production /vrc/* Serialized VRCUrls")]
        [SerializeField] private VRCUrl channelListUrl;
        [SerializeField] private VRCUrl contributorsUrl;
        [SerializeField] private VRCUrl coverJpgUrl;
        [SerializeField] private VRCUrl channelAudioUrl;
        [SerializeField] private VRCUrl randomNextUrl;
        [SerializeField] private VRCUrl randomAudioUrl;

        [Header("Display Targets")]
        [SerializeField] private Renderer coverPreviewRenderer;
        [SerializeField] private Text summaryText;
        [SerializeField] private Text detailLogText;

        [Header("Automation")]
        [SerializeField] private bool autoRunOnReady = true;
        [SerializeField] private float stepHoldSeconds = 3.0f;
        [SerializeField] private float stepTimeoutSeconds = 26.0f;
        [SerializeField] private int videoPlayerCount = 3;

        private VRCImageDownloader _imageDownloader;

        private string _resList = "WAIT";
        private string _resContrib = "WAIT";
        private string _resCover = "WAIT";
        private string _resChannelAudio = "WAIT";
        private string _resRandomNext = "WAIT";
        private string _resRandomAudio = "WAIT";

        private float _listStartTime;
        private float _contribStartTime;
        private float _coverStartTime;
        private float _randomNextStartTime;
        private float _audioStartTime;

        // Active audio test ID: 0=none, 1=channel_audio, 2=random_audio
        private int _activeAudioTest = 0;
        private string _expectedAudioUrl = "";
        private bool _autoMatrixRunning = false;
        private bool _autoStartedOnce = false;
        private string _recentLogs = "";

        public override void Start()
        {
            if (init) return;
            base.Start();
            _imageDownloader = new VRCImageDownloader();
            AppendLog("MediaTestBench initialized. Waiting for ProTV _TvReady...");
            RefreshBoard();
        }

        public override void _TvReady()
        {
            AppendLog($"ProTV Ready: player={GetPlayerName()} (idx={tv.videoPlayer})");
            RefreshBoard();
            if (autoRunOnReady && !_autoStartedOnce)
            {
                _autoStartedOnce = true;
                SendCustomEventDelayedSeconds(nameof(RunAutoMatrix), 2.5f);
            }
        }

        public void RunAutoMatrix()
        {
            if (_autoMatrixRunning) return;
            _autoMatrixRunning = true;
            AppendLog("=== START /vrc/* PRODUCTION MATRIX ===");
            TestChannelList();
            SendCustomEventDelayedSeconds(nameof(TestContributors), 5.5f);
            SendCustomEventDelayedSeconds(nameof(TestCoverJpg), 1.8f);
            SendCustomEventDelayedSeconds(nameof(TestChannelAudio), 3.2f);
        }

        public void TestChannelList()
        {
            if (channelListUrl == null || string.IsNullOrEmpty(channelListUrl.Get())) return;
            _resList = "LOADING...";
            _listStartTime = Time.realtimeSinceStartup;
            RefreshBoard();
            VRCStringDownloader.LoadUrl(channelListUrl, (IUdonEventReceiver)this);
        }

        public void TestContributors()
        {
            if (contributorsUrl == null || string.IsNullOrEmpty(contributorsUrl.Get())) return;
            _resContrib = "LOADING...";
            _contribStartTime = Time.realtimeSinceStartup;
            RefreshBoard();
            VRCStringDownloader.LoadUrl(contributorsUrl, (IUdonEventReceiver)this);
        }

        public void TestCoverJpg()
        {
            if (coverJpgUrl == null || string.IsNullOrEmpty(coverJpgUrl.Get())) return;
            if (_imageDownloader == null) _imageDownloader = new VRCImageDownloader();
            _resCover = "LOADING...";
            _coverStartTime = Time.realtimeSinceStartup;
            RefreshBoard();

            TextureInfo ti = new TextureInfo();
            ti.GenerateMipMaps = true;
            _imageDownloader.DownloadImage(coverJpgUrl, null, (IUdonEventReceiver)this, ti);
        }

        public void TestChannelAudio()
        {
            StartAudioTest(1, channelAudioUrl, "[#1641] Channel Audio (302 -> R2 MP3)");
        }

        public void TestRandomNext()
        {
            if (randomNextUrl == null || string.IsNullOrEmpty(randomNextUrl.Get())) return;
            _resRandomNext = "LOADING...";
            _randomNextStartTime = Time.realtimeSinceStartup;
            RefreshBoard();
            VRCStringDownloader.LoadUrl(randomNextUrl, (IUdonEventReceiver)this);
        }

        public void TestRandomAudio()
        {
            StartAudioTest(2, randomAudioUrl, "[#1641] Random Audio (302 -> R2 MP3)");
        }

        public void CycleVideoPlayer()
        {
            if (!hasTV || videoPlayerCount <= 1) return;
            int next = (tv.videoPlayer + 1) % videoPlayerCount;
            tv.ChangeVideoPlayer(next);
            AppendLog($"Switched ProTV player -> idx={next} ({GetPlayerName()})");
            RefreshBoard();
        }

        private void StartAudioTest(int testId, VRCUrl targetUrl, string label)
        {
            if (!hasTV || targetUrl == null || string.IsNullOrEmpty(targetUrl.Get()))
            {
                AppendLog($"Skip testId={testId}: TV or URL missing");
                return;
            }

            _activeAudioTest = testId;
            _expectedAudioUrl = targetUrl.Get();
            _audioStartTime = Time.realtimeSinceStartup;
            SetAudioResult(testId, $"LOADING [{GetPlayerName()}]...");
            AppendLog($"Start {label} -> {_expectedAudioUrl}");
            RefreshBoard();

            tv._Stop();
            tv.ChangeMedia(targetUrl, VRCUrl.Empty, label);
            SendCustomEventDelayedSeconds(nameof(CheckAudioTimeout), stepTimeoutSeconds);
        }

        public void CheckAudioTimeout()
        {
            if (_activeAudioTest == 0) return;
            float elapsed = Time.realtimeSinceStartup - _audioStartTime;
            if (elapsed < stepTimeoutSeconds - 0.5f) return;

            int timedOut = _activeAudioTest;
            _activeAudioTest = 0;
            string verdict = $"TIMEOUT ({elapsed:F1}s) [{GetPlayerName()}]";
            SetAudioResult(timedOut, verdict);
            AppendLog($"RESULT testId={timedOut}: {verdict}");
            RefreshBoard();
            AdvanceAutoMatrix(timedOut);
        }

        public override void OnStringLoadSuccess(IVRCStringDownload result)
        {
            string u = result.Url != null ? result.Url.Get() : "";
            string body = result.Result;

            if (channelListUrl != null && u == channelListUrl.Get())
            {
                int ms = Mathf.RoundToInt((Time.realtimeSinceStartup - _listStartTime) * 1000f);
                int itemCount = 0;
                string slot0 = "";
                if (VRCJson.TryDeserializeFromJson(body, out DataToken tok) && tok.TokenType == TokenType.DataDictionary)
                {
                    if (tok.DataDictionary.TryGetValue("items", TokenType.DataList, out DataToken listTok))
                    {
                        itemCount = listTok.DataList.Count;
                        if (itemCount > 0 && listTok.DataList[0].TokenType == TokenType.DataDictionary)
                        {
                            if (listTok.DataList[0].DataDictionary.TryGetValue("title", TokenType.String, out DataToken tTok))
                            {
                                slot0 = tTok.String;
                            }
                        }
                    }
                }
                _resList = $"PASS ({itemCount} items, {ms}ms) #{slot0}";
                AppendLog($"RESULT channel/list: {_resList}");
                RefreshBoard();
            }
            else if (contributorsUrl != null && u == contributorsUrl.Get())
            {
                int ms = Mathf.RoundToInt((Time.realtimeSinceStartup - _contribStartTime) * 1000f);
                _resContrib = $"PASS ({body.Length}B, {ms}ms)";
                AppendLog($"RESULT contributors: {_resContrib}");
                RefreshBoard();
            }
            else if (randomNextUrl != null && u == randomNextUrl.Get())
            {
                int ms = Mathf.RoundToInt((Time.realtimeSinceStartup - _randomNextStartTime) * 1000f);
                _resRandomNext = $"PASS ({body.Length}B, {ms}ms)";
                AppendLog($"RESULT random/next: {_resRandomNext}");
                RefreshBoard();
                if (_autoMatrixRunning)
                {
                    SendCustomEventDelayedSeconds(nameof(TestRandomAudio), 1.0f);
                }
            }
        }

        public override void OnStringLoadError(IVRCStringDownload result)
        {
            string u = result.Url != null ? result.Url.Get() : "";
            if (channelListUrl != null && u == channelListUrl.Get())
            {
                _resList = $"FAIL ({result.ErrorCode}: {result.Error})";
                AppendLog($"RESULT channel/list: {_resList}");
                RefreshBoard();
            }
            else if (contributorsUrl != null && u == contributorsUrl.Get())
            {
                _resContrib = $"FAIL ({result.ErrorCode}: {result.Error})";
                AppendLog($"RESULT contributors: {_resContrib}");
                RefreshBoard();
            }
            else if (randomNextUrl != null && u == randomNextUrl.Get())
            {
                _resRandomNext = $"FAIL ({result.ErrorCode}: {result.Error})";
                AppendLog($"RESULT random/next: {_resRandomNext}");
                RefreshBoard();
            }
        }

        public override void OnImageLoadSuccess(IVRCImageDownload result)
        {
            int ms = Mathf.RoundToInt((Time.realtimeSinceStartup - _coverStartTime) * 1000f);
            Texture2D tex = result.Result;
            if (tex != null)
            {
                if (coverPreviewRenderer != null)
                {
                    coverPreviewRenderer.material.mainTexture = tex;
                }
                _resCover = $"PASS ({tex.width}x{tex.height}, {ms}ms)";
            }
            else
            {
                _resCover = $"FAIL (null texture, {ms}ms)";
            }
            AppendLog($"RESULT direct R2 cover: {_resCover}");
            RefreshBoard();
        }

        public override void OnImageLoadError(IVRCImageDownload result)
        {
            _resCover = $"FAIL ({result.Error}: {result.ErrorMessage})";
            AppendLog($"RESULT direct R2 cover: {_resCover}");
            RefreshBoard();
        }

        public override void _TvMediaReady()
        {
            base._TvMediaReady();
            if (_activeAudioTest == 0) return;
            string readyUrl = (OUT_URL != null && !string.IsNullOrEmpty(OUT_URL.Get()))
                ? OUT_URL.Get()
                : (tv != null && tv.url != null ? tv.url.Get() : "");
            if (!string.IsNullOrEmpty(_expectedAudioUrl) && !string.IsNullOrEmpty(readyUrl) && readyUrl != _expectedAudioUrl)
            {
                AppendLog($"Ignore stale _TvMediaReady for {readyUrl} (expecting {_expectedAudioUrl})");
                return;
            }
            int id = _activeAudioTest;
            _activeAudioTest = 0;
            _expectedAudioUrl = "";
            int ms = Mathf.RoundToInt((Time.realtimeSinceStartup - _audioStartTime) * 1000f);
            string verdict = $"PASS ({ms}ms, dur={tv.videoDuration:F1}s) [{GetPlayerName()}]";
            SetAudioResult(id, verdict);
            AppendLog($"RESULT testId={id}: {verdict} | url={readyUrl}");
            RefreshBoard();
            AdvanceAutoMatrix(id);
        }

        public override void _TvVideoPlayerError()
        {
            if (_activeAudioTest == 0) return;
            int id = _activeAudioTest;
            _activeAudioTest = 0;
            _expectedAudioUrl = "";
            int ms = Mathf.RoundToInt((Time.realtimeSinceStartup - _audioStartTime) * 1000f);
            string verdict = $"FAIL ({OUT_ERROR}, {ms}ms) [{GetPlayerName()}]";
            SetAudioResult(id, verdict);
            AppendLog($"RESULT testId={id}: {verdict}");
            RefreshBoard();
            AdvanceAutoMatrix(id);
        }

        private void AdvanceAutoMatrix(int finishedTestId)
        {
            if (!_autoMatrixRunning) return;
            if (finishedTestId == 1)
            {
                SendCustomEventDelayedSeconds(nameof(TestRandomNext), stepHoldSeconds);
            }
            else if (finishedTestId == 2)
            {
                _autoMatrixRunning = false;
                LogFinalSummary();
            }
        }

        private void LogFinalSummary()
        {
            string summary =
                $"[Hachimi#1641] === BENCH FINAL SUMMARY (Player={GetPlayerName()}) ===\n" +
                $"[Hachimi#1641] channel/list  : {_resList}\n" +
                $"[Hachimi#1641] contributors  : {_resContrib}\n" +
                $"[Hachimi#1641] R2 cover (0)  : {_resCover}\n" +
                $"[Hachimi#1641] channel/audio : {_resChannelAudio}\n" +
                $"[Hachimi#1641] random/next   : {_resRandomNext}\n" +
                $"[Hachimi#1641] random/audio  : {_resRandomAudio}";
            UnityEngine.Debug.Log(summary);
            AppendLog("=== /vrc/* MATRIX COMPLETE ===");
            RefreshBoard();
        }

        private void SetAudioResult(int testId, string text)
        {
            if (testId == 1) _resChannelAudio = text;
            else if (testId == 2) _resRandomAudio = text;
        }

        private string GetPlayerName()
        {
            if (!hasTV) return "NoTV";
            VPManager mgr = tv.ActiveManager;
            return mgr != null ? mgr.gameObject.name : $"VP#{tv.videoPlayer}";
        }

        private void AppendLog(string line)
        {
            UnityEngine.Debug.Log($"[Hachimi#1641] {line}");
            string stamped = $"[{Time.realtimeSinceStartup:F1}s] {line}";
            if (string.IsNullOrEmpty(_recentLogs))
            {
                _recentLogs = stamped;
            }
            else
            {
                _recentLogs = stamped + "\n" + _recentLogs;
                if (_recentLogs.Length > 420)
                {
                    _recentLogs = _recentLogs.Substring(0, 420);
                }
            }
        }

        private void RefreshBoard()
        {
            if (summaryText != null)
            {
                summaryText.text =
                    $"#1641 生产协议媒体验证  [Player: {GetPlayerName()}]\n" +
                    $"1. channel/list  : {_resList}\n" +
                    $"2. contributors  : {_resContrib}\n" +
                    $"3. R2 cover (0)  : {_resCover}\n" +
                    $"4. channel/audio : {_resChannelAudio}\n" +
                    $"5. random/next   : {_resRandomNext}\n" +
                    $"6. random/audio  : {_resRandomAudio}";
            }
            if (detailLogText != null)
            {
                detailLogText.text = _recentLogs;
            }
        }

        private void OnDestroy()
        {
            if (_imageDownloader != null)
            {
                _imageDownloader.Dispose();
                _imageDownloader = null;
            }
        }
    }
}
