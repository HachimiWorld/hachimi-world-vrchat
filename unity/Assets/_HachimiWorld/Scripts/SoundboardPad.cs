using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive 4x4 (16-pad) VR MPC Soundboard Launchpad with 0.08s rhythm-friendly debounce,
    /// lightweight NetworkEvent broadcast, physical 3D pad press bounce animation,
    /// and a strictly local per-player Mute switch.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class SoundboardPad : UdonSharpBehaviour
    {
        [Header("Audio")]
        [SerializeField] private AudioSource padAudioSource;
        [SerializeField] private AudioClip[] padClips;
        [SerializeField] private string[] padLabels;
        [SerializeField] private float debounceSeconds = 0.08f;

        [Header("Visual Feedback (16 Pad Transforms)")]
        [SerializeField] private Transform[] padTransforms;
        [SerializeField] private Text statusText;

        private Vector3[] _baseLocalPositions;
        private float[] _pressTimers;
        private float[] _lastTriggerTimes;
        private bool _localMuted = false;
        private string _lastPlayedLabel = "就绪 · 按下任意音效键试听";

        private void Start()
        {
            int count = padTransforms != null ? padTransforms.Length : 16;
            _baseLocalPositions = new Vector3[count];
            _pressTimers = new float[count];
            _lastTriggerTimes = new float[count];

            for (int i = 0; i < count; i++)
            {
                if (padTransforms != null && i < padTransforms.Length && padTransforms[i] != null)
                {
                    _baseLocalPositions[i] = padTransforms[i].localPosition;
                }
                _lastTriggerTimes[i] = -10f;
            }
            RefreshStatus();
        }

        private void Update()
        {
            if (padTransforms == null || _pressTimers == null) return;
            for (int i = 0; i < padTransforms.Length; i++)
            {
                if (_pressTimers[i] <= 0f || padTransforms[i] == null) continue;
                _pressTimers[i] = Mathf.Max(0f, _pressTimers[i] - Time.deltaTime * 4.5f);
                float depth = _pressTimers[i] * 0.012f;
                Vector3 basePos = _baseLocalPositions[i];
                padTransforms[i].localPosition = new Vector3(basePos.x, basePos.y - depth, basePos.z);
            }
        }

        public void ToggleLocalMute()
        {
            _localMuted = !_localMuted;
            RefreshStatus();
        }

        public void PlayPad0() => TriggerPad(0, nameof(NetPlayPad0));
        public void PlayPad1() => TriggerPad(1, nameof(NetPlayPad1));
        public void PlayPad2() => TriggerPad(2, nameof(NetPlayPad2));
        public void PlayPad3() => TriggerPad(3, nameof(NetPlayPad3));
        public void PlayPad4() => TriggerPad(4, nameof(NetPlayPad4));
        public void PlayPad5() => TriggerPad(5, nameof(NetPlayPad5));
        public void PlayPad6() => TriggerPad(6, nameof(NetPlayPad6));
        public void PlayPad7() => TriggerPad(7, nameof(NetPlayPad7));
        public void PlayPad8() => TriggerPad(8, nameof(NetPlayPad8));
        public void PlayPad9() => TriggerPad(9, nameof(NetPlayPad9));
        public void PlayPad10() => TriggerPad(10, nameof(NetPlayPad10));
        public void PlayPad11() => TriggerPad(11, nameof(NetPlayPad11));
        public void PlayPad12() => TriggerPad(12, nameof(NetPlayPad12));
        public void PlayPad13() => TriggerPad(13, nameof(NetPlayPad13));
        public void PlayPad14() => TriggerPad(14, nameof(NetPlayPad14));
        public void PlayPad15() => TriggerPad(15, nameof(NetPlayPad15));

        public void NetPlayPad0() => ExecutePadLocal(0);
        public void NetPlayPad1() => ExecutePadLocal(1);
        public void NetPlayPad2() => ExecutePadLocal(2);
        public void NetPlayPad3() => ExecutePadLocal(3);
        public void NetPlayPad4() => ExecutePadLocal(4);
        public void NetPlayPad5() => ExecutePadLocal(5);
        public void NetPlayPad6() => ExecutePadLocal(6);
        public void NetPlayPad7() => ExecutePadLocal(7);
        public void NetPlayPad8() => ExecutePadLocal(8);
        public void NetPlayPad9() => ExecutePadLocal(9);
        public void NetPlayPad10() => ExecutePadLocal(10);
        public void NetPlayPad11() => ExecutePadLocal(11);
        public void NetPlayPad12() => ExecutePadLocal(12);
        public void NetPlayPad13() => ExecutePadLocal(13);
        public void NetPlayPad14() => ExecutePadLocal(14);
        public void NetPlayPad15() => ExecutePadLocal(15);

        private void TriggerPad(int index, string netEventName)
        {
            if (_lastTriggerTimes == null || index < 0 || index >= _lastTriggerTimes.Length) return;
            float now = Time.realtimeSinceStartup;
            if (now - _lastTriggerTimes[index] < debounceSeconds) return;
            _lastTriggerTimes[index] = now;
            SendCustomNetworkEvent(NetworkEventTarget.All, netEventName);
        }

        private void ExecutePadLocal(int index)
        {
            if (_pressTimers != null && index >= 0 && index < _pressTimers.Length)
            {
                _pressTimers[index] = 1.0f;
            }

            if (padLabels != null && index >= 0 && index < padLabels.Length && !string.IsNullOrEmpty(padLabels[index]))
            {
                _lastPlayedLabel = $"最近触发：{padLabels[index]}";
            }
            else
            {
                _lastPlayedLabel = $"最近触发：音效 {index + 1}";
            }

            if (!_localMuted && padAudioSource != null && padClips != null && index >= 0 && index < padClips.Length && padClips[index] != null)
            {
                padAudioSource.PlayOneShot(padClips[index], 0.92f);
            }

            RefreshStatus();
        }

        private void RefreshStatus()
        {
            if (statusText == null) return;
            string muteTag = _localMuted ? "已静音" : "已开启";
            statusText.text = $"音效打击垫 · {muteTag}\n{_lastPlayedLabel}";
        }
    }
}
