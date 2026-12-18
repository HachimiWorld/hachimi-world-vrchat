using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Cozy interactive Mambo Cat Pat Lamp: tap or use while held to cycle 4 warm mood glow colors
    /// accompanied by a soft wooden bell chime.
    /// Uses MaterialPropertyBlock (zero .material instance leak!) and supports real VR drop gravity
    /// + 45s upright auto-return when attached to a grabbable pickup lamp.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MamboPatLamp : UdonSharpBehaviour
    {
        [SerializeField] private Renderer[] glowRenderers;
        [SerializeField] private AudioSource chimeAudio;
        [SerializeField] private float autoReturnSeconds = 45f;

        private int _modeIndex = 0;
        private MaterialPropertyBlock _mpb;
        private int _emissionPropId;

        private Vector3 _homePos;
        private Quaternion _homeRot;
        private VRCObjectSync _objectSync;
        private Rigidbody _rb;
        private bool _isPickup = false;
        private bool _isHeld = false;
        private float _idleTimer = 0f;

        private void Start()
        {
            InteractionText = "切换夜灯光色";
            _mpb = new MaterialPropertyBlock();
            _emissionPropId = VRCShader.PropertyToID("_EmissionColor");
            _homePos = transform.position;
            _homeRot = transform.rotation;
            _objectSync = (VRCObjectSync)GetComponent(typeof(VRCObjectSync));
            _rb = GetComponent<Rigidbody>();
            _isPickup = GetComponent(typeof(VRC_Pickup)) != null;
        }

        private void Update()
        {
            if (!_isPickup || _isHeld) return;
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
            if (!_isPickup || !Networking.IsOwner(gameObject)) return;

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
        }

        public override void Interact()
        {
            CycleMood();
        }

        public override void OnPickupUseDown()
        {
            CycleMood();
        }

        public void CycleMood()
        {
            _modeIndex = (_modeIndex + 1) % 4;
            Color emission = new Color(1.0f, 0.90f, 0.65f) * 1.4f; // Warm Honey Gold
            if (_modeIndex == 1) emission = new Color(1.0f, 0.44f, 0.13f) * 1.5f; // Hachimi Orange
            else if (_modeIndex == 2) emission = new Color(0.58f, 0.76f, 0.24f) * 1.3f; // Mung Green
            else if (_modeIndex == 3) emission = new Color(0.55f, 0.75f, 1.0f) * 1.3f; // Moonlight Blue

            if (glowRenderers != null && _mpb != null)
            {
                for (int i = 0; i < glowRenderers.Length; i++)
                {
                    Renderer r = glowRenderers[i];
                    if (r != null)
                    {
                        r.GetPropertyBlock(_mpb);
                        _mpb.SetColor(_emissionPropId, emission);
                        r.SetPropertyBlock(_mpb);
                    }
                }
            }

            if (chimeAudio != null)
            {
                chimeAudio.Play();
            }
        }
    }
}
