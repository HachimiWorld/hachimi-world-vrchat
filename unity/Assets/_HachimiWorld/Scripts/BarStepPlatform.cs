using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Strictly local-only 3-state Petite Avatar Step Platform along the Hi-Fi Bar front wall.
    /// Cycles: 0 (Off) -> 1 (+35 cm step) -> 2 (+60 cm two-tier step) -> 0 (Off).
    /// Zero network traffic, zero per-frame GC, mounted at waist/short-avatar reach (Y ~ 0.65m).
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class BarStepPlatform : UdonSharpBehaviour
    {
        [SerializeField] private GameObject lowStepGroup;
        [SerializeField] private GameObject highStepGroup;
        [SerializeField] private GameObject[] hideWhileStepActive;
        [SerializeField] private Text buttonLabel;
        [SerializeField] private AudioSource clickAudio;

        private int _stepLevel = 0; // 0 = Off, 1 = +35 cm, 2 = +60 cm

        private void Start()
        {
            ApplyStepLevel(true);
        }

        public override void Interact()
        {
            CycleStepLevel();
        }

        public void CycleStepLevel()
        {
            _stepLevel = (_stepLevel + 1) % 3;
            ApplyStepLevel(false);
        }

        public void SetStepLevel(int level)
        {
            _stepLevel = Mathf.Clamp(level, 0, 2);
            ApplyStepLevel(true);
        }

        private void ApplyStepLevel(bool silent)
        {
            if (lowStepGroup != null)
            {
                lowStepGroup.SetActive(_stepLevel == 1);
            }
            if (highStepGroup != null)
            {
                highStepGroup.SetActive(_stepLevel == 2);
            }
            if (hideWhileStepActive != null)
            {
                bool showStools = _stepLevel == 0;
                for (int i = 0; i < hideWhileStepActive.Length; i++)
                {
                    if (hideWhileStepActive[i] != null)
                    {
                        hideWhileStepActive[i].SetActive(showStools);
                    }
                }
            }

            if (_stepLevel == 0)
            {
                InteractionText = "开启增高踏台（+35 cm）";
                if (buttonLabel != null) buttonLabel.text = "增高踏台：关";
            }
            else if (_stepLevel == 1)
            {
                InteractionText = "调高增高踏台（+60 cm）";
                if (buttonLabel != null) buttonLabel.text = "增高踏台：+35 cm";
            }
            else
            {
                InteractionText = "收起增高踏台";
                if (buttonLabel != null) buttonLabel.text = "增高踏台：+60 cm";
            }

            if (!silent && clickAudio != null && clickAudio.clip != null)
            {
                clickAudio.pitch = _stepLevel == 0 ? 0.88f : (_stepLevel == 1 ? 1.02f : 1.14f);
                clickAudio.PlayOneShot(clickAudio.clip, 0.48f);
            }
        }

        public int GetStepLevel() => _stepLevel;
    }
}
