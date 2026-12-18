using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive Wittner-Style Walnut & Brass Pyramid Metronome (Sprint 8 S8.3, local-only UX).
    /// Cycles Off -> 72 BPM (Lo-Fi Ballad) -> 96 BPM (Jazz Swing) -> 120 BPM (City Pop) -> Off,
    /// swinging the articulated pendulum arm smoothly with soft spatial woodblock ticks (120s auto-stop).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiMetronome : UdonSharpBehaviour
    {
        [SerializeField] private Transform pendulumPivot;
        [SerializeField] private AudioSource tickAudio;
        [SerializeField] private float maxAngleDeg = 28f;
        [SerializeField] private float autoStopSeconds = 120f;

        private int _bpmMode = 0; // 0=Off, 1=72 BPM, 2=96 BPM, 3=120 BPM
        private float _phase = 0f;
        private float _lastSinSign = 0f;
        private float _runTimer = 0f;
        private Quaternion _restLocalRot;
        private bool _hasRest = false;

        private void Start()
        {
            if (pendulumPivot != null)
            {
                _restLocalRot = pendulumPivot.localRotation;
                _hasRest = true;
            }
            UpdateInteractionText();
        }

        private void Update()
        {
            if (_bpmMode == 0 || !_hasRest || pendulumPivot == null) return;

            float dt = Time.deltaTime;
            _runTimer += dt;
            if (_runTimer >= autoStopSeconds)
            {
                _bpmMode = 0;
                _runTimer = 0f;
                pendulumPivot.localRotation = _restLocalRot;
                UpdateInteractionText();
                return;
            }

            float bpm = _bpmMode == 1 ? 72f : (_bpmMode == 2 ? 96f : 120f);
            // Half-cycle (one beat) occurs every 60 / bpm seconds -> full cosine cycle = 120 / bpm seconds
            float radPerSec = (bpm / 60f) * Mathf.PI;
            _phase += dt * radPerSec;

            float s = Mathf.Sin(_phase);
            float deg = s * maxAngleDeg;
            // Pre-multiply in parent space around Z (front face normal) so pendulum swings cleanly left-right across BPM scale!
            pendulumPivot.localRotation = Quaternion.Euler(0f, 0f, deg) * _restLocalRot;

            // Crisp soft spatial woodblock tick on every center zero-crossing (exact beat!)
            float sign = s >= 0f ? 1f : -1f;
            if (_lastSinSign != 0f && sign != _lastSinSign)
            {
                if (tickAudio != null && tickAudio.clip != null)
                {
                    tickAudio.pitch = sign > 0f ? 1.18f : 0.96f;
                    tickAudio.PlayOneShot(tickAudio.clip, 0.22f);
                }
            }
            _lastSinSign = sign;
        }

        public override void Interact()
        {
            CycleTempo();
        }

        public void CycleTempo()
        {
            _bpmMode = (_bpmMode + 1) % 4;
            _runTimer = 0f;
            _phase = 0f;
            _lastSinSign = 0f;
            if (_bpmMode == 0 && _hasRest && pendulumPivot != null)
            {
                pendulumPivot.localRotation = _restLocalRot;
            }
            UpdateInteractionText();
        }

        private void UpdateInteractionText()
        {
            if (_bpmMode == 0)
                InteractionText = "启动节拍器：72 BPM";
            else if (_bpmMode == 1)
                InteractionText = "切换节拍：96 BPM";
            else if (_bpmMode == 2)
                InteractionText = "切换节拍：120 BPM";
            else
                InteractionText = "停止节拍器";
        }

        public int GetBpmMode() => _bpmMode;
    }
}
