using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Bar-counter Free URL Input Kiosk (#1699 B): lets any player paste an external
    /// audio/video URL into VRCUrlInputField and play it directly through ProTV 3 (PlayerBridge).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class FreeUrlInputPanel : UdonSharpBehaviour
    {
        [SerializeField] private VRCUrlInputField urlInputField;
        [SerializeField] private PlayerBridge playerBridge;
        [SerializeField] private Text statusText;
        [SerializeField] private AudioSource clickAudio;

        private string _lastStatus = "输入音频或视频链接后按回车，或点击「播放」";

        private void Start()
        {
            if (statusText != null)
            {
                statusText.text = _lastStatus;
            }
        }

        public void OnUrlSubmit()
        {
            if (urlInputField == null || playerBridge == null) return;

            VRCUrl url = urlInputField.GetUrl();
            if (url == null || string.IsNullOrEmpty(url.Get()))
            {
                SetStatus("无法识别链接，请确认已开启 Allow Untrusted URLs");
                return;
            }

            string raw = url.Get().Trim();
            if (string.IsNullOrEmpty(raw))
            {
                SetStatus("未输入链接，请重新粘贴");
                return;
            }

            if (clickAudio != null)
            {
                clickAudio.Play();
            }

            playerBridge.PlayCustomUrl(url);
            SetStatus("已推送至唱机播放，可随时切回黑胶墙");
            urlInputField.SetUrl(VRCUrl.Empty);
        }

        private void SetStatus(string msg)
        {
            _lastStatus = msg;
            if (statusText != null)
            {
                statusText.text = msg;
            }
        }

        public string GetStatus()
        {
            return _lastStatus;
        }
    }
}
