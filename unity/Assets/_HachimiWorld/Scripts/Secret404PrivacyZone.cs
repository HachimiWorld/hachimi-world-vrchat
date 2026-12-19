using ArchiTech.ProTV;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// 404 Secret Sanctum Privacy & Audio Isolation Zone (100% local per-player, zero network traffic).
    /// 1. Two-way Voice Isolation: Players outside the 404 room cannot hear players inside the 404 room,
    ///    and players inside the 404 room are shielded from outside hall chatter (while still hearing
    ///    everyone inside the 404 room clearly).
    /// 2. Local Music Mute Toggle: Inside the 404 room, each player can independently toggle whether
    ///    to mute the main lounge ProTV Hachimi music; exiting the room automatically restores music
    ///    if muted by this panel.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class Secret404PrivacyZone : UdonSharpBehaviour
    {
        [Header("404 Room World Bounds")]
        [SerializeField] private Vector3 zoneMin = new Vector3(3.92f, -0.25f, -5.05f);
        [SerializeField] private Vector3 zoneMax = new Vector3(7.15f, 2.55f, -1.75f);

        [Header("ProTV Music Control")]
        [SerializeField] private TVManager tv;

        [Header("In-Room Wall Panel UI")]
        [SerializeField] private Text voiceStatusText;
        [SerializeField] private Text musicBtnLabel;
        [SerializeField] private Renderer musicBtnRenderer;
        [SerializeField] private Renderer voiceLedRenderer;

        [Header("Tuning")]
        [SerializeField] private float scanIntervalSeconds = 0.25f;
        [SerializeField] private float defaultVoiceGain = 15f;
        [SerializeField] private float defaultVoiceFar = 25f;

        private VRCPlayerApi[] _players = new VRCPlayerApi[64];
        private float _scanTimer = 0f;
        private bool _localIn404 = false;
        private bool _muteMusicIn404 = false;
        private bool _appliedLocalMute = false;

        private MaterialPropertyBlock _btnMpb;
        private MaterialPropertyBlock _ledMpb;
        private int _colorId;
        private int _emissionId;

        private void Start()
        {
            _btnMpb = new MaterialPropertyBlock();
            _ledMpb = new MaterialPropertyBlock();
            _colorId = VRCShader.PropertyToID("_Color");
            _emissionId = VRCShader.PropertyToID("_EmissionColor");
            RefreshPanelUi();
        }

        private void Update()
        {
            _scanTimer += Time.deltaTime;
            if (_scanTimer < scanIntervalSeconds) return;
            _scanTimer = 0f;
            ScanVoiceAndZone();
        }

        public void ToggleLocalMusicIn404()
        {
            _muteMusicIn404 = !_muteMusicIn404;
            ApplyMusicState();
            RefreshPanelUi();
        }

        private void ScanVoiceAndZone()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !Utilities.IsValid(local)) return;

            bool nowIn404 = IsInsideZone(local.GetPosition());
            if (nowIn404 != _localIn404)
            {
                _localIn404 = nowIn404;
                ApplyMusicState();
                RefreshPanelUi();
            }

            int count = VRCPlayerApi.GetPlayerCount();
            if (count <= 1) return;
            if (count > _players.Length)
            {
                _players = new VRCPlayerApi[count + 8];
            }
            VRCPlayerApi.GetPlayers(_players);

            for (int i = 0; i < count; i++)
            {
                VRCPlayerApi p = _players[i];
                if (p == null || !Utilities.IsValid(p) || p.isLocal) continue;

                bool otherIn404 = IsInsideZone(p.GetPosition());
                if (otherIn404 != _localIn404)
                {
                    // Strictly isolate voice across the 404 room boundary
                    p.SetVoiceGain(0f);
                    p.SetVoiceDistanceNear(0f);
                    p.SetVoiceDistanceFar(0.01f);
                }
                else
                {
                    // Same side of the wall (both outside or both inside 404): normal spatial voice
                    p.SetVoiceGain(defaultVoiceGain);
                    p.SetVoiceDistanceNear(0f);
                    p.SetVoiceDistanceFar(defaultVoiceFar);
                }
            }
        }

        private void ApplyMusicState()
        {
            if (tv == null) return;

            if (_localIn404 && _muteMusicIn404)
            {
                if (!tv.mute)
                {
                    tv._Mute();
                    _appliedLocalMute = true;
                }
            }
            else
            {
                if (_appliedLocalMute)
                {
                    if (tv.mute)
                    {
                        tv._UnMute();
                    }
                    _appliedLocalMute = false;
                }
            }
        }

        private void RefreshPanelUi()
        {
            if (voiceStatusText != null)
            {
                voiceStatusText.text = _localIn404
                    ? "语音隔音：生效中（房外听不到此处语音）"
                    : "语音隔音：进入 404 自动开启";
            }

            if (musicBtnLabel != null)
            {
                musicBtnLabel.text = _muteMusicIn404
                    ? "房内音乐：已静音（点此恢复）"
                    : "房内音乐：开启中（点此静音）";
            }

            if (musicBtnRenderer != null)
            {
                if (_btnMpb == null) _btnMpb = new MaterialPropertyBlock();
                musicBtnRenderer.GetPropertyBlock(_btnMpb);
                Color btnCol = _muteMusicIn404
                    ? new Color(1.0f, 0.44f, 0.13f, 1f)   // #FF7022 muted active
                    : new Color(0.24f, 0.22f, 0.19f, 1f); // warm charcoal
                _btnMpb.SetColor(_colorId, btnCol);
                musicBtnRenderer.SetPropertyBlock(_btnMpb);
            }

            if (voiceLedRenderer != null)
            {
                if (_ledMpb == null) _ledMpb = new MaterialPropertyBlock();
                voiceLedRenderer.GetPropertyBlock(_ledMpb);
                Color ledCol = _localIn404
                    ? new Color(0.58f, 0.80f, 0.26f, 1f)  // #94C33E active green
                    : new Color(0.45f, 0.42f, 0.38f, 1f);
                _ledMpb.SetColor(_colorId, ledCol);
                _ledMpb.SetColor(_emissionId, ledCol * (_localIn404 ? 1.4f : 0.2f));
                voiceLedRenderer.SetPropertyBlock(_ledMpb);
            }
        }

        private bool IsInsideZone(Vector3 pos)
        {
            return pos.x >= zoneMin.x && pos.x <= zoneMax.x &&
                   pos.y >= zoneMin.y && pos.y <= zoneMax.y &&
                   pos.z >= zoneMin.z && pos.z <= zoneMax.z;
        }
    }
}
