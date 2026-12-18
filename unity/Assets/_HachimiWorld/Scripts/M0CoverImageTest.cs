using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Image;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// M0 validation script: loads 1 JPEG cover from a serialized VRCUrl
    /// onto a target Renderer via VRCImageDownloader (PC + Quest compatible).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class M0CoverImageTest : UdonSharpBehaviour
    {
        [Header("Serialized VRCUrl (must be set in Inspector, never built dynamically)")]
        [SerializeField] private VRCUrl coverUrl = new VRCUrl("https://storage.hachimi.world/vrc/vinyl_lounge/channel/hot/slot-0.jpg");

        [Header("Targets")]
        [SerializeField] private Renderer targetRenderer;
        [SerializeField] private Text statusText;

        [Header("Behavior")]
        [SerializeField] private float initialDelaySeconds = 1.5f;

        private VRCImageDownloader _imageDownloader;
        private bool _isLoading;

        private void Start()
        {
            _imageDownloader = new VRCImageDownloader();
            SetStatus("M0 Cover Test: waiting to load...");
            SendCustomEventDelayedSeconds(nameof(LoadCover), initialDelaySeconds);
        }

        public override void Interact()
        {
            LoadCover();
        }

        public void LoadCover()
        {
            if (_isLoading)
            {
                return;
            }

            if (coverUrl == null || string.IsNullOrEmpty(coverUrl.Get()))
            {
                SetStatus("M0 Cover Test: coverUrl is empty.");
                return;
            }

            if (targetRenderer == null)
            {
                SetStatus("M0 Cover Test: targetRenderer not assigned.");
                return;
            }

            if (_imageDownloader == null)
            {
                _imageDownloader = new VRCImageDownloader();
            }

            _isLoading = true;
            SetStatus("Loading JPEG cover...\n" + coverUrl.Get());

            TextureInfo texInfo = new TextureInfo();
            texInfo.GenerateMipMaps = true;

            _imageDownloader.DownloadImage(
                coverUrl,
                targetRenderer.material,
                (IUdonEventReceiver)this,
                texInfo
            );
        }

        public override void OnImageLoadSuccess(IVRCImageDownload result)
        {
            _isLoading = false;
            Texture2D tex = result.Result;
            if (tex != null && targetRenderer != null)
            {
                targetRenderer.material.mainTexture = tex;
                SetStatus($"Cover OK ({tex.width}x{tex.height})!\nClick to reload.");
            }
            else
            {
                SetStatus("Cover loaded (null texture).");
            }
        }

        public override void OnImageLoadError(IVRCImageDownload result)
        {
            _isLoading = false;
            SetStatus(
                $"Cover Error: {result.Error}\n" +
                $"{result.ErrorMessage}\n" +
                "Check VRChat Settings -> Allow Untrusted URLs."
            );
        }

        private void SetStatus(string message)
        {
            if (statusText != null)
            {
                statusText.text = message;
            }
        }

        private void OnDestroy()
        {
            if (_imageDownloader != null)
            {
                _imageDownloader.Dispose();
                _imageDownloader = null;
            }
        }
    }
}
