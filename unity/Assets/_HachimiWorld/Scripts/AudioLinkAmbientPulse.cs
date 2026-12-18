using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Subtle Tokyo listening-bar ambient LED bass breathing (#1699 D).
    /// Modulates warm amber-orange LED strips smoothly via MaterialPropertyBlock
    /// using HiFiSpectrumVisualizer's low-band bass energy (100% local, zero material leaks).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class AudioLinkAmbientPulse : UdonSharpBehaviour
    {
        [SerializeField] private Renderer[] ledRenderers;
        [SerializeField] private HiFiSpectrumVisualizer spectrumVisualizer;
        [SerializeField] private TurntableController turntableController;
        [SerializeField] private Color baseEmissionColor = new Color(1.0f, 0.44f, 0.13f, 1.0f);
        [SerializeField] private float minIntensity = 1.20f;
        [SerializeField] private float maxIntensity = 2.10f;
        [SerializeField] private float smoothSpeed = 8.0f;

        private MaterialPropertyBlock _mpb;
        private int _emissionColorId;
        private float _smoothedIntensity = 1.45f;

        private void Start()
        {
            _mpb = new MaterialPropertyBlock();
            _emissionColorId = VRCShader.PropertyToID("_EmissionColor");
        }

        private void Update()
        {
            if (ledRenderers == null || ledRenderers.Length == 0 || _mpb == null) return;

            bool liveAudio = spectrumVisualizer != null && spectrumVisualizer.HasLiveAudioSignal();
            bool playing = liveAudio || (turntableController != null && turntableController.IsPlaying());
            float target;
            if (playing && spectrumVisualizer != null)
            {
                float bass = Mathf.Clamp01(spectrumVisualizer.CurrentBassEnergy);
                target = Mathf.Lerp(minIntensity, maxIntensity, bass);
            }
            else
            {
                // Calm late-night jazz-bar breathing when paused
                float breath = 0.5f + 0.5f * Mathf.Sin(Time.time * 1.4f);
                target = Mathf.Lerp(minIntensity, minIntensity + 0.24f, breath);
            }

            _smoothedIntensity = Mathf.Lerp(_smoothedIntensity, target, Mathf.Clamp01(Time.deltaTime * smoothSpeed));
            Color hdrColor = baseEmissionColor * _smoothedIntensity;

            for (int i = 0; i < ledRenderers.Length; i++)
            {
                Renderer r = ledRenderers[i];
                if (r == null || !r.gameObject.activeInHierarchy) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(_emissionColorId, hdrColor);
                r.SetPropertyBlock(_mpb);
            }
        }
    }
}
