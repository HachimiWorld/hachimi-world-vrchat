using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Hidden 404 Shrine Cassette Deck easter egg ("404 秘密八音盒磁带" — Sprint 5 3-Mood Upgrade).
    /// Clicking cycles 3 distinct cozy lo-fi Easter egg audio moods (怀旧八音盒 1.0x / 深夜慢放 Lo-Fi 0.82x / 极秘星光弦 1.18x) -> Off,
    /// with gentle cassette hover pulse and warm musical sparkle particles!
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class Secret404CassettePlayer : UdonSharpBehaviour
    {
        [Header("Audio & Visual")]
        [SerializeField] private AudioSource musicBoxAudio;
        [SerializeField] private Transform cassetteTransform;
        [SerializeField] private ParticleSystem noteParticles;

        private Vector3 _baseLocalPos;
        private Quaternion _baseLocalRot;
        private float _playTimer = 0f;
        private int _triggerCount = 0;
        private int _moodIndex = -1; // -1 = Off, 0 = 怀旧八音盒 (1.0x), 1 = 深夜慢放 Lo-Fi (0.82x), 2 = 极秘星光弦 (1.18x)

        private void Start()
        {
            if (cassetteTransform == null) cassetteTransform = transform;
            _baseLocalPos = cassetteTransform.localPosition;
            _baseLocalRot = cassetteTransform.localRotation;
            InteractionText = "播放磁带";
        }

        private void Update()
        {
            if (_playTimer > 0f)
            {
                _playTimer -= Time.deltaTime;
                float speedMul = _moodIndex == 1 ? 0.78f : (_moodIndex == 2 ? 1.25f : 1.0f);
                float hover = 0.012f + Mathf.Sin(Time.time * 3.4f * speedMul) * 0.008f;
                float tilt = Mathf.Sin(Time.time * 2.2f * speedMul) * 5.0f;
                cassetteTransform.localPosition = _baseLocalPos + new Vector3(0f, hover, 0f);
                cassetteTransform.localRotation = _baseLocalRot * Quaternion.Euler(0f, tilt, 0f);
                if (_playTimer <= 0f)
                {
                    _moodIndex = -1;
                    cassetteTransform.localPosition = _baseLocalPos;
                    cassetteTransform.localRotation = _baseLocalRot;
                    InteractionText = "播放磁带";
                }
            }
        }

        public override void Interact()
        {
            SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetToggleMusicBox));
        }

        public void NetToggleMusicBox()
        {
            _triggerCount++;
            if (musicBoxAudio == null || musicBoxAudio.clip == null) return;

            // Cycle: Off(-1) -> 0 (Music Box 1.0x) -> 1 (Slowed Lo-Fi 0.82x) -> 2 (High Celesta 1.18x) -> Off(-1)
            if (_moodIndex >= 2)
            {
                _moodIndex = -1;
                musicBoxAudio.Stop();
                _playTimer = 0f;
                cassetteTransform.localPosition = _baseLocalPos;
                cassetteTransform.localRotation = _baseLocalRot;
                if (noteParticles != null) noteParticles.Stop();
                InteractionText = "播放磁带";
                return;
            }

            _moodIndex++;
            float pitch = _moodIndex == 0 ? 1.00f : (_moodIndex == 1 ? 0.82f : 1.18f);
            musicBoxAudio.Stop();
            musicBoxAudio.pitch = pitch;
            musicBoxAudio.Play();
            _playTimer = musicBoxAudio.clip.length / Mathf.Max(0.5f, pitch);
            if (noteParticles != null)
            {
                if (!noteParticles.isPlaying) noteParticles.Play();
                noteParticles.Emit(6);
            }

            if (_moodIndex == 0)
                InteractionText = "切换磁带：慢放";
            else if (_moodIndex == 1)
                InteractionText = "切换磁带：星光弦";
            else
                InteractionText = "停止磁带";
        }

        public bool IsMusicBoxPlaying()
        {
            return musicBoxAudio != null && musicBoxAudio.isPlaying;
        }

        public int GetTriggerCount()
        {
            return _triggerCount;
        }

        public int GetMoodIndex()
        {
            return _moodIndex;
        }
    }
}
