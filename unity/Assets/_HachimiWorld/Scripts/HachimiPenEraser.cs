using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Brushed-brass one-click eraser & tray reset button for the 4-color 3D Lounge Pens (#1699 A).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiPenEraser : UdonSharpBehaviour
    {
        [SerializeField] private HachimiLoungePen[] pens;
        [SerializeField] private AudioSource clickAudio;
        [SerializeField] private Text buttonLabel;

        private float _feedbackTimer = 0f;
        private int _clearCount = 0;

        private void Start()
        {
            InteractionText = "清空画笔";
        }

        private void Update()
        {
            if (_feedbackTimer > 0f)
            {
                _feedbackTimer -= Time.deltaTime;
                if (_feedbackTimer <= 0f && buttonLabel != null)
                {
                    buttonLabel.text = "清空画笔";
                }
            }
        }

        public override void Interact()
        {
            ClearAllPens();
        }

        public void ClearAllPens()
        {
            if (pens != null)
            {
                for (int i = 0; i < pens.Length; i++)
                {
                    if (pens[i] != null)
                    {
                        pens[i].SendCustomNetworkEvent(NetworkEventTarget.All, nameof(HachimiLoungePen.NetClearTrail));
                        pens[i].ReturnToTray();
                    }
                }
            }

            _clearCount++;
            if (clickAudio != null)
            {
                clickAudio.Play();
            }
            if (buttonLabel != null)
            {
                buttonLabel.text = "已清空";
                _feedbackTimer = 1.8f;
            }
        }

        public int GetClearCount()
        {
            return _clearCount;
        }
    }
}
