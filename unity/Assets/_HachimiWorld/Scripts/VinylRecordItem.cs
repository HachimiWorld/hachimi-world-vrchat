using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.Components;

namespace HachimiWorld
{
    /// <summary>
    /// Attached to each grabbable Vinyl Record on the Top 20 Wall.
    /// Holds live chart metadata, drives its wall shelf nameplate + in-hand pickup info card,
    /// supports one-click QuickPlay from its shelf button, and auto-returns home if dropped.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
    public class VinylRecordItem : UdonSharpBehaviour
    {
        [Header("Chart Slot Metadata")]
        public int slotIndex;
        public int boundChannel = 0;      // 0=hot, 1=recommend, 2=recent
        public int boundBackendSlot = 0;  // 0..79 (A=0..19, B=20..39, C=40..59, D=60..79)
        public string displayId = "";
        public string trackTitle = "Hachimi Midnight Groove";
        public string artistName = "Hachimi Artist";
        public string originTitle = "Original Mix";
        public int durationSecs = 0;
        public int playCount = 0;
        public float gainDb = 0f;
        public string coverRev = "";
        public int coverChannel = -1;
        public int coverBackendSlot = -1;
        public Texture2D coverTexture;
        public Texture2D placeholderCoverTexture;
        public Renderer coverRenderer;

        [Header("Shelf Nameplate & In-Hand Card")]
        public Text shelfTitleText;
        public Text shelfArtistText;
        public GameObject pickupInfoCard;
        public Text pickupCardText;
        public TurntableController turntableController;

        [Header("Return Home")]
        [SerializeField] private float autoReturnSeconds = 60f;

        private Vector3 _homePos;
        private Quaternion _homeRot;
        private bool _isHeld;
        private bool _onTurntable;
        private float _dropTimer;

        private void Start()
        {
            _homePos = transform.position;
            _homeRot = transform.rotation;
            if (pickupInfoCard != null) pickupInfoCard.SetActive(false);
            if (coverRenderer != null && coverTexture != null)
            {
                ApplyCoverFit(coverRenderer, coverTexture);
            }
            RefreshLabels();
        }

        public override void OnPickup()
        {
            _isHeld = true;
            _onTurntable = false;
            _dropTimer = 0f;
            if (pickupInfoCard != null) pickupInfoCard.SetActive(true);
        }

        public override void OnDrop()
        {
            _isHeld = false;
            _dropTimer = 0f;
            if (pickupInfoCard != null) pickupInfoCard.SetActive(false);
            CheckDroppedNearTurntable();
        }

        public void CheckDroppedNearTurntable()
        {
            if (turntableController != null)
            {
                float distToDeck = Vector3.Distance(transform.position, turntableController.transform.position);
                if (distToDeck <= 0.65f)
                {
                    turntableController.AcceptDroppedVinyl(this);
                }
            }
        }

        public void QuickPlayThisVinyl()
        {
            if (turntableController != null)
            {
                turntableController.SelectSlot(slotIndex);
            }
        }

        public void SetOnTurntable(bool active)
        {
            _onTurntable = active;
            _dropTimer = 0f;
            if (active && pickupInfoCard != null) pickupInfoCard.SetActive(false);
        }

        public void ApplyChartMetadata(string dispId, string title, string artist, string origin, int durSecs, int plays)
        {
            ApplyChannelMetadata(0, slotIndex, dispId, title, artist, origin, durSecs, plays);
        }

        public void ApplyChannelMetadata(int channelIdx, int backendSlot, string dispId, string title, string artist, string origin, int durSecs, int plays)
        {
            ApplyChannelMetadataWithGain(channelIdx, backendSlot, dispId, title, artist, origin, durSecs, plays, 0f);
        }

        public void ApplyChannelMetadataWithGain(int channelIdx, int backendSlot, string dispId, string title, string artist, string origin, int durSecs, int plays, float trackGainDb)
        {
            bool slotChanged = boundChannel != channelIdx || boundBackendSlot != backendSlot ||
                               (!string.IsNullOrEmpty(dispId) && displayId != dispId);
            boundChannel = channelIdx;
            boundBackendSlot = backendSlot;
            displayId = dispId != null ? dispId : "";
            if (!string.IsNullOrEmpty(title)) trackTitle = title;
            if (!string.IsNullOrEmpty(artist)) artistName = artist;
            originTitle = origin != null ? origin : "";
            durationSecs = durSecs;
            playCount = plays;
            gainDb = Mathf.Clamp(trackGainDb, -18f, 6f);

            // Immediately invalidate stale cover from previous channel/batch so a wrong song's art NEVER pairs with new metadata!
            if (slotChanged || !HasFreshCoverFor(channelIdx, backendSlot))
            {
                coverChannel = -1;
                coverBackendSlot = -1;
                coverRev = "";
                coverTexture = null;
                if (coverRenderer != null && placeholderCoverTexture != null)
                {
                    ApplyCoverFit(coverRenderer, placeholderCoverTexture);
                }
            }
            RefreshLabels();
        }

        public bool HasFreshCoverFor(int ch, int backendSlot)
        {
            return coverTexture != null &&
                   !string.IsNullOrEmpty(coverRev) &&
                   coverChannel == ch &&
                   coverBackendSlot == backendSlot;
        }

        public void ApplyCoverTexture(Texture2D tex, string rev)
        {
            ApplyCoverTextureForSlot(boundChannel, boundBackendSlot, tex, rev);
        }

        public void ApplyCoverTextureForSlot(int ch, int backendSlot, Texture2D tex, string rev)
        {
            if (tex == null) return;
            // Reject stale async downloads that arrived after this wall slot already switched channel/buffer!
            if (ch != boundChannel || backendSlot != boundBackendSlot) return;
            coverChannel = ch;
            coverBackendSlot = backendSlot;
            coverTexture = tex;
            coverRev = !string.IsNullOrEmpty(rev) ? rev : $"loaded_{ch}_{backendSlot}";
            if (coverRenderer != null)
            {
                ApplyCoverFit(coverRenderer, tex);
            }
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

        private void RefreshLabels()
        {
            int rank = slotIndex + 1;
            string rankStr = rank < 10 ? "0" + rank : rank.ToString();
            string shortTitle = trackTitle != null && trackTitle.Length > 13
                ? trackTitle.Substring(0, 12) + "…"
                : trackTitle;
            string shortArtist = artistName != null && artistName.Length > 12
                ? artistName.Substring(0, 11) + "…"
                : artistName;
            string durStr = FormatDuration(durationSecs);

            if (shelfTitleText != null)
            {
                shelfTitleText.text = $"#{rankStr} {shortTitle}";
            }
            if (shelfArtistText != null)
            {
                shelfArtistText.text = durationSecs > 0 ? $"{shortArtist} · {durStr}" : shortArtist;
            }
            if (pickupCardText != null)
            {
                string orig = string.IsNullOrEmpty(originTitle) ? "原创" : originTitle;
                string playStr = playCount > 0 ? $"  ·  ▶ {playCount}" : "";
                pickupCardText.text =
                    $"No.{rankStr}  {trackTitle}\n" +
                    $"神人：{artistName} · {durStr}{playStr}\n" +
                    $"原曲：{orig}{(string.IsNullOrEmpty(displayId) ? "" : "（" + displayId + "）")}";
            }
        }

        private string FormatDuration(int secs)
        {
            if (secs <= 0) return "--:--";
            int m = secs / 60;
            int s = secs % 60;
            return (m < 10 ? "0" + m : m.ToString()) + ":" + (s < 10 ? "0" + s : s.ToString());
        }

        public void ReturnHome()
        {
            // Force-release from VRChat hand FIRST, otherwise the held pickup snaps straight back onto the turntable next frame!
            VRC_Pickup pickup = (VRC_Pickup)GetComponent(typeof(VRC_Pickup));
            if (pickup != null && pickup.IsHeld)
            {
                pickup.Drop();
            }

            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _onTurntable = false;
            _isHeld = false;
            _dropTimer = 0f;
            if (pickupInfoCard != null) pickupInfoCard.SetActive(false);

            // Use official VRCObjectSync.Respawn() so the vinyl sleeve teleports back to its wall slot cleanly for ALL players!
            VRCObjectSync sync = (VRCObjectSync)GetComponent(typeof(VRCObjectSync));
            if (sync != null)
            {
                sync.Respawn();
            }
            transform.SetPositionAndRotation(_homePos, _homeRot);
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }

        private void Update()
        {
            if (_isHeld || _onTurntable) return;
            if (!Networking.IsOwner(gameObject)) return;

            if (turntableController != null && Vector3.Distance(transform.position, turntableController.transform.position) <= 0.65f)
            {
                turntableController.AcceptDroppedVinyl(this);
                return;
            }

            if (Vector3.SqrMagnitude(transform.position - _homePos) > 0.04f)
            {
                _dropTimer += Time.deltaTime;
                if (_dropTimer >= autoReturnSeconds)
                {
                    ReturnHome();
                }
            }
        }
    }
}
