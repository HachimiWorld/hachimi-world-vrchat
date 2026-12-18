using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive Hachimi community meme prop (#1699 C): clicking or using while held
    /// triggers a synced 3D audio reaction with a lively elastic bounce animation.
    /// VR Drop Physics (#1779):
    /// - Releasing near home (< 0.24m) seats it cleanly upright at its home spot.
    /// - Releasing away enables real gravity (NEVER freezes sideways in mid-air!) and
    ///   gently returns it upright to home after 45s idle (or immediately if below floor).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
    public class HachimiInteractiveProp : UdonSharpBehaviour
    {
        [SerializeField] private AudioSource reactionAudio;
        [SerializeField] private float cooldownSeconds = 1.2f;
        [SerializeField] private float bounceAmplitude = 0.14f;
        [SerializeField] private float bounceDuration = 0.38f;
        [SerializeField] private float autoReturnSeconds = 45f;

        private Vector3 _baseScale;
        private Vector3 _homePos;
        private Quaternion _homeRot;
        private VRCObjectSync _objectSync;
        private Rigidbody _rb;
        private bool _isHeld = false;
        private float _idleTimer = 0f;
        private float _lastTriggerTime = -10f;
        private float _bounceTimer = -1f;
        private int _reactionCount = 0;

        private void Start()
        {
            _baseScale = transform.localScale;
            _homePos = transform.position;
            _homeRot = transform.rotation;
            _objectSync = (VRCObjectSync)GetComponent(typeof(VRCObjectSync));
            _rb = GetComponent<Rigidbody>();
        }

        private void Update()
        {
            if (_bounceTimer >= 0f)
            {
                _bounceTimer += Time.deltaTime;
                if (_bounceTimer >= bounceDuration)
                {
                    _bounceTimer = -1f;
                    transform.localScale = _baseScale;
                }
                else
                {
                    float t = _bounceTimer / Mathf.Max(0.01f, bounceDuration);
                    float decay = 1.0f - t;
                    float wave = Mathf.Sin(t * Mathf.PI * 2.5f) * decay * bounceAmplitude;
                    transform.localScale = new Vector3(
                        _baseScale.x * (1.0f - wave * 0.55f),
                        _baseScale.y * (1.0f + wave),
                        _baseScale.z * (1.0f - wave * 0.55f)
                    );
                }
            }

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
            else
            {
                EnableDropGravity();
            }
        }

        private void EnableDropGravity()
        {
            if (_objectSync != null)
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

        public override void Interact()
        {
            TriggerReaction();
        }

        public override void OnPickupUseDown()
        {
            TriggerReaction();
        }

        public void TriggerReaction()
        {
            if (Time.time - _lastTriggerTime < cooldownSeconds) return;
            _lastTriggerTime = Time.time;
            SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetPlayReaction));
        }

        public void NetPlayReaction()
        {
            _reactionCount++;
            _bounceTimer = 0f;
            if (reactionAudio != null)
            {
                reactionAudio.pitch = UnityEngine.Random.Range(0.96f, 1.05f);
                reactionAudio.Play();
            }
        }

        public int GetReactionCount()
        {
            return _reactionCount;
        }
    }
}
