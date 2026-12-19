using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Interactive 3-Page Entrance App Showcase & Website Portal.
    /// Pairs real Hachimi World App screenshots (3:2) with scannable 3-second intro pages
    /// (0: About Community, 1: All-Platform App, 2: Open Source), a compact QR code, and a
    /// one-click copyable URL InputField. Local-only so visitors can browse pages independently.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class WebsitePortalPanel : UdonSharpBehaviour
    {
        [Header("URL Copy Controls")]
        [SerializeField] private InputField urlField;
        [SerializeField] private Text hintText;
        [SerializeField] private AudioSource clickAudio;
        [SerializeField] private string websiteUrl = "https://hachimi.world";

        [Header("3-Page Showcase Elements")]
        [SerializeField] private Renderer screenshotRenderer;
        [SerializeField] private Texture2D[] pageTextures;
        [SerializeField] private Text eyebrowText;
        [SerializeField] private Text headlineText;
        [SerializeField] private Text bodyText;
        [SerializeField] private Text badgeText;
        [SerializeField] private Renderer[] tabButtonRenderers;

        private int _activePage = 0;
        private MaterialPropertyBlock _screenMpb;
        private MaterialPropertyBlock _tabMpb;
        private int _mainTexId;
        private int _colorId;

        private void Start()
        {
            _screenMpb = new MaterialPropertyBlock();
            _tabMpb = new MaterialPropertyBlock();
            _mainTexId = VRCShader.PropertyToID("_MainTex");
            _colorId = VRCShader.PropertyToID("_Color");
            ResetUrlText();
            ApplyPage(0, true);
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
                hintText.text = "已选中网址，按 Ctrl+C 复制后在浏览器打开，或用手机扫码下载 App";
            }
        }

        public void OnInputChanged()
        {
            ResetUrlText();
        }

        private void ApplyPage(int page, bool silent)
        {
            _activePage = Mathf.Clamp(page, 0, 2);

            if (screenshotRenderer != null && pageTextures != null && _activePage < pageTextures.Length && pageTextures[_activePage] != null)
            {
                if (_screenMpb == null) _screenMpb = new MaterialPropertyBlock();
                screenshotRenderer.GetPropertyBlock(_screenMpb);
                _screenMpb.SetTexture(_mainTexId, pageTextures[_activePage]);
                screenshotRenderer.SetPropertyBlock(_screenMpb);
            }

            if (_activePage == 0)
            {
                if (eyebrowText != null) eyebrowText.text = "01 / 03  ·  什么是基米天堂";
                if (headlineText != null) headlineText.text = "开源免费的哈基米音乐社区";
                if (bodyText != null) bodyText.text = "眼前黑胶墙的每首歌，都实时同步自基米天堂曲库\n海量社区二创 · 同步滚动歌词 · 关联原曲 · 永久无广告";
                if (badgeText != null) badgeText.text = "免费无广告   |   实时同步曲库   |   社区为爱发电";
            }
            else if (_activePage == 1)
            {
                if (eyebrowText != null) eyebrowText.text = "02 / 03  ·  全平台独立客户端";
                if (headlineText != null) headlineText.text = "手机电脑都有 App · 随时随地听";
                if (bodyText != null) bodyText.text = "独立客户端支持 Android · iOS · Windows · macOS · Linux · Web\n手机扫码直达官网下载安装，歌单与收藏全端同步";
                if (badgeText != null) badgeText.text = "Android / iOS   |   Win / Mac / Linux   |   Web 网页版";
            }
            else
            {
                if (eyebrowText != null) eyebrowText.text = "03 / 03  ·  100% 开源共建";
                if (headlineText != null) headlineText.text = "全栈开源 · 欢迎一起共建";
                if (bodyText != null) bodyText.text = "客户端、服务端与这张 VRChat 官方地图均已开源\n查看代码或参与贡献：github.com/HachimiWorld";
                if (badgeText != null) badgeText.text = "客户端开源   |   服务端开源   |   本 VRC 地图已开源";
            }

            if (tabButtonRenderers != null)
            {
                if (_tabMpb == null) _tabMpb = new MaterialPropertyBlock();
                Color activeCol = new Color(1.0f, 0.44f, 0.13f, 1.0f);     // #FF7022 Hachimi Orange
                Color inactiveCol = new Color(0.22f, 0.20f, 0.18f, 1.0f);  // Warm Charcoal
                for (int i = 0; i < tabButtonRenderers.Length; i++)
                {
                    Renderer r = tabButtonRenderers[i];
                    if (r == null) continue;
                    r.GetPropertyBlock(_tabMpb);
                    _tabMpb.SetColor(_colorId, i == _activePage ? activeCol : inactiveCol);
                    r.SetPropertyBlock(_tabMpb);
                }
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
