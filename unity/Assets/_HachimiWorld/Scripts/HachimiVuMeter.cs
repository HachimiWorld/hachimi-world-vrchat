using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Audio-reactive Twin Analog VU Meter Needles & Breathing Vacuum Tube Filaments for BackBar_HiFiTubeAmp.
    /// Drives Left (bass-weighted) and Right (mid-high-weighted) needles with realistic spring-damped
    /// analog VU ballistics AND subtly modulates the 4 vacuum-tube filaments via MaterialPropertyBlock
    /// (zero realtime lights, zero material leaks, 100% local).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiVuMeter : UdonSharpBehaviour
    {
        [SerializeField] private Transform needleLeft;
        [SerializeField] private Transform needleRight;
        [SerializeField] private Renderer[] tubeFilamentRenderers;
        [SerializeField] private int[] tubeMaterialIndices;
        [SerializeField] private HiFiSpectrumVisualizer spectrumVisualizer;
        [SerializeField] private TurntableController turntableController;
        [SerializeField] private float minAngleDeg = -36f;
        [SerializeField] private float maxAngleDeg = 34f;
        [SerializeField] private float attackSpeed = 16f;
        [SerializeField] private float decaySpeed = 5.5f;
        [SerializeField] private Color tubeBaseEmission = new Color(1.0f, 0.37f, 0.08f, 1.0f);
        [SerializeField] private float tubeIdleGain = 1.65f;
        [SerializeField] private float tubePeakGain = 3.65f;

        private float _levelL = 0f;
        private float _levelR = 0f;
        private float _tubeGlowLevel = 0.08f;
        private Quaternion _baseRotL;
        private Quaternion _baseRotR;
        private MaterialPropertyBlock _tubeMpb;
        private int _emId;

        private void Start()
        {
            if (needleLeft != null) _baseRotL = needleLeft.localRotation;
            if (needleRight != null) _baseRotR = needleRight.localRotation;
            _tubeMpb = new MaterialPropertyBlock();
            _emId = VRCShader.PropertyToID("_EmissionColor");
        }

        private void Update()
        {
            bool liveAudio = spectrumVisualizer != null && spectrumVisualizer.HasLiveAudioSignal();
            bool playing = liveAudio || (turntableController != null && turntableController.IsPlaying());
            float targetL = 0.04f;
            float targetR = 0.04f;
            float tubeTarget = 0.06f;

            if (playing && spectrumVisualizer != null)
            {
                float t = Time.time;
                float bass = spectrumVisualizer.CurrentBassEnergy;
                float mid = spectrumVisualizer.CurrentMidEnergy;
                // Natural stereo micro-flutter so L & R needles breathe organically like real analog meters
                float flutterL = 0.06f * Mathf.Sin(t * 9.3f) + 0.04f * Mathf.Cos(t * 15.1f);
                float flutterR = 0.06f * Mathf.Cos(t * 8.7f + 0.9f) + 0.04f * Mathf.Sin(t * 14.3f);
                targetL = Mathf.Clamp01(0.14f + bass * 0.82f + (liveAudio ? flutterL : 0f));
                targetR = Mathf.Clamp01(0.14f + mid * 0.82f + (liveAudio ? flutterR : 0f));
                tubeTarget = Mathf.Clamp01(bass * 0.62f + mid * 0.38f);
            }
            else if (playing)
            {
                float t = Time.time;
                targetL = Mathf.Clamp01(0.45f + 0.28f * Mathf.Sin(t * 5.8f));
                targetR = Mathf.Clamp01(0.42f + 0.28f * Mathf.Cos(t * 6.3f));
                tubeTarget = 0.38f;
            }

            float dt = Time.deltaTime;
            float rateL = targetL > _levelL ? attackSpeed : decaySpeed;
            float rateR = targetR > _levelR ? attackSpeed : decaySpeed;
            _levelL = Mathf.Lerp(_levelL, targetL, Mathf.Clamp01(dt * rateL));
            _levelR = Mathf.Lerp(_levelR, targetR, Mathf.Clamp01(dt * rateR));
            _tubeGlowLevel = Mathf.Lerp(_tubeGlowLevel, tubeTarget, Mathf.Clamp01(dt * 8.5f));

            // Negative Z rotation sweeps right from -36 deg (left rest) to +34 deg (right peak) when facing the meter
            float angL = Mathf.Lerp(minAngleDeg, maxAngleDeg, _levelL);
            float angR = Mathf.Lerp(minAngleDeg, maxAngleDeg, _levelR);

            if (needleLeft != null)
            {
                // Pre-multiply in parent space: FBX needles have Lcl Rotation (-90,0,0), so local +Z is needle shaft, not dial normal
                needleLeft.localRotation = Quaternion.Euler(0f, 0f, -angL) * _baseRotL;
            }
            if (needleRight != null)
            {
                needleRight.localRotation = Quaternion.Euler(0f, 0f, -angR) * _baseRotR;
            }

            // Velvety Class-A vacuum-tube filament breathing driven by AudioLink bass + vocal energy (MPB-only!)
            if (tubeFilamentRenderers != null && tubeFilamentRenderers.Length > 0 && _tubeMpb != null)
            {
                float t = Time.time;
                for (int i = 0; i < tubeFilamentRenderers.Length; i++)
                {
                    Renderer r = tubeFilamentRenderers[i];
                    if (r == null || !r.gameObject.activeInHierarchy) continue;
                    int matIdx = (tubeMaterialIndices != null && i < tubeMaterialIndices.Length) ? tubeMaterialIndices[i] : 0;
                    float warmRipple = 0.06f * Mathf.Sin(t * 2.1f + i * 1.15f);
                    float gain = Mathf.Lerp(tubeIdleGain, tubePeakGain, Mathf.Clamp01(_tubeGlowLevel + warmRipple));
                    r.GetPropertyBlock(_tubeMpb, matIdx);
                    _tubeMpb.SetColor(_emId, tubeBaseEmission * gain);
                    r.SetPropertyBlock(_tubeMpb, matIdx);
                }
            }
        }

        public float GetTubeGlowLevel() => _tubeGlowLevel;
    }
}
