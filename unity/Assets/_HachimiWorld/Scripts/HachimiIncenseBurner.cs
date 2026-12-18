using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive Ceramic Sandalwood Incense Burner inside 404 Secret Sanctum (Sprint 15 S15.2, local-only UX).
    /// Click to light or extinguish a delicate rising bluish-silver sandalwood incense wisp + warm MPB glowing ember tip,
    /// with a soothing 60-second auto-burn cycle (0 realtime lights, 0 .material leaks).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiIncenseBurner : UdonSharpBehaviour
    {
        [SerializeField] private Renderer emberTipRenderer;
        [SerializeField] private ParticleSystem incenseSmokeParticles;
        [SerializeField] private AudioSource toggleAudio;

        private bool _isLit = true;
        private float _burnRemaining = 180f;
        private float _emberWeight = 1.0f;
        private MaterialPropertyBlock _mpb;
        private int _emissionId;
        private Color _emberHotColor = new Color(3.10f, 0.86f, 0.16f, 1.0f);

        private void Start()
        {
            _mpb = new MaterialPropertyBlock();
            _emissionId = VRCShader.PropertyToID("_EmissionColor");
            ApplySmokeState();
            UpdateInteractionText();
        }

        private void Update()
        {
            if (_isLit)
            {
                _burnRemaining -= Time.deltaTime;
                if (_burnRemaining <= 0f)
                {
                    _isLit = false;
                    _burnRemaining = 0f;
                    ApplySmokeState();
                    UpdateInteractionText();
                }
            }

            float target = _isLit ? 1.0f : 0.0f;
            _emberWeight = Mathf.MoveTowards(_emberWeight, target, Time.deltaTime * 2.8f);

            if (emberTipRenderer != null && _mpb != null)
            {
                float pulse = _emberWeight > 0.005f
                    ? (0.82f + 0.26f * Mathf.Sin(Time.time * 3.4f) + 0.12f * Mathf.Sin(Time.time * 7.1f)) * _emberWeight
                    : 0f;
                emberTipRenderer.GetPropertyBlock(_mpb);
                _mpb.SetColor(_emissionId, _emberHotColor * pulse);
                emberTipRenderer.SetPropertyBlock(_mpb);
            }
        }

        public override void Interact()
        {
            ToggleIncense();
        }

        public void ToggleIncense()
        {
            _isLit = !_isLit;
            if (_isLit) _burnRemaining = 180f;
            if (toggleAudio != null && toggleAudio.clip != null)
            {
                toggleAudio.pitch = _isLit ? 1.08f : 0.84f;
                toggleAudio.PlayOneShot(toggleAudio.clip, 0.42f);
            }
            ApplySmokeState();
            UpdateInteractionText();
        }

        private void ApplySmokeState()
        {
            if (incenseSmokeParticles == null) return;
            if (_isLit)
            {
                if (!incenseSmokeParticles.isPlaying) incenseSmokeParticles.Play();
            }
            else
            {
                if (incenseSmokeParticles.isPlaying) incenseSmokeParticles.Stop();
            }
        }

        private void UpdateInteractionText()
        {
            InteractionText = _isLit
                ? "熄灭线香"
                : "点燃线香";
        }

        public bool IsLit() => _isLit;
    }
}
