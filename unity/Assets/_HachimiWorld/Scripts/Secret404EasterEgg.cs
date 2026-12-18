using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Secret 404 Shrine Easter Egg Visitor Counter (#1699 C): Manual-synced counter tracking
    /// how many players in the current instance have discovered "404 · 哦马基立，页面没路多".
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class Secret404EasterEgg : UdonSharpBehaviour
    {
        [SerializeField] private Text plaqueText;
        [SerializeField] private Text buttonLabel;
        [SerializeField] private AudioSource easterEggAudio;

        [UdonSynced] private int _visitorCount = 0;
        [UdonSynced] private string _lastVisitorName = "";

        private bool _hasCheckedIn = false;

        private void Start()
        {
            RefreshDisplay();
        }

        public override void Interact()
        {
            CheckIn();
        }

        public void CheckIn()
        {
            if (easterEggAudio != null)
            {
                easterEggAudio.Play();
            }

            if (_hasCheckedIn)
            {
                if (buttonLabel != null)
                {
                    buttonLabel.text = "已打卡";
                }
                return;
            }

            _hasCheckedIn = true;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }

            _visitorCount++;
            string playerName = (Networking.LocalPlayer != null && !string.IsNullOrEmpty(Networking.LocalPlayer.displayName))
                ? Networking.LocalPlayer.displayName
                : "访客";
            if (playerName.Length > 16)
            {
                playerName = playerName.Substring(0, 15) + "…";
            }
            _lastVisitorName = playerName;

            RequestSerialization();
            RefreshDisplay();
        }

        public override void OnDeserialization()
        {
            RefreshDisplay();
        }

        private void RefreshDisplay()
        {
            if (plaqueText != null)
            {
                if (_visitorCount <= 0)
                {
                    plaqueText.text = "404 · 哦马基立，页面没路多\n暂无打卡记录，可按左侧铜牌留念";
                }
                else
                {
                    string who = string.IsNullOrEmpty(_lastVisitorName) ? "访客" : _lastVisitorName;
                    plaqueText.text = $"404 · 哦马基立，页面没路多\n已有 {_visitorCount} 位访客到访 · 最近打卡：{who}";
                }
            }

            InteractionText = _hasCheckedIn ? "已打卡" : "打卡留念";

            if (buttonLabel != null)
            {
                buttonLabel.text = _hasCheckedIn ? "已打卡" : "404 打卡";
            }
        }

        public int GetVisitorCount()
        {
            return _visitorCount;
        }
    }
}
