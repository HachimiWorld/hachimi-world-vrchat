using ArchiTech.ProTV;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Local-only sleeping loft audio attenuation zone.
    /// When the local player enters the 2nd-floor sleeping loft, smoothly lowers local ProTV volume
    /// to a cozy background level and restores it upon walking back downstairs.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class LoftAudioZone : UdonSharpBehaviour
    {
        [SerializeField] private TVManager tv;
        [SerializeField] private float loftVolumeMultiplier = 0.42f;
        [SerializeField] private float fadeDurationSeconds = 0.8f;

        private bool _inLoft = false;
        private float _savedDownstairsVolume = 0.30f;
        private float _targetVolume = 0.30f;
        private bool _isFading = false;

        private void Update()
        {
            if (!_isFading || tv == null || !tv.isReady) return;
            float speed = 1f / Mathf.Max(0.1f, fadeDurationSeconds);
            float next = Mathf.MoveTowards(tv.volume, _targetVolume, Time.deltaTime * speed);
            tv.ChangeVolume(next, true);
            if (Mathf.Abs(next - _targetVolume) < 0.005f)
            {
                tv.ChangeVolume(_targetVolume, true);
                _isFading = false;
            }
        }

        public override void OnPlayerTriggerEnter(VRCPlayerApi player)
        {
            if (player == null || !player.isLocal || tv == null || !tv.isReady) return;
            if (_inLoft) return;
            _inLoft = true;
            _savedDownstairsVolume = tv.volume;
            _targetVolume = Mathf.Clamp01(_savedDownstairsVolume * loftVolumeMultiplier);
            _isFading = true;
        }

        public override void OnPlayerTriggerExit(VRCPlayerApi player)
        {
            if (player == null || !player.isLocal || tv == null || !tv.isReady) return;
            if (!_inLoft) return;
            _inLoft = false;
            _targetVolume = Mathf.Clamp01(_savedDownstairsVolume);
            _isFading = true;
        }
    }
}
