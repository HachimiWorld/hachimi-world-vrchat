using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Sprint 21 S21.3: Interactive Audiophile Carbon-Fiber Anti-Static Vinyl Cleaning Brush.
    /// Local-only tactile micro-delight beside Hero_Turntable & Bar_VinylWeightPuck:
    /// clicking glides the brush in a graceful 1.2s anti-static hover-sweep, releases
    /// subtle golden static-discharge motes, and plays a crisp tactile click. Zero per-frame GC!
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiVinylBrush : UdonSharpBehaviour
    {
        public Transform brushPivot;
        public ParticleSystem antiStaticSparkles;
        public AudioSource brushAudio;

        private const float SweepDuration = 1.20f;
        private bool _isSweeping;
        private float _sweepTimer;
        private int _sweepCount;
        private Vector3 _baseLocalPos;
        private Quaternion _baseLocalRot;
        private bool _baseCaptured;

        private void Start()
        {
            CaptureBasePose();
            InteractionText = "清理黑胶表面";
        }

        private void CaptureBasePose()
        {
            if (_baseCaptured || brushPivot == null) return;
            _baseLocalPos = brushPivot.localPosition;
            _baseLocalRot = brushPivot.localRotation;
            _baseCaptured = true;
        }

        public override void Interact()
        {
            TriggerBrushSweep();
        }

        public void TriggerBrushSweep()
        {
            CaptureBasePose();
            _isSweeping = true;
            _sweepTimer = 0f;
            _sweepCount++;

            if (brushAudio != null && brushAudio.clip != null)
            {
                brushAudio.pitch = 1.18f;
                brushAudio.PlayOneShot(brushAudio.clip, 0.55f);
            }

            if (antiStaticSparkles != null)
            {
                antiStaticSparkles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                antiStaticSparkles.Play();
            }
        }

        private void Update()
        {
            if (!_isSweeping || brushPivot == null) return;

            _sweepTimer += Time.deltaTime;
            float u = _sweepTimer / SweepDuration;
            if (u >= 1f)
            {
                _isSweeping = false;
                brushPivot.localPosition = _baseLocalPos;
                brushPivot.localRotation = _baseLocalRot;
                return;
            }

            // Smooth lift-glide-settle envelope (sin(pi*u)) + twin gentle anti-static brush passes (sin(2*pi*u))
            float env = Mathf.Sin(u * Mathf.PI);
            float sweep = Mathf.Sin(u * Mathf.PI * 2f);
            float liftY = env * 0.024f;
            float glideX = sweep * 0.018f * env;
            float tiltZ = -sweep * 8.5f * env;

            brushPivot.localPosition = new Vector3(
                _baseLocalPos.x + glideX,
                _baseLocalPos.y + liftY,
                _baseLocalPos.z);
            brushPivot.localRotation = _baseLocalRot * Quaternion.Euler(0f, 0f, tiltZ);
        }
    }
}
