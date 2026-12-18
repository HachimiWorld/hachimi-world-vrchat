using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive Entrance Website Portal (#1704): pairs a high-contrast scannable QR code
    /// with a read-only selectable InputField pre-filled with https://hachimi.world so PC/VR
    /// players can copy the URL in one click (VRChat Udon blocks Application.OpenURL).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class WebsitePortalPanel : UdonSharpBehaviour
    {
        [SerializeField] private InputField urlField;
        [SerializeField] private Text hintText;
        [SerializeField] private AudioSource clickAudio;
        [SerializeField] private string websiteUrl = "https://hachimi.world";

        private void Start()
        {
            ResetUrlText();
        }

        public void SelectUrlForCopy()
        {
            ResetUrlText();
            if (urlField != null)
            {
                urlField.Select();
                urlField.ActivateInputField();
            }
            if (clickAudio != null)
            {
                clickAudio.Play();
            }
            if (hintText != null)
            {
                hintText.text = "已选中网址，按 Ctrl+C 复制后在浏览器中打开，或用手机扫码访问";
            }
        }

        public void OnInputChanged()
        {
            // Keep displayed URL clean & immutable
            ResetUrlText();
        }

        private void ResetUrlText()
        {
            if (urlField != null && urlField.text != websiteUrl)
            {
                urlField.text = websiteUrl;
            }
        }
    }
}
