using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Hinged smoked-acrylic turntable dust cover (Technics SL-1200 style).
    /// Defaults OPEN (60 deg) so the spinning LP, slipmat & tonearm stay 100% showcased and drop-ready!
    /// Clicking the front brass pull-lip smoothly hinges the cover open/closed (synced for late-joiners).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class TurntableDustCover : UdonSharpBehaviour
    {
        [SerializeField] private Transform coverPivot;
        [SerializeField] private float openAngleZ = -62f;
        [SerializeField] private float closedAngleZ = 0f;
        [SerializeField] private float smoothSpeed = 6.5f;
        [SerializeField] private AudioSource hingeClickAudio;

        [UdonSynced] private bool _isOpen = true;

        private float _currentAngleZ = -62f;
        private bool _appliedInitial = false;

        private void Start()
        {
            _currentAngleZ = _isOpen ? openAngleZ : closedAngleZ;
            ApplyPivotImmediate();
            UpdateInteractionText();
            _appliedInitial = true;
        }

        private void Update()
        {
            if (coverPivot == null) return;
            float target = _isOpen ? openAngleZ : closedAngleZ;
            if (Mathf.Abs(_currentAngleZ - target) > 0.08f)
            {
                _currentAngleZ = Mathf.Lerp(_currentAngleZ, target, Mathf.Clamp01(Time.deltaTime * smoothSpeed));
                ApplyPivotImmediate();
            }
        }

        public override void Interact()
        {
            ToggleCover();
        }

        public void ToggleCover()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _isOpen = !_isOpen;
            RequestSerialization();
            UpdateInteractionText();
            if (hingeClickAudio != null && hingeClickAudio.clip != null)
            {
                hingeClickAudio.pitch = _isOpen ? 1.06f : 0.86f;
                hingeClickAudio.PlayOneShot(hingeClickAudio.clip, 0.38f);
            }
        }

        public override void OnDeserialization()
        {
            if (!_appliedInitial)
            {
                _currentAngleZ = _isOpen ? openAngleZ : closedAngleZ;
                ApplyPivotImmediate();
                _appliedInitial = true;
            }
            UpdateInteractionText();
        }

        private void ApplyPivotImmediate()
        {
            if (coverPivot != null)
            {
                coverPivot.localRotation = Quaternion.Euler(0f, 0f, _currentAngleZ);
            }
        }

        private void UpdateInteractionText()
        {
            InteractionText = _isOpen
                ? "合上防尘罩"
                : "打开防尘罩";
        }

        public bool IsOpen() => _isOpen;
    }
}
