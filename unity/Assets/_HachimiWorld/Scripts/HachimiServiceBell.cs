using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Synced Boutique Brass Countertop Service Bell (Sprint 17 S17.1, BehaviourSyncMode.Manual).
    /// Clicking presses the brushed-brass plunger smoothly downward with a spring rebound and broadcasts
    /// a throttled boutique "叮~" bell chime + tiny warm brass shimmer ripple to everyone at the bar!
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class HachimiServiceBell : UdonSharpBehaviour
    {
        [SerializeField] private Transform plungerTransform;
        [SerializeField] private AudioSource bellAudio;
        [SerializeField] private ParticleSystem ringShimmerParticles;

        private Vector3 _plungerRestPos = Vector3.zero;
        private bool _hasRestPos = false;
        private float _pressAnim = 0f;
        private float _lastRingTime = -10f;
        private int _ringCount = 0;

        private void Start()
        {
            if (plungerTransform != null)
            {
                _plungerRestPos = plungerTransform.localPosition;
                _hasRestPos = true;
            }
            InteractionText = "敲响吧台按铃";
        }

        private void Update()
        {
            if (!_hasRestPos || plungerTransform == null || _pressAnim <= 0f) return;
            _pressAnim = Mathf.Max(0f, _pressAnim - Time.deltaTime * 4.5f);
            float dip = Mathf.Sin(_pressAnim * Mathf.PI) * 0.0055f;
            plungerTransform.localPosition = _plungerRestPos + new Vector3(0f, -dip, 0f);
        }

        public override void Interact()
        {
            RingBell();
        }

        public void RingBell()
        {
            if (Time.realtimeSinceStartup - _lastRingTime < 0.75f) return;
            _lastRingTime = Time.realtimeSinceStartup;
            SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetPlayBellRing));
        }

        public void NetPlayBellRing()
        {
            _ringCount++;
            _pressAnim = 1.0f;
            if (bellAudio != null && bellAudio.clip != null)
            {
                bellAudio.pitch = 1.18f + Random.Range(-0.03f, 0.03f);
                bellAudio.PlayOneShot(bellAudio.clip, 0.68f);
            }
            if (ringShimmerParticles != null)
            {
                ringShimmerParticles.Emit(8);
            }
        }

        public int GetRingCount() => _ringCount;
    }
}
