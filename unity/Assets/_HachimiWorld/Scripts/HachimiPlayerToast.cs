using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Local head-tracked broadcast Toast HUD for player join / leave notifications,
    /// paired with a crisp '叮' chime sliced from 叮咚鸡 (Sfx_PlayerToast_Ding.wav).
    /// Works identically on Desktop PC, PC VR (Single-Pass Instanced), and Quest/Android.
    /// Zero network sync needed — VRChat delivers OnPlayerJoined / OnPlayerLeft locally to every client.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiPlayerToast : UdonSharpBehaviour
    {
        private const int QueueCapacity = 16;

        [Header("HUD Rig & Visuals")]
        [SerializeField] private GameObject hudRoot;
        [SerializeField] private Image cardBackgroundImage;
        [SerializeField] private Image accentBarImage;
        [SerializeField] private Text iconGlyphText;
        [SerializeField] private Text mainLineText;
        [SerializeField] private Text subLineText;

        [Header("DingDongJi '叮' Chime Audio (2D Local)")]
        [SerializeField] private AudioSource chimeAudio;
        [SerializeField] private AudioClip dingClip;
        [SerializeField] private float joinVolume = 0.56f;
        [SerializeField] private float leaveVolume = 0.42f;
        [SerializeField] private float joinPitch = 1.00f;
        [SerializeField] private float leavePitch = 0.88f;

        [Header("Timing & Placement")]
        [SerializeField] private float fadeInSeconds = 0.24f;
        [SerializeField] private float holdSeconds = 3.20f;
        [SerializeField] private float fadeOutSeconds = 0.36f;
        [SerializeField] private float desktopDistance = 0.72f;
        [SerializeField] private float desktopOffsetY = 0.335f;
        [SerializeField] private float vrDistance = 0.84f;
        [SerializeField] private float vrOffsetY = 0.285f;
        [SerializeField] private float startupQuietSeconds = 3.2f;
        [SerializeField] private float welcomeDelaySeconds = 1.6f;

        private VRCPlayerApi _localPlayer;
        private bool _broadcastReady = false;
        private bool _isActive = false;
        private bool _activeIsJoin = true;
        private float _activeTimer = 0f;
        private float _lastChimeTime = -10f;
        private Quaternion _smoothHeadRot = Quaternion.identity;
        private bool _hasSmoothRot = false;

        // Ring buffer FIFO queue for burst joins / leaves (zero heap allocations)
        private string[] _qMain;
        private string[] _qSub;
        private bool[] _qIsJoin;
        private int _qHead = 0;
        private int _qTail = 0;
        private int _qCount = 0;

        // Locked Hachimi Vinyl Lounge palette (Style B: Minimal Floating Subtitle)
        private readonly Color _joinAccentColor  = new Color(1.000f, 0.494f, 0.196f, 1.0f); // #FF7E32 Warm Orange Diamond
        private readonly Color _leaveAccentColor = new Color(0.580f, 0.765f, 0.243f, 1.0f); // #94C33E Fresh Green Diamond
        private readonly Color _joinMainColor    = new Color(0.988f, 0.965f, 0.925f, 1.0f); // #FCF6EC Crisp Warm Cream
        private readonly Color _leaveMainColor   = new Color(0.910f, 0.882f, 0.835f, 1.0f); // #E8E1D5 Soft Warm Cream
        private readonly Color _subTextColor     = new Color(0.855f, 0.800f, 0.729f, 0.92f); // #DACCB9 Warm Champagne Muted

        private void Start()
        {
            _localPlayer = Networking.LocalPlayer;
            _qMain = new string[QueueCapacity];
            _qSub = new string[QueueCapacity];
            _qIsJoin = new bool[QueueCapacity];

            if (hudRoot != null)
            {
                hudRoot.SetActive(false);
            }
            ApplyAlpha(0f);

            // Delay remote broadcast slightly so joining an already-occupied room doesn't burst 20 toasts.
            SendCustomEventDelayedSeconds(nameof(ShowLocalWelcomeToast), welcomeDelaySeconds);
            SendCustomEventDelayedSeconds(nameof(EnableBroadcast), startupQuietSeconds);
        }

        public void EnableBroadcast()
        {
            _broadcastReady = true;
        }

        public void ShowLocalWelcomeToast()
        {
            string name = (_localPlayer != null && _localPlayer.IsValid() && !string.IsNullOrEmpty(_localPlayer.displayName))
                ? TruncateVisualWidth(_localPlayer.displayName, 18)
                : "访客";
            int count = Mathf.Max(1, VRCPlayerApi.GetPlayerCount());
            EnqueueToast($"{name} 加入了房间", $"当前在线 {count} 人", true);
        }

        public override void OnPlayerJoined(VRCPlayerApi player)
        {
            if (!_broadcastReady) return;
            if (!Utilities.IsValid(player) || player.isLocal) return;

            string name = !string.IsNullOrEmpty(player.displayName)
                ? TruncateVisualWidth(player.displayName, 18)
                : "新访客";
            int count = Mathf.Max(1, VRCPlayerApi.GetPlayerCount());
            EnqueueToast($"{name} 加入了房间", $"当前在线 {count} 人", true);
        }

        public override void OnPlayerLeft(VRCPlayerApi player)
        {
            if (!_broadcastReady) return;
            if (player == null || player.isLocal) return;

            string rawName = player.displayName;
            string name = !string.IsNullOrEmpty(rawName)
                ? TruncateVisualWidth(rawName, 18)
                : "一位访客";
            // During OnPlayerLeft, GetPlayerCount() may still include the leaving player on the same frame.
            int remain = Mathf.Max(1, VRCPlayerApi.GetPlayerCount() - 1);
            EnqueueToast($"{name} 离开了房间", $"当前在线 {remain} 人", false);
        }

        public void EnqueueToast(string mainLine, string subLine, bool isJoin)
        {
            if (_qMain == null) return;
            if (_qCount >= QueueCapacity)
            {
                // Drop oldest queued entry if room has an extreme burst
                _qHead = (_qHead + 1) % QueueCapacity;
                _qCount--;
            }
            _qMain[_qTail] = mainLine;
            _qSub[_qTail] = subLine;
            _qIsJoin[_qTail] = isJoin;
            _qTail = (_qTail + 1) % QueueCapacity;
            _qCount++;

            if (!_isActive)
            {
                StartNextQueuedToast();
            }
        }

        private void StartNextQueuedToast()
        {
            if (_qCount <= 0)
            {
                _isActive = false;
                _hasSmoothRot = false;
                if (hudRoot != null && hudRoot.activeSelf)
                {
                    hudRoot.SetActive(false);
                }
                return;
            }

            string mainLine = _qMain[_qHead];
            string subLine = _qSub[_qHead];
            bool isJoin = _qIsJoin[_qHead];
            _qHead = (_qHead + 1) % QueueCapacity;
            _qCount--;

            _isActive = true;
            _activeIsJoin = isJoin;
            _activeTimer = 0f;
            _hasSmoothRot = false;

            if (mainLineText != null) mainLineText.text = mainLine;
            if (subLineText != null) subLineText.text = subLine;
            if (iconGlyphText != null) iconGlyphText.text = "";

            if (hudRoot != null && !hudRoot.activeSelf)
            {
                hudRoot.SetActive(true);
            }
            ApplyAlpha(0f);
            PlayDingChime(isJoin);
        }

        private void PlayDingChime(bool isJoin)
        {
            if (chimeAudio == null || dingClip == null) return;
            float now = Time.realtimeSinceStartup;
            if (now - _lastChimeTime < 0.42f) return;
            _lastChimeTime = now;

            chimeAudio.pitch = isJoin ? joinPitch : leavePitch;
            chimeAudio.PlayOneShot(dingClip, isJoin ? joinVolume : leaveVolume);
        }

        private void LateUpdate()
        {
            if (!_isActive || hudRoot == null) return;

            float dt = Time.deltaTime;
            _activeTimer += dt;

            float totalDur = fadeInSeconds + holdSeconds + fadeOutSeconds;
            if (_activeTimer >= totalDur)
            {
                StartNextQueuedToast();
                return;
            }

            // Compute smooth fade & gentle slide-down / float-up motion
            float alpha = 1f;
            float slideOffsetY = 0f;
            if (_activeTimer < fadeInSeconds)
            {
                float t = Mathf.Clamp01(_activeTimer / Mathf.Max(0.01f, fadeInSeconds));
                float inv = 1f - t;
                float easeOut = 1f - inv * inv * inv;
                alpha = easeOut;
                slideOffsetY = Mathf.Lerp(0.024f, 0f, easeOut);
            }
            else if (_activeTimer > fadeInSeconds + holdSeconds)
            {
                float t = Mathf.Clamp01((_activeTimer - fadeInSeconds - holdSeconds) / Mathf.Max(0.01f, fadeOutSeconds));
                float easeIn = t * t;
                alpha = 1f - easeIn;
                slideOffsetY = Mathf.Lerp(0f, 0.018f, easeIn);
            }

            ApplyAlpha(alpha);

            if (_localPlayer != null && _localPlayer.IsValid())
            {
                VRCPlayerApi.TrackingData head = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
                bool inVr = _localPlayer.IsUserInVR();
                float dist = inVr ? vrDistance : desktopDistance;
                float baseY = inVr ? vrOffsetY : desktopOffsetY;

                if (!_hasSmoothRot)
                {
                    _smoothHeadRot = head.rotation;
                    _hasSmoothRot = true;
                }
                else
                {
                    // Gentle rotational follow in VR for comfort; crisp & responsive on Desktop
                    float followRate = inVr ? 8.5f : 18.0f;
                    _smoothHeadRot = Quaternion.Slerp(_smoothHeadRot, head.rotation, 1f - Mathf.Exp(-followRate * dt));
                }

                hudRoot.transform.position = head.position + _smoothHeadRot * new Vector3(0f, baseY + slideOffsetY, dist);
                hudRoot.transform.rotation = _smoothHeadRot;
            }
        }

        private void ApplyAlpha(float alpha)
        {
            alpha = Mathf.Clamp01(alpha);
            Color accent = _activeIsJoin ? _joinAccentColor : _leaveAccentColor;
            Color mainCol = _activeIsJoin ? _joinMainColor : _leaveMainColor;

            if (cardBackgroundImage != null)
            {
                cardBackgroundImage.color = new Color(1f, 1f, 1f, alpha);
            }
            if (accentBarImage != null)
            {
                accentBarImage.color = new Color(accent.r, accent.g, accent.b, alpha);
            }
            if (iconGlyphText != null)
            {
                iconGlyphText.color = new Color(accent.r, accent.g, accent.b, alpha);
            }
            if (mainLineText != null)
            {
                mainLineText.color = new Color(mainCol.r, mainCol.g, mainCol.b, alpha);
            }
            if (subLineText != null)
            {
                subLineText.color = new Color(_subTextColor.r, _subTextColor.g, _subTextColor.b, _subTextColor.a * alpha);
            }
        }

        private string TruncateVisualWidth(string s, int maxUnits)
        {
            if (string.IsNullOrEmpty(s)) return "";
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
    }
}
