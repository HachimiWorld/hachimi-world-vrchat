using System;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

namespace HachimiWorld
{
    /// <summary>
    /// Warm vintage Nixie/OLED live wall clock mounted above the back-bar Now Playing display (#1699 D).
    /// Updates once per second using local player time.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class LoungeLiveClock : UdonSharpBehaviour
    {
        [SerializeField] private Text timeText;
        [SerializeField] private Text dateText;
        [SerializeField] private AudioSource hourlyChimeAudio;

        private float _timer = 1.0f;
        private bool _colonVisible = true;
        private string _lastTimeString = "";
        private int _lastChimedHour = -1;

        private void Start()
        {
            _lastChimedHour = DateTime.Now.Hour;
            RefreshClock();
        }

        private void Update()
        {
            _timer += Time.deltaTime;
            if (_timer < 1.0f) return;
            _timer = 0f;
            _colonVisible = !_colonVisible;
            RefreshClock();
        }

        public void RefreshClock()
        {
            DateTime now = DateTime.Now;
            string sep = _colonVisible ? ":" : " ";
            _lastTimeString = $"{now.Hour:00}{sep}{now.Minute:00}";

            if (timeText != null)
            {
                timeText.text = _lastTimeString;
            }

            if (dateText != null)
            {
                string[] weekdays = { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" };
                int dow = (int)now.DayOfWeek;
                string wd = (dow >= 0 && dow < weekdays.Length) ? weekdays[dow] : "DAY";
                dateText.text = $"{now.Year:0000}.{now.Month:00}.{now.Day:00} · {wd} · HACHIMI LOUNGE";
            }

            // One soft warm wooden kissaten chime on the exact top of the hour (never loops!)
            if (now.Minute == 0 && now.Second <= 2 && now.Hour != _lastChimedHour)
            {
                _lastChimedHour = now.Hour;
                if (hourlyChimeAudio != null)
                {
                    hourlyChimeAudio.Play();
                }
            }
        }

        public string GetDisplayedTime()
        {
            return _lastTimeString;
        }
    }
}
