using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Grabbable 3D Hachimi World App showcase smartphone.
    /// Pick up and press Trigger / Left-Click (or tap directly) to flip through real App screens
    /// (Home -> Player -> Lyrics -> Download QR Card), synced across players so friends can pass
    /// the phone around and view the same screen together. Kept completely silent to preserve
    /// the calm listening lounge atmosphere.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
    public class HachimiShowcasePhone : UdonSharpBehaviour
    {
        [Header("Screen Renderer & App Slide Textures")]
        [SerializeField] private Renderer screenRenderer;
        [SerializeField] private Texture2D[] slideTextures;
        [SerializeField] private int defaultSlideIndex = 0;

        [Header("Drop & Auto-Return")]
        [SerializeField] private float autoReturnSeconds = 30f;

        [UdonSynced] private int _slideIndex = 0;

        private MaterialPropertyBlock _mpb;
        private int _mainTexId;
        private Vector3 _homePos;
        private Quaternion _homeRot;
        private VRCObjectSync _objectSync;
        private Rigidbody _rb;
        private bool _isHeld = false;
        private float _idleTimer = 0f;
        private int _appliedSlide = -1;

        private void Start()
        {
            _mpb = new MaterialPropertyBlock();
            _mainTexId = VRCShader.PropertyToID("_MainTex");
            _homePos = transform.position;
            _homeRot = transform.rotation;
            _objectSync = (VRCObjectSync)GetComponent(typeof(VRCObjectSync));
            _rb = GetComponent<Rigidbody>();
            if (_rb != null)
            {
                _rb.useGravity = false;
                _rb.isKinematic = true;
            }
            if (Networking.IsOwner(gameObject))
            {
                if (_objectSync != null)
                {
                    _objectSync.SetGravity(false);
                    _objectSync.SetKinematic(true);
                }
                if (slideTextures != null && slideTextures.Length > 0)
                {
                    _slideIndex = Mathf.Clamp(defaultSlideIndex, 0, slideTextures.Length - 1);
                }
            }
            ApplySlideVisual();
            UpdateInteractionText();
        }

        private void Update()
        {
            if (_isHeld) return;
            if (!Networking.IsOwner(gameObject)) return;

            if (transform.position.y < -0.5f)
            {
                ReturnToStand();
                return;
            }

            if (Vector3.SqrMagnitude(transform.position - _homePos) > 0.04f)
            {
                _idleTimer += Time.deltaTime;
                if (_idleTimer >= autoReturnSeconds)
                {
                    ReturnToStand();
                }
            }
        }

        public override void OnPickup()
        {
            _isHeld = true;
            _idleTimer = 0f;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
        }

        public override void OnDrop()
        {
            _isHeld = false;
            _idleTimer = 0f;
            if (!Networking.IsOwner(gameObject)) return;

            if (Vector3.SqrMagnitude(transform.position - _homePos) <= 0.16f)
            {
                ReturnToStand();
            }
            else if (_objectSync != null)
            {
                _objectSync.SetKinematic(false);
                _objectSync.SetGravity(true);
            }
            else if (_rb != null)
            {
                _rb.isKinematic = false;
                _rb.useGravity = true;
            }
        }

        public override void OnPickupUseDown()
        {
            NextSlide();
        }

        public override void Interact()
        {
            NextSlide();
        }

        public void NextSlide()
        {
            if (slideTextures == null || slideTextures.Length == 0) return;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _slideIndex = (_slideIndex + 1) % slideTextures.Length;
            ApplySlideVisual();
            UpdateInteractionText();
        }

        public override void OnDeserialization()
        {
            ApplySlideVisual();
            UpdateInteractionText();
        }

        public void ReturnToStand()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _isHeld = false;
            _idleTimer = 0f;
            if (_objectSync != null)
            {
                _objectSync.SetGravity(false);
                _objectSync.SetKinematic(true);
                _objectSync.FlagDiscontinuity();
            }
            else if (_rb != null)
            {
                _rb.useGravity = false;
                _rb.isKinematic = true;
            }
            transform.SetPositionAndRotation(_homePos, _homeRot);
        }

        private void ApplySlideVisual()
        {
            if (screenRenderer == null || slideTextures == null || slideTextures.Length == 0) return;
            int idx = Mathf.Clamp(_slideIndex, 0, slideTextures.Length - 1);
            if (_appliedSlide == idx) return;
            _appliedSlide = idx;

            Texture2D tex = slideTextures[idx];
            if (tex == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            screenRenderer.GetPropertyBlock(_mpb);
            _mpb.SetTexture(_mainTexId, tex);
            screenRenderer.SetPropertyBlock(_mpb);
        }

        private void UpdateInteractionText()
        {
            int idx = slideTextures != null && slideTextures.Length > 0
                ? Mathf.Clamp(_slideIndex, 0, slideTextures.Length - 1)
                : 0;
            if (idx == 0) InteractionText = "拿起手机（主页）";
            else if (idx == 1) InteractionText = "拿起手机（播放页）";
            else if (idx == 2) InteractionText = "拿起手机（歌词页）";
            else InteractionText = "拿起手机（下载与官网）";
        }
    }
}
