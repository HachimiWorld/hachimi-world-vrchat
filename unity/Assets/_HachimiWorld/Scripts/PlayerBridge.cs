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
    /// Bridges TurntableController & ChartManager with ProTV 3 (TVManager) and AudioLink using the
    /// official production /vrc/* protocol (#1641/#1676/#1660):
    /// - 3 channels x 80-slot A/B/C/D ring (240 flat audio + direct R2 cover VRCUrls)
    /// - 8 rotating global random slots (0..7: /vrc/random/next, /vrc/random/audio, direct R2 JPEG covers)
    /// - Client-side ReplayGain loudness equalization via the single `replay_gain` dB field.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class PlayerBridge : TVPlugin
    {
        private const int SlotsPerChannel = 80; // 4-buffer ring: a(0..19), b(20..39), c(40..59), d(60..79)

        [Header("Multi-Channel 4-Buffer Ring Flat URLs (3 channels x 80 slots = 240)")]
        [SerializeField] private VRCUrl[] channelAudioUrls;
        [SerializeField] private VRCUrl[] channelCoverUrls;

        [Header("Full-Catalog Random Radio Rotating Slots (0..7, #1660)")]
        [SerializeField] private VRCUrl[] randomNextUrls;
        [SerializeField] private VRCUrl[] randomAudioUrls;
        [SerializeField] private VRCUrl[] randomCoverUrls;

        [Header("Scene Links")]
        [SerializeField] private TurntableController turntableController;
        [SerializeField] private ChartManager chartManager;
        [SerializeField] private VinylRecordItem[] vinylCatalog;
        [SerializeField] private Text playbackStatusText;
        [SerializeField] private Text playbackTelemetryRightText;
        [SerializeField] private Image progressFillImage;

        [Header("Behavior")]
        [SerializeField] private bool autoAdvanceNextTrack = true;
        [SerializeField] private bool autoPlayFirstTrackOnMaster = true;
        [SerializeField] private float autoPlayDelaySeconds = 6.5f;
        [SerializeField] private int videoPlayerCount = 3;

        private float _uiTimer = 0f;
        private int _lastRequestedSlot = -1;
        private bool _autoPlayScheduled = false;
        private bool _hasUserTriggeredTrack = false;
        private int _playbackEpoch = 0;
        private float _nextSafeLoadTime = -10f;
        private bool _hasPendingMedia = false;
        private VRCUrl _pendingMediaUrl;
        private string _pendingMediaTitle = "";
        private string _pendingMediaStatus = "";
        private string _statusPrefix = "等待播放 · 放置黑胶唱片至唱机即可播放";

        private bool _randomRequestInFlight = false;
        private int _randomSlotCursor = -1;
        private int _pendingRandomSlot = -1;
        private int _randomRequestEpoch = 0;
        private int _inFlightRandomEpoch = 0;
        private VRCImageDownloader _nowPlayingCoverDownloader;
        private string _expectedCoverUrl = "";

        // Client-side ReplayGain loudness equalization (official single `replay_gain` dB field)
        private float _userVolume = -1f;
        private float _activeGainDb = 0f;
        private bool _suppressPreReadyAudio = false;
        private float _suppressAudioStartedAt = -999f;
        private float _lastAutoRecoverTime = -999f;
        private int _recoveryPlaybackEpoch = -1;
        private int _recoveryChannel = -1;
        private int _recoveryWallSlot = -1;
        private bool _recoveryWasRandom = false;

        public override void Start()
        {
            if (init) return;
            base.Start();
            UpdateStatusDisplay();
        }

        private void Update()
        {
            if (!hasTV) return;

            float now = Time.realtimeSinceStartup;
            if (_suppressPreReadyAudio && ((tv.IsPlaying && !tv.IsLoadingMedia) || (now - _suppressAudioStartedAt) > 18f))
            {
                _suppressPreReadyAudio = false;
                ApplyEffectiveVolume();
            }

            if (_hasPendingMedia)
            {
                if (now >= _nextSafeLoadTime && !tv.IsLoadingMedia)
                {
                    DispatchPendingMedia();
                }
                else if (now < _nextSafeLoadTime)
                {
                    int remain = Mathf.Max(1, Mathf.CeilToInt(_nextSafeLoadTime - now));
                    _statusPrefix = $"切歌冷却中（约 {remain} 秒后加载）……";
                }
            }

            _uiTimer += Time.deltaTime;
            if (_uiTimer < 0.25f) return;
            _uiTimer = 0f;
            UpdateStatusDisplay();
        }

        private void RequestMediaLoad(VRCUrl mainUrl, string title, string loadingStatus)
        {
            if (!hasTV || mainUrl == null || string.IsNullOrEmpty(mainUrl.Get())) return;

            _hasUserTriggeredTrack = true;
            _playbackEpoch++;
            _recoveryPlaybackEpoch = -1;

            _pendingMediaUrl = mainUrl;
            _pendingMediaTitle = title;
            _pendingMediaStatus = loadingStatus;
            _hasPendingMedia = true;

            // Abort any in-flight/stuck ProTV load immediately so ProTV never drops the new track
            // ("Cannot change to another media while loading") and the superseded track cannot sneak in.
            if (tv.IsLoadingMedia)
            {
                tv._Stop();
            }

            float now = Time.realtimeSinceStartup;
            if (now >= _nextSafeLoadTime && !tv.IsLoadingMedia)
            {
                DispatchPendingMedia();
            }
            else
            {
                int remain = Mathf.Max(1, Mathf.CeilToInt(_nextSafeLoadTime - now));
                _statusPrefix = now < _nextSafeLoadTime
                    ? $"切歌冷却中（约 {remain} 秒后加载）……"
                    : loadingStatus;
                UpdateStatusDisplay();
            }
        }

        private void DispatchPendingMedia()
        {
            if (!hasTV || !_hasPendingMedia) return;
            VRCUrl urlToLoad = _pendingMediaUrl;
            string titleToLoad = _pendingMediaTitle;
            string statusToShow = _pendingMediaStatus;
            _hasPendingMedia = false;

            if (urlToLoad == null || string.IsNullOrEmpty(urlToLoad.Get())) return;

            _nextSafeLoadTime = Time.realtimeSinceStartup + 6.1f;
            _statusPrefix = statusToShow;
            UpdateStatusDisplay();
            tv.ChangeMedia(urlToLoad, VRCUrl.Empty, titleToLoad);
        }

        /// <summary>
        /// Called by TurntableController when a remote player takes over and selects a new track,
        /// so any locally queued cooldown track never overwrites the newer room track.
        /// </summary>
        public void CancelPendingMediaFromRemote()
        {
            _hasUserTriggeredTrack = true;
            _hasPendingMedia = false;
            _randomRequestInFlight = false;
            _randomRequestEpoch++;
            _playbackEpoch++;
            _recoveryPlaybackEpoch = -1;
        }

        public void PlayChannelSlot(int channelIdx, int backendSlot, int wallSlot, string trackTitle, string artistName)
        {
            if (!hasTV)
            {
                UnityEngine.Debug.LogWarning("[Hachimi#1641] PlayerBridge has no TVManager assigned.");
                return;
            }
            if (backendSlot < 0 || backendSlot >= SlotsPerChannel)
            {
                UnityEngine.Debug.LogWarning($"[Hachimi#1641] Invalid channel backendSlot={backendSlot}");
                return;
            }

            int flatIdx = channelIdx * SlotsPerChannel + backendSlot;
            if (channelAudioUrls == null || flatIdx < 0 || flatIdx >= channelAudioUrls.Length)
            {
                UnityEngine.Debug.LogWarning($"[Hachimi#1641] channelAudioUrls missing flatIdx={flatIdx}");
                return;
            }

            VRCUrl mainUrl = channelAudioUrls[flatIdx];
            if (mainUrl == null || string.IsNullOrEmpty(mainUrl.Get()))
            {
                UnityEngine.Debug.LogWarning($"[Hachimi#1641] Empty channel audio URL for flatIdx={flatIdx}");
                return;
            }

            _randomRequestEpoch++;
            _randomRequestInFlight = false;
            string title = $"No.{wallSlot + 1:00} {trackTitle} - {artistName}";
            _lastRequestedSlot = flatIdx;
            if (chartManager != null)
            {
                chartManager.PrioritizeSlot(wallSlot);
            }

            UnityEngine.Debug.Log($"[Hachimi#1641] AUDIO_LOAD type=channel ch={channelIdx} slot={backendSlot} wall={wallSlot} url={mainUrl.Get()}");
            RequestMediaLoad(mainUrl, title, $"正在加载第 {wallSlot + 1:00} 槽曲目……");
        }

        public void SetPlayingChannel(bool shouldPlay, int channelIdx, int backendSlot, int wallSlot, string trackTitle, string artistName)
        {
            if (!hasTV) return;
            if (shouldPlay)
            {
                if (_hasPendingMedia || tv.IsLoadingMedia) return;
                if (tv.IsStopped || tv.IsWaitingForMedia)
                {
                    PlayChannelSlot(channelIdx, backendSlot, wallSlot, trackTitle, artistName);
                }
                else
                {
                    tv._Play();
                }
            }
            else
            {
                if (_hasPendingMedia)
                {
                    _hasPendingMedia = false;
                    _statusPrefix = $"已暂停 · {GetActivePlayerName()}";
                    UpdateStatusDisplay();
                    return;
                }
                tv._Pause();
            }
        }

        public void LoadChannelSlotCover(int channelIdx, int backendSlot)
        {
            if (backendSlot < 0 || backendSlot >= SlotsPerChannel) return;
            int flatIdx = channelIdx * SlotsPerChannel + backendSlot;
            if (channelCoverUrls == null || flatIdx < 0 || flatIdx >= channelCoverUrls.Length) return;
            VRCUrl url = channelCoverUrls[flatIdx];
            if (url == null || string.IsNullOrEmpty(url.Get())) return;
            DownloadNowPlayingCover(url);
        }

        public void PlayCustomUrl(VRCUrl url)
        {
            if (!hasTV)
            {
                UnityEngine.Debug.LogWarning("[Hachimi#1699] PlayerBridge has no TVManager assigned for custom URL.");
                return;
            }
            if (url == null || string.IsNullOrEmpty(url.Get()))
            {
                return;
            }

            _randomRequestEpoch++;
            _randomRequestInFlight = false;
            string raw = url.Get().Trim();
            _lastRequestedSlot = -999;

            if (turntableController != null)
            {
                turntableController.SetCustomUrlPlaying(raw);
            }

            UnityEngine.Debug.Log($"[Hachimi#1699] ChangeMedia customUrl={raw}");
            RequestMediaLoad(url, "链接点歌", "正在加载外部链接……");
        }

        public void PlayRandomSlot(int randomSlot, string trackTitle, string artistName)
        {
            if (!hasTV) return;
            if (randomAudioUrls == null || randomSlot < 0 || randomSlot >= randomAudioUrls.Length) return;

            VRCUrl mainUrl = randomAudioUrls[randomSlot];
            if (mainUrl == null || string.IsNullOrEmpty(mainUrl.Get())) return;

            string title = $"{trackTitle} - {artistName}";
            _lastRequestedSlot = -100 - randomSlot;

            UnityEngine.Debug.Log($"[Hachimi#1641] AUDIO_LOAD type=random slot={randomSlot} url={mainUrl.Get()}");
            RequestMediaLoad(mainUrl, title, "正在加载随机曲目……");
        }

        public void SetPlayingRandom(int randomSlot, string trackTitle, string artistName)
        {
            if (!hasTV) return;
            if (_hasPendingMedia || tv.IsLoadingMedia) return;
            if (tv.IsStopped || tv.IsWaitingForMedia)
            {
                PlayRandomSlot(randomSlot, trackTitle, artistName);
            }
            else
            {
                tv._Play();
            }
        }

        public bool TryRequestFullCatalogRandom()
        {
            if (_randomRequestInFlight) return false;
            if (randomNextUrls == null || randomNextUrls.Length == 0 || randomAudioUrls == null || randomAudioUrls.Length == 0)
            {
                return false;
            }

            _randomSlotCursor = (_randomSlotCursor + 1) % randomNextUrls.Length;
            VRCUrl nextUrl = randomNextUrls[_randomSlotCursor];
            if (nextUrl == null || string.IsNullOrEmpty(nextUrl.Get()))
            {
                return false;
            }

            _hasUserTriggeredTrack = true;
            _randomRequestEpoch++;
            _inFlightRandomEpoch = _randomRequestEpoch;
            _pendingRandomSlot = _randomSlotCursor;
            _randomRequestInFlight = true;
            _statusPrefix = "正在从全站曲库抽取曲目……";
            UpdateStatusDisplay();
            UnityEngine.Debug.Log($"[Hachimi#1641] RANDOM_NEXT_REQ slot={_pendingRandomSlot} url={nextUrl.Get()}");
            VRCStringDownloader.LoadUrl(nextUrl, (IUdonEventReceiver)this);
            return true;
        }

        public void ResetFullRandomProbe()
        {
            _randomRequestInFlight = false;
        }

        public void LoadRandomCover(int randomSlot)
        {
            if (randomCoverUrls == null || randomSlot < 0 || randomSlot >= randomCoverUrls.Length) return;
            VRCUrl url = randomCoverUrls[randomSlot];
            if (url == null || string.IsNullOrEmpty(url.Get())) return;
            DownloadNowPlayingCover(url);
        }

        public void CancelPendingNowPlayingCover()
        {
            _expectedCoverUrl = "";
        }

        private void DownloadNowPlayingCover(VRCUrl url)
        {
            if (url == null || string.IsNullOrEmpty(url.Get())) return;
            if (chartManager != null)
            {
                chartManager.YieldCoverQueueForNowPlaying();
            }
            if (_nowPlayingCoverDownloader == null)
            {
                _nowPlayingCoverDownloader = new VRCImageDownloader();
            }
            _expectedCoverUrl = url.Get();
            TextureInfo texInfo = new TextureInfo();
            texInfo.GenerateMipMaps = true;
            _nowPlayingCoverDownloader.DownloadImage(url, null, (IUdonEventReceiver)this, texInfo);
        }

        public override void OnStringLoadSuccess(IVRCStringDownload result)
        {
            _randomRequestInFlight = false;
            if (_inFlightRandomEpoch != _randomRequestEpoch)
            {
                UnityEngine.Debug.Log("[Hachimi#1641] Ignoring stale random response superseded by manual selection.");
                return;
            }
            int fallbackSlot = _pendingRandomSlot;
            string json = result != null ? result.Result : "";

            if (fallbackSlot < 0 || string.IsNullOrEmpty(json) ||
                !VRCJson.TryDeserializeFromJson(json, out DataToken rootToken) ||
                rootToken.TokenType != TokenType.DataDictionary)
            {
                UnityEngine.Debug.LogWarning("[Hachimi#1641] Invalid random track JSON, falling back to local shuffle bag.");
                if (turntableController != null) turntableController.SelectRandomWallSlot();
                return;
            }

            DataDictionary root = rootToken.DataDictionary;
            int respSlot = GetJsonInt(root, "slot", fallbackSlot);
            if (randomAudioUrls != null && (respSlot < 0 || respSlot >= randomAudioUrls.Length))
            {
                respSlot = fallbackSlot;
            }
            string dispId = GetJsonString(root, "display_id", "");
            string title = GetJsonString(root, "title", "随机曲目");
            string artist = GetJsonString(root, "artist", "Hachimi World");
            string origin = GetJsonString(root, "origin_title", "");
            int duration = GetJsonInt(root, "duration_secs", 0);
            float gainDb = ParseTrackGainDb(root);

            UnityEngine.Debug.Log($"[Hachimi#1641] RANDOM_NEXT_OK slot={respSlot} id={dispId} title={title} rg={gainDb:F2}");
            if (turntableController != null)
            {
                turntableController.ApplyFullCatalogRandomTrack(respSlot, dispId, title, artist, origin, duration, gainDb);
            }
        }

        public override void OnStringLoadError(IVRCStringDownload result)
        {
            _randomRequestInFlight = false;
            if (_inFlightRandomEpoch != _randomRequestEpoch)
            {
                UnityEngine.Debug.Log("[Hachimi#1641] Ignoring stale random error superseded by newer selection.");
                return;
            }
            int code = result != null ? result.ErrorCode : -1;
            string err = result != null ? result.Error : "";
            UnityEngine.Debug.LogWarning($"[Hachimi#1641] RANDOM_NEXT_ERR code={code} err={err} slot={_pendingRandomSlot}; falling back to Fisher-Yates for this click.");
            if (turntableController != null)
            {
                turntableController.SelectRandomWallSlot();
            }
        }

        public override void OnImageLoadSuccess(IVRCImageDownload result)
        {
            if (chartManager != null) chartManager.ResumeCoverQueueNow();
            if (result == null || result.Result == null) return;
            string loadedUrl = result.Url != null ? result.Url.Get() : "";
            if (string.IsNullOrEmpty(_expectedCoverUrl) || loadedUrl != _expectedCoverUrl)
            {
                UnityEngine.Debug.Log($"[Hachimi#1641] Rejected stale NowPlaying cover ({loadedUrl} != expected {_expectedCoverUrl}).");
                return;
            }
            UnityEngine.Debug.Log($"[Hachimi#1641] NP_COVER_OK size={result.Result.width}x{result.Result.height} url={loadedUrl}");
            if (turntableController != null)
            {
                turntableController.ApplyLockedCoverTexture(result.Result);
            }
        }

        public override void OnImageLoadError(IVRCImageDownload result)
        {
            if (chartManager != null) chartManager.ResumeCoverQueueNow();
            string err = result != null ? result.Error.ToString() : "Unknown";
            string msg = result != null ? result.ErrorMessage : "";
            UnityEngine.Debug.LogWarning($"[Hachimi#1641] NP_COVER_ERR err={err} msg={msg} expected={_expectedCoverUrl}");
        }

        public void StopPlayback()
        {
            if (!hasTV) return;
            _hasPendingMedia = false;
            _recoveryPlaybackEpoch = -1;
            _suppressPreReadyAudio = false;
            ApplyEffectiveVolume();
            tv._Stop();
        }

        public void ReloadCurrent()
        {
            if (!hasTV) return;
            _hasUserTriggeredTrack = true;
            _recoveryPlaybackEpoch = -1;
            _statusPrefix = "正在重新加载……";
            UpdateStatusDisplay();
            if (tv.IsLoadingMedia)
            {
                tv._Stop();
            }
            if ((tv.IsStopped || tv.IsWaitingForMedia) && turntableController != null)
            {
                turntableController.ReplayCurrentTrack();
            }
            else if (Time.realtimeSinceStartup >= _nextSafeLoadTime)
            {
                _nextSafeLoadTime = Time.realtimeSinceStartup + 6.1f;
                tv._ReloadMedia();
            }
            else if (turntableController != null)
            {
                turntableController.ReplayCurrentTrack();
            }
            else
            {
                tv._ReloadMedia();
            }
        }

        public void ForceReloadTvMedia()
        {
            if (!hasTV) return;
            tv._ReloadMedia();
        }

        public void SetActiveTrackGainDb(float gainDb)
        {
            _activeGainDb = Mathf.Clamp(gainDb, -18f, 6f);
            RefreshReplayGainDisplay();
        }

        public void RefreshReplayGainDisplay()
        {
            ApplyEffectiveVolume();
            UpdateStatusDisplay();
        }

        public float GetActiveTrackGainDb()
        {
            return _activeGainDb;
        }

        public float ComputeEffectiveVolume(float baseUserVolume, float gainDb)
        {
            float clampedDb = Mathf.Clamp(gainDb, -18f, 6f);
            float linear = Mathf.Pow(10f, clampedDb / 20f);
            return Mathf.Clamp01(Mathf.Clamp01(baseUserVolume) * linear);
        }

        private void EnsureUserVolumeInitialized()
        {
            if (_userVolume < 0f && hasTV)
            {
                _userVolume = Mathf.Clamp01(tv.volume);
            }
        }

        private void ApplyEffectiveVolume()
        {
            if (!hasTV) return;
            EnsureUserVolumeInitialized();
            if (_suppressPreReadyAudio) return;
            float effective = ComputeEffectiveVolume(_userVolume, _activeGainDb);
            tv.ChangeVolume(effective);
        }

        public void VolumeUp()
        {
            if (!hasTV) return;
            EnsureUserVolumeInitialized();
            _userVolume = Mathf.Clamp01(_userVolume + 0.08f);
            ApplyEffectiveVolume();
            UpdateStatusDisplay();
        }

        public void VolumeDown()
        {
            if (!hasTV) return;
            EnsureUserVolumeInitialized();
            _userVolume = Mathf.Clamp01(_userVolume - 0.08f);
            ApplyEffectiveVolume();
            UpdateStatusDisplay();
        }

        public void ToggleMute()
        {
            if (!hasTV) return;
            tv._ToggleMute();
        }

        public void CycleVideoPlayer()
        {
            if (!hasTV || videoPlayerCount <= 1) return;
            int next = (tv.videoPlayer + 1) % videoPlayerCount;
            tv.ChangeVideoPlayer(next);
            UnityEngine.Debug.Log($"[Hachimi#1641] Switched ProTV video player to index {next}");
            UpdateStatusDisplay();
        }

        public void OnChartMetadataUpdated()
        {
            if (turntableController != null)
            {
                turntableController.RefreshVisuals();
            }
            UpdateStatusDisplay();
        }

        #region ProTV Events

        public override void _TvReady()
        {
            EnsureUserVolumeInitialized();
            ApplyEffectiveVolume();
            string playerName = GetActivePlayerName();
            UnityEngine.Debug.Log($"[Hachimi#1641] ProTV Ready | ActivePlayer={playerName} (idx={tv.videoPlayer}) | Volume={tv.volume:F2}");
            _statusPrefix = $"播放器就绪（{playerName}）· 放置黑胶开始播放";
            UpdateStatusDisplay();

            if (autoPlayFirstTrackOnMaster && !_autoPlayScheduled && Networking.IsMaster && tv.IsWaitingForMedia)
            {
                _autoPlayScheduled = true;
                SendCustomEventDelayedSeconds(nameof(AutoStartSlotZero), autoPlayDelaySeconds);
            }
        }

        public void AutoStartSlotZero()
        {
            if (!hasTV || !Networking.IsMaster || !tv.IsWaitingForMedia) return;
            if (_hasUserTriggeredTrack || _randomRequestInFlight || _hasPendingMedia || tv.IsLoadingMedia) return;
            if (turntableController != null)
            {
                if (turntableController.IsRandomMode())
                {
                    turntableController.NextTrack();
                }
                else
                {
                    turntableController.SelectSlot(0);
                }
            }
            else
            {
                PlayChannelSlot(0, 0, 0, "No.01", "Hachimi World");
            }
        }

        public override void _TvMediaChange()
        {
            string urlStr = OUT_URL != null ? OUT_URL.Get() : "";
            UnityEngine.Debug.Log($"[Hachimi#1641] _TvMediaChange: {urlStr}");
            float now = Time.realtimeSinceStartup;
            if (_nextSafeLoadTime < now + 6.1f)
            {
                _nextSafeLoadTime = now + 6.1f;
            }
            // Silence AVPro's 0.2s pre-buffer audio bleed before ProTV's 1s owner buffer pause,
            // then restore cleanly inside _TvMediaReady() right before playback starts from 00:00.
            EnsureUserVolumeInitialized();
            _suppressPreReadyAudio = true;
            _suppressAudioStartedAt = now;
            tv.ChangeVolume(0f);

            _statusPrefix = $"正在加载音频（{GetActivePlayerName()}）……";
            UpdateStatusDisplay();
        }

        public override void _TvMediaReady()
        {
            base._TvMediaReady();
            _suppressPreReadyAudio = false;
            ApplyEffectiveVolume();
            UnityEngine.Debug.Log($"[Hachimi#1641] AUDIO_READY dur={tv.videoDuration:F1}s player={GetActivePlayerName()} rg={_activeGainDb:F2}dB slot={_lastRequestedSlot}");
            _statusPrefix = $"正在播放 · {GetActivePlayerName()}";
            if (turntableController != null) turntableController.SyncVisualPlayState(true);

            // Auto-heal stale channel metadata: if backend rotated the channel list since join,
            // actual audio duration will differ from cached duration -> refresh immediately!
            if (chartManager != null && turntableController != null && !turntableController.IsPlayingRandomTrack())
            {
                float actualDur = tv.videoDuration;
                int cachedDur = turntableController.GetCurrentTrackDurationFallback();
                if (actualDur > 5f && cachedDur > 5 && Mathf.Abs(actualDur - cachedDur) > 3.0f)
                {
                    UnityEngine.Debug.Log($"[Hachimi#1641] Duration mismatch detected (playing={actualDur:F1}s vs cached={cachedDur}s); refreshing channel list!");
                    chartManager.RequestRefreshIfStale(12f);
                }
            }

            UpdateStatusDisplay();
        }

        public override void _TvPlay()
        {
            _suppressPreReadyAudio = false;
            ApplyEffectiveVolume();
            _statusPrefix = $"正在播放 · {GetActivePlayerName()}";
            if (turntableController != null) turntableController.SyncVisualPlayState(true);
            UpdateStatusDisplay();
        }

        public override void _TvPause()
        {
            _suppressPreReadyAudio = false;
            ApplyEffectiveVolume();
            _statusPrefix = $"已暂停 · {GetActivePlayerName()}";
            if (turntableController != null) turntableController.SyncVisualPlayState(false);
            UpdateStatusDisplay();
        }

        public override void _TvLoadingAbort()
        {
            _suppressPreReadyAudio = false;
            ApplyEffectiveVolume();
        }

        public override void _TvStop()
        {
            _suppressPreReadyAudio = false;
            ApplyEffectiveVolume();
            if (_hasPendingMedia) return;
            _statusPrefix = $"已停止 · {GetActivePlayerName()}";
            if (turntableController != null) turntableController.SyncVisualPlayState(false);
            UpdateStatusDisplay();
        }

        public override void _TvMediaEnd()
        {
            UnityEngine.Debug.Log($"[Hachimi#1641] _TvMediaEnd (IsTVOwner={IsTVOwner}, autoAdvance={autoAdvanceNextTrack})");
            if (autoAdvanceNextTrack && IsTVOwner && turntableController != null && !_hasPendingMedia)
            {
                turntableController.NextTrack();
            }
        }

        public override void _TvVideoPlayerError()
        {
            _suppressPreReadyAudio = false;
            ApplyEffectiveVolume();
            UnityEngine.Debug.LogWarning($"[Hachimi#1641] AUDIO_ERR err={OUT_ERROR} player={GetActivePlayerName()} slot={_lastRequestedSlot}");

            if (OUT_ERROR == VideoError.RateLimited)
            {
                _nextSafeLoadTime = Time.realtimeSinceStartup + 6.5f;
                _statusPrefix = "触发切歌限流，约 6 秒后自动重试……";
                UpdateStatusDisplay();
                return;
            }

            if (OUT_ERROR == VideoError.PlayerError)
            {
                bool triggeredRefresh = chartManager != null && chartManager.RequestRefreshIfStale(15f);
                _statusPrefix = triggeredRefresh
                    ? "曲目列表已更新，正在刷新并重新加载……"
                    : "无法加载音频，可切换下一首或点击「重试」";
                if (!_hasPendingMedia && turntableController != null) turntableController.SyncVisualPlayState(false);
                UpdateStatusDisplay();

                float now = Time.realtimeSinceStartup;
                if (triggeredRefresh && IsTVOwner && !_hasPendingMedia && turntableController != null && !turntableController.IsPlayingCustomUrl() && (now - _lastAutoRecoverTime) > 15f)
                {
                    _lastAutoRecoverTime = now;
                    _recoveryPlaybackEpoch = _playbackEpoch;
                    _recoveryWasRandom = turntableController.IsPlayingRandomTrack();
                    _recoveryChannel = turntableController.GetActiveChannel();
                    _recoveryWallSlot = turntableController.GetActiveSlot();
                    SendCustomEventDelayedSeconds(nameof(AutoRecoverFromPlayerError), 2.5f);
                }
                return;
            }

            string hint = OUT_ERROR == VideoError.AccessDenied
                ? "请在设置中开启 Allow Untrusted URLs"
                : "可点击「重试」或切换曲目";
            _statusPrefix = $"无法播放（{OUT_ERROR}）：{hint}";
            if (!_hasPendingMedia && turntableController != null) turntableController.SyncVisualPlayState(false);
            UpdateStatusDisplay();
        }

        public void AutoRecoverFromPlayerError()
        {
            if (!hasTV || !IsTVOwner || turntableController == null) return;
            if (_recoveryPlaybackEpoch != _playbackEpoch || _hasPendingMedia) return;
            if (tv.IsPlaying || tv.IsLoadingMedia) return;
            _recoveryPlaybackEpoch = -1;
            UnityEngine.Debug.Log("[Hachimi#1641] Auto-recovering playback after PlayerError.");
            if (_recoveryWasRandom && turntableController.IsPlayingRandomTrack())
            {
                ResetFullRandomProbe();
                turntableController.PlayNextRandom();
            }
            else if (!_recoveryWasRandom && !turntableController.IsPlayingRandomTrack() &&
                     chartManager != null && chartManager.GetActiveChannel() == _recoveryChannel &&
                     _recoveryWallSlot >= 0)
            {
                turntableController.SelectSlot(_recoveryWallSlot);
            }
        }

        #endregion

        private string GetActivePlayerName()
        {
            if (!hasTV) return "None";
            VPManager mgr = tv.ActiveManager;
            if (mgr != null) return mgr.gameObject.name;
            return $"VP#{tv.videoPlayer}";
        }

        private void UpdateStatusDisplay()
        {
            if (!hasTV) return;
            float cur = tv.currentTime;
            float dur = tv.videoDuration;
            if (dur <= 0f && turntableController != null)
            {
                dur = turntableController.GetCurrentTrackDurationFallback();
            }

            if (progressFillImage != null)
            {
                float ratio = (dur > 0.1f && tv.IsPlaying) ? Mathf.Clamp01(cur / dur) : (dur > 0.1f && tv.IsPaused ? Mathf.Clamp01(cur / dur) : 0f);
                progressFillImage.fillAmount = ratio;
            }

            if (playbackStatusText != null)
            {
                string timeStr = $"{FormatTime(cur)} / {FormatTime(dur)}";
                float displayVol = _userVolume >= 0f ? _userVolume : tv.volume;
                string volStr = tv.mute ? "MUTE" : $"{Mathf.RoundToInt(displayVol * 100f)}%";
                string rgStr = Mathf.Abs(_activeGainDb) > 0.05f
                    ? (_activeGainDb >= 0f ? $" · RG +{_activeGainDb:F1}dB" : $" · RG {_activeGainDb:F1}dB")
                    : "";
                if (playbackTelemetryRightText != null)
                {
                    playbackStatusText.text = _statusPrefix;
                    playbackTelemetryRightText.text = $"{timeStr}  <color=#6E665C>|</color>  VOL {volStr}{rgStr}";
                }
                else
                {
                    string modeStr = "顺序";
                    if (turntableController != null)
                    {
                        if (turntableController.IsPlayingRandomTrack()) modeStr = "全库随机";
                        else if (turntableController.IsRandomMode()) modeStr = "随机";
                    }
                    playbackStatusText.text = $"{_statusPrefix} · {modeStr} · {timeStr} · VOL {volStr}{rgStr}";
                }
            }
        }

        private string GetJsonString(DataDictionary dict, string key, string fallback)
        {
            if (dict.TryGetValue(key, TokenType.String, out DataToken tok))
            {
                return tok.String;
            }
            return fallback;
        }

        private float ParseTrackGainDb(DataDictionary dict)
        {
            if (TryGetJsonFloat(dict, "replay_gain", out float v)) return Mathf.Clamp(v, -18f, 6f);
            return 0f;
        }

        private bool TryGetJsonFloat(DataDictionary dict, string key, out float value)
        {
            if (dict.TryGetValue(key, TokenType.Double, out DataToken dTok))
            {
                value = (float)dTok.Double;
                return true;
            }
            if (dict.TryGetValue(key, TokenType.Float, out DataToken fTok))
            {
                value = fTok.Float;
                return true;
            }
            if (dict.TryGetValue(key, TokenType.Int, out DataToken iTok))
            {
                value = iTok.Int;
                return true;
            }
            value = 0f;
            return false;
        }

        private int GetJsonInt(DataDictionary dict, string key, int fallback)
        {
            if (dict.TryGetValue(key, TokenType.Double, out DataToken tok))
            {
                return (int)tok.Double;
            }
            if (dict.TryGetValue(key, TokenType.Int, out DataToken intTok))
            {
                return intTok.Int;
            }
            return fallback;
        }

        private void OnDestroy()
        {
            if (_nowPlayingCoverDownloader != null)
            {
                _nowPlayingCoverDownloader.Dispose();
                _nowPlayingCoverDownloader = null;
            }
        }

        private string FormatTime(float seconds)
        {
            if (seconds < 0f || float.IsNaN(seconds) || float.IsInfinity(seconds)) return "00:00";
            int total = Mathf.FloorToInt(seconds);
            int m = total / 60;
            int s = total % 60;
            return (m < 10 ? "0" + m : m.ToString()) + ":" + (s < 10 ? "0" + s : s.ToString());
        }
    }
}
