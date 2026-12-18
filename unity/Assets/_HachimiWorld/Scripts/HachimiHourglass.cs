using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive Flippable Golden-Sand Brass Hourglass (Sprint 17 S17.2, local-only UX).
    /// Click to smoothly flip the brass & walnut hourglass 180° with a delicate sand-whisper chime
    /// and watch the golden sand drain gradually from top bulb to bottom bulb over 60 seconds!
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiHourglass : UdonSharpBehaviour
    {
        [SerializeField] private Transform bodyPivot;
        [SerializeField] private Transform sandTop;
        [SerializeField] private Transform sandBottom;
        [SerializeField] private GameObject sandStreamObject;
        [SerializeField] private AudioSource flipAudio;

        private const float DrainDuration = 60f;
        private bool _isFlipped = false;
        private float _flipAngleCurrent = 0f;
        private float _flipAngleTarget = 0f;
        private float _sandProgress = 0.28f; // Starts mid-flow so visitors see active golden sand immediately!
        private Quaternion _basePivotRot = Quaternion.identity;
        private bool _hasBase = false;

        private void Start()
        {
            if (bodyPivot != null)
            {
                _basePivotRot = bodyPivot.localRotation;
                _hasBase = true;
            }
            ApplySandVisuals();
            UpdateInteractionText();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (_hasBase && bodyPivot != null)
            {
                _flipAngleCurrent = Mathf.MoveTowards(_flipAngleCurrent, _flipAngleTarget, dt * 420f);
                bodyPivot.localRotation = Quaternion.Euler(0f, 0f, _flipAngleCurrent) * _basePivotRot;
            }

            if (_sandProgress < 1.0f)
            {
                _sandProgress = Mathf.Min(1.0f, _sandProgress + dt / DrainDuration);
                ApplySandVisuals();
                if (_sandProgress >= 1.0f)
                {
                    UpdateInteractionText();
                }
            }
        }

        public override void Interact()
        {
            FlipHourglass();
        }

        public void FlipHourglass()
        {
            _isFlipped = !_isFlipped;
            _flipAngleTarget = _isFlipped ? 180f : 0f;
            // Flipping turns whatever accumulated in the bottom bulb into the new upper sand reservoir!
            _sandProgress = Mathf.Clamp(1.0f - _sandProgress, 0.02f, 0.92f);
            if (_sandProgress > 0.85f) _sandProgress = 0.02f;

            if (flipAudio != null && flipAudio.clip != null)
            {
                flipAudio.pitch = _isFlipped ? 1.05f : 0.95f;
                flipAudio.PlayOneShot(flipAudio.clip, 0.38f);
            }
            ApplySandVisuals();
            UpdateInteractionText();
        }

        private void ApplySandVisuals()
        {
            // When flipped 180°, sandTop & sandBottom swap roles visually!
            float upperRemaining = 1.0f - _sandProgress;
            float lowerAccumulated = _sandProgress;

            Transform activeUpper = _isFlipped ? sandBottom : sandTop;
            Transform activeLower = _isFlipped ? sandTop : sandBottom;

            if (activeUpper != null)
            {
                float s = Mathf.Max(0.01f, Mathf.Pow(upperRemaining, 0.45f));
                activeUpper.localScale = new Vector3(s, upperRemaining > 0.01f ? s : 0.001f, s);
            }
            if (activeLower != null)
            {
                float s = Mathf.Max(0.01f, Mathf.Pow(lowerAccumulated, 0.45f));
                activeLower.localScale = new Vector3(s, lowerAccumulated > 0.01f ? s : 0.001f, s);
            }
            if (sandStreamObject != null)
            {
                bool flowing = _sandProgress < 0.995f && Mathf.Abs(_flipAngleCurrent - _flipAngleTarget) < 30f;
                if (sandStreamObject.activeSelf != flowing) sandStreamObject.SetActive(flowing);
            }
        }

        private void UpdateInteractionText()
        {
            InteractionText = _sandProgress >= 0.995f
                ? "翻转沙漏重新计时"
                : "翻转沙漏";
        }

        public bool IsFlipped() => _isFlipped;
    }
}
