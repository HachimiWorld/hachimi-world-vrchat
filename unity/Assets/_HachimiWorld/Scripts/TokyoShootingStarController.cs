using UdonSharp;
using UnityEngine;

namespace HachimiWorld
{
    /// <summary>
    /// Local starry-night shooting star & West Window Sill Wish Bell controller.
    /// - Automatically glides a delicate meteor across the Tokyo Tower night sky every 22-38s
    ///   when EnvironmentController is in Late-Night Lounge preset (preset == 0).
    /// - Clicking the brushed-brass Wish Bell on the West Window sill rings the temple chime,
    ///   swings the hanging bell gently, and summons a bright golden wish shooting star right across the window!
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TokyoShootingStarController : UdonSharpBehaviour
    {
        [Header("Shooting Star Rig")]
        [SerializeField] private Transform starHeadTransform;
        [SerializeField] private TrailRenderer starTrail;

        [Header("Window Sill Wish Bell")]
        [SerializeField] private Transform bellDomeTransform;
        [SerializeField] private AudioSource wishChimeAudio;
        [SerializeField] private ParticleSystem wishSparkleParticles;

        [Header("Environment Link")]
        [SerializeField] private EnvironmentController environmentController;

        [Header("Timing")]
        [SerializeField] private float minAutoInterval = 22f;
        [SerializeField] private float maxAutoInterval = 38f;
        [SerializeField] private float wishCooldownSeconds = 3.2f;

        private bool _starActive = false;
        private float _starElapsed = 0f;
        private float _starDuration = 1.65f;
        private Vector3 _starStartPos;
        private Vector3 _starEndPos;
        private float _nextAutoTimer = 14f;
        private float _lastWishTime = -10f;
        private float _bellSwingTimer = 0f;
        private Quaternion _bellInitLocalRot = Quaternion.identity;
        private int _wishCount = 0;

        private void Start()
        {
            InteractionText = "摇响许愿铃";
            if (bellDomeTransform != null)
            {
                _bellInitLocalRot = bellDomeTransform.localRotation;
            }
            if (starHeadTransform != null)
            {
                starHeadTransform.gameObject.SetActive(false);
            }
            if (starTrail != null)
            {
                starTrail.emitting = false;
            }
            _nextAutoTimer = UnityEngine.Random.Range(10f, 18f);
        }

        private void Update()
        {
            // Physically accurate damped harmonic pendulum swing from the top hook eyelet (local X = perpendicular to arch plane, zero clipping!)
            if (_bellSwingTimer > 0f && bellDomeTransform != null)
            {
                _bellSwingTimer -= Time.deltaTime;
                float elapsed = Mathf.Max(0f, 2.6f - _bellSwingTimer);
                float angle = Mathf.Sin(elapsed * 10.5f) * Mathf.Exp(-elapsed * 1.35f) * 24f;
                bellDomeTransform.localRotation = _bellInitLocalRot * Quaternion.Euler(angle, 0f, 0f);
                if (_bellSwingTimer <= 0f)
                {
                    bellDomeTransform.localRotation = _bellInitLocalRot;
                }
            }

            // Active shooting star glide across the West Tokyo skyline
            if (_starActive && starHeadTransform != null)
            {
                _starElapsed += Time.deltaTime;
                float t = Mathf.Clamp01(_starElapsed / _starDuration);
                float eased = 1f - (1f - t) * (1f - t);
                Vector3 p = Vector3.Lerp(_starStartPos, _starEndPos, eased);
                p.y += Mathf.Sin(t * Mathf.PI) * 1.4f; // subtle atmospheric arc
                starHeadTransform.position = p;

                if (t >= 1f)
                {
                    _starActive = false;
                    if (starTrail != null) starTrail.emitting = false;
                    starHeadTransform.gameObject.SetActive(false);
                }
                return;
            }

            // Ambient shooting star only during clear starry Late-Night Lounge preset
            bool clearNight = environmentController == null || environmentController.GetCurrentPreset() == 0;
            if (!clearNight) return;

            _nextAutoTimer -= Time.deltaTime;
            if (_nextAutoTimer <= 0f)
            {
                LaunchStar(false);
                _nextAutoTimer = UnityEngine.Random.Range(minAutoInterval, maxAutoInterval);
            }
        }

        public override void Interact()
        {
            SummonWishStar();
        }

        public void SummonWishStar()
        {
            float now = Time.realtimeSinceStartup;
            if (now - _lastWishTime < wishCooldownSeconds) return;
            _lastWishTime = now;

            _wishCount++;
            _bellSwingTimer = 2.6f;
            if (wishChimeAudio != null && wishChimeAudio.clip != null)
            {
                wishChimeAudio.pitch = UnityEngine.Random.Range(0.98f, 1.03f);
                wishChimeAudio.PlayOneShot(wishChimeAudio.clip, 0.85f);
            }
            if (wishSparkleParticles != null)
            {
                wishSparkleParticles.Play();
            }

            LaunchStar(true);
            _nextAutoTimer = UnityEngine.Random.Range(minAutoInterval, maxAutoInterval);
        }

        public bool IsStarActive()
        {
            return _starActive;
        }

        public int GetWishCount()
        {
            return _wishCount;
        }

        private void LaunchStar(bool brightHeroWish)
        {
            if (starHeadTransform == null) return;

            // Glide right across the West floor-to-ceiling window skyline (X ≈ -36, visible behind Tokyo Tower!)
            float xPlane = brightHeroWish ? -34f : -42f;
            float zStart = brightHeroWish ? 18f : UnityEngine.Random.Range(10f, 24f);
            float zEnd = brightHeroWish ? -18f : zStart - UnityEngine.Random.Range(22f, 34f);
            float yStart = brightHeroWish ? 13.5f : UnityEngine.Random.Range(13f, 19f);
            float yEnd = brightHeroWish ? 5.8f : yStart - UnityEngine.Random.Range(5.5f, 9.5f);

            _starStartPos = new Vector3(xPlane, yStart, zStart);
            _starEndPos = new Vector3(xPlane, yEnd, zEnd);
            _starDuration = brightHeroWish ? 1.85f : 1.45f;
            _starElapsed = 0f;
            _starActive = true;

            starHeadTransform.position = _starStartPos;
            starHeadTransform.localScale = Vector3.one * (brightHeroWish ? 0.42f : 0.26f);
            starHeadTransform.gameObject.SetActive(true);
            if (starTrail != null)
            {
                starTrail.Clear();
                starTrail.widthMultiplier = brightHeroWish ? 0.36f : 0.22f;
                starTrail.emitting = true;
            }
        }
    }
}
