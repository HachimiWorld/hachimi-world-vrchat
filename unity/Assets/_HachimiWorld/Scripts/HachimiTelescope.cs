using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive 2F Loft Vintage Brass Telescope (local-only Easter egg UX).
    /// Instead of magnifying the skyline, peering into the brass eyepiece reveals
    /// an ultra-wide fisheye close-up of a curious anime horse-girl / Hachimi cat
    /// peeking straight back at you from the other end of the lens!
    /// Works seamlessly in PC Desktop, PC VR, and Quest/Android via a local head-tracked
    /// overlay viewfinder rig. Click again, jump, or step away to exit.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiTelescope : UdonSharpBehaviour
    {
        [SerializeField] private Transform tubePivot;
        [SerializeField] private AudioSource gearClickAudio;

        [Header("Head-Tracked Eyepiece Viewfinder (Local-Only)")]
        [SerializeField] private GameObject viewfinderRoot;
        [SerializeField] private Renderer viewfinderRenderer;
        [SerializeField] private Renderer creditBadgeRenderer;
        [SerializeField] private Texture2D[] peekTextures;
        [SerializeField] private float exitDistance = 1.75f;
        [SerializeField] private float eyeDistance = 0.36f;

        private int _presetIndex = 0;
        private int _peekIndex = -1;
        private float _currentYaw = 0f;
        private float _currentPitch = 0f;
        private float _targetYaw = 0f;
        private float _targetPitch = 0f;
        private Quaternion _baseLocalRot = Quaternion.identity;
        private bool _hasBase = false;

        private bool _isPeeking = false;
        private float _peekTimer = 0f;
        private float _opacity = 0f;
        private VRCPlayerApi _localPlayer;
        private MaterialPropertyBlock _mpb;

        private int _mainTexId;
        private int _opacityId;
        private int _zoomId;
        private int _tiltId;
        private int _panXId;
        private int _panYId;

        private readonly float[] _presetYaws    = new float[] { 0f, -12f, 10f, -5f };
        private readonly float[] _presetPitches = new float[] { 0f,  -6f, -10f,  4f };

        private void Start()
        {
            _localPlayer = Networking.LocalPlayer;
            _mpb = new MaterialPropertyBlock();
            _mainTexId = VRCShader.PropertyToID("_MainTex");
            _opacityId = VRCShader.PropertyToID("_Opacity");
            _zoomId    = VRCShader.PropertyToID("_Zoom");
            _tiltId    = VRCShader.PropertyToID("_Tilt");
            _panXId    = VRCShader.PropertyToID("_PanX");
            _panYId    = VRCShader.PropertyToID("_PanY");

            if (tubePivot != null)
            {
                _baseLocalRot = tubePivot.localRotation;
                _hasBase = true;
            }
            if (viewfinderRoot != null)
            {
                viewfinderRoot.SetActive(false);
            }
            ApplyPresetTargets();
            InteractionText = "使用";
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (_hasBase && tubePivot != null)
            {
                _currentYaw = Mathf.Lerp(_currentYaw, _targetYaw, dt * 4.5f);
                _currentPitch = Mathf.Lerp(_currentPitch, _targetPitch, dt * 4.5f);
                tubePivot.localRotation = Quaternion.Euler(_currentPitch, _currentYaw, 0f) * _baseLocalRot;
            }

            if (_isPeeking)
            {
                _peekTimer += dt;
                if (_localPlayer != null && _localPlayer.IsValid())
                {
                    float dist = Vector3.Distance(_localPlayer.GetPosition(), transform.position);
                    if (dist > exitDistance)
                    {
                        ClosePeek();
                    }
                }
            }
        }

        private void LateUpdate()
        {
            if (viewfinderRoot == null || viewfinderRenderer == null) return;

            float dt = Time.deltaTime;
            float targetOp = _isPeeking ? 1f : 0f;
            if (!_isPeeking && _opacity <= 0.005f)
            {
                if (viewfinderRoot.activeSelf) viewfinderRoot.SetActive(false);
                return;
            }

            _opacity = Mathf.MoveTowards(_opacity, targetOp, dt * (_isPeeking ? 6.5f : 7.5f));
            if (!_isPeeking && _opacity <= 0.005f)
            {
                _opacity = 0f;
                viewfinderRoot.SetActive(false);
                return;
            }

            if (!viewfinderRoot.activeSelf) viewfinderRoot.SetActive(true);

            // Track local player's head cleanly on both Desktop PC and VR / Quest
            if (_localPlayer != null && _localPlayer.IsValid())
            {
                VRCPlayerApi.TrackingData head = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
                viewfinderRoot.transform.position = head.position + head.rotation * new Vector3(0f, 0f, eyeDistance);
                viewfinderRoot.transform.rotation = head.rotation;
            }

            // Comedic curious lean-in zoom pop + gentle alive breathing & head tilt!
            float t = _peekTimer;
            float popT = Mathf.Clamp01(t / 0.28f);
            float easeOutBack = 1f + 1.45f * Mathf.Pow(popT - 1f, 3f) + 0.45f * Mathf.Pow(popT - 1f, 2f);
            float baseZoom = Mathf.Lerp(0.82f, 1.10f, easeOutBack);
            float breathe = Mathf.Sin(t * 2.1f) * 0.022f;
            // Preset C playful -7 deg curious head tilt + gentle alive sway
            float curiousTilt = -0.122f + Mathf.Sin(t * 1.15f + 0.6f) * 0.042f;
            float panX = Mathf.Sin(t * 0.85f) * 0.012f;
            float panY = Mathf.Cos(t * 1.05f) * 0.010f;

            viewfinderRenderer.GetPropertyBlock(_mpb);
            _mpb.SetFloat(_opacityId, _opacity);
            _mpb.SetFloat(_zoomId, baseZoom + breathe);
            _mpb.SetFloat(_tiltId, curiousTilt);
            _mpb.SetFloat(_panXId, panX);
            _mpb.SetFloat(_panYId, panY);
            viewfinderRenderer.SetPropertyBlock(_mpb);

            if (creditBadgeRenderer != null)
            {
                creditBadgeRenderer.GetPropertyBlock(_mpb);
                _mpb.SetFloat(_opacityId, _opacity);
                creditBadgeRenderer.SetPropertyBlock(_mpb);
            }
        }

        public override void Interact()
        {
            if (_isPeeking)
            {
                ClosePeek();
            }
            else
            {
                OpenNextPeek();
            }
        }

        public override void InputJump(bool value, UdonInputEventArgs args)
        {
            if (value && _isPeeking && _peekTimer > 0.25f)
            {
                ClosePeek();
            }
        }

        public override void InputUse(bool value, UdonInputEventArgs args)
        {
            if (value && _isPeeking && _peekTimer > 0.40f)
            {
                ClosePeek();
            }
        }

        public void OpenNextPeek()
        {
            _presetIndex = (_presetIndex + 1) % _presetYaws.Length;
            ApplyPresetTargets();

            if (peekTextures != null && peekTextures.Length > 0 && viewfinderRenderer != null)
            {
                _peekIndex = (_peekIndex + 1) % peekTextures.Length;
                Texture2D tex = peekTextures[_peekIndex];
                if (tex != null)
                {
                    viewfinderRenderer.GetPropertyBlock(_mpb);
                    _mpb.SetTexture(_mainTexId, tex);
                    viewfinderRenderer.SetPropertyBlock(_mpb);
                }
            }

            _isPeeking = true;
            _peekTimer = 0f;
            if (viewfinderRoot != null) viewfinderRoot.SetActive(true);
        }

        public void ClosePeek()
        {
            _isPeeking = false;
        }

        public void CycleStargazeAngle()
        {
            OpenNextPeek();
        }

        private void ApplyPresetTargets()
        {
            _targetYaw = _presetYaws[_presetIndex];
            _targetPitch = _presetPitches[_presetIndex];
        }

        public int GetPresetIndex() => _presetIndex;
    }
}
