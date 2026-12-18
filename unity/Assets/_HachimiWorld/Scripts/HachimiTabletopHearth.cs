using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive Boutique Glass-Walled Tabletop Ethanol Hearth (Sprint 13 S13.1, local-only UX).
    /// Animates the non-static flame core with organic multi-harmonic sway, scale breathing & MPB emissive warmth,
    /// plus delicate rising micro-embers (0 realtime lights!). Click to smoothly ignite or extinguish.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiTabletopHearth : UdonSharpBehaviour
    {
        [SerializeField] private Transform flameCoreTransform;
        [SerializeField] private Renderer flameCoreRenderer;
        [SerializeField] private ParticleSystem emberParticles;
        [SerializeField] private AudioSource toggleAudio;

        private bool _isLit = true;
        private float _litWeight = 1.0f;
        private Vector3 _baseScale = Vector3.one;
        private Quaternion _baseLocalRot = Quaternion.identity;
        private bool _hasBase = false;
        private MaterialPropertyBlock _mpb;
        private int _emissionId;
        private Color _baseFlameEmission = new Color(2.85f, 0.96f, 0.14f, 1.0f);

        private void Start()
        {
            _mpb = new MaterialPropertyBlock();
            _emissionId = VRCShader.PropertyToID("_EmissionColor");
            if (flameCoreTransform != null)
            {
                _baseScale = flameCoreTransform.localScale;
                _baseLocalRot = flameCoreTransform.localRotation;
                _hasBase = true;
            }
            UpdateInteractionText();
            ApplyEmberState();
        }

        private void Update()
        {
            float target = _isLit ? 1.0f : 0.0f;
            _litWeight = Mathf.MoveTowards(_litWeight, target, Time.deltaTime * 3.8f);

            if (flameCoreTransform != null && _hasBase)
            {
                if (_litWeight <= 0.005f)
                {
                    if (flameCoreTransform.gameObject.activeSelf) flameCoreTransform.gameObject.SetActive(false);
                }
                else
                {
                    if (!flameCoreTransform.gameObject.activeSelf) flameCoreTransform.gameObject.SetActive(true);
                    float t = Time.time;
                    float hBreath = 1.0f + 0.14f * Mathf.Sin(t * 7.3f) + 0.08f * Mathf.Sin(t * 13.1f + 0.9f);
                    float wBreath = 1.0f + 0.07f * Mathf.Cos(t * 9.2f + 0.4f);
                    float swayX = 5.5f * Mathf.Sin(t * 5.8f) + 2.8f * Mathf.Cos(t * 11.4f);
                    float swayZ = 4.5f * Mathf.Cos(t * 6.4f + 1.1f);

                    flameCoreTransform.localScale = new Vector3(
                        _baseScale.x * wBreath * _litWeight,
                        _baseScale.y * hBreath * _litWeight,
                        _baseScale.z * wBreath * _litWeight);
                    flameCoreTransform.localRotation = Quaternion.Euler(swayX, 0f, swayZ) * _baseLocalRot;

                    if (flameCoreRenderer != null && _mpb != null)
                    {
                        float flicker = (0.86f + 0.22f * Mathf.Sin(t * 10.7f) + 0.12f * Mathf.Sin(t * 19.3f)) * _litWeight;
                        flameCoreRenderer.GetPropertyBlock(_mpb);
                        _mpb.SetColor(_emissionId, _baseFlameEmission * flicker);
                        flameCoreRenderer.SetPropertyBlock(_mpb);
                    }
                }
            }
        }

        public override void Interact()
        {
            ToggleHearth();
        }

        public void ToggleHearth()
        {
            _isLit = !_isLit;
            if (toggleAudio != null && toggleAudio.clip != null)
            {
                toggleAudio.pitch = _isLit ? 0.82f : 0.66f;
                toggleAudio.PlayOneShot(toggleAudio.clip, 0.45f);
            }
            ApplyEmberState();
            UpdateInteractionText();
        }

        private void ApplyEmberState()
        {
            if (emberParticles == null) return;
            if (_isLit)
            {
                if (!emberParticles.isPlaying) emberParticles.Play();
            }
            else
            {
                if (emberParticles.isPlaying) emberParticles.Stop();
            }
        }

        private void UpdateInteractionText()
        {
            InteractionText = _isLit
                ? "熄灭桌炉"
                : "点燃桌炉";
        }

        public bool IsLit() => _isLit;
    }
}
