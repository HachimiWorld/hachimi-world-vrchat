using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Clickable 3-step warm desk/oil lamp brightness switch (local-only, MPB-driven: ZERO material leaks & 0 realtime lights!).
    /// Mode 0 = Warm Cozy (default 100%), Mode 1 = Sleep Dim (35%), Mode 2 = Off (0%).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiToggleLamp : UdonSharpBehaviour
    {
        [SerializeField] private Renderer[] emissiveRenderers;
        [SerializeField] private int[] emissiveMaterialIndices;
        [SerializeField] private Color baseEmissionColor = new Color(1.0f, 0.62f, 0.22f, 1.0f);
        [SerializeField] private float cozyMultiplier = 1.65f;
        [SerializeField] private float dimMultiplier = 0.42f;
        [SerializeField] private AudioSource clickAudio;

        private int _mode = 0; // 0 = 100% 暖光, 1 = 35% 助眠微光, 2 = 关闭
        private MaterialPropertyBlock _mpb;
        private int _emId;
        private int _colId;

        private void Start()
        {
            _mpb = new MaterialPropertyBlock();
            _emId = VRCShader.PropertyToID("_EmissionColor");
            _colId = VRCShader.PropertyToID("_Color");
            ApplyMode(true);
        }

        public override void Interact()
        {
            CycleBrightness();
        }

        public void CycleBrightness()
        {
            _mode = (_mode + 1) % 3;
            ApplyMode(false);
        }

        public void SetMode(int mode)
        {
            _mode = Mathf.Clamp(mode, 0, 2);
            ApplyMode(true);
        }

        private void ApplyMode(bool silent)
        {
            float mult = _mode == 0 ? cozyMultiplier : (_mode == 1 ? dimMultiplier : 0.0f);
            Color glassTint = _mode == 0
                ? new Color(0.96f, 0.66f, 0.26f, 0.78f)
                : (_mode == 1 ? new Color(0.66f, 0.42f, 0.18f, 0.74f) : new Color(0.26f, 0.20f, 0.15f, 0.66f));

            InteractionText = _mode == 0
                ? "调暗台灯"
                : (_mode == 1 ? "关闭台灯" : "打开台灯");

            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
                _emId = VRCShader.PropertyToID("_EmissionColor");
                _colId = VRCShader.PropertyToID("_Color");
            }
            if (emissiveRenderers != null)
            {
                for (int i = 0; i < emissiveRenderers.Length; i++)
                {
                    Renderer r = emissiveRenderers[i];
                    if (r == null) continue;
                    int matIdx = (emissiveMaterialIndices != null && i < emissiveMaterialIndices.Length) ? emissiveMaterialIndices[i] : 0;
                    r.GetPropertyBlock(_mpb, matIdx);
                    _mpb.SetColor(_emId, baseEmissionColor * mult);
                    _mpb.SetColor(_colId, glassTint);
                    r.SetPropertyBlock(_mpb, matIdx);
                }
            }

            if (!silent && clickAudio != null && clickAudio.clip != null)
            {
                clickAudio.pitch = _mode == 1 ? 1.10f : (_mode == 2 ? 0.82f : 0.96f);
                clickAudio.PlayOneShot(clickAudio.clip, 0.36f);
            }
        }

        public int GetMode() => _mode;
    }
}
