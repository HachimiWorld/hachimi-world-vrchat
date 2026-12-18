using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// 2F Loft Local 3-Mode Cozy Mood Dimmer (Sprint 5 S5.3 — strictly local, BehaviourSyncMode.None):
    /// Mode 0 = 明亮阅读 (Bright: Lights ON, Loft Halo 100%, Star Projector OFF)
    /// Mode 1 = 微醺暖光 (Warm Dim: Lights-Off cozy mood, Loft Halo 35% ember, Warm Constellations)
    /// Mode 2 = 助眠星空 (Sleep Starlight: Lights-Off cozy mood, Loft Halo OFF, Aurora Nebula canopy)
    /// Uses MaterialPropertyBlock on the Loft Halo diffuser (0 realtime lights, 0 material leaks!).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class LoftMoodDimmer : UdonSharpBehaviour
    {
        [SerializeField] private EnvironmentController environmentController;
        [SerializeField] private HachimiStarProjector starProjector;
        [SerializeField] private Renderer[] loftHaloRenderers;
        [SerializeField] private int[] loftHaloMaterialIndices;
        [SerializeField] private Text buttonLabel;
        [SerializeField] private AudioSource clickAudio;
        [SerializeField] private Color haloBaseEmission = new Color(1.0f, 0.84f, 0.62f, 1.0f);

        private int _loftMode = 0; // 0=明亮阅读, 1=微醺暖光, 2=助眠星空
        private MaterialPropertyBlock _mpb;
        private int _emId;

        private void Start()
        {
            _mpb = new MaterialPropertyBlock();
            _emId = VRCShader.PropertyToID("_EmissionColor");
            ApplyLoftMode(true);
        }

        public override void Interact()
        {
            CycleLoftMood();
        }

        public void CycleLoftMood()
        {
            _loftMode = (_loftMode + 1) % 3;
            ApplyLoftMode(false);
        }

        public void SetLoftMood(int mode)
        {
            _loftMode = Mathf.Clamp(mode, 0, 2);
            ApplyLoftMode(true);
        }

        private void ApplyLoftMode(bool silent)
        {
            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
                _emId = VRCShader.PropertyToID("_EmissionColor");
            }

            float haloGain = _loftMode == 0 ? 1.55f : (_loftMode == 1 ? 0.42f : 0.0f);
            if (loftHaloRenderers != null)
            {
                for (int i = 0; i < loftHaloRenderers.Length; i++)
                {
                    Renderer r = loftHaloRenderers[i];
                    if (r == null) continue;
                    int matIdx = (loftHaloMaterialIndices != null && i < loftHaloMaterialIndices.Length) ? loftHaloMaterialIndices[i] : 0;
                    r.GetPropertyBlock(_mpb, matIdx);
                    _mpb.SetColor(_emId, haloBaseEmission * haloGain);
                    r.SetPropertyBlock(_mpb, matIdx);
                }
            }

            if (!silent)
            {
                if (environmentController != null)
                {
                    environmentController.SetLightsOffState(_loftMode >= 1);
                }
                if (starProjector != null)
                {
                    starProjector.SetThemeMode(_loftMode == 0 ? 0 : (_loftMode == 1 ? 1 : 2));
                }
            }

            if (_loftMode == 0)
            {
                InteractionText = "切换阁楼灯光：微醺暖光";
                if (buttonLabel != null) buttonLabel.text = "阁楼灯光：明亮阅读";
            }
            else if (_loftMode == 1)
            {
                InteractionText = "切换阁楼灯光：助眠星空";
                if (buttonLabel != null) buttonLabel.text = "阁楼灯光：微醺暖光";
            }
            else
            {
                InteractionText = "切换阁楼灯光：明亮阅读";
                if (buttonLabel != null) buttonLabel.text = "阁楼灯光：助眠星空";
            }

            if (!silent && clickAudio != null && clickAudio.clip != null)
            {
                clickAudio.pitch = _loftMode == 0 ? 1.04f : (_loftMode == 1 ? 0.94f : 0.84f);
                clickAudio.PlayOneShot(clickAudio.clip, 0.40f);
            }
        }

        public int GetLoftMode() => _loftMode;
    }
}
