using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Synced Bar Counter "♪ 打Call / 喜欢" reaction button!
    /// Clicking triggers a warm Hachimi-orange & golden musical sparkle fountain above the bar
    /// + cheerful harmonic chime + tactile elastic keycap bounce for all players in the instance!
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class HachimiBarCallButton : UdonSharpBehaviour
    {
        [SerializeField] private ParticleSystem callSparkles;
        [SerializeField] private AudioSource chimeAudio;
        [SerializeField] private Transform buttonCap;
        [SerializeField] private float cooldownSeconds = 0.75f;

        private float _lastTriggerTime = -10f;
        private Vector3 _capRestLocalPos;
        private bool _hasCapRest = false;
        private float _bounceTimer = 0f;
        private int _callCount = 0;

        private void Start()
        {
            InteractionText = "为当前曲目喝彩";
            if (buttonCap != null)
            {
                _capRestLocalPos = buttonCap.localPosition;
                _hasCapRest = true;
            }
        }

        private void Update()
        {
            if (!_hasCapRest || buttonCap == null || _bounceTimer <= 0f) return;
            _bounceTimer -= Time.deltaTime;
            float t = Mathf.Clamp01(_bounceTimer / 0.24f);
            float dip = Mathf.Sin(t * Mathf.PI) * 0.008f;
            buttonCap.localPosition = _capRestLocalPos + new Vector3(0f, -dip, 0f);
            if (_bounceTimer <= 0f)
            {
                buttonCap.localPosition = _capRestLocalPos;
            }
        }

        public override void Interact()
        {
            TriggerCall();
        }

        public void TriggerCall()
        {
            float now = Time.realtimeSinceStartup;
            if (now - _lastTriggerTime < cooldownSeconds) return;
            _lastTriggerTime = now;
            SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetTriggerCall));
        }

        public void NetTriggerCall()
        {
            _callCount++;
            _bounceTimer = 0.24f;
            if (callSparkles != null)
            {
                if (!callSparkles.isPlaying) callSparkles.Play();
                callSparkles.Emit(16);
            }
            if (chimeAudio != null && chimeAudio.clip != null)
            {
                chimeAudio.pitch = UnityEngine.Random.Range(1.12f, 1.28f);
                chimeAudio.PlayOneShot(chimeAudio.clip, 0.55f);
            }
        }

        public int GetCallCount() => _callCount;
    }
}
