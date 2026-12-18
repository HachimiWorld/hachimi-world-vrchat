using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Clickable V60 Pour-Over Coffee aromatic steam curl & gentle brewing chime (local-only UX).
    /// Clicking toggles soft warm-cream rising coffee steam for up to 35 seconds!
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiCoffeeSteam : UdonSharpBehaviour
    {
        [SerializeField] private ParticleSystem steamParticles;
        [SerializeField] private AudioSource pourAudio;
        [SerializeField] private float autoBrewDuration = 35f;

        private bool _isBrewing = false;
        private float _brewTimer = 0f;
        private int _brewCount = 0;

        private void Start()
        {
            InteractionText = "冲泡手冲咖啡";
            ApplySteamState();
        }

        private void Update()
        {
            if (!_isBrewing) return;
            _brewTimer += Time.deltaTime;
            if (_brewTimer >= autoBrewDuration)
            {
                _isBrewing = false;
                _brewTimer = 0f;
                ApplySteamState();
            }
        }

        public override void Interact()
        {
            ToggleBrew();
        }

        public void ToggleBrew()
        {
            _isBrewing = !_isBrewing;
            _brewTimer = 0f;
            if (_isBrewing)
            {
                _brewCount++;
                if (pourAudio != null && pourAudio.clip != null)
                {
                    pourAudio.pitch = UnityEngine.Random.Range(0.95f, 1.05f);
                    pourAudio.PlayOneShot(pourAudio.clip, 0.42f);
                }
            }
            ApplySteamState();
        }

        private void ApplySteamState()
        {
            InteractionText = _isBrewing
                ? "停止冲泡"
                : "冲泡手冲咖啡";
            if (steamParticles != null)
            {
                if (_isBrewing)
                {
                    if (!steamParticles.isPlaying) steamParticles.Play();
                    steamParticles.Emit(5);
                }
                else
                {
                    if (steamParticles.isPlaying) steamParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                }
            }
        }

        public bool IsBrewing() => _isBrewing;
        public int GetBrewCount() => _brewCount;
    }
}
