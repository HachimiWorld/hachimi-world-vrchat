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
    /// Explicit finite-state playback engine bridging TurntableController & ChartManager with ProTV 3.
    ///
    /// Design invariants (eliminates track snap-back, track-end races, and mid-fade ReplayGain jumps):
    /// 1. Single explicit playback state (_state): Idle / FetchingRandom / CooldownWait / Loading / Playing / Paused / Error.
    /// 2. Track-epoch guard: _TvMediaEnd() auto-advances ONLY when _state == StatePlaying,
    ///    !tv.IsLoadingMedia, and turntableController.GetTrackEpoch() == _playingEpoch.
    /// 3. Staged ReplayGain: switching tracks stages _stagedGainDb without altering the currently playing
    ///    song's volume; _appliedGainDb commits strictly inside _TvMediaReady() as the new track starts.
    /// 4. Latest-wins cooldown queue: rapid switches within VRChat's 6s video rate-limit collapse into
    ///    one pending slot and dispatch cleanly once ProTV is idle and cooldown expires.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class PlayerBridge : TVPlugin
    {
        private const int SlotsPerChannel = 80; // 4-buffer ring: a(0..19), b(20..39), c(40..59), d(60..79)
        private const float RateLimitCooldownSeconds = 6.1f;

        // Explicit mutually-exclusive FSM states
        private const int StateIdle           = 0;
        private const int StateFetchingRandom = 1;
        private const int StateCooldownWait   = 2;
        private const int StateLoading        = 3;
        private const int StatePlaying        = 4;
        private const int StatePaused         = 5;
        private const int StateError          = 6;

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
        [SerializeField] private GameObject transitionBannerRoot;
        [SerializeField] private Text transitionBannerText;

        [Header("Behavior")]
        [SerializeField] private bool autoAdvanceNextTrack = true;
        [SerializeField] private bool autoPlayFirstTrackOnMaster = true;
        [SerializeField] private float autoPlayDelaySeconds = 6.5f;
        [SerializeField] private int videoPlayerCount = 3;

        // FSM core state
        private int _state = StateIdle;
        private bool _autoPlayScheduled = false;
        private bool _autoPlayConsumed = false;
        private float _nextSafeLoadTime = -10f;
        private float _loadStartedAt = -1f;
        private float _uiTimer = 0f;
        private string _statusPrefix = "等待播放 · 放置黑胶唱片至唱机即可播放";

        // Epoch tracking (aligned with TurntableController._trackEpoch)
        private int _queuedEpoch = -1;
        private int _loadingEpoch = -1;
        private int _playingEpoch = -1;
        private int _lastRequestedSlot = -1;

        // Single-slot latest-wins pending load queue (active iff _state == StateCooldownWait)
        private VRCUrl _queuedUrl;
        private string _queuedTitle = "";
        private string _queuedShortTitle = "";
        private string _queuedStatus = "";
        private VRCUrl _loadingUrl;
        private string _loadingTitle = "";
        private string _loadingShortTitle = "";
        private string _loadingStatus = "";

        // Full-catalog random fetch state
        private int _randomSlotCursor = -1;
        private int _pendingRandomSlot = -1;
        private int _randomRequestEpoch = 0;
        private int _inFlightRandomEpoch = -1;

        // Dedicated Now Playing cover downloader
        private VRCImageDownloader _nowPlayingCoverDownloader;
        private string _expectedCoverUrl = "";

        // Staged -> Loading -> Applied ReplayGain pipeline (prevents abrupt volume jumps on outgoing tracks)
        private float _userVolume = -1f;
        private float _appliedGainDb = 0f;
        private float _loadingGainDb = 0f;
        private float _stagedGainDb = 0f;
        private bool _suppressNextPlayForSkip = false;
        private bool _hasUnmatchedRemoteReady = false;

        public override void Start()
        {
            if (init) return;
            base.Start();
            UpdateStatusDisplay();
        }

        private void Update()
        {
            if (!hasTV) return;

            if (_state == StateCooldownWait)
            {
                float now = Time.realtimeSinceStartup;
                if (now >= _nextSafeLoadTime && !tv.IsLoadingMedia)
                {
                    DispatchQueuedTrack();
                }
                else
                {
                    _statusPrefix = FormatQueuedWaitStatus(now);
                }
            }

            _uiTimer += Time.deltaTime;
            if (_uiTimer < 0.25f) return;
            _uiTimer = 0f;
            UpdateStatusDisplay();
        }

        #region Track Scheduling & FSM Transitions

        public bool IsLoadingOrQueued()
        {
            return IsTransitioningTrack();
        }

        private bool IsTransitioningTrack()
        {
            return _state == StateFetchingRandom || _state == StateCooldownWait || _state == StateLoading;
        }

        private void CancelInFlightRandom()
        {
            _randomRequestEpoch++;
            _inFlightRandomEpoch = -1;
        }

        private string FormatQueuedWaitStatus(float now)
        {
            string label = !string.IsNullOrEmpty(_queuedShortTitle) ? $"即将切换：《{_queuedShortTitle}》· " : "";
            if (tv.IsLoadingMedia)
            {
                return !string.IsNullOrEmpty(label)
                    ? $"{label}等待当前加载完成"
                    : "等待当前加载完成，随后自动切歌……";
            }
            int remain = Mathf.Max(1, Mathf.CeilToInt(_nextSafeLoadTime - now));
            return !string.IsNullOrEmpty(label)
                ? $"{label}约 {remain} 秒后加载"
                : $"切歌冷却中（约 {remain} 秒后加载）……";
        }

        private string TruncateShortTitle(string raw, int maxUnits)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            int units = 0;
            for (int i = 0; i < s.Length; i++)
            {
                int w = s[i] > 127 ? 2 : 1;
                if (units + w > maxUnits)
                {
                    return s.Substring(0, i) + "…";
                }
                units += w;
            }
            return s;
        }

        private void RequestTrackLoad(int trackEpoch, VRCUrl mainUrl, string title, string shortTitle, string loadingStatus)
        {
            if (!hasTV || mainUrl == null || string.IsNullOrEmpty(mainUrl.Get())) return;

            _autoPlayConsumed = true;
            CancelInFlightRandom();

            _queuedEpoch = trackEpoch;
            _queuedUrl = mainUrl;
            _queuedTitle = title;
            _queuedShortTitle = TruncateShortTitle(shortTitle, 16);
            _queuedStatus = loadingStatus;

            float now = Time.realtimeSinceStartup;
            if (now >= _nextSafeLoadTime && !tv.IsLoadingMedia)
            {
                DispatchQueuedTrack();
            }
            else
            {
                _state = StateCooldownWait;
                _statusPrefix = FormatQueuedWaitStatus(now);
                if (turntableController != null) turntableController.RefreshVisuals();
                UpdateStatusDisplay();
            }
        }

        private void DispatchQueuedTrack()
        {
            if (!hasTV || _queuedUrl == null || string.IsNullOrEmpty(_queuedUrl.Get()))
            {
                _state = StateIdle;
                return;
            }

            VRCUrl urlToLoad = _queuedUrl;
            string titleToLoad = _queuedTitle;
            string shortToLoad = _queuedShortTitle;
            string statusToShow = _queuedStatus;
            _loadingEpoch = _queuedEpoch;
            _loadingUrl = urlToLoad;
            _loadingTitle = titleToLoad;
            _loadingShortTitle = shortToLoad;
            _loadingStatus = statusToShow;
            _loadingGainDb = _stagedGainDb;
            _queuedUrl = null;
            _queuedShortTitle = "";

            _state = StateLoading;
            _hasUnmatchedRemoteReady = false;
            float now = Time.realtimeSinceStartup;
            _loadStartedAt = now;
            _nextSafeLoadTime = now + RateLimitCooldownSeconds;
            _statusPrefix = statusToShow;
            if (turntableController != null) turntableController.RefreshVisuals();
            UpdateStatusDisplay();

            tv.ChangeMedia(urlToLoad, VRCUrl.Empty, titleToLoad);
        }

        /// <summary>
        /// Called by TurntableController.OnDeserialization() when a remote player selects a new track.
        /// Stages the incoming track's ReplayGain without altering the outgoing song's volume,
        /// and cancels any stale local queued track or random request.
        /// </summary>
        public void OnRemoteTrackChanged(int newTrackEpoch, float stagedGainDb)
        {
            _autoPlayConsumed = true;
            CancelInFlightRandom();
            _queuedUrl = null;
            _queuedShortTitle = "";
            _loadingShortTitle = "";
            float clamped = Mathf.Clamp(stagedGainDb, -18f, 6f);
            _stagedGainDb = clamped;
            _loadingEpoch = newTrackEpoch;

            // Late-joiner OR rare remote catch-up: ProTV already fired _TvMediaReady() before TurntableController synced.
            // Only apply immediately if no outgoing song is active (_playingEpoch <= 0) OR _TvMediaReady arrived with an unmatched epoch!
            if (hasTV && newTrackEpoch > _playingEpoch && _state == StatePlaying && !tv.IsLoadingMedia &&
                (_playingEpoch <= 0 || _hasUnmatchedRemoteReady))
            {
                _hasUnmatchedRemoteReady = false;
                _playingEpoch = newTrackEpoch;
                _loadingGainDb = clamped;
                _appliedGainDb = clamped;
                ApplyEffectiveVolume();
                if (turntableController != null) turntableController.CommitPlayingTrackSnapshot();
                UpdateStatusDisplay();
                return;
            }

            if (_state == StateLoading)
            {
                // ProTV's _TvMediaChange arrived slightly ahead of TurntableController sync; update in-flight gain.
                _loadingGainDb = clamped;
            }
            else if (_state == StateCooldownWait || _state == StateFetchingRandom)
            {
                _loadingGainDb = clamped;
                _state = StateLoading;
                _statusPrefix = $"正在同步曲目（{GetActivePlayerName()}）……";
                UpdateStatusDisplay();
            }
        }

        #endregion

        #region Public Playback Commands (Preserved Scene & Script Contract)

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

            string title = $"No.{wallSlot + 1:00} {trackTitle} - {artistName}";
            _lastRequestedSlot = flatIdx;
            if (chartManager != null)
            {
                chartManager.PrioritizeSlot(wallSlot);
            }

            int epoch = turntableController != null ? turntableController.GetTrackEpoch() : 0;
            string shortTitle = TruncateShortTitle(trackTitle, 16);
            string loadMsg = !string.IsNullOrEmpty(shortTitle) ? $"正在加载《{shortTitle}》……" : $"正在加载第 {wallSlot + 1:00} 槽曲目……";
            UnityEngine.Debug.Log($"[Hachimi#1641] AUDIO_LOAD type=channel epoch={epoch} ch={channelIdx} slot={backendSlot} wall={wallSlot} url={mainUrl.Get()}");
            RequestTrackLoad(epoch, mainUrl, title, trackTitle, loadMsg);
        }

        public void PlayRandomSlot(int randomSlot, string trackTitle, string artistName)
        {
            if (!hasTV) return;
            if (randomAudioUrls == null || randomSlot < 0 || randomSlot >= randomAudioUrls.Length) return;

            VRCUrl mainUrl = randomAudioUrls[randomSlot];
            if (mainUrl == null || string.IsNullOrEmpty(mainUrl.Get())) return;

            string title = $"{trackTitle} - {artistName}";
            _lastRequestedSlot = -100 - randomSlot;

            int epoch = turntableController != null ? turntableController.GetTrackEpoch() : 0;
            string shortTitle = TruncateShortTitle(trackTitle, 16);
            string loadMsg = !string.IsNullOrEmpty(shortTitle) ? $"正在加载《{shortTitle}》……" : "正在加载随机曲目……";
            UnityEngine.Debug.Log($"[Hachimi#1641] AUDIO_LOAD type=random epoch={epoch} slot={randomSlot} url={mainUrl.Get()}");
            RequestTrackLoad(epoch, mainUrl, title, trackTitle, loadMsg);
        }

        public void PlayCustomUrl(VRCUrl url)
        {
            if (!hasTV || url == null || string.IsNullOrEmpty(url.Get())) return;

            string raw = url.Get().Trim();
            _lastRequestedSlot = -999;

            if (turntableController != null)
            {
                turntableController.SetCustomUrlPlaying(raw);
            }

            int epoch = turntableController != null ? turntableController.GetTrackEpoch() : 0;
            UnityEngine.Debug.Log($"[Hachimi#1699] ChangeMedia customUrl={raw} epoch={epoch}");
            RequestTrackLoad(epoch, url, "链接点歌", "外部链接", "正在加载外部链接……");
        }

        public void SetPlayingChannel(bool shouldPlay, int channelIdx, int backendSlot, int wallSlot, string trackTitle, string artistName)
        {
            if (!hasTV) return;
            if (shouldPlay)
            {
                if (IsTransitioningTrack() || tv.IsLoadingMedia) return;
                if (_state == StateError || tv.IsStopped || tv.IsWaitingForMedia || tv.errorState == TVErrorState.FAILED)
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
                PauseOrCancelPending();
            }
        }

        public void SetPlayingRandom(int randomSlot, string trackTitle, string artistName)
        {
            if (!hasTV) return;
            if (IsTransitioningTrack() || tv.IsLoadingMedia) return;
            if (_state == StateError || tv.IsStopped || tv.IsWaitingForMedia || tv.errorState == TVErrorState.FAILED)
            {
                PlayRandomSlot(randomSlot, trackTitle, artistName);
            }
            else
            {
                tv._Play();
            }
        }

        private void PauseOrCancelPending()
        {
            CancelInFlightRandom();
            _queuedUrl = null;
            _queuedShortTitle = "";
            _state = StatePaused;
            _statusPrefix = $"已暂停 · {GetActivePlayerName()}";
            if (hasTV && !tv.IsLoadingMedia && tv.IsPlaying)
            {
                tv._Pause();
            }
            if (turntableController != null) turntableController.RefreshVisuals();
            UpdateStatusDisplay();
        }

        public void StopPlayback()
        {
            if (!hasTV) return;
            CancelInFlightRandom();
            _queuedUrl = null;
            _loadStartedAt = -1f;
            _state = StatePaused;
            tv._Stop();
        }

        public void ReloadCurrent()
        {
            if (!hasTV) return;
            _autoPlayConsumed = true;
            if (turntableController != null && !turntableController.IsPlayingCustomUrl())
            {
                turntableController.ReplayCurrentTrack();
                return;
            }

            if (!tv.IsLoadingMedia && Time.realtimeSinceStartup >= _nextSafeLoadTime)
            {
                _loadingEpoch = turntableController != null ? turntableController.GetTrackEpoch() : _loadingEpoch;
                _loadingGainDb = _stagedGainDb;
                _state = StateLoading;
                _nextSafeLoadTime = Time.realtimeSinceStartup + RateLimitCooldownSeconds;
                _statusPrefix = "正在重新加载……";
                UpdateStatusDisplay();
                tv._ReloadMedia();
            }
            else
            {
                int remain = Mathf.Max(1, Mathf.CeilToInt(_nextSafeLoadTime - Time.realtimeSinceStartup));
                _statusPrefix = tv.IsLoadingMedia
                    ? "正在加载中，请稍候……"
                    : $"切歌冷却中，请约 {remain} 秒后重试";
                UpdateStatusDisplay();
            }
        }

        #endregion

        #region Full-Catalog Random Request

        public bool TryRequestFullCatalogRandom()
        {
            if (_state == StateFetchingRandom) return true;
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

            _autoPlayConsumed = true;
            _queuedUrl = null;
            _randomRequestEpoch++;
            _inFlightRandomEpoch = _randomRequestEpoch;
            _pendingRandomSlot = _randomSlotCursor;
            _state = StateFetchingRandom;
            _statusPrefix = "正在从全站曲库抽取曲目……";
            if (turntableController != null) turntableController.RefreshVisuals();
            UpdateStatusDisplay();

            UnityEngine.Debug.Log($"[Hachimi#1641] RANDOM_NEXT_REQ slot={_pendingRandomSlot} url={nextUrl.Get()}");
            VRCStringDownloader.LoadUrl(nextUrl, (IUdonEventReceiver)this);
            return true;
        }

        public override void OnStringLoadSuccess(IVRCStringDownload result)
        {
            if (_inFlightRandomEpoch != _randomRequestEpoch)
            {
                UnityEngine.Debug.Log("[Hachimi#1641] Ignoring stale random response superseded by newer selection.");
                return;
            }
            _inFlightRandomEpoch = -1;

            int fallbackSlot = _pendingRandomSlot;
            string json = result != null ? result.Result : "";

            if (fallbackSlot < 0 || string.IsNullOrEmpty(json) ||
                !VRCJson.TryDeserializeFromJson(json, out DataToken rootToken) ||
                rootToken.TokenType != TokenType.DataDictionary)
            {
                UnityEngine.Debug.LogWarning("[Hachimi#1641] Invalid random track JSON, falling back to local shuffle bag.");
                _state = StateIdle;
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
            if (_inFlightRandomEpoch != _randomRequestEpoch)
            {
                UnityEngine.Debug.Log("[Hachimi#1641] Ignoring stale random error superseded by newer selection.");
                return;
            }
            _inFlightRandomEpoch = -1;
            _state = StateIdle;

            int code = result != null ? result.ErrorCode : -1;
            string err = result != null ? result.Error : "";
            UnityEngine.Debug.LogWarning($"[Hachimi#1641] RANDOM_NEXT_ERR code={code} err={err} slot={_pendingRandomSlot}; falling back to Fisher-Yates.");
            if (turntableController != null)
            {
                turntableController.SelectRandomWallSlot();
            }
        }

        #endregion

        #region Dedicated Now Playing Cover Downloader

        public void LoadChannelSlotCover(int channelIdx, int backendSlot)
        {
            if (backendSlot < 0 || backendSlot >= SlotsPerChannel) return;
            int flatIdx = channelIdx * SlotsPerChannel + backendSlot;
            if (channelCoverUrls == null || flatIdx < 0 || flatIdx >= channelCoverUrls.Length) return;
            DownloadNowPlayingCover(channelCoverUrls[flatIdx]);
        }

        public void LoadRandomCover(int randomSlot)
        {
            if (randomCoverUrls == null || randomSlot < 0 || randomSlot >= randomCoverUrls.Length) return;
            DownloadNowPlayingCover(randomCoverUrls[randomSlot]);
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

        public override void OnImageLoadSuccess(IVRCImageDownload result)
        {
            if (chartManager != null) chartManager.ResumeCoverQueueNow();
            if (result == null || result.Result == null) return;
            string loadedUrl = result.Url != null ? result.Url.Get() : "";
            if (string.IsNullOrEmpty(_expectedCoverUrl) || loadedUrl != _expectedCoverUrl) return;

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

        #endregion

        #region ReplayGain & Volume Control (Staged Until _TvMediaReady)

        /// <summary>
        /// Stages the next track's ReplayGain WITHOUT altering the currently playing song's volume.
        /// Applied atomically when _TvMediaReady() fires for the new track.
        /// </summary>
        public void StageTrackGainDb(float gainDb)
        {
            _stagedGainDb = Mathf.Clamp(gainDb, -18f, 6f);
        }

        /// <summary>
        /// Called when ChartManager hydrates metadata for a track that started before the initial chart list arrived.
        /// Applies immediately ONLY if that exact trackEpoch is already actively playing.
        /// </summary>
        public void UpdateHydratedGainDb(float gainDb, int trackEpoch)
        {
            float clamped = Mathf.Clamp(gainDb, -18f, 6f);
            _stagedGainDb = clamped;
            if (_state == StatePlaying && _playingEpoch == trackEpoch)
            {
                _loadingGainDb = clamped;
                _appliedGainDb = clamped;
                ApplyEffectiveVolume();
                UpdateStatusDisplay();
            }
            else if (_state == StateLoading && _loadingEpoch == trackEpoch)
            {
                _loadingGainDb = clamped;
            }
        }

        public float GetActiveTrackGainDb()
        {
            return _appliedGainDb;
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
            tv.ChangeVolume(ComputeEffectiveVolume(_userVolume, _appliedGainDb));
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
            UpdateStatusDisplay();
        }

        public void OnChartMetadataUpdated()
        {
            if (turntableController != null) turntableController.RefreshVisuals();
            UpdateStatusDisplay();
        }

        #endregion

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
            if (_autoPlayConsumed || _state != StateIdle || tv.IsLoadingMedia) return;

            _autoPlayConsumed = true;
            if (turntableController != null)
            {
                if (turntableController.IsRandomMode()) turntableController.NextTrack();
                else turntableController.SelectSlot(0);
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
            _loadStartedAt = now;
            _hasUnmatchedRemoteReady = false;
            if (_nextSafeLoadTime < now + RateLimitCooldownSeconds)
            {
                _nextSafeLoadTime = now + RateLimitCooldownSeconds;
            }
            if (_state != StateCooldownWait)
            {
                _state = StateLoading;
                _loadingGainDb = _stagedGainDb;
                if (turntableController != null)
                {
                    _loadingEpoch = turntableController.GetTrackEpoch();
                }
                _statusPrefix = !string.IsNullOrEmpty(_loadingShortTitle)
                    ? $"正在加载《{_loadingShortTitle}》……"
                    : $"正在加载音频（{GetActivePlayerName()}）……";
                if (turntableController != null) turntableController.RefreshVisuals();
            }
            UpdateStatusDisplay();
        }

        public override void _TvMediaReady()
        {
            base._TvMediaReady();
            _loadStartedAt = -1f;

            int prevPlayingEpoch = _playingEpoch;
            int currentEpoch = turntableController != null ? turntableController.GetTrackEpoch() : -1;
            _playingEpoch = _loadingEpoch >= 0 ? _loadingEpoch : currentEpoch;

            // If the user explicitly paused while this track was in-flight, keep playback paused
            // rather than unpausing the turntable or committing a mismatched track snapshot.
            if (_state == StatePaused)
            {
                _suppressNextPlayForSkip = true;
                if (turntableController != null && _loadingEpoch == currentEpoch)
                {
                    _appliedGainDb = _loadingGainDb;
                    ApplyEffectiveVolume();
                    turntableController.CommitPlayingTrackSnapshot();
                }
                UpdateStatusDisplay();
                return;
            }

            // If the user already queued a newer track while this superseded track was loading:
            // suppress audio playback of this skipped track (paused synchronously in _TvPlay) and
            // immediately clear the old background track display so the screen shows LOADING for the queued track!
            if (_state == StateCooldownWait)
            {
                _suppressNextPlayForSkip = true;
                UnityEngine.Debug.Log($"[Hachimi#1641] AUDIO_SKIP_SUPERSEDED epoch={_playingEpoch} queuedEpoch={_queuedEpoch} queued={_queuedShortTitle}");
                if (turntableController != null)
                {
                    turntableController.ClearAudibleSnapshotForSilentLoad();
                }
                UpdateStatusDisplay();
                return;
            }

            _suppressNextPlayForSkip = false;
            // Detect rare remote ordering where _TvMediaReady finishes before TurntableController.OnDeserialization bumps epoch.
            _hasUnmatchedRemoteReady = !IsTVOwner && prevPlayingEpoch > 0 && currentEpoch <= prevPlayingEpoch;

            // Commit loading track's ReplayGain atomically right before the new track starts playing!
            _appliedGainDb = _loadingGainDb;
            ApplyEffectiveVolume();

            _state = StatePlaying;
            _statusPrefix = $"正在播放 · {GetActivePlayerName()}";

            UnityEngine.Debug.Log($"[Hachimi#1641] AUDIO_READY epoch={_playingEpoch} dur={tv.videoDuration:F1}s player={GetActivePlayerName()} rg={_appliedGainDb:F2}dB slot={_lastRequestedSlot}");
            if (turntableController != null)
            {
                turntableController.CommitPlayingTrackSnapshot();
                turntableController.SyncVisualPlayState(true);
                turntableController.RefreshVisuals();
            }

            // Auto-heal stale channel metadata if actual duration differs from cached duration
            if (chartManager != null && turntableController != null && !turntableController.IsPlayingRandomTrack())
            {
                float actualDur = tv.videoDuration;
                int cachedDur = turntableController.GetCurrentTrackDurationFallback();
                if (actualDur > 5f && cachedDur > 5 && Mathf.Abs(actualDur - cachedDur) > 3.0f)
                {
                    chartManager.RequestRefreshIfStale(12f);
                }
            }

            UpdateStatusDisplay();
        }

        public override void _TvPlay()
        {
            if (_suppressNextPlayForSkip && (_state == StateCooldownWait || _state == StatePaused))
            {
                _suppressNextPlayForSkip = false;
                if (IsTVOwner || _queuedUrl != null || _state == StatePaused)
                {
                    tv._Pause();
                }
                UpdateStatusDisplay();
                return;
            }
            _suppressNextPlayForSkip = false;
            ApplyEffectiveVolume();
            if (_state != StateCooldownWait && _state != StateLoading && _state != StateFetchingRandom)
            {
                _state = StatePlaying;
                _statusPrefix = $"正在播放 · {GetActivePlayerName()}";
            }
            if (turntableController != null) turntableController.SyncVisualPlayState(true);
            UpdateStatusDisplay();
        }

        public override void _TvPause()
        {
            // Ignore pause callbacks caused by the outgoing track ending while a new track is loading/queued.
            if (IsTransitioningTrack() || tv.IsLoadingMedia) return;
            _state = StatePaused;
            _statusPrefix = $"已暂停 · {GetActivePlayerName()}";
            if (turntableController != null)
            {
                turntableController.SyncVisualPlayState(hasTV && tv.IsPlaying);
                turntableController.RefreshVisuals();
            }
            UpdateStatusDisplay();
        }

        public override void _TvStop()
        {
            if (IsTransitioningTrack() || tv.IsLoadingMedia) return;
            _state = StatePaused;
            _statusPrefix = $"已停止 · {GetActivePlayerName()}";
            if (turntableController != null)
            {
                turntableController.SyncVisualPlayState(hasTV && tv.IsPlaying);
                turntableController.RefreshVisuals();
            }
            UpdateStatusDisplay();
        }

        public override void _TvMediaEnd()
        {
            int currentEpoch = turntableController != null ? turntableController.GetTrackEpoch() : -1;
            UnityEngine.Debug.Log($"[Hachimi#1641] _TvMediaEnd state={_state} playingEpoch={_playingEpoch} currentEpoch={currentEpoch} loading={tv.IsLoadingMedia} isOwner={IsTVOwner}");

            if (!autoAdvanceNextTrack || !IsTVOwner || turntableController == null) return;
            // Ironclad race guard: only auto-advance if we are genuinely playing the CURRENT room track!
            if (_state != StatePlaying || tv.IsLoadingMedia) return;
            if (currentEpoch != _playingEpoch) return;

            turntableController.NextTrack();
        }

        public override void _TvVideoPlayerError()
        {
            _loadStartedAt = -1f;
            UnityEngine.Debug.LogWarning($"[Hachimi#1641] AUDIO_ERR err={OUT_ERROR} state={_state} player={GetActivePlayerName()} slot={_lastRequestedSlot}");

            if (OUT_ERROR == VideoError.RateLimited)
            {
                float now = Time.realtimeSinceStartup;
                _nextSafeLoadTime = now + 6.5f;
                if (_state != StateCooldownWait)
                {
                    // ProTV 3 automatically schedules its own 6s retry on RateLimited (TVErrorState.RETRY / IsLoadingMedia).
                    // Keep StateLoading so we never collide with ProTV's built-in retry or self-suppress the retried track!
                    if (hasTV && (tv.IsLoadingMedia || tv.errorState == TVErrorState.RETRY))
                    {
                        _state = StateLoading;
                        _loadStartedAt = now;
                        _statusPrefix = "触发切歌限流，约 6 秒后自动重试……";
                    }
                    else if (IsTVOwner && _loadingUrl != null && !string.IsNullOrEmpty(_loadingUrl.Get()))
                    {
                        _queuedEpoch = _loadingEpoch;
                        _queuedUrl = _loadingUrl;
                        _queuedTitle = _loadingTitle;
                        _queuedShortTitle = _loadingShortTitle;
                        _queuedStatus = _loadingStatus;
                        _state = StateCooldownWait;
                        _statusPrefix = FormatQueuedWaitStatus(now);
                    }
                    else
                    {
                        _state = StateError;
                        _statusPrefix = "触发切歌限流，请约 6 秒后点击「重试」";
                    }
                }
                UpdateStatusDisplay();
                return;
            }

            // If the user already queued a newer track, let the cooldown queue dispatch it without reverting to Error.
            if (_state == StateCooldownWait) return;

            _state = StateError;
            if (OUT_ERROR == VideoError.PlayerError)
            {
                bool triggeredRefresh = chartManager != null && chartManager.RequestRefreshIfStale(15f);
                _statusPrefix = triggeredRefresh
                    ? "曲目列表已更新，可点击「重试」或切换下一首"
                    : "无法加载音频，可切换下一首或点击「重试」";
            }
            else if (OUT_ERROR == VideoError.AccessDenied)
            {
                _statusPrefix = "无法播放（AccessDenied）：请在设置中开启 Allow Untrusted URLs";
            }
            else
            {
                _statusPrefix = $"无法播放（{OUT_ERROR}）：可点击「重试」或切换曲目";
            }

            if (turntableController != null)
            {
                turntableController.SyncVisualPlayState(hasTV && tv.IsPlaying);
                turntableController.RefreshVisuals();
            }
            UpdateStatusDisplay();
        }

        #endregion

        #region Status Telemetry & Helpers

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
                float ratio = (dur > 0.1f && (tv.IsPlaying || tv.IsPaused)) ? Mathf.Clamp01(cur / dur) : 0f;
                progressFillImage.fillAmount = ratio;
            }

            UpdateTransitionBanner();

            if (playbackStatusText != null)
            {
                string timeStr = $"{FormatTime(cur)} / {FormatTime(dur)}";
                float displayVol = _userVolume >= 0f ? _userVolume : tv.volume;
                string volStr = tv.mute ? "MUTE" : $"{Mathf.RoundToInt(displayVol * 100f)}%";
                string rgStr = Mathf.Abs(_appliedGainDb) > 0.05f
                    ? (_appliedGainDb >= 0f ? $" (+{_appliedGainDb:F1}dB)" : $" ({_appliedGainDb:F1}dB)")
                    : "";
                bool hasAudible = turntableController != null && turntableController.HasAudibleTrack();
                string leftStatus;
                if (hasAudible && IsTransitioningTrack() && transitionBannerRoot != null)
                {
                    leftStatus = $"正在播放 · {GetActivePlayerName()}";
                }
                else if (!hasAudible && _state == StateLoading)
                {
                    int elapsed = GetLoadElapsedSeconds();
                    string loadingName = !string.IsNullOrEmpty(_loadingShortTitle)
                        ? _loadingShortTitle
                        : (turntableController != null ? TruncateShortTitle(turntableController.GetTargetTrackTitle(), 10) : "");
                    string phase = elapsed >= 12 ? $" · {elapsed}s（解析中，约 15–20s）" : $" · {elapsed}s";
                    leftStatus = !string.IsNullOrEmpty(loadingName)
                        ? $"正在加载《{loadingName}》{phase}"
                        : $"正在加载音频{phase}";
                }
                else
                {
                    leftStatus = _statusPrefix;
                }
                if (playbackTelemetryRightText != null)
                {
                    playbackStatusText.text = leftStatus;
                    playbackTelemetryRightText.text = $"{timeStr} <color=#6E665C>|</color> VOL {volStr}{rgStr}";
                }
                else
                {
                    string modeStr = "顺序";
                    if (turntableController != null)
                    {
                        if (turntableController.IsPlayingRandomTrack()) modeStr = "全库随机";
                        else if (turntableController.IsRandomMode()) modeStr = "随机";
                    }
                    playbackStatusText.text = $"{leftStatus} · {modeStr} · {timeStr} · VOL {volStr}{rgStr}";
                }
            }
        }

        private int GetLoadElapsedSeconds()
        {
            if (_loadStartedAt < 0f) return 0;
            return Mathf.Max(0, Mathf.FloorToInt(Time.realtimeSinceStartup - _loadStartedAt));
        }

        private void UpdateTransitionBanner()
        {
            if (transitionBannerRoot == null || transitionBannerText == null) return;

            if (_state == StateFetchingRandom)
            {
                transitionBannerRoot.SetActive(true);
                transitionBannerText.text = "<color=#FF9F5A>↻ 正在抽取全站随机曲目……</color>";
                return;
            }

            if (_state == StateCooldownWait)
            {
                transitionBannerRoot.SetActive(true);
                string queuedName = !string.IsNullOrEmpty(_queuedShortTitle)
                    ? _queuedShortTitle
                    : (turntableController != null ? TruncateShortTitle(turntableController.GetTargetTrackTitle(), 14) : "");
                string queuedPart = !string.IsNullOrEmpty(queuedName)
                    ? $"<color=#FF9F5A>待切队列：</color><color=#FAF5EC>《{queuedName}》</color>"
                    : "<color=#FF9F5A>待切队列已就绪</color>";

                if (hasTV && tv.IsLoadingMedia)
                {
                    int elapsed = GetLoadElapsedSeconds();
                    string elapsedTag = elapsed >= 12 ? $"（{elapsed}s，解析中）" : $"（{elapsed}s）";
                    string skipName = TruncateShortTitle(_loadingShortTitle, 10);
                    string skipPart = !string.IsNullOrEmpty(skipName)
                        ? $"<color=#B8A997>↻ 跳过《{skipName}》{elapsedTag}</color>"
                        : $"<color=#B8A997>↻ 等待前序加载{elapsedTag}</color>";
                    transitionBannerText.text = $"{skipPart}  <color=#FF7022>→</color>  {queuedPart}";
                }
                else
                {
                    int remain = Mathf.Max(1, Mathf.CeilToInt(_nextSafeLoadTime - Time.realtimeSinceStartup));
                    transitionBannerText.text = $"{queuedPart}  <color=#B8A997>· 约 {remain} 秒后开始加载</color>";
                }
                return;
            }

            if (_state == StateLoading)
            {
                bool hasAudible = turntableController != null && turntableController.HasAudibleTrack();
                string loadingName = !string.IsNullOrEmpty(_loadingShortTitle)
                    ? _loadingShortTitle
                    : (turntableController != null ? TruncateShortTitle(turntableController.GetTargetTrackTitle(), 14) : "");

                if (hasAudible)
                {
                    int elapsed = GetLoadElapsedSeconds();
                    string phase = elapsed >= 12
                        ? $"<color=#B8A997>  ·  {elapsed}s（音频解析中，约需 15–20s）</color>"
                        : $"<color=#B8A997>  ·  {elapsed}s</color>";
                    transitionBannerRoot.SetActive(true);
                    transitionBannerText.text = !string.IsNullOrEmpty(loadingName)
                        ? $"<color=#FF9F5A>↻ 正在切歌：</color><color=#FAF5EC>《{loadingName}》</color>{phase}"
                        : $"<color=#FF9F5A>↻ 正在加载新曲</color>{phase}";
                }
                else
                {
                    // Cold-start or silent-skip load: main area already shows LOADING + target track
                    transitionBannerRoot.SetActive(false);
                }
                return;
            }

            transitionBannerRoot.SetActive(false);
        }

        private string GetJsonString(DataDictionary dict, string key, string fallback)
        {
            if (dict.TryGetValue(key, TokenType.String, out DataToken tok)) return tok.String;
            return fallback;
        }

        private float ParseTrackGainDb(DataDictionary dict)
        {
            if (TryGetJsonFloat(dict, "replay_gain", out float v)) return Mathf.Clamp(v, -18f, 6f);
            return 0f;
        }

        private bool TryGetJsonFloat(DataDictionary dict, string key, out float value)
        {
            if (dict.TryGetValue(key, TokenType.Double, out DataToken dTok)) { value = (float)dTok.Double; return true; }
            if (dict.TryGetValue(key, TokenType.Float, out DataToken fTok)) { value = fTok.Float; return true; }
            if (dict.TryGetValue(key, TokenType.Int, out DataToken iTok)) { value = iTok.Int; return true; }
            value = 0f;
            return false;
        }

        private int GetJsonInt(DataDictionary dict, string key, int fallback)
        {
            if (dict.TryGetValue(key, TokenType.Double, out DataToken tok)) return (int)tok.Double;
            if (dict.TryGetValue(key, TokenType.Int, out DataToken intTok)) return intTok.Int;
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

        #endregion
    }
}
