using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive grabbable lounge drink (Whiskey Highball / Matcha Honey Latte).
    /// - Left-click / Trigger while holding: Take a sip (liquid lowers 3 -> 2 -> 1 -> 0 Empty -> Refill!).
    /// - Clink two drinks together: Plays crisp crystal clink SFX + bursts golden cheers sparkles!
    /// - Auto-returns neatly to its coaster after 120s idle if left elsewhere.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
    public class HachimiDrinkGlass : UdonSharpBehaviour
    {
        [Header("Liquid & Ice Parts")]
        [SerializeField] private Transform liquidTransform;
        [SerializeField] private GameObject iceOrFoamObject;

        [Header("Audio & Cheers VFX")]
        [SerializeField] private AudioSource sipAudio;
        [SerializeField] private AudioSource clinkAudio;
        [SerializeField] private ParticleSystem cheersParticles;

        [Header("Behavior")]
        [SerializeField] private float clinkCooldownSeconds = 1.1f;
        [SerializeField] private float autoReturnSeconds = 45f;

        [UdonSynced] private int _sipStage = 3; // 3=Full, 2=2/3, 1=1/3, 0=Empty

        private Vector3 _homePos;
        private Quaternion _homeRot;
        private VRCObjectSync _objectSync;
        private Rigidbody _rb;
        private Vector3 _liquidBaseScale = Vector3.one;
        private bool _liquidIsZUp = false;
        private int _appliedStage = -1;
        private bool _isHeld = false;
        private float _idleTimer = 0f;
        private float _lastClinkTime = -10f;

        private void Start()
        {
            _homePos = transform.position;
            _homeRot = transform.rotation;
            _objectSync = (VRCObjectSync)GetComponent(typeof(VRCObjectSync));
            _rb = GetComponent<Rigidbody>();
            if (liquidTransform != null)
            {
                _liquidBaseScale = liquidTransform.localScale;
                _liquidIsZUp = Mathf.Abs(Vector3.Dot(liquidTransform.localRotation * Vector3.forward, Vector3.up)) > 0.7f;
            }
            ApplyLiquidVisual();
        }

        private void Update()
        {
            if (_appliedStage != _sipStage)
            {
                ApplyLiquidVisual();
            }

            if (_isHeld) return;
            if (!Networking.IsOwner(gameObject)) return;

            if (transform.position.y < -0.5f)
            {
                ReturnToCoaster();
                return;
            }

            if (Vector3.SqrMagnitude(transform.position - _homePos) > 0.04f)
            {
                _idleTimer += Time.deltaTime;
                if (_idleTimer >= autoReturnSeconds)
                {
                    ReturnToCoaster();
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
                ReturnToCoaster();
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
            TriggerSipOrRefill();
        }

        public void TriggerSipOrRefill()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }

            if (_sipStage > 0)
            {
                _sipStage--;
                ApplyLiquidVisual();
                SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetPlaySipFx));
            }
            else
            {
                _sipStage = 3;
                ApplyLiquidVisual();
                SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetPlayCheersFx));
            }
        }

        public int GetSipStage()
        {
            return _sipStage;
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other == null) return;
            if (Time.realtimeSinceStartup - _lastClinkTime < clinkCooldownSeconds) return;

            HachimiDrinkGlass otherDrink = other.GetComponent<HachimiDrinkGlass>();
            if (otherDrink == null)
            {
                otherDrink = other.GetComponentInParent<HachimiDrinkGlass>();
            }
            if (otherDrink == null || otherDrink == this) return;

            _lastClinkTime = Time.realtimeSinceStartup;
            // Only the owner (or lower instance ID if both local) fires the network cheers burst
            if (Networking.IsOwner(gameObject))
            {
                SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetPlayCheersFx));
            }
        }

        public void NetPlaySipFx()
        {
            if (sipAudio != null && sipAudio.clip != null)
            {
                sipAudio.pitch = UnityEngine.Random.Range(0.95f, 1.06f);
                sipAudio.PlayOneShot(sipAudio.clip, 0.85f);
            }
            // Sprint 13 S13.3: Delicate warm champagne-gold "干杯 / Cheers!" sparkle puff on every sip!
            if (cheersParticles != null)
            {
                cheersParticles.Emit(8);
            }
            ApplyLiquidVisual();
        }

        public void NetPlayCheersFx()
        {
            _lastClinkTime = Time.realtimeSinceStartup;
            if (clinkAudio != null && clinkAudio.clip != null)
            {
                clinkAudio.pitch = UnityEngine.Random.Range(0.96f, 1.05f);
                clinkAudio.PlayOneShot(clinkAudio.clip, 0.92f);
            }
            if (cheersParticles != null)
            {
                cheersParticles.Play();
            }
            ApplyLiquidVisual();
        }

        public void ReturnToCoaster()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _isHeld = false;
            _idleTimer = 0f;
            _sipStage = 3;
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
            ApplyLiquidVisual();
        }

        public override void OnDeserialization()
        {
            ApplyLiquidVisual();
        }

        private void ApplyLiquidVisual()
        {
            _appliedStage = _sipStage;
            float yScale = 1.0f;
            if (_sipStage == 2) yScale = 0.64f;
            else if (_sipStage == 1) yScale = 0.30f;
            else if (_sipStage <= 0) yScale = 0.01f;

            if (liquidTransform != null)
            {
                liquidTransform.gameObject.SetActive(_sipStage > 0);
                liquidTransform.localScale = _liquidIsZUp
                    ? new Vector3(_liquidBaseScale.x, _liquidBaseScale.y, _liquidBaseScale.z * yScale)
                    : new Vector3(_liquidBaseScale.x, _liquidBaseScale.y * yScale, _liquidBaseScale.z);
            }
            if (iceOrFoamObject != null)
            {
                iceOrFoamObject.SetActive(_sipStage > 0);
            }
        }
    }
}
