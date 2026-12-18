using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Local-only atmosphere, ambient white-noise & comfort controller (never networked so players
    /// never fight over settings). Controls 360° Skyboxes, 3D city window glow, 3D rain particles,
    /// afternoon sunbeams, layered ambient audio crossfades (Rainy Night / Vinyl Crackle / Sunny Cafe),
    /// ambient volume & mute controls, and the VRChat Mirror toggle.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class EnvironmentController : UdonSharpBehaviour
    {
        [Header("Real 360° Skyboxes")]
        [SerializeField] private Material nightSkyboxMaterial;
        [SerializeField] private Material rainySkyboxMaterial;
        [SerializeField] private Material afternoonSkyboxMaterial;

        [Header("Exterior & Interior Preset Groups")]
        [SerializeField] private GameObject nightAccentGroup;
        [SerializeField] private GameObject cityLightsGroup;
        [SerializeField] private GameObject rainyFxGroup;
        [SerializeField] private GameObject winterSnowGroup;
        [SerializeField] private GameObject clearGlassObject;
        [SerializeField] private GameObject rainyGlassObject;
        [SerializeField] private GameObject windowDecalObject;
        [SerializeField] private GameObject sunnyBeamsGroup;
        [SerializeField] private GameObject sunnyPostVolume;
        [SerializeField] private GameObject lightsOffPostVolume;
        [SerializeField] private Light keyFillLight;
        [SerializeField] private Light sunnyDirectionalSun;

        [Header("Active Mood Button Highlights")]
        [SerializeField] private Renderer btnLateNightRenderer;
        [SerializeField] private Renderer btnRainyNightRenderer;
        [SerializeField] private Renderer btnSunnyAfternoonRenderer;
        [SerializeField] private Renderer btnLightsOffRenderer;
        [SerializeField] private Material activeButtonMaterial;
        [SerializeField] private Material inactiveButtonMaterial;

        [Header("Local Layered Ambient Audio")]
        [SerializeField] private AudioSource rainyAmbientSource;
        [SerializeField] private AudioSource vinylCrackleSource;
        [SerializeField] private AudioSource sunnyAmbientSource;
        [SerializeField] private TurntableController turntableController;
        [SerializeField] private float rainMaxVolume = 0.28f;
        [SerializeField] private float crackleMaxVolume = 0.11f;
        [SerializeField] private float sunnyMaxVolume = 0.0f;
        [SerializeField] private float crossfadeSpeed = 0.45f;

        [Header("Dual Local Mirrors (Corner: 0=OFF,1=LQ,2=HQ | Window: 0=OFF,1=VLQ Gray,2=LQ Transparent,3=HQ)")]
        [SerializeField] private GameObject cornerMirrorHQ;
        [SerializeField] private GameObject cornerMirrorLQ;
        [SerializeField] private GameObject windowMirrorHQ;
        [SerializeField] private GameObject windowMirrorLQ;
        [SerializeField] private GameObject windowMirrorVLQ;

        [Header("Rainy Night Wet-Gloss Balcony Timber Sheen (MPB-only!)")]
        [SerializeField] private Renderer[] balconyDeckRenderers;
        [SerializeField] private int[] balconyDeckMatIndices;

        [Header("2F Loft Recessed Moonbeam Skylight (MPB-only!) & Live Guest Counter")]
        [SerializeField] private Renderer loftSkylightRenderer;
        [SerializeField] private HachimiGuestCounter guestCounter;

        [Header("UI Status")]
        [SerializeField] private Text statusText;
        [SerializeField] private Text cornerMirrorStatusText;

        private int _currentPreset = 0; // 0 = Late-Night, 1 = Rainy, 2 = Sunny
        private bool _lightsOff = false;
        private int _cornerMirrorMode = 0; // 0 = OFF, 1 = LQ, 2 = HQ
        private int _windowMirrorMode = 0; // 0 = OFF, 1 = VLQ Gray, 2 = LQ Transparent Window, 3 = HQ Full Scene
        private float _ambientMaster = 0.70f;
        private bool _ambientMuted = false;
        private int _crackleMode = 1; // 0 = Off, 1 = Auto (Follow Turntable), 2 = Always-On Cozy Vinyl Crackle

        private float _targetRainVol = 0f;
        private float _targetCrackleVol = 0f;
        private float _targetSunnyVol = 0f;
        private MaterialPropertyBlock _balconyMpb;
        private MaterialPropertyBlock _skylightMpb;
        private int _glossId;
        private int _colorId;
        private int _emissionId;
        private bool _balconyWetActive = false;
        private int _skylightPresetApplied = -1;

        private void Start()
        {
            _balconyMpb = new MaterialPropertyBlock();
            _skylightMpb = new MaterialPropertyBlock();
            _glossId = VRCShader.PropertyToID("_Glossiness");
            _colorId = VRCShader.PropertyToID("_Color");
            _emissionId = VRCShader.PropertyToID("_EmissionColor");
            InitLoopSource(rainyAmbientSource);
            InitLoopSource(vinylCrackleSource);
            InitLoopSource(sunnyAmbientSource);

            ApplyPreset(0);
            ApplyCornerMirror(0);
            ApplyWindowMirror(0);
            SnapAmbientVolumes();
        }

        private void Update()
        {
            // Local vinyl crackle supports 3 modes: 0=Off, 1=Follow Turntable, 2=Always-On Cozy Vinyl Warmth!
            float master = _ambientMuted ? 0f : _ambientMaster;
            bool turntableSpinning = turntableController != null && turntableController.IsPlaying();
            bool crackleOn = (_crackleMode == 2) || (_crackleMode == 1 && turntableSpinning);
            _targetCrackleVol = (crackleOn ? crackleMaxVolume : 0f) * master;

            FadeAudioSource(rainyAmbientSource, _targetRainVol);
            FadeAudioSource(vinylCrackleSource, _targetCrackleVol);
            FadeAudioSource(sunnyAmbientSource, 0f);
        }

        public int GetCurrentPreset() => _currentPreset;
        public bool IsLightsOff() => _lightsOff;
        public int GetVinylCrackleMode() => _crackleMode;
        public void CycleVinylCrackle()
        {
            _crackleMode = (_crackleMode + 1) % 3;
            UpdateAmbientTargets();
            RefreshStatus();
        }
        public void SetVinylCrackleMode(int mode)
        {
            _crackleMode = Mathf.Clamp(mode, 0, 2);
            UpdateAmbientTargets();
            RefreshStatus();
        }
        public void SetLateNight() => ApplyPreset(0);
        public void SetRainyNight() => ApplyPreset(1);
        public void SetSunnyAfternoon() => ApplyPreset(2);
        public void CyclePreset() => ApplyPreset((_currentPreset + 1) % 3);
        public void ToggleLightsOff()
        {
            _lightsOff = !_lightsOff;
            ApplyLightingState();
            RefreshStatus();
        }

        public void SetLightsOffState(bool off)
        {
            if (_lightsOff == off) return;
            _lightsOff = off;
            ApplyLightingState();
            RefreshStatus();
        }
        public void ToggleMirror() => ApplyCornerMirror((_cornerMirrorMode + 1) % 3);
        public void SetCornerMirrorOff() => ApplyCornerMirror(0);
        public void SetCornerMirrorLQ() => ApplyCornerMirror(1);
        public void SetCornerMirrorHQ() => ApplyCornerMirror(2);
        public void SetLoftMirrorOff() => ApplyCornerMirror(0);
        public void SetLoftMirrorLQ() => ApplyCornerMirror(1);
        public void SetLoftMirrorHQ() => ApplyCornerMirror(2);
        public void SetWindowMirrorOff() => ApplyWindowMirror(0);
        public void SetWindowMirrorVLQ() => ApplyWindowMirror(1);
        public void SetWindowMirrorLQ() => ApplyWindowMirror(2);
        public void SetWindowMirrorHQ() => ApplyWindowMirror(3);

        public void AmbientVolumeUp()
        {
            _ambientMuted = false;
            _ambientMaster = Mathf.Clamp01(_ambientMaster + 0.15f);
            UpdateAmbientTargets();
            RefreshStatus();
        }

        public void AmbientVolumeDown()
        {
            _ambientMaster = Mathf.Clamp01(_ambientMaster - 0.15f);
            if (_ambientMaster <= 0.01f) _ambientMuted = true;
            UpdateAmbientTargets();
            RefreshStatus();
        }

        public void ToggleAmbientMute()
        {
            _ambientMuted = !_ambientMuted;
            UpdateAmbientTargets();
            RefreshStatus();
        }

        private void ApplyPreset(int preset)
        {
            _currentPreset = preset;
            if (preset == 2) _lightsOff = false;

            if (rainyFxGroup != null) rainyFxGroup.SetActive(preset == 1);
            if (winterSnowGroup != null) winterSnowGroup.SetActive(preset == 0);
            ApplyBalconyWetSheen(preset == 1);
            ApplySkylightTint(preset);
            ApplyWindowGlassState();

            if (preset == 0 && nightSkyboxMaterial != null)
            {
                RenderSettings.skybox = nightSkyboxMaterial;
            }
            else if (preset == 1 && rainySkyboxMaterial != null)
            {
                RenderSettings.skybox = rainySkyboxMaterial;
            }
            else if (preset == 2 && afternoonSkyboxMaterial != null)
            {
                RenderSettings.skybox = afternoonSkyboxMaterial;
            }

            if (preset == 2)
            {
                // Sunny Afternoon: crystal-clear vibrant exterior city skyline & blue sky with ZERO milky fog!
                RenderSettings.fog = false;
            }
            else
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogStartDistance = 28f;
                RenderSettings.fogEndDistance = 140f;
            }

            ApplyLightingState();
            UpdateAmbientTargets();
            RefreshStatus();
            if (guestCounter != null) guestCounter.RefreshDisplay();
        }

        private void ApplySkylightTint(int preset)
        {
            _skylightPresetApplied = preset;
            if (loftSkylightRenderer == null) return;
            if (_skylightMpb == null)
            {
                _skylightMpb = new MaterialPropertyBlock();
                _colorId = VRCShader.PropertyToID("_Color");
                _emissionId = VRCShader.PropertyToID("_EmissionColor");
            }
            Color baseCol;
            Color emisCol;
            if (preset == 2)
            {
                // Sunny Afternoon: bright crisp azure daylight sky (stars blend cleanly into bright sky!)
                baseCol = new Color(0.58f, 0.84f, 1.00f, 1.0f);
                emisCol = new Color(0.68f, 0.94f, 1.15f, 1.0f) * 1.42f;
            }
            else if (preset == 1)
            {
                // Rainy Night: moody rain-mist slate matching stormy night skybox
                baseCol = new Color(0.08f, 0.12f, 0.19f, 1.0f);
                emisCol = new Color(0.14f, 0.20f, 0.30f, 1.0f);
            }
            else
            {
                // Late-Night Lounge (#197/#198): velvety midnight starry sky + subtle glowing crescent moon!
                baseCol = new Color(0.07f, 0.10f, 0.20f, 1.0f);
                emisCol = new Color(0.15f, 0.20f, 0.34f, 1.0f);
            }
            loftSkylightRenderer.GetPropertyBlock(_skylightMpb);
            _skylightMpb.SetColor(_colorId, baseCol);
            _skylightMpb.SetColor(_emissionId, emisCol);
            loftSkylightRenderer.SetPropertyBlock(_skylightMpb);
        }

        private void ApplyBalconyWetSheen(bool wet)
        {
            _balconyWetActive = wet;
            if (balconyDeckRenderers == null || balconyDeckRenderers.Length == 0) return;
            if (!wet)
            {
                // Clear MPB cleanly so Late-Night & Sunny Afternoon restore the exact rich dry cedar/walnut base material tint!
                for (int i = 0; i < balconyDeckRenderers.Length; i++)
                {
                    Renderer r = balconyDeckRenderers[i];
                    if (r == null) continue;
                    int matIdx = (balconyDeckMatIndices != null && i < balconyDeckMatIndices.Length) ? balconyDeckMatIndices[i] : 0;
                    r.SetPropertyBlock(null, matIdx);
                }
                return;
            }
            if (_balconyMpb == null)
            {
                _balconyMpb = new MaterialPropertyBlock();
                _glossId = VRCShader.PropertyToID("_Glossiness");
                _colorId = VRCShader.PropertyToID("_Color");
            }
            Color wetTint = new Color(0.56f, 0.49f, 0.43f, 1.0f);
            for (int i = 0; i < balconyDeckRenderers.Length; i++)
            {
                Renderer r = balconyDeckRenderers[i];
                if (r == null) continue;
                int matIdx = (balconyDeckMatIndices != null && i < balconyDeckMatIndices.Length) ? balconyDeckMatIndices[i] : 0;
                r.GetPropertyBlock(_balconyMpb, matIdx);
                _balconyMpb.SetFloat(_glossId, 0.80f);
                _balconyMpb.SetColor(_colorId, wetTint);
                r.SetPropertyBlock(_balconyMpb, matIdx);
            }
        }

        private void ApplyLightingState()
        {
            int preset = _currentPreset;

            if (lightsOffPostVolume != null) lightsOffPostVolume.SetActive(_lightsOff);
            if (sunnyPostVolume != null) sunnyPostVolume.SetActive(!_lightsOff && preset == 2);
            if (cityLightsGroup != null) cityLightsGroup.SetActive(preset != 2);

            UpdateMoodButtonHighlights();

            if (_lightsOff)
            {
                if (nightAccentGroup != null) nightAccentGroup.SetActive(false);
                if (sunnyBeamsGroup != null) sunnyBeamsGroup.SetActive(false);
                if (sunnyDirectionalSun != null) sunnyDirectionalSun.gameObject.SetActive(false);

                RenderSettings.ambientSkyColor = new Color(0.12f, 0.13f, 0.18f);
                RenderSettings.ambientEquatorColor = new Color(0.09f, 0.10f, 0.14f);
                RenderSettings.ambientGroundColor = new Color(0.05f, 0.06f, 0.09f);
                RenderSettings.fogColor = new Color(0.03f, 0.04f, 0.08f);
                if (keyFillLight != null)
                {
                    keyFillLight.color = new Color(0.55f, 0.68f, 0.92f);
                    keyFillLight.intensity = 0.06f;
                }
                return;
            }

            if (nightAccentGroup != null) nightAccentGroup.SetActive(preset != 2);
            if (sunnyBeamsGroup != null) sunnyBeamsGroup.SetActive(preset == 2);
            if (sunnyDirectionalSun != null) sunnyDirectionalSun.gameObject.SetActive(preset == 2);

            if (preset == 0)
            {
                // Nano Banana matched warm-stone charcoal shadow floor: inviting warm plaster & parquet, crisp under-loft shadows!
                RenderSettings.ambientSkyColor = new Color(0.282f, 0.255f, 0.227f);
                RenderSettings.ambientEquatorColor = new Color(0.220f, 0.196f, 0.173f);
                RenderSettings.ambientGroundColor = new Color(0.133f, 0.122f, 0.110f);
                RenderSettings.fogColor = new Color(0.05f, 0.06f, 0.10f);
                if (keyFillLight != null)
                {
                    keyFillLight.color = new Color(0.95f, 0.92f, 0.86f);
                    keyFillLight.intensity = 0.16f;
                }
            }
            else if (preset == 1)
            {
                RenderSettings.ambientSkyColor = new Color(0.204f, 0.243f, 0.306f);
                RenderSettings.ambientEquatorColor = new Color(0.161f, 0.196f, 0.251f);
                RenderSettings.ambientGroundColor = new Color(0.094f, 0.118f, 0.157f);
                RenderSettings.fogColor = new Color(0.08f, 0.11f, 0.17f);
                if (keyFillLight != null)
                {
                    keyFillLight.color = new Color(0.72f, 0.84f, 0.98f);
                    keyFillLight.intensity = 0.14f;
                }
            }
            else
            {
                // Bright, airy, crisp sun-drenched afternoon daylight (crystal-clear skyline, zero blown-out white glare!)
                RenderSettings.ambientSkyColor = new Color(0.84f, 0.85f, 0.84f);
                RenderSettings.ambientEquatorColor = new Color(0.76f, 0.74f, 0.70f);
                RenderSettings.ambientGroundColor = new Color(0.50f, 0.46f, 0.41f);
                RenderSettings.fogColor = new Color(0.76f, 0.86f, 0.96f);
                if (keyFillLight != null)
                {
                    keyFillLight.color = new Color(1.0f, 0.96f, 0.90f);
                    keyFillLight.intensity = 0.68f;
                }
            }
        }

        private void UpdateMoodButtonHighlights()
        {
            if (activeButtonMaterial == null || inactiveButtonMaterial == null) return;
            if (btnLateNightRenderer != null) btnLateNightRenderer.sharedMaterial = (!_lightsOff && _currentPreset == 0) ? activeButtonMaterial : inactiveButtonMaterial;
            if (btnRainyNightRenderer != null) btnRainyNightRenderer.sharedMaterial = (!_lightsOff && _currentPreset == 1) ? activeButtonMaterial : inactiveButtonMaterial;
            if (btnSunnyAfternoonRenderer != null) btnSunnyAfternoonRenderer.sharedMaterial = (!_lightsOff && _currentPreset == 2) ? activeButtonMaterial : inactiveButtonMaterial;
            if (btnLightsOffRenderer != null) btnLightsOffRenderer.sharedMaterial = _lightsOff ? activeButtonMaterial : inactiveButtonMaterial;
        }

        private void UpdateAmbientTargets()
        {
            float master = _ambientMuted ? 0f : _ambientMaster;
            _targetRainVol = (_currentPreset == 1 ? rainMaxVolume : 0f) * master;
            bool turntableSpinning = turntableController != null && turntableController.IsPlaying();
            bool crackleOn = (_crackleMode == 2) || (_crackleMode == 1 && turntableSpinning);
            _targetCrackleVol = (crackleOn ? crackleMaxVolume : 0f) * master;
            _targetSunnyVol = 0f;
        }

        private void InitLoopSource(AudioSource src)
        {
            if (src == null || src.clip == null) return;
            src.loop = true;
            src.volume = 0f;
            if (!src.isPlaying) src.Play();
        }

        private void SnapAmbientVolumes()
        {
            if (rainyAmbientSource != null) rainyAmbientSource.volume = _targetRainVol;
            if (vinylCrackleSource != null) vinylCrackleSource.volume = _targetCrackleVol;
            if (sunnyAmbientSource != null) sunnyAmbientSource.volume = _targetSunnyVol;
        }

        private void FadeAudioSource(AudioSource src, float targetVol)
        {
            if (src == null || src.clip == null) return;
            if (targetVol > 0.002f && !src.isPlaying) src.Play();
            if (Mathf.Abs(src.volume - targetVol) > 0.002f)
            {
                src.volume = Mathf.MoveTowards(src.volume, targetVol, Time.deltaTime * crossfadeSpeed);
            }
            else
            {
                src.volume = targetVol;
                if (targetVol <= 0.002f && src.isPlaying) src.Pause();
            }
        }

        private void ApplyWindowGlassState()
        {
            // Keep outside window glass visible in OFF (0) and LQ Transparent Window Overlay (2);
            // hide glass in opaque VLQ Gray (1) and HQ Full Scene (3).
            bool hideGlass = _windowMirrorMode == 1 || _windowMirrorMode == 3;
            bool hideDecal = _windowMirrorMode != 0;
            if (clearGlassObject != null) clearGlassObject.SetActive(!hideGlass && _currentPreset != 1);
            if (rainyGlassObject != null) rainyGlassObject.SetActive(!hideGlass && _currentPreset == 1);
            if (windowDecalObject != null) windowDecalObject.SetActive(!hideDecal);
        }

        private void ApplyCornerMirror(int mode)
        {
            _cornerMirrorMode = Mathf.Clamp(mode, 0, 2);
            if (cornerMirrorLQ != null) cornerMirrorLQ.SetActive(_cornerMirrorMode == 1);
            if (cornerMirrorHQ != null) cornerMirrorHQ.SetActive(_cornerMirrorMode == 2);
            RefreshStatus();
        }

        private void ApplyWindowMirror(int mode)
        {
            _windowMirrorMode = Mathf.Clamp(mode, 0, 3);
            if (windowMirrorVLQ != null) windowMirrorVLQ.SetActive(_windowMirrorMode == 1);
            if (windowMirrorLQ != null) windowMirrorLQ.SetActive(_windowMirrorMode == 2);
            if (windowMirrorHQ != null) windowMirrorHQ.SetActive(_windowMirrorMode == 3);
            ApplyWindowGlassState();
            RefreshStatus();
        }

        private string FormatCornerMirrorMode(int mode)
        {
            if (mode == 2) return "HQ";
            if (mode == 1) return "LQ";
            return "关";
        }

        private string FormatWindowMirrorMode(int mode)
        {
            if (mode == 3) return "HQ";
            if (mode == 2) return "LQ 透窗";
            if (mode == 1) return "VLQ 灰底";
            return "关";
        }

        private void RefreshStatus()
        {
            string windowShort = FormatWindowMirrorMode(_windowMirrorMode);

            if (cornerMirrorStatusText != null)
            {
                string detail = _cornerMirrorMode == 2 ? "HQ 高画质" :
                                _cornerMirrorMode == 1 ? "LQ 低画质" : "已关闭";
                cornerMirrorStatusText.text = $"阁楼立镜：{detail}";
            }

            if (statusText == null) return;
            string modeName = _currentPreset == 0 ? "深夜小酒馆" :
                              _currentPreset == 1 ? "雨夜黑胶" :
                                                    "午后阳光";
            string lightLabel = _lightsOff ? "关灯" : "开灯";
            string crackleLabel = _crackleMode == 2 ? "常驻" : (_crackleMode == 1 ? "自动" : "关");
            string ambLabel = _ambientMuted ? "已静音" : $"{Mathf.RoundToInt(_ambientMaster * 100f)}%";
            statusText.text = $"氛围：{modeName} · 灯光：{lightLabel} · 炒豆声：{crackleLabel}\n落地窗全景大镜：{windowShort} · 环境音：{ambLabel}";
        }
    }
}
