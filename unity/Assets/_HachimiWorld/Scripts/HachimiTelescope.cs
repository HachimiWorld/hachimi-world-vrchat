using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive 2F Loft Vintage Brass Stargazing Telescope (Sprint 16 S16.3, local-only UX).
    /// Click to smoothly pan & tilt the brass optical tube across 4 curated stargazing angles
    /// overlooking the panoramic West window & snowy city skyline with a soft brass gear click.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiTelescope : UdonSharpBehaviour
    {
        [SerializeField] private Transform tubePivot;
        [SerializeField] private AudioSource gearClickAudio;

        private int _presetIndex = 0;
        private float _currentYaw = 0f;
        private float _currentPitch = 0f;
        private float _targetYaw = 0f;
        private float _targetPitch = 0f;
        private Quaternion _baseLocalRot = Quaternion.identity;
        private bool _hasBase = false;

        // 4 gentle panoramic stargazing angles (yaw deg, pitch delta deg)
        private readonly float[] _presetYaws   = new float[] { 0f, -14f,  12f,  -6f };
        private readonly float[] _presetPitches = new float[] { 0f,  -8f, -14f,   6f };
        private readonly string[] _presetNames = new string[]
        {
            "星夜天际线",
            "北窗月色",
            "冬夜星云",
            "都市车河"
        };

        private void Start()
        {
            if (tubePivot != null)
            {
                _baseLocalRot = tubePivot.localRotation;
                _hasBase = true;
            }
            ApplyPresetTargets();
            UpdateInteractionText();
        }

        private void Update()
        {
            if (!_hasBase || tubePivot == null) return;
            float dt = Time.deltaTime;
            _currentYaw = Mathf.Lerp(_currentYaw, _targetYaw, dt * 4.5f);
            _currentPitch = Mathf.Lerp(_currentPitch, _targetPitch, dt * 4.5f);

            // FBX-safe pre-multiplied parent-space yaw/pitch offset on top of calibrated _baseLocalRot!
            tubePivot.localRotation = Quaternion.Euler(_currentPitch, _currentYaw, 0f) * _baseLocalRot;
        }

        public override void Interact()
        {
            CycleStargazeAngle();
        }

        public void CycleStargazeAngle()
        {
            _presetIndex = (_presetIndex + 1) % _presetYaws.Length;
            ApplyPresetTargets();
            if (gearClickAudio != null && gearClickAudio.clip != null)
            {
                gearClickAudio.pitch = 0.92f + 0.06f * _presetIndex;
                gearClickAudio.PlayOneShot(gearClickAudio.clip, 0.48f);
            }
            UpdateInteractionText();
        }

        private void ApplyPresetTargets()
        {
            _targetYaw = _presetYaws[_presetIndex];
            _targetPitch = _presetPitches[_presetIndex];
        }

        private void UpdateInteractionText()
        {
            InteractionText = $"切换望远镜视角（当前：{_presetNames[_presetIndex]}）";
        }

        public int GetPresetIndex() => _presetIndex;
    }
}
