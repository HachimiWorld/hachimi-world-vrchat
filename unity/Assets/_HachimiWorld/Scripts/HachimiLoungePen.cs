using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Grabbable 3D glowing lounge stylus pen (#1699 A): hold trigger/use to draw
    /// luminous ink trails in mid-air, synced via lightweight network events with auto-return.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
    public class HachimiLoungePen : UdonSharpBehaviour
    {
        [SerializeField] private TrailRenderer trailRenderer;
        [SerializeField] private AudioSource clickAudio;
        [SerializeField] private float autoReturnIdleSeconds = 120f;

        private Vector3 _homePos;
        private Quaternion _homeRot;
        private VRC_Pickup _pickup;
        private Rigidbody _rb;
        private bool _isHeld = false;
        private float _idleTimer = 0f;
        private bool _isDrawing = false;

        private void Start()
        {
            _homePos = transform.position;
            _homeRot = transform.rotation;
            _pickup = (VRC_Pickup)GetComponent(typeof(VRC_Pickup));
            _rb = GetComponent<Rigidbody>();
            if (trailRenderer != null)
            {
                trailRenderer.emitting = false;
            }
        }

        private void Update()
        {
            if (_isHeld || autoReturnIdleSeconds <= 0f) return;
            if (Vector3.Distance(transform.position, _homePos) > 0.06f)
            {
                _idleTimer += Time.deltaTime;
                if (_idleTimer >= autoReturnIdleSeconds)
                {
                    _idleTimer = 0f;
                    if (Networking.IsOwner(gameObject))
                    {
                        ReturnToTray();
                    }
                }
            }
            else
            {
                _idleTimer = 0f;
            }
        }

        public override void OnPickup()
        {
            _isHeld = true;
            _idleTimer = 0f;
        }

        public override void OnDrop()
        {
            _isHeld = false;
            _idleTimer = 0f;
            SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetStopDrawing));
        }

        public override void OnPickupUseDown()
        {
            _idleTimer = 0f;
            SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetStartDrawing));
            if (clickAudio != null)
            {
                clickAudio.Play();
            }
        }

        public override void OnPickupUseUp()
        {
            SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetStopDrawing));
        }

        public void NetStartDrawing()
        {
            _isDrawing = true;
            if (trailRenderer != null)
            {
                trailRenderer.emitting = true;
            }
        }

        public void NetStopDrawing()
        {
            _isDrawing = false;
            if (trailRenderer != null)
            {
                trailRenderer.emitting = false;
            }
        }

        public void NetClearTrail()
        {
            _isDrawing = false;
            if (trailRenderer != null)
            {
                trailRenderer.emitting = false;
                trailRenderer.Clear();
            }
        }

        public void ReturnToTray()
        {
            if (_pickup != null && _pickup.IsHeld)
            {
                _pickup.Drop();
            }
            _isHeld = false;
            _idleTimer = 0f;
            if (_rb != null)
            {
                _rb.velocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
            transform.SetPositionAndRotation(_homePos, _homeRot);
        }

        public bool IsDrawing()
        {
            return _isDrawing;
        }
    }
}
