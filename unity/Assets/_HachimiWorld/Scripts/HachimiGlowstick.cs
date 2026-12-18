using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Tokyo Live Concert Kingblade Glowstick with 6 synced color modes + ribbon TrailRenderer.
    /// - Left-click / Trigger while holding: Cycles color (Hachimi Orange -> Mung Green -> Starlight Blue -> Sakura Pink -> Champagne Gold -> Rainbow Auto-Flow).
    /// - Waving leaves a soft glowing concert trail!
    /// - Auto-returns to its lounge stand after 120s idle.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
    public class HachimiGlowstick : UdonSharpBehaviour
    {
        [Header("Visual Parts")]
        [SerializeField] private Renderer lightTubeRenderer;
        [SerializeField] private TrailRenderer ribbonTrail;
        [SerializeField] private int initialColorIndex = 0;

        [Header("Behavior")]
        [SerializeField] private float autoReturnSeconds = 45f;

        [UdonSynced] private int _colorIndex = 0; // 0..4 fixed, 5=rainbow flow

        private Vector3 _homePos;
        private Quaternion _homeRot;
        private VRCObjectSync _objectSync;
        private Rigidbody _rb;
        private bool _isHeld = false;
        private float _idleTimer = 0f;
        private int _appliedColorIndex = -1;
        private MaterialPropertyBlock _mpb;
        private int _colorPropId;
        private int _emissionPropId;
        private Color[] _palette;

        private void Start()
        {
            _homePos = transform.position;
            _homeRot = transform.rotation;
            _objectSync = (VRCObjectSync)GetComponent(typeof(VRCObjectSync));
            _rb = GetComponent<Rigidbody>();
            _mpb = new MaterialPropertyBlock();
            _colorPropId = VRCShader.PropertyToID("_Color");
            _emissionPropId = VRCShader.PropertyToID("_EmissionColor");
            _palette = new Color[]
            {
                new Color(1.00f, 0.44f, 0.13f), // 0: Hachimi Orange (#FF7022)
                new Color(0.58f, 0.76f, 0.24f), // 1: Mung Bean Green (#94C33E)
                new Color(0.24f, 0.64f, 1.00f), // 2: Starlight Blue
                new Color(1.00f, 0.42f, 0.68f), // 3: Sakura Pink
                new Color(1.00f, 0.82f, 0.34f)  // 4: Champagne Gold
            };

            if (Networking.IsOwner(gameObject))
            {
                _colorIndex = Mathf.Clamp(initialColorIndex, 0, 5);
            }
            ApplyColorVisual(GetCurrentColor());
            if (ribbonTrail != null) ribbonTrail.emitting = false;
        }

        private void Update()
        {
            if (_colorIndex == 5)
            {
                ApplyColorVisual(GetCurrentColor());
            }
            else if (_appliedColorIndex != _colorIndex)
            {
                ApplyColorVisual(GetCurrentColor());
            }

            if (ribbonTrail != null)
            {
                ribbonTrail.emitting = _isHeld;
            }

            if (_isHeld) return;
            if (!Networking.IsOwner(gameObject)) return;

            if (transform.position.y < -0.5f)
            {
                ReturnToStand();
                return;
            }

            if (Vector3.SqrMagnitude(transform.position - _homePos) > 0.04f)
            {
                _idleTimer += Time.deltaTime;
                if (_idleTimer >= autoReturnSeconds)
                {
                    ReturnToStand();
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
            if (ribbonTrail != null)
            {
                ribbonTrail.Clear();
                ribbonTrail.emitting = true;
            }
        }

        public override void OnDrop()
        {
            _isHeld = false;
            _idleTimer = 0f;
            if (ribbonTrail != null) ribbonTrail.emitting = false;
            if (!Networking.IsOwner(gameObject)) return;

            if (Vector3.SqrMagnitude(transform.position - _homePos) <= 0.0576f)
            {
                ReturnToStand();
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
            CycleColor();
        }

        public void CycleColor()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _colorIndex = (_colorIndex + 1) % 6;
            ApplyColorVisual(GetCurrentColor());
        }

        public int GetColorIndex()
        {
            return _colorIndex;
        }

        public override void OnDeserialization()
        {
            ApplyColorVisual(GetCurrentColor());
        }

        public void ReturnToStand()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _isHeld = false;
            _idleTimer = 0f;
            if (ribbonTrail != null)
            {
                ribbonTrail.emitting = false;
                ribbonTrail.Clear();
            }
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

        private Color GetCurrentColor()
        {
            if (_palette == null || _palette.Length == 0) return new Color(1.0f, 0.44f, 0.13f);
            if (_colorIndex == 5)
            {
                float t = Time.time * 1.4f;
                float r = 0.55f + 0.45f * Mathf.Sin(t);
                float g = 0.55f + 0.45f * Mathf.Sin(t + 2.094f);
                float b = 0.55f + 0.45f * Mathf.Sin(t + 4.188f);
                return new Color(r, g, b);
            }
            return _palette[Mathf.Clamp(_colorIndex, 0, _palette.Length - 1)];
        }

        private void ApplyColorVisual(Color c)
        {
            _appliedColorIndex = _colorIndex;
            if (lightTubeRenderer != null && _mpb != null)
            {
                lightTubeRenderer.GetPropertyBlock(_mpb);
                _mpb.SetColor(_colorPropId, c);
                _mpb.SetColor(_emissionPropId, c * 0.82f);
                lightTubeRenderer.SetPropertyBlock(_mpb);
            }
            if (ribbonTrail != null)
            {
                ribbonTrail.startColor = new Color(c.r, c.g, c.b, 0.85f);
                ribbonTrail.endColor = new Color(c.r, c.g, c.b, 0.0f);
            }
        }
    }
}
