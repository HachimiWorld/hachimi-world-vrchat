using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive 5-channel vintage tube radio on the living-room coffee table (local-only).
    /// Smoothly slides the glowing analog dial needle as players cycle cozy atmosphere & analog vinyl crackle stations
    /// (and reserves live FM channels for Hachimi Radio #1603).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VintageRadioTuner : UdonSharpBehaviour
    {
        [SerializeField] private EnvironmentController environmentController;
        [SerializeField] private AudioSource clickAudio;
        [SerializeField] private Text dialLabel;
        [SerializeField] private Transform tuningNeedle;
        [SerializeField] private float needleSpanX = 0.076f;
        [SerializeField] private float needleSmoothSpeed = 9.0f;

        private int _channel = 0; // 0=LateNight, 1=Rainy, 2=Sunny, 3=AM740 Crackle Always-On, 4=LightsOff
        private float _targetNeedleX = -0.076f;
        private Vector3 _needleBasePos;
        private bool _hasNeedleBase = false;

        private void Start()
        {
            InteractionText = "切换收音机频道";
            if (tuningNeedle != null)
            {
                _needleBasePos = tuningNeedle.localPosition;
                _hasNeedleBase = true;
            }
            UpdateDial(true);
        }

        private void Update()
        {
            if (!_hasNeedleBase || tuningNeedle == null) return;
            Vector3 p = tuningNeedle.localPosition;
            if (Mathf.Abs(p.x - _targetNeedleX) > 0.0004f)
            {
                p.x = Mathf.Lerp(p.x, _targetNeedleX, Time.deltaTime * needleSmoothSpeed);
                tuningNeedle.localPosition = p;
            }
            else if (p.x != _targetNeedleX)
            {
                p.x = _targetNeedleX;
                tuningNeedle.localPosition = p;
            }
        }

        public override void Interact()
        {
            TuneNextChannel();
        }

        public void TuneNextChannel()
        {
            if (clickAudio != null && clickAudio.clip != null)
            {
                clickAudio.pitch = UnityEngine.Random.Range(0.95f, 1.08f);
                clickAudio.PlayOneShot(clickAudio.clip, 0.55f);
            }

            _channel = (_channel + 1) % 5;
            if (environmentController != null)
            {
                if (_channel == 0)
                {
                    environmentController.SetLightsOffState(false);
                    environmentController.SetLateNight();
                    environmentController.SetVinylCrackleMode(1);
                }
                else if (_channel == 1)
                {
                    environmentController.SetLightsOffState(false);
                    environmentController.SetRainyNight();
                    environmentController.SetVinylCrackleMode(1);
                }
                else if (_channel == 2)
                {
                    environmentController.SetLightsOffState(false);
                    environmentController.SetSunnyAfternoon();
                    environmentController.SetVinylCrackleMode(1);
                }
                else if (_channel == 3)
                {
                    environmentController.SetLightsOffState(false);
                    environmentController.SetLateNight();
                    environmentController.SetVinylCrackleMode(2);
                }
                else
                {
                    environmentController.SetLightsOffState(true);
                }
            }
            UpdateDial(false);
        }

        private void UpdateDial(bool snapNeedle)
        {
            // Map 5 stations evenly across [-needleSpanX .. +needleSpanX] along the backlit amber dial window
            float t = _channel / 4.0f;
            _targetNeedleX = Mathf.Lerp(-needleSpanX, needleSpanX, t);
            if (snapNeedle && _hasNeedleBase && tuningNeedle != null)
            {
                tuningNeedle.localPosition = new Vector3(_targetNeedleX, _needleBasePos.y, _needleBasePos.z);
            }

            if (dialLabel == null) return;
            if (_channel == 0) dialLabel.text = "FM 88.8 · 深夜小酒馆";
            else if (_channel == 1) dialLabel.text = "FM 92.4 · 深夜雨声";
            else if (_channel == 2) dialLabel.text = "FM 96.6 · 午后爵士";
            else if (_channel == 3) dialLabel.text = "AM 740 · 黑胶炒豆常驻";
            else dialLabel.text = "FM 00.0 · 关灯夜听";
        }

        public int GetChannel() => _channel;
    }
}
