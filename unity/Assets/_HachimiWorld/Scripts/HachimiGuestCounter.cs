using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Live Instance Welcome & Guest Counter Plaque on South Entrance Wall (Sprint 9 S9.3, local-only UX).
    /// Updates cleanly on Start, OnPlayerJoined, OnPlayerLeft, and Atmosphere preset changes (0 Update polling!).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiGuestCounter : UdonSharpBehaviour
    {
        [SerializeField] private Text countText;
        [SerializeField] private Text moodBadgeText;
        [SerializeField] private EnvironmentController environmentController;

        private int _lastDisplayedCount = 0;

        private void Start()
        {
            RefreshDisplay();
        }

        public override void OnPlayerJoined(VRCPlayerApi player)
        {
            RefreshDisplay();
        }

        public override void OnPlayerLeft(VRCPlayerApi player)
        {
            // During OnPlayerLeft in VRChat, GetPlayerCount() may still include the leaving player on that frame;
            // schedule a 0.25s delayed refresh in addition to immediate update for 100% accuracy!
            RefreshDisplay();
            SendCustomEventDelayedSeconds(nameof(RefreshDisplay), 0.25f);
        }

        public void RefreshDisplay()
        {
            int count = VRCPlayerApi.GetPlayerCount();
            if (count < 1) count = 1;
            _lastDisplayedCount = count;

            if (countText != null)
            {
                countText.text = $"当前在店 · {count} 位访客";
            }

            if (moodBadgeText != null)
            {
                string moodName = "深夜小酒馆";
                if (environmentController != null)
                {
                    int preset = environmentController.GetCurrentPreset();
                    if (preset == 1) moodName = "雨夜黑胶";
                    else if (preset == 2) moodName = "午后阳光";
                }
                moodBadgeText.text = $"当前氛围：{moodName}";
            }
        }

        public int GetLastDisplayedCount() => _lastDisplayedCount;
    }
}
