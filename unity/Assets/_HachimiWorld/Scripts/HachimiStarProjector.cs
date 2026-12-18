using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// 2F Loft Celestial Star-Dome Projector (Sprint 3 Upgrade — 4-Mode Synced Planetarium Cycler):
    /// 0 = 关闭 OFF
    /// 1 = 星座星图 (Warm Gold Constellations)
    /// 2 = 极光星云 (Emerald / Cyan Aurora)
    /// 3 = 萤火夏夜 (Golden Summer Fireflies)
    /// Uses MaterialPropertyBlock on the core glow (ZERO material leaks!) and stays late-joiner synced.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class HachimiStarProjector : UdonSharpBehaviour
    {
        [Header("Starfield & Animated Rings")]
        [SerializeField] private ParticleSystem starfieldParticles;
        [SerializeField] private GameObject constellationCanopy;
        [SerializeField] private Transform meridianRingA;
        [SerializeField] private Transform meridianRingB;
        [SerializeField] private Renderer starCoreRenderer;
        [SerializeField] private AudioSource toggleChimeAudio;

        [UdonSynced] private int _themeMode = 0; // 0=Off, 1=Constellations, 2=Aurora, 3=Fireflies

        private Light _canopySpot;
        private MaterialPropertyBlock _coreMpb;
        private int _emId;
        private int _appliedMode = -1;

        private void Start()
        {
            _coreMpb = new MaterialPropertyBlock();
            _emId = VRCShader.PropertyToID("_EmissionColor");
            if (constellationCanopy != null)
            {
                _canopySpot = constellationCanopy.GetComponent<Light>();
            }
            ApplyState(true);
        }

        private void Update()
        {
            if (_themeMode == 0) return;
            float dt = Time.deltaTime;
            float speedMul = _themeMode == 2 ? 1.35f : (_themeMode == 3 ? 0.72f : 1.0f);
            if (meridianRingA != null)
            {
                meridianRingA.Rotate(0f, 14f * speedMul * dt, 0f, Space.Self);
            }
            if (meridianRingB != null)
            {
                meridianRingB.Rotate(0f, -10f * speedMul * dt, 0f, Space.Self);
            }
        }

        public override void Interact()
        {
            ToggleProjector();
        }

        public void ToggleProjector()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _themeMode = (_themeMode + 1) % 4;
            RequestSerialization();
            ApplyState(false);
        }

        public void SetThemeMode(int mode)
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _themeMode = Mathf.Clamp(mode, 0, 3);
            RequestSerialization();
            ApplyState(false);
        }

        public override void OnDeserialization()
        {
            ApplyState(false);
        }

        private void ApplyState(bool silent)
        {
            bool changed = _themeMode != _appliedMode;
            _appliedMode = _themeMode;
            bool isOn = _themeMode > 0;

            if (_themeMode == 0) InteractionText = "开启星空投影：星座";
            else if (_themeMode == 1) InteractionText = "切换星空投影：极光";
            else if (_themeMode == 2) InteractionText = "切换星空投影：萤火";
            else InteractionText = "关闭星空投影";

            Color spotCol = new Color(1.0f, 0.88f, 0.61f, 1f);
            float spotInt = 5.2f;
            Color pColA = new Color(1.0f, 0.88f, 0.56f, 0.78f);
            Color pColB = new Color(0.74f, 0.88f, 1.0f, 0.65f);
            float pRate = 11f;
            Color coreEm = new Color(1.0f, 0.84f, 0.48f, 1f) * 3.2f;

            if (_themeMode == 2)
            {
                // 极光星云 (Emerald & Twilight Cyan Aurora)
                spotCol = new Color(0.45f, 0.96f, 0.86f, 1f);
                spotInt = 4.9f;
                pColA = new Color(0.40f, 0.98f, 0.82f, 0.82f);
                pColB = new Color(0.42f, 0.72f, 1.0f, 0.72f);
                pRate = 15f;
                coreEm = new Color(0.38f, 0.95f, 0.84f, 1f) * 3.4f;
            }
            else if (_themeMode == 3)
            {
                // 萤火夏夜 (Warm Golden-Lime Summer Fireflies)
                spotCol = new Color(0.95f, 0.96f, 0.56f, 1f);
                spotInt = 4.4f;
                pColA = new Color(1.0f, 0.92f, 0.42f, 0.88f);
                pColB = new Color(0.68f, 0.94f, 0.36f, 0.76f);
                pRate = 18f;
                coreEm = new Color(0.96f, 0.88f, 0.36f, 1f) * 3.4f;
            }
            else if (_themeMode == 0)
            {
                coreEm = new Color(0.32f, 0.26f, 0.16f, 1f) * 0.45f;
            }

            if (constellationCanopy != null)
            {
                constellationCanopy.SetActive(isOn);
                if (isOn && _canopySpot != null)
                {
                    _canopySpot.color = spotCol;
                    _canopySpot.intensity = spotInt;
                }
            }

            if (starfieldParticles != null)
            {
                var main = starfieldParticles.main;
                main.startColor = new ParticleSystem.MinMaxGradient(pColA, pColB);
                var em = starfieldParticles.emission;
                em.rateOverTime = pRate;

                if (isOn)
                {
                    if (!starfieldParticles.isPlaying) starfieldParticles.Play();
                }
                else
                {
                    if (starfieldParticles.isPlaying) starfieldParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                }
            }

            if (starCoreRenderer != null)
            {
                if (_coreMpb == null)
                {
                    _coreMpb = new MaterialPropertyBlock();
                    _emId = VRCShader.PropertyToID("_EmissionColor");
                }
                starCoreRenderer.GetPropertyBlock(_coreMpb);
                _coreMpb.SetColor(_emId, coreEm);
                starCoreRenderer.SetPropertyBlock(_coreMpb);
            }

            if (!silent && changed && toggleChimeAudio != null && toggleChimeAudio.clip != null)
            {
                toggleChimeAudio.pitch = _themeMode == 0 ? 0.86f : (0.98f + _themeMode * 0.08f);
                toggleChimeAudio.PlayOneShot(toggleChimeAudio.clip, 0.40f);
            }
        }

        public int GetThemeMode() => _themeMode;
    }
}
