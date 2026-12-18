using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive Boutique Nordic Christmas Tree (#1729):
    /// Clicking the tree or wrapped gift boxes cycles 4 warm synced festive light palettes,
    /// bounces the 3 gift boxes playfully, bursts golden celebration sparkles, and rings soft sleigh bells.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class HachimiChristmasTree : UdonSharpBehaviour
    {
        [Header("Light Renderers")]
        [SerializeField] private Renderer fairyLightsRenderer;
        [SerializeField] private Renderer starTopperRenderer;

        [Header("Gift Boxes (Playful Tap Bounce)")]
        [SerializeField] private Transform[] giftBoxes;

        [Header("Audio & Celebration VFX")]
        [SerializeField] private AudioSource chimeAudio;
        [SerializeField] private ParticleSystem celebrationParticles;

        [UdonSynced] private int _themeIndex = 0;
        [UdonSynced] private int _tapEpoch = 0;

        private int _appliedEpoch = 0;
        private float _bounceTimer = 0f;
        private Vector3[] _giftHomePositions;
        private MaterialPropertyBlock _mpb;
        private int _colorId;
        private int _emissionId;
        private Color _activeBaseColor = new Color(1.0f, 0.86f, 0.56f, 1f);
        private Color _activeEmColor = new Color(1.0f, 0.78f, 0.36f, 1f);

        private void Start()
        {
            _mpb = new MaterialPropertyBlock();
            _colorId = VRCShader.PropertyToID("_Color");
            _emissionId = VRCShader.PropertyToID("_EmissionColor");
            if (giftBoxes != null)
            {
                _giftHomePositions = new Vector3[giftBoxes.Length];
                for (int i = 0; i < giftBoxes.Length; i++)
                {
                    if (giftBoxes[i] != null)
                    {
                        _giftHomePositions[i] = giftBoxes[i].localPosition;
                    }
                }
            }
            ApplyThemeVisuals();
        }

        private void Update()
        {
            float t = Time.time;
            if (_mpb != null)
            {
                float twinkle = 0.5f + 0.5f * (Mathf.Sin(t * 2.15f) * 0.65f + Mathf.Cos(t * 4.65f) * 0.35f);
                float hdr = Mathf.Lerp(2.15f, 3.65f, twinkle);
                if (fairyLightsRenderer != null)
                {
                    fairyLightsRenderer.GetPropertyBlock(_mpb);
                    _mpb.SetColor(_colorId, _activeBaseColor);
                    _mpb.SetColor(_emissionId, _activeEmColor * hdr);
                    fairyLightsRenderer.SetPropertyBlock(_mpb);
                }
                if (starTopperRenderer != null)
                {
                    starTopperRenderer.GetPropertyBlock(_mpb);
                    _mpb.SetColor(_colorId, Color.Lerp(new Color(1.0f, 0.90f, 0.62f, 1f), _activeBaseColor, 0.55f));
                    _mpb.SetColor(_emissionId, _activeEmColor * (hdr * 0.58f));
                    starTopperRenderer.SetPropertyBlock(_mpb);
                }
            }

            if (_bounceTimer > 0f)
            {
                _bounceTimer -= Time.deltaTime;
                float norm = Mathf.Clamp01(_bounceTimer / 0.65f);
                if (giftBoxes != null && _giftHomePositions != null)
                {
                    for (int i = 0; i < giftBoxes.Length; i++)
                    {
                        if (giftBoxes[i] == null) continue;
                        float hop = Mathf.Abs(Mathf.Sin((1f - norm) * Mathf.PI * 2.5f + i * 0.7f)) * 0.042f * norm;
                        giftBoxes[i].localPosition = _giftHomePositions[i] + new Vector3(0f, hop, 0f);
                    }
                }
                if (_bounceTimer <= 0f && giftBoxes != null && _giftHomePositions != null)
                {
                    for (int i = 0; i < giftBoxes.Length; i++)
                    {
                        if (giftBoxes[i] != null) giftBoxes[i].localPosition = _giftHomePositions[i];
                    }
                }
            }
        }

        public override void Interact()
        {
            CycleHolidayLights();
        }

        public void CycleHolidayLights()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _themeIndex = (_themeIndex + 1) % 4;
            _tapEpoch++;
            _appliedEpoch = _tapEpoch;
            RequestSerialization();
            ApplyThemeVisuals();
            PlayTapFx();
        }

        public override void OnDeserialization()
        {
            ApplyThemeVisuals();
            if (_tapEpoch != _appliedEpoch)
            {
                _appliedEpoch = _tapEpoch;
                PlayTapFx();
            }
        }

        private void PlayTapFx()
        {
            _bounceTimer = 0.65f;
            if (chimeAudio != null && chimeAudio.clip != null)
            {
                chimeAudio.pitch = UnityEngine.Random.Range(0.96f, 1.05f);
                chimeAudio.PlayOneShot(chimeAudio.clip, 0.72f);
            }
            if (celebrationParticles != null)
            {
                celebrationParticles.Play();
            }
        }

        private void ApplyThemeVisuals()
        {
            if (_themeIndex == 1)
            {
                // Cozy Warm Holiday Crimson-Amber
                _activeBaseColor = new Color(1.0f, 0.32f, 0.16f, 1f);
                _activeEmColor = new Color(1.0f, 0.22f, 0.08f, 1f);
                InteractionText = "切换圣诞树灯效：冰蓝";
            }
            else if (_themeIndex == 2)
            {
                // Winter Starlight Ice-Blue
                _activeBaseColor = new Color(0.45f, 0.82f, 1.0f, 1f);
                _activeEmColor = new Color(0.22f, 0.68f, 1.0f, 1f);
                InteractionText = "切换圣诞树灯效：松翠";
            }
            else if (_themeIndex == 3)
            {
                // Soft Pine Emerald-Mint
                _activeBaseColor = new Color(0.42f, 0.96f, 0.58f, 1f);
                _activeEmColor = new Color(0.22f, 0.88f, 0.42f, 1f);
                InteractionText = "切换圣诞树灯效：暖金";
            }
            else
            {
                // Default: Warm Champagne Gold Micro-Fairy Lights
                _activeBaseColor = new Color(1.0f, 0.86f, 0.56f, 1f);
                _activeEmColor = new Color(1.0f, 0.74f, 0.28f, 1f);
                InteractionText = "切换圣诞树灯效：暖红";
            }

            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
                _colorId = VRCShader.PropertyToID("_Color");
                _emissionId = VRCShader.PropertyToID("_EmissionColor");
            }
            if (fairyLightsRenderer != null)
            {
                fairyLightsRenderer.GetPropertyBlock(_mpb);
                _mpb.SetColor(_colorId, _activeBaseColor);
                _mpb.SetColor(_emissionId, _activeEmColor * 3.0f);
                fairyLightsRenderer.SetPropertyBlock(_mpb);
            }
            if (starTopperRenderer != null)
            {
                starTopperRenderer.GetPropertyBlock(_mpb);
                _mpb.SetColor(_colorId, Color.Lerp(new Color(1.0f, 0.90f, 0.62f, 1f), _activeBaseColor, 0.55f));
                _mpb.SetColor(_emissionId, _activeEmColor * 1.75f);
                starTopperRenderer.SetPropertyBlock(_mpb);
            }
        }
    }
}
