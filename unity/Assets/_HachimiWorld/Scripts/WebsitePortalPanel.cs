using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Direction-B Boutique Gallery Lightbox Portal.
    /// Swaps between 3 full-bleed 2048x1152 exhibition plates via MaterialPropertyBlock
    /// (zero clunky 3D UI widgets), driven by invisible hotspots aligned to the bottom
    /// hairline tab bar and the rounded Hachimi-orange copy CTA pill.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class WebsitePortalPanel : UdonSharpBehaviour
    {
        [Header("Full-Bleed 16:9 Exhibition Plate")]
        [SerializeField] private Renderer plateRenderer;
        [SerializeField] private Texture2D[] plateTextures;

        [Header("Copyable URL Toast (shown on CTA click)")]
        [SerializeField] private GameObject copyToastRoot;
        [SerializeField] private InputField urlField;
        [SerializeField] private Text toastText;
        [SerializeField] private AudioSource clickAudio;
        [SerializeField] private string websiteUrl = "https://hachimi.world";

        private int _activePage = 0;
        private float _toastTimer = 0f;
        private MaterialPropertyBlock _mpb;
        private int _mainTexId;

        private void Start()
        {
            _mpb = new MaterialPropertyBlock();
            _mainTexId = VRCShader.PropertyToID("_MainTex");
            ResetUrlText();
            if (copyToastRoot != null) copyToastRoot.SetActive(false);
            ApplyPage(0, true);
        }

        private void Update()
        {
            if (_toastTimer > 0f)
            {
                _toastTimer -= Time.deltaTime;
                if (_toastTimer <= 0f && copyToastRoot != null)
                {
                    copyToastRoot.SetActive(false);
                }
            }
        }

        public void ShowPage0()
        {
            ApplyPage(0, false);
        }

        public void ShowPage1()
        {
            ApplyPage(1, false);
        }

        public void ShowPage2()
        {
            ApplyPage(2, false);
        }

        public void NextPage()
        {
            ApplyPage((_activePage + 1) % 3, false);
        }

        public void SelectUrlForCopy()
        {
            if (copyToastRoot != null) copyToastRoot.SetActive(true);
            _toastTimer = 6.0f;
            ResetUrlText();
            if (urlField != null)
            {
                urlField.Select();
                urlField.ActivateInputField();
            }
            if (toastText != null)
            {
                toastText.text = "已选中网址，按 Ctrl+C 复制后在浏览器打开";
            }
            if (clickAudio != null)
            {
                clickAudio.Play();
            }
        }

        public void OnInputChanged()
        {
            ResetUrlText();
        }

        private void ApplyPage(int page, bool silent)
        {
            _activePage = Mathf.Clamp(page, 0, 2);
            if (plateRenderer != null && plateTextures != null && _activePage < plateTextures.Length && plateTextures[_activePage] != null)
            {
                if (_mpb == null) _mpb = new MaterialPropertyBlock();
                plateRenderer.GetPropertyBlock(_mpb);
                _mpb.SetTexture(_mainTexId, plateTextures[_activePage]);
                plateRenderer.SetPropertyBlock(_mpb);
            }
            if (!silent && clickAudio != null)
            {
                clickAudio.Play();
            }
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
