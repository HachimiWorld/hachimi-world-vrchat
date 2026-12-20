using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Hero Vinyl Turntable controller with Manual Sync and Late-Joiner restoration.
    /// Accepts any VinylRecordItem dropped into its trigger zone, spins the platter at 33.3 RPM,
    /// pivots the brass tonearm onto the disc, drives PlayerBridge (ProTV 3), and updates Now Playing UI.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class TurntableController : UdonSharpBehaviour
    {
        [Header("Animated Parts")]
        [SerializeField] private Transform platterTransform;
        [SerializeField] private Transform tonearmTransform;
        [SerializeField] private Transform vinylDiscPivot;
        [SerializeField] private Renderer vinylDiscLabelRenderer;
        [SerializeField] private AudioSource vinylDropAudio;
        [SerializeField] private ParticleSystem playingMusicMotes;
        [SerializeField] private float spinSpeedDegPerSec = 200f; // ~33.3 RPM clockwise
        [SerializeField] private float tonearmRestAngleY = -10f;
        [SerializeField] private float tonearmPlayAngleY = 14f;
        [SerializeField] private float tonearmLiftAngleDeg = 9f;

        [Header("Now Playing Display")]
        [SerializeField] private Renderer nowPlayingCoverRenderer;
        [SerializeField] private Renderer nowPlayingEaselCoverRenderer;
        [SerializeField] private Renderer[] vinylSlotHaloRenderers;
        [SerializeField] private ChartManager chartManager;
        [SerializeField] private Texture2D placeholderCoverTexture;
        [SerializeField] private Text nowPlayingEyebrowText;
        [SerializeField] private Text nowPlayingTitleText;
        [SerializeField] private Text nowPlayingSubText;
        [SerializeField] private Text randomModeButtonLabel;

        [Header("Linked Systems")]
        [SerializeField] private PlayerBridge playerBridge;

        [Header("Chart Vinyl Catalog (20 Slots)")]
        [SerializeField] private VinylRecordItem[] vinylCatalog;

        [UdonSynced] private int _activeSlot = 0;         // wall_index 0..19
        [UdonSynced] private int _activeChannel = 0;      // 0=hot, 1=recommend, 2=recent
        [UdonSynced] private int _activeBackendSlot = 0;  // 0..79 (A=0..19, B=20..39, C=40..59, D=60..79)
        [UdonSynced] private bool _isPlaying = false;
        [UdonSynced] private bool _randomMode = true;
        [UdonSynced] private bool _isRandomTrack = false;
        [UdonSynced] private bool _isCustomUrl = false;
        [UdonSynced] private int _randomSlot = -1;
        [UdonSynced] private int _trackEpoch = 0;
        [UdonSynced] private string _playingChannelLabel = "本周热榜";
        [UdonSynced] private string _playingTitle = "";
        [UdonSynced] private string _playingArtist = "";
        [UdonSynced] private string _playingOrigin = "";
        [UdonSynced] private string _playingDisplayId = "";
        [UdonSynced] private int _playingDurationSecs = 0;
        [UdonSynced] private float _playingGainDb = 0f;

        private Quaternion _platterInitRot;
        private Quaternion _tonearmInitRot;
        private Vector3 _discHomeLocalPos;
        private Vector3 _discHomeLocalScale = Vector3.one;
        private float _platterAngle;
        private float _currentSpinSpeed;
        private float _currentArmY;
        private float _currentArmLift;
        private int _dropAnimStage = 0; // 0=idle, 1=lift-out old disc, 2=drop new disc onto spindle, 3=tonearm lower
        private float _dropAnimTimer = 0f;
        private bool _hasDiscOnPlatter = false;
        private bool _dropSfxPlayed = false;
        private int[] _shuffleBag;
        private int _shuffleCursor = 0;
        private int _lastLoadedTrackEpoch = -1;
        private Texture2D _lockedCoverTexture;

        // Option A ("所听即所见"): committed audible track snapshot displayed on the big Now Playing screen
        // while a newly chosen track is still loading or queued in PlayerBridge.
        private bool _hasAudibleSnapshot = false;
        private int _audibleEpoch = -1;
        private int _audibleSlot = 0;
        private int _audibleChannel = 0;
        private int _audibleBackendSlot = 0;
        private bool _audibleIsRandom = false;
        private bool _audibleIsCustom = false;
        private string _audibleChannelLabel = "";
        private string _audibleTitle = "";
        private string _audibleArtist = "";
        private string _audibleOrigin = "";
        private string _audibleDisplayId = "";
        private int _audibleDurationSecs = 0;
        private Texture2D _audibleCoverTexture;
        private MaterialPropertyBlock _haloMpb;
        private int _haloEmissionId;
        private int _haloColorId;
        private int _haloLitSlot = -1;
        private Color _haloRestColor = new Color(0.149f, 0.118f, 0.094f, 1.0f);
        private Color _haloActiveAlbedo = new Color(1.0f, 0.56f, 0.24f, 1.0f);
        private Color _haloActiveEmission = new Color(1.0f, 0.439f, 0.133f, 1.0f);

        private void EnsureHaloMpb()
        {
            if (_haloMpb == null)
            {
                _haloMpb = new MaterialPropertyBlock();
                _haloEmissionId = VRCShader.PropertyToID("_EmissionColor");
                _haloColorId = VRCShader.PropertyToID("_Color");
            }
        }

        private void ApplyHaloSlotColor(int slotIdx, Color albedo, Color emission)
        {
            if (vinylSlotHaloRenderers == null || slotIdx < 0 || slotIdx >= vinylSlotHaloRenderers.Length) return;
            Renderer r = vinylSlotHaloRenderers[slotIdx];
            if (r == null) return;
            EnsureHaloMpb();
            r.GetPropertyBlock(_haloMpb);
            _haloMpb.SetColor(_haloColorId, albedo);
            _haloMpb.SetColor(_haloEmissionId, emission);
            r.SetPropertyBlock(_haloMpb);
        }

        public void RefreshVinylWallHalo()
        {
            if (vinylSlotHaloRenderers == null || vinylSlotHaloRenderers.Length == 0)
            {
                _haloLitSlot = -1;
                return;
            }
            int dispCh = _hasAudibleSnapshot ? _audibleChannel : _activeChannel;
            int dispSlot = _hasAudibleSnapshot ? _audibleSlot : _activeSlot;
            bool dispRandom = _hasAudibleSnapshot ? _audibleIsRandom : _isRandomTrack;
            bool dispCustom = _hasAudibleSnapshot ? _audibleIsCustom : _isCustomUrl;
            bool channelMatches = (chartManager == null || chartManager.GetActiveChannel() == dispCh);
            int targetSlot = (_isPlaying && !dispRandom && !dispCustom && channelMatches) ? dispSlot : -1;
            if (targetSlot < 0 || targetSlot >= vinylSlotHaloRenderers.Length) targetSlot = -1;

            if (_haloLitSlot >= 0 && _haloLitSlot != targetSlot)
            {
                ApplyHaloSlotColor(_haloLitSlot, _haloRestColor, Color.black);
            }
            _haloLitSlot = targetSlot;
            if (_haloLitSlot >= 0)
            {
                float breath = 1.75f + 0.65f * Mathf.Sin(Time.time * 2.6f);
                ApplyHaloSlotColor(_haloLitSlot, _haloActiveAlbedo, _haloActiveEmission * breath);
            }
        }

        public int GetLitHaloSlot() => _haloLitSlot;

        private void Start()
        {
            if (platterTransform != null) _platterInitRot = platterTransform.localRotation;
            if (tonearmTransform != null) _tonearmInitRot = tonearmTransform.localRotation;
            if (vinylDiscPivot != null)
            {
                _discHomeLocalPos = vinylDiscPivot.localPosition;
                _discHomeLocalScale = vinylDiscPivot.localScale;
                vinylDiscPivot.gameObject.SetActive(false);
            }
            _currentArmY = _isPlaying ? tonearmPlayAngleY : tonearmRestAngleY;
            _currentArmLift = _isPlaying ? 0f : tonearmLiftAngleDeg;
            EnsureHaloMpb();
            InitShuffleBag();
            ApplyArmRotation();
            RefreshVisuals();
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            // 3-stage audiophile record drop & swap ritual animation
            UpdateVinylDropAnimation(dt);

            // Belt-drive smooth RPM acceleration / deceleration
            bool discSeatedAndSpinning = _isPlaying && (_dropAnimStage == 0 || _dropAnimStage == 3);
            float targetSpin = discSeatedAndSpinning ? spinSpeedDegPerSec : 0f;
            _currentSpinSpeed = Mathf.MoveTowards(_currentSpinSpeed, targetSpin, dt * 360f);

            if (_currentSpinSpeed > 0.1f)
            {
                _platterAngle = (_platterAngle + _currentSpinSpeed * dt) % 360f;
                if (platterTransform != null)
                {
                    // Pre-multiply parent-space vertical Y rotation so the platter ALWAYS spins flat horizontally!
                    platterTransform.localRotation = Quaternion.AngleAxis(_platterAngle, Vector3.up) * _platterInitRot;
                }
                if (vinylDiscPivot != null && _hasDiscOnPlatter && _dropAnimStage == 0)
                {
                    vinylDiscPivot.localRotation = Quaternion.AngleAxis(_platterAngle, Vector3.up);
                }
            }

            if (tonearmTransform != null)
            {
                bool armShouldPlay = _isPlaying && (_dropAnimStage == 0 || _dropAnimStage == 3);
                float targetY = armShouldPlay ? tonearmPlayAngleY : tonearmRestAngleY;
                float targetLift = (_isPlaying && _dropAnimStage == 0) ? 0f : tonearmLiftAngleDeg;
                if (_dropAnimStage == 3 && _dropAnimTimer > 0.18f)
                {
                    targetLift = 0f;
                }
                _currentArmY = Mathf.Lerp(_currentArmY, targetY, dt * 6.5f);
                _currentArmLift = Mathf.Lerp(_currentArmLift, targetLift, dt * 8.0f);
                ApplyArmRotation();
            }

            if (_haloLitSlot >= 0 && vinylSlotHaloRenderers != null && _haloLitSlot < vinylSlotHaloRenderers.Length)
            {
                float breath = 1.75f + 0.65f * Mathf.Sin(Time.time * 2.6f);
                ApplyHaloSlotColor(_haloLitSlot, _haloActiveAlbedo, _haloActiveEmission * breath);
            }
        }

        private void UpdateVinylDropAnimation(float dt)
        {
            if (vinylDiscPivot == null || _dropAnimStage == 0) return;

            _dropAnimTimer += dt;
            if (_dropAnimStage == 1)
            {
                // Stage 1 (0..0.24s): Lift previous LP cleanly off the spindle and slide/fade away
                float t = Mathf.Clamp01(_dropAnimTimer / 0.24f);
                float ease = t * t;
                vinylDiscPivot.localPosition = _discHomeLocalPos + new Vector3(0f, ease * 0.12f, 0f);
                vinylDiscPivot.localRotation = Quaternion.AngleAxis(_platterAngle, Vector3.up) * Quaternion.Euler(0f, 0f, ease * 10f);
                vinylDiscPivot.localScale = _discHomeLocalScale * Mathf.Lerp(1f, 0.08f, ease);
                if (t >= 1f)
                {
                    _dropAnimStage = 2;
                    _dropAnimTimer = 0f;
                    _dropSfxPlayed = false;
                    ApplyDiscLabelTexture(_lockedCoverTexture != null ? _lockedCoverTexture : placeholderCoverTexture);
                }
            }
            else if (_dropAnimStage == 2)
            {
                // Stage 2 (0..0.42s): New 12-inch vinyl LP glides down from above onto the brass spindle with a subtle tactile settle!
                float t = Mathf.Clamp01(_dropAnimTimer / 0.42f);
                float inv = 1f - t;
                float easeOut = 1f - inv * inv * inv;
                float height = Mathf.Lerp(0.145f, 0f, easeOut);
                // Delicate 3.5mm micro-settle bounce right as the LP seats onto the felt slipmat
                if (t > 0.80f)
                {
                    float bt = (t - 0.80f) / 0.20f;
                    height += Mathf.Sin(bt * Mathf.PI) * 0.0035f;
                }
                float tilt = Mathf.Lerp(12f, 0f, easeOut);
                float scaleFactor = Mathf.Lerp(0.86f, 1.0f, Mathf.Clamp01(t * 2.2f));
                vinylDiscPivot.gameObject.SetActive(true);
                vinylDiscPivot.localPosition = _discHomeLocalPos + new Vector3(0f, height, 0f);
                vinylDiscPivot.localRotation = Quaternion.AngleAxis(_platterAngle, Vector3.up) * Quaternion.Euler(tilt * 0.5f, 0f, tilt);
                vinylDiscPivot.localScale = _discHomeLocalScale * scaleFactor;

                if (!_dropSfxPlayed && t >= 0.72f)
                {
                    _dropSfxPlayed = true;
                    if (vinylDropAudio != null && vinylDropAudio.clip != null)
                    {
                        vinylDropAudio.pitch = UnityEngine.Random.Range(0.97f, 1.03f);
                        vinylDropAudio.PlayOneShot(vinylDropAudio.clip, 0.85f);
                    }
                }

                if (t >= 1f)
                {
                    _hasDiscOnPlatter = true;
                    vinylDiscPivot.localPosition = _discHomeLocalPos;
                    vinylDiscPivot.localScale = _discHomeLocalScale;
                    vinylDiscPivot.localRotation = Quaternion.AngleAxis(_platterAngle, Vector3.up);
                    _dropAnimStage = 3;
                    _dropAnimTimer = 0f;
                }
            }
            else if (_dropAnimStage == 3)
            {
                // Stage 3 (0..0.38s): Tonearm swings over the outer groove & lowers stylus gently onto the spinning vinyl!
                vinylDiscPivot.localPosition = _discHomeLocalPos;
                vinylDiscPivot.localScale = _discHomeLocalScale;
                vinylDiscPivot.localRotation = Quaternion.AngleAxis(_platterAngle, Vector3.up);
                if (_dropAnimTimer >= 0.38f)
                {
                    _dropAnimStage = 0;
                    _dropAnimTimer = 0f;
                }
            }
        }

        private void TriggerVinylDropAnimation()
        {
            if (vinylDiscPivot == null) return;
            vinylDiscPivot.gameObject.SetActive(true);
            _dropSfxPlayed = false;
            _dropAnimTimer = 0f;
            if (_hasDiscOnPlatter)
            {
                _dropAnimStage = 1;
            }
            else
            {
                ApplyDiscLabelTexture(_lockedCoverTexture != null ? _lockedCoverTexture : placeholderCoverTexture);
                _dropAnimStage = 2;
            }
        }

        private void ApplyDiscLabelTexture(Texture2D tex)
        {
            ApplyCoverFit(vinylDiscLabelRenderer, tex);
        }

        private void ApplyCoverFit(Renderer targetRenderer, Texture2D tex)
        {
            if (targetRenderer == null || tex == null) return;
            Material mat = targetRenderer.material;
            if (mat == null) return;
            mat.mainTexture = tex;
            int w = tex.width;
            int h = tex.height;
            if (w > 0 && h > 0 && w > h)
            {
                float sx = (float)h / (float)w;
                mat.mainTextureScale = new Vector2(sx, 1f);
                mat.mainTextureOffset = new Vector2((1f - sx) * 0.5f, 0f);
            }
            else if (w > 0 && h > 0 && h > w)
            {
                float sy = (float)w / (float)h;
                mat.mainTextureScale = new Vector2(1f, sy);
                mat.mainTextureOffset = new Vector2(0f, (1f - sy) * 0.5f);
            }
            else
            {
                mat.mainTextureScale = Vector2.one;
                mat.mainTextureOffset = Vector2.zero;
            }
        }

        private void ApplyArmRotation()
        {
            if (tonearmTransform != null)
            {
                tonearmTransform.localRotation =
                    Quaternion.AngleAxis(_currentArmY, Vector3.up) *
                    Quaternion.AngleAxis(-_currentArmLift, Vector3.right) *
                    _tonearmInitRot;
            }
        }

        private float _lastAcceptTime = -10f;
        private int _lastAcceptSlot = -1;

        private void OnTriggerEnter(Collider other)
        {
            if (other == null) return;
            VinylRecordItem record = other.GetComponent<VinylRecordItem>();
            if (record == null)
            {
                record = other.GetComponentInParent<VinylRecordItem>();
            }
            if (record == null) return;
            // Only the player who owns/dropped this vinyl should trigger playback,
            // preventing all N clients in a multiplayer room from racing ChangeMedia() simultaneously!
            if (!Networking.IsOwner(record.gameObject)) return;

            AcceptDroppedVinyl(record);
        }

        /// <summary>
        /// Immediately releases & returns the grabbed wall vinyl sleeve back to its shelf slot,
        /// then triggers the 3-stage 12-inch spinning LP drop & needle-drop animation with anti-bounce debounce.
        /// </summary>
        public void AcceptDroppedVinyl(VinylRecordItem record)
        {
            if (record == null) return;

            // Always snap the square wall sleeve immediately back to its shelf so it NEVER lingers on the platter!
            record.ReturnHome();

            float now = Time.realtimeSinceStartup;
            if (record.slotIndex == _lastAcceptSlot && (now - _lastAcceptTime) < 0.75f)
            {
                return;
            }
            _lastAcceptSlot = record.slotIndex;
            _lastAcceptTime = now;

            SelectSlot(record.slotIndex);
        }

        public int GetActiveSlot()
        {
            return _activeSlot;
        }

        public bool IsPlaying()
        {
            return _isPlaying;
        }

        public bool IsRandomMode()
        {
            return _randomMode;
        }

        public bool IsPlayingRandomTrack()
        {
            return _isRandomTrack;
        }

        public int GetActiveChannel()
        {
            return _activeChannel;
        }

        public int GetActiveBackendSlot()
        {
            return _activeBackendSlot;
        }

        public int GetTrackEpoch()
        {
            return _trackEpoch;
        }

        public bool HasAudibleTrack()
        {
            return _hasAudibleSnapshot;
        }

        public string GetTargetTrackTitle()
        {
            return _playingTitle != null ? _playingTitle : "";
        }

        /// <summary>
        /// Called by PlayerBridge._TvMediaReady() when audio genuinely begins playing:
        /// atomically commits the target track metadata & cover to the main Now Playing screen.
        /// </summary>
        public void CommitPlayingTrackSnapshot()
        {
            _hasAudibleSnapshot = true;
            _audibleEpoch = _trackEpoch;
            _audibleSlot = _activeSlot;
            _audibleChannel = _activeChannel;
            _audibleBackendSlot = _activeBackendSlot;
            _audibleIsRandom = _isRandomTrack;
            _audibleIsCustom = _isCustomUrl;
            _audibleChannelLabel = _playingChannelLabel;
            _audibleTitle = _playingTitle;
            _audibleArtist = _playingArtist;
            _audibleOrigin = _playingOrigin;
            _audibleDisplayId = _playingDisplayId;
            _audibleDurationSecs = _playingDurationSecs;
            _audibleCoverTexture = _lockedCoverTexture;
            if (_audibleCoverTexture != null)
            {
                ApplyScreenCover(_audibleCoverTexture);
            }
            else if (placeholderCoverTexture != null)
            {
                ApplyScreenCover(placeholderCoverTexture);
            }
            RefreshVisuals();
        }

        /// <summary>
        /// Called when a superseded track finishes loading and is silently skipped while a newer
        /// track is queued: releases the old audible snapshot so the main screen shows LOADING for the queued track.
        /// </summary>
        public void ClearAudibleSnapshotForSilentLoad()
        {
            _hasAudibleSnapshot = false;
            _audibleEpoch = -1;
            if (_lockedCoverTexture != null)
            {
                ApplyScreenCover(_lockedCoverTexture);
            }
            else if (placeholderCoverTexture != null)
            {
                ApplyScreenCover(placeholderCoverTexture);
            }
            RefreshVisuals();
        }

        public int GetCurrentTrackDurationFallback()
        {
            if (_hasAudibleSnapshot && _audibleDurationSecs > 0) return _audibleDurationSecs;
            if (_playingDurationSecs > 0) return _playingDurationSecs;
            if (vinylCatalog != null && _activeSlot >= 0 && _activeSlot < vinylCatalog.Length && vinylCatalog[_activeSlot] != null)
            {
                return vinylCatalog[_activeSlot].durationSecs;
            }
            return 0;
        }

        private string GetChannelDisplayName(int channelIdx)
        {
            if (channelIdx == 1) return "实时推荐";
            if (channelIdx == 2) return "最新发布";
            return "本周热榜";
        }

        /// <summary>
        /// On-demand wall vinyl selection ("墙上点播"): locks the track's exact (channel, A/B backendSlot)
        /// & metadata snapshot so switching channels or clicking "换一批" NEVER causes song/title drift!
        /// </summary>
        public void SelectSlot(int slot)
        {
            if (vinylCatalog != null && vinylCatalog.Length > 0)
            {
                slot = Mathf.Clamp(slot, 0, vinylCatalog.Length - 1);
            }

            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }

            int ch = 0;
            int backendSlot = slot;
            string dispId = "";
            string title = $"No.{slot + 1:00}";
            string artist = "Hachimi World";
            string origin = "";
            int dur = 0;
            float gainDb = 0f;
            Texture2D coverTex = null;

            if (vinylCatalog != null && slot >= 0 && slot < vinylCatalog.Length && vinylCatalog[slot] != null)
            {
                VinylRecordItem item = vinylCatalog[slot];
                ch = item.boundChannel;
                backendSlot = item.boundBackendSlot;
                dispId = item.displayId != null ? item.displayId : "";
                title = !string.IsNullOrEmpty(item.trackTitle) ? item.trackTitle : title;
                artist = !string.IsNullOrEmpty(item.artistName) ? item.artistName : artist;
                origin = item.originTitle != null ? item.originTitle : "";
                dur = item.durationSecs;
                gainDb = item.gainDb;
                // CRITICAL: ONLY reuse wall cover if it genuinely belongs to THIS exact (ch, backendSlot)!
                if (item.HasFreshCoverFor(ch, backendSlot))
                {
                    coverTex = item.coverTexture;
                }
            }

            _isRandomTrack = false;
            _isCustomUrl = false;
            _randomSlot = -1;
            _activeSlot = slot;
            _activeChannel = ch;
            _activeBackendSlot = backendSlot;
            _trackEpoch++;
            _lastLoadedTrackEpoch = _trackEpoch;
            _playingChannelLabel = GetChannelDisplayName(ch);
            _playingDisplayId = dispId;
            _playingTitle = title;
            _playingArtist = artist;
            _playingOrigin = origin;
            _playingDurationSecs = dur;
            _playingGainDb = gainDb;
            if (coverTex != null)
            {
                _lockedCoverTexture = coverTex;
            }
            else
            {
                ClearNowPlayingCoverToPlaceholder();
            }
            _isPlaying = true;
            TriggerVinylDropAnimation();

            RequestSerialization();
            RefreshVisuals();

            if (playerBridge != null)
            {
                playerBridge.StageTrackGainDb(_playingGainDb);
                playerBridge.PlayChannelSlot(_activeChannel, _activeBackendSlot, _activeSlot, _playingTitle, _playingArtist);
                if (_lockedCoverTexture == null)
                {
                    // Immediately fetch via dedicated Now Playing downloader (zero waiting behind 20-cover wall queue!)
                    playerBridge.LoadChannelSlotCover(_activeChannel, _activeBackendSlot);
                }
                else
                {
                    // Cancel any slower in-flight cover request from a previous track so it can never overwrite this one!
                    playerBridge.CancelPendingNowPlayingCover();
                }
            }
        }

        public void ToggleRandomMode()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _randomMode = !_randomMode;
            if (_randomMode)
            {
                ReshuffleBag(_activeSlot);
            }
            RequestSerialization();
            RefreshVisuals();
        }

        public void TogglePlayPause()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _isPlaying = !_isPlaying;
            RequestSerialization();
            RefreshVisuals();

            if (playerBridge != null)
            {
                if (_isPlaying && _isRandomTrack && _randomSlot >= 0)
                {
                    playerBridge.SetPlayingRandom(_randomSlot, _playingTitle, _playingArtist);
                }
                else
                {
                    playerBridge.SetPlayingChannel(_isPlaying, _activeChannel, _activeBackendSlot, _activeSlot, _playingTitle, _playingArtist);
                }
            }
        }

        public void NextTrack()
        {
            if (_randomMode)
            {
                PlayNextRandom();
                return;
            }
            if (vinylCatalog == null || vinylCatalog.Length == 0) return;
            SelectSlot((_activeSlot + 1) % vinylCatalog.Length);
        }

        public void PrevTrack()
        {
            if (_randomMode && _isRandomTrack)
            {
                PlayNextRandom();
                return;
            }
            if (vinylCatalog == null || vinylCatalog.Length == 0) return;
            SelectSlot((_activeSlot - 1 + vinylCatalog.Length) % vinylCatalog.Length);
        }

        /// <summary>
        /// True random rotation: tries full-catalog backend gateway (/vrc/random/next?world=vinyl_lounge&slot={0..7}) first,
        /// and seamlessly falls back to a non-repeating Fisher-Yates shuffle bag if backend is not yet live.
        /// </summary>
        public void PlayNextRandom()
        {
            if (playerBridge != null && playerBridge.TryRequestFullCatalogRandom())
            {
                return;
            }
            SelectRandomWallSlot();
        }

        public void SelectRandomWallSlot()
        {
            if (vinylCatalog == null || vinylCatalog.Length == 0) return;
            int len = vinylCatalog.Length;
            if (_shuffleBag == null || _shuffleBag.Length != len)
            {
                InitShuffleBag();
            }
            if (_shuffleCursor >= len)
            {
                ReshuffleBag(_activeSlot);
            }

            int picked = _shuffleBag[_shuffleCursor];
            _shuffleCursor++;
            if (picked == _activeSlot && len > 1)
            {
                if (_shuffleCursor >= len)
                {
                    ReshuffleBag(_activeSlot);
                }
                picked = _shuffleBag[_shuffleCursor];
                _shuffleCursor++;
            }

            SelectSlot(picked);
        }

        public void ApplyFullCatalogRandomTrack(int randomSlot, string displayId, string title, string artist, string origin, int durationSecs, float gainDb)
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _isRandomTrack = true;
            _isCustomUrl = false;
            _randomSlot = randomSlot;
            _trackEpoch++;
            _lastLoadedTrackEpoch = _trackEpoch;
            _playingChannelLabel = "全站随机电台";
            _playingDisplayId = displayId != null ? displayId : "";
            _playingTitle = !string.IsNullOrEmpty(title) ? title : "全库随机曲目";
            _playingArtist = !string.IsNullOrEmpty(artist) ? artist : "Hachimi World";
            _playingOrigin = origin != null ? origin : "";
            _playingDurationSecs = durationSecs;
            _playingGainDb = Mathf.Clamp(gainDb, -18f, 6f);
            ClearNowPlayingCoverToPlaceholder();
            _isPlaying = true;
            TriggerVinylDropAnimation();

            RequestSerialization();
            RefreshVisuals();

            if (playerBridge != null)
            {
                playerBridge.StageTrackGainDb(_playingGainDb);
                playerBridge.PlayRandomSlot(randomSlot, _playingTitle, _playingArtist);
                playerBridge.LoadRandomCover(randomSlot);
            }
        }

        public void SetCustomUrlPlaying(string urlHint)
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _isRandomTrack = false;
            _isCustomUrl = true;
            _randomSlot = -1;
            _trackEpoch++;
            _lastLoadedTrackEpoch = _trackEpoch;
            _playingChannelLabel = "链接点歌";
            _playingDisplayId = "CUSTOM";

            string cleanHint = "外部链接点播";
            if (!string.IsNullOrEmpty(urlHint))
            {
                string trimmed = urlHint.Trim();
                int proto = trimmed.IndexOf("://");
                if (proto >= 0 && proto + 3 < trimmed.Length)
                {
                    trimmed = trimmed.Substring(proto + 3);
                }
                if (trimmed.Length > 34)
                {
                    trimmed = trimmed.Substring(0, 31) + "...";
                }
                if (!string.IsNullOrEmpty(trimmed))
                {
                    cleanHint = trimmed;
                }
            }

            _playingTitle = cleanHint;
            _playingArtist = (Networking.LocalPlayer != null && !string.IsNullOrEmpty(Networking.LocalPlayer.displayName))
                ? Networking.LocalPlayer.displayName
                : "现场点歌";
            _playingOrigin = "外部音视频直链";
            _playingDurationSecs = 0;
            _playingGainDb = 0f;
            ClearNowPlayingCoverToPlaceholder();
            _isPlaying = true;
            TriggerVinylDropAnimation();

            RequestSerialization();
            RefreshVisuals();
            if (playerBridge != null)
            {
                playerBridge.CancelPendingNowPlayingCover();
                playerBridge.StageTrackGainDb(0f);
            }
        }

        public bool IsPlayingCustomUrl()
        {
            return _isCustomUrl;
        }

        public void ReplayCurrentTrack()
        {
            if (playerBridge == null) return;
            _isPlaying = true;
            RefreshVisuals();
            if (_isCustomUrl)
            {
                playerBridge.ReloadCurrent();
            }
            else if (_isRandomTrack && _randomSlot >= 0)
            {
                playerBridge.StageTrackGainDb(_playingGainDb);
                playerBridge.PlayRandomSlot(_randomSlot, _playingTitle, _playingArtist);
            }
            else
            {
                playerBridge.StageTrackGainDb(_playingGainDb);
                playerBridge.PlayChannelSlot(_activeChannel, _activeBackendSlot, _activeSlot, _playingTitle, _playingArtist);
            }
        }

        private void ApplyScreenCover(Texture2D tex)
        {
            if (tex == null) return;
            if (nowPlayingCoverRenderer != null)
            {
                ApplyCoverFit(nowPlayingCoverRenderer, tex);
            }
            if (nowPlayingEaselCoverRenderer != null)
            {
                ApplyCoverFit(nowPlayingEaselCoverRenderer, tex);
            }
            if (_dropAnimStage != 1)
            {
                ApplyDiscLabelTexture(tex);
            }
        }

        private void ClearNowPlayingCoverToPlaceholder()
        {
            _lockedCoverTexture = null;
            // Under Option A, keep the currently audible song's cover on screen while the new track loads!
            if (_hasAudibleSnapshot) return;
            if (placeholderCoverTexture != null)
            {
                ApplyScreenCover(placeholderCoverTexture);
            }
        }

        public void ApplyLockedCoverTexture(Texture2D tex)
        {
            if (tex == null) return;
            _lockedCoverTexture = tex;
            if (!_hasAudibleSnapshot || _audibleEpoch == _trackEpoch)
            {
                if (_hasAudibleSnapshot) _audibleCoverTexture = tex;
                ApplyScreenCover(tex);
            }
        }

        /// <summary>
        /// Called by ChartManager when a wall cover finishes loading. Updates Now Playing ONLY if
        /// the currently playing or target track matches the exact (channelIdx, backendSlot).
        /// </summary>
        public void OnWallCoverLoaded(int channelIdx, int backendSlot, Texture2D tex)
        {
            if (tex == null) return;
            if (!_isRandomTrack && _activeChannel == channelIdx && _activeBackendSlot == backendSlot)
            {
                ApplyLockedCoverTexture(tex);
            }
            if (_hasAudibleSnapshot && !_audibleIsRandom && _audibleChannel == channelIdx && _audibleBackendSlot == backendSlot)
            {
                _audibleCoverTexture = tex;
                ApplyScreenCover(tex);
            }
        }

        /// <summary>
        /// Hydrates locked playing metadata if a track started before its initial channel list arrived.
        /// </summary>
        public void OnWallTrackMetadataHydrated(int channelIdx, int backendSlot, string dispId, string title, string artist, string origin, int durationSecs, float gainDb)
        {
            if (_isRandomTrack) return;
            bool changed = false;
            if (_activeChannel == channelIdx && _activeBackendSlot == backendSlot)
            {
                if (Mathf.Abs(gainDb - _playingGainDb) > 0.05f)
                {
                    _playingGainDb = Mathf.Clamp(gainDb, -18f, 6f);
                    if (playerBridge != null) playerBridge.UpdateHydratedGainDb(_playingGainDb, _trackEpoch);
                }
                if (string.IsNullOrEmpty(_playingDisplayId))
                {
                    _playingDisplayId = dispId != null ? dispId : "";
                    if (!string.IsNullOrEmpty(title)) _playingTitle = title;
                    if (!string.IsNullOrEmpty(artist)) _playingArtist = artist;
                    _playingOrigin = origin != null ? origin : "";
                    _playingDurationSecs = durationSecs;
                    changed = true;
                }
            }
            if (_hasAudibleSnapshot && !_audibleIsRandom && _audibleChannel == channelIdx && _audibleBackendSlot == backendSlot && string.IsNullOrEmpty(_audibleDisplayId))
            {
                _audibleDisplayId = dispId != null ? dispId : "";
                if (!string.IsNullOrEmpty(title)) _audibleTitle = title;
                if (!string.IsNullOrEmpty(artist)) _audibleArtist = artist;
                _audibleOrigin = origin != null ? origin : "";
                _audibleDurationSecs = durationSecs;
                changed = true;
            }
            if (changed) RefreshVisuals();
        }

        private void InitShuffleBag()
        {
            int len = vinylCatalog != null ? vinylCatalog.Length : 0;
            if (len <= 0) return;
            _shuffleBag = new int[len];
            for (int i = 0; i < len; i++)
            {
                _shuffleBag[i] = i;
            }
            ReshuffleBag(-1);
        }

        private void ReshuffleBag(int avoidFirst)
        {
            if (_shuffleBag == null || _shuffleBag.Length <= 1)
            {
                _shuffleCursor = 0;
                return;
            }
            int len = _shuffleBag.Length;
            for (int i = len - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                int tmp = _shuffleBag[i];
                _shuffleBag[i] = _shuffleBag[j];
                _shuffleBag[j] = tmp;
            }
            if (avoidFirst >= 0 && _shuffleBag[0] == avoidFirst)
            {
                int swapIdx = UnityEngine.Random.Range(1, len);
                int tmp = _shuffleBag[0];
                _shuffleBag[0] = _shuffleBag[swapIdx];
                _shuffleBag[swapIdx] = tmp;
            }
            _shuffleCursor = 0;
        }

        /// <summary>
        /// Called locally by PlayerBridge when ProTV changes play/pause state so the platter
        /// and tonearm match actual playback without re-triggering network commands.
        /// </summary>
        public void SyncVisualPlayState(bool playing)
        {
            if (_isPlaying == playing) return;
            _isPlaying = playing;
            RefreshVisuals();
        }

        public override void OnDeserialization()
        {
            if (_trackEpoch != _lastLoadedTrackEpoch)
            {
                _lastLoadedTrackEpoch = _trackEpoch;
                if (playerBridge != null)
                {
                    playerBridge.OnRemoteTrackChanged(_trackEpoch, _playingGainDb);
                }
                if (_isCustomUrl)
                {
                    ClearNowPlayingCoverToPlaceholder();
                }
                else if (_isRandomTrack && _randomSlot >= 0)
                {
                    ClearNowPlayingCoverToPlaceholder();
                    if (playerBridge != null) playerBridge.LoadRandomCover(_randomSlot);
                }
                else
                {
                    // Reuse matching wall cover ONLY if genuinely fresh for this exact (channel, backendSlot)!
                    Texture2D wallTex = null;
                    if (vinylCatalog != null && _activeSlot >= 0 && _activeSlot < vinylCatalog.Length && vinylCatalog[_activeSlot] != null)
                    {
                        VinylRecordItem wi = vinylCatalog[_activeSlot];
                        if (wi.HasFreshCoverFor(_activeChannel, _activeBackendSlot))
                        {
                            wallTex = wi.coverTexture;
                        }
                    }
                    if (wallTex != null)
                    {
                        _lockedCoverTexture = wallTex;
                    }
                    else
                    {
                        ClearNowPlayingCoverToPlaceholder();
                        if (playerBridge != null && _activeBackendSlot >= 0)
                        {
                            playerBridge.LoadChannelSlotCover(_activeChannel, _activeBackendSlot);
                        }
                    }
                }

                if (_isPlaying)
                {
                    TriggerVinylDropAnimation();
                }
            }
            else if (playerBridge != null)
            {
                playerBridge.UpdateHydratedGainDb(_playingGainDb, _trackEpoch);
            }
            RefreshVisuals();
        }

        public void RefreshVisuals()
        {
            RefreshVinylWallHalo();
            if (playingMusicMotes != null)
            {
                if (_isPlaying && !playingMusicMotes.isPlaying) playingMusicMotes.Play();
                else if (!_isPlaying && playingMusicMotes.isPlaying) playingMusicMotes.Stop();
            }
            if (randomModeButtonLabel != null)
            {
                randomModeButtonLabel.text = _randomMode ? "随机轮播" : "顺序连播";
            }

            // Option A ("所听即所见"): show the currently audible track snapshot while another track loads,
            // or show the target track with LOADING tag on cold-start / silent-skip transitions.
            bool useAudible = _hasAudibleSnapshot;
            bool isLoadingOrQueued = playerBridge != null && playerBridge.IsLoadingOrQueued();
            string stateTag = (!useAudible && isLoadingOrQueued)
                ? "↻  LOADING"
                : (_isPlaying ? "▶  NOW PLAYING" : "⏸  READY / PAUSED");

            bool dispCustom = useAudible ? _audibleIsCustom : _isCustomUrl;
            bool dispRandom = useAudible ? _audibleIsRandom : _isRandomTrack;
            int dispSlot = useAudible ? _audibleSlot : _activeSlot;
            int dispCh = useAudible ? _audibleChannel : _activeChannel;
            string dispChLabel = useAudible ? _audibleChannelLabel : _playingChannelLabel;
            string dispTitle = useAudible ? _audibleTitle : _playingTitle;
            string dispArtist = useAudible ? _audibleArtist : _playingArtist;
            string dispOrigin = useAudible ? _audibleOrigin : _playingOrigin;
            string dispId = useAudible ? _audibleDisplayId : _playingDisplayId;
            Texture2D dispCover = useAudible ? _audibleCoverTexture : _lockedCoverTexture;

            if (dispCustom)
            {
                if (nowPlayingEyebrowText != null)
                {
                    nowPlayingEyebrowText.text = $"{stateTag}   ·   链接点歌";
                }
                if (nowPlayingTitleText != null)
                {
                    nowPlayingTitleText.text = string.IsNullOrEmpty(dispTitle) ? "外部链接点播" : dispTitle;
                }
                if (nowPlayingSubText != null)
                {
                    nowPlayingSubText.text = $"<color=#F4EDE2>{dispArtist}</color>   <color=#787066>/</color>   {dispOrigin}   <color=#FF8A42>CUSTOM URL</color>";
                }
                return;
            }

            if (dispRandom)
            {
                if (dispCover != null)
                {
                    ApplyScreenCover(dispCover);
                }
                if (nowPlayingEyebrowText != null)
                {
                    nowPlayingEyebrowText.text = $"{stateTag}   ·   全站随机电台";
                }
                if (nowPlayingTitleText != null)
                {
                    nowPlayingTitleText.text = dispTitle;
                }
                if (nowPlayingSubText != null)
                {
                    string originPart = string.IsNullOrEmpty(dispOrigin) ? "原创" : dispOrigin;
                    string idPart = string.IsNullOrEmpty(dispId) ? "" : $"   <color=#FF8A42>{dispId}</color>";
                    nowPlayingSubText.text = $"<color=#F4EDE2>{dispArtist}</color>   <color=#787066>/</color>   原曲：{originPart}{idPart}";
                }
                return;
            }

            // Use locked track snapshot (immune to wall channel switching & A/B/C/D buffer flips!)
            if (!string.IsNullOrEmpty(dispTitle))
            {
                if (dispCover != null)
                {
                    ApplyScreenCover(dispCover);
                }
                string chTag = string.IsNullOrEmpty(dispChLabel) ? GetChannelDisplayName(dispCh) : dispChLabel;
                if (nowPlayingEyebrowText != null)
                {
                    nowPlayingEyebrowText.text = $"{stateTag}   ·   {chTag}   ·   NO.{dispSlot + 1:00}";
                }
                if (nowPlayingTitleText != null)
                {
                    nowPlayingTitleText.text = dispTitle;
                }
                if (nowPlayingSubText != null)
                {
                    string originPart = string.IsNullOrEmpty(dispOrigin) ? "原创" : dispOrigin;
                    string idPart = string.IsNullOrEmpty(dispId) ? "" : $"   <color=#FF8A42>{dispId}</color>";
                    nowPlayingSubText.text = $"<color=#F4EDE2>{dispArtist}</color>   <color=#787066>/</color>   原曲：{originPart}{idPart}";
                }
                return;
            }

            // Initial pre-playback fallback before first track is chosen
            if (vinylCatalog == null || vinylCatalog.Length == 0) return;
            int clamped = Mathf.Clamp(_activeSlot, 0, vinylCatalog.Length - 1);
            VinylRecordItem item = vinylCatalog[clamped];
            if (item == null) return;

            if (item.HasFreshCoverFor(item.boundChannel, item.boundBackendSlot))
            {
                if (nowPlayingCoverRenderer != null) ApplyCoverFit(nowPlayingCoverRenderer, item.coverTexture);
                if (nowPlayingEaselCoverRenderer != null) ApplyCoverFit(nowPlayingEaselCoverRenderer, item.coverTexture);
            }
            else if (placeholderCoverTexture != null)
            {
                if (nowPlayingCoverRenderer != null) ApplyCoverFit(nowPlayingCoverRenderer, placeholderCoverTexture);
                if (nowPlayingEaselCoverRenderer != null) ApplyCoverFit(nowPlayingEaselCoverRenderer, placeholderCoverTexture);
            }
            if (nowPlayingEyebrowText != null)
            {
                string modeLabel = _randomMode ? "随机轮播" : "顺序连播";
                nowPlayingEyebrowText.text = $"{stateTag}   ·   {modeLabel}   ·   NO.{clamped + 1:00}";
            }
            if (nowPlayingTitleText != null)
            {
                nowPlayingTitleText.text = item.trackTitle;
            }
            if (nowPlayingSubText != null)
            {
                string originPart = string.IsNullOrEmpty(item.originTitle) ? "原创" : item.originTitle;
                string idPart = string.IsNullOrEmpty(item.displayId) ? "" : $"   <color=#FF8A42>{item.displayId}</color>";
                nowPlayingSubText.text = $"<color=#F4EDE2>{item.artistName}</color>   <color=#787066>/</color>   原曲：{originPart}{idPart}";
            }
        }
    }
}
