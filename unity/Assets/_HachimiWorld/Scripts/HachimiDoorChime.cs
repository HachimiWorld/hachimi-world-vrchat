using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Clickable Vintage Brass Shopkeeper Door Chime on Hero_BoutiqueEntryDoor (Sprint 8 S8.1, local-only).
    /// Swings the hanging brass bell with damped pendulum physics and plays a warm crisp brass chime!
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiDoorChime : UdonSharpBehaviour
    {
        [SerializeField] private Transform bellPivot;
        [SerializeField] private AudioSource chimeAudio;
        [SerializeField] private float maxSwingDeg = 26f;

        private Quaternion _restLocalRot;
        private bool _hasRest = false;
        private float _swingTime = -1f;
        private int _ringCount = 0;

        private void Start()
        {
            InteractionText = "摇响门铃";
            if (bellPivot != null)
            {
                _restLocalRot = bellPivot.localRotation;
                _hasRest = true;
            }
        }

        private void Update()
        {
            if (_swingTime < 0f || !_hasRest || bellPivot == null) return;
            _swingTime += Time.deltaTime;
            if (_swingTime >= 2.8f)
            {
                _swingTime = -1f;
                bellPivot.localRotation = _restLocalRot;
                return;
            }
            float deg = Mathf.Sin(_swingTime * 13.5f) * Mathf.Exp(-_swingTime * 2.1f) * maxSwingDeg;
            bellPivot.localRotation = Quaternion.Euler(0f, 0f, deg) * _restLocalRot;
        }

        public override void Interact()
        {
            RingBell();
        }

        public void RingBell()
        {
            _ringCount++;
            _swingTime = 0f;
            if (chimeAudio != null && chimeAudio.clip != null)
            {
                chimeAudio.pitch = UnityEngine.Random.Range(1.26f, 1.38f);
                chimeAudio.PlayOneShot(chimeAudio.clip, 0.48f);
            }
        }

        public int GetRingCount() => _ringCount;
    }
}
