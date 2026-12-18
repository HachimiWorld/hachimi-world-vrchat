using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive grabbable Winter Skyline Christmas Snowglobe ("星空圣诞水晶雪花球").
    /// - Left-click / Trigger while holding: Shakes the snowglobe, plays sparkling sleigh-bell & celesta chime,
    ///   and bursts swirling white snowflakes inside the crystal glass dome (synced to all players!).
    /// - Auto-returns neatly to the lounge coffee table after 120s idle.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
    public class HachimiSnowglobe : UdonSharpBehaviour
    {
        [Header("Audio & Snow VFX")]
        [SerializeField] private AudioSource chimeAudio;
        [SerializeField] private ParticleSystem innerSnowParticles;

        [Header("Behavior")]
        [SerializeField] private float shakeCooldownSeconds = 1.4f;
        [SerializeField] private float autoReturnSeconds = 45f;

        private Vector3 _homePos;
        private Quaternion _homeRot;
        private VRCObjectSync _objectSync;
        private Rigidbody _rb;
        private bool _isHeld = false;
        private float _idleTimer = 0f;
        private float _lastShakeTime = -10f;
        private int _shakeCount = 0;

        private void Start()
        {
            _homePos = transform.position;
            _homeRot = transform.rotation;
            _objectSync = (VRCObjectSync)GetComponent(typeof(VRCObjectSync));
            _rb = GetComponent<Rigidbody>();
        }

        private void Update()
        {
            if (_isHeld) return;
            if (!Networking.IsOwner(gameObject)) return;

            if (transform.position.y < -0.5f)
            {
                ReturnHome();
                return;
            }

            if (Vector3.SqrMagnitude(transform.position - _homePos) > 0.04f)
            {
                _idleTimer += Time.deltaTime;
                if (_idleTimer >= autoReturnSeconds)
                {
                    ReturnHome();
                }
            }
        }

        public override void OnPickup()
        {
            _isHeld = true;
            _idleTimer = 0f;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
        }

        public override void OnDrop()
        {
            _isHeld = false;
            _idleTimer = 0f;
            if (!Networking.IsOwner(gameObject)) return;

            if (Vector3.SqrMagnitude(transform.position - _homePos) <= 0.0576f)
            {
                ReturnHome();
            }
            else if (_objectSync != null)
            {
                _objectSync.SetKinematic(false);
                _objectSync.SetGravity(true);
            }
            else if (_rb != null)
            {
                _rb.isKinematic = false;
                _rb.useGravity = true;
            }
        }

        public override void OnPickupUseDown()
        {
            ShakeSnowglobe();
        }

        public void ShakeSnowglobe()
        {
            float now = Time.realtimeSinceStartup;
            if (now - _lastShakeTime < shakeCooldownSeconds) return;
            _lastShakeTime = now;
            SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetPlaySnowglobeFx));
        }

        public void NetPlaySnowglobeFx()
        {
            _shakeCount++;
            if (chimeAudio != null && chimeAudio.clip != null)
            {
                chimeAudio.pitch = UnityEngine.Random.Range(0.97f, 1.04f);
                chimeAudio.PlayOneShot(chimeAudio.clip, 0.85f);
            }
            if (innerSnowParticles != null)
            {
                innerSnowParticles.Play();
            }
        }

        public int GetShakeCount()
        {
            return _shakeCount;
        }

        public void ReturnHome()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _isHeld = false;
            _idleTimer = 0f;
            if (_objectSync != null)
            {
                _objectSync.SetGravity(false);
                _objectSync.SetKinematic(true);
                _objectSync.FlagDiscontinuity();
            }
            else if (_rb != null)
            {
                _rb.useGravity = false;
                _rb.isKinematic = true;
            }
            transform.SetPositionAndRotation(_homePos, _homeRot);
            if (_rb != null && !_rb.isKinematic)
            {
                _rb.velocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
        }
    }
}
