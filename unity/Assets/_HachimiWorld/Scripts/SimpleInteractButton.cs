using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Reusable local interactive button that invokes a custom event on a target UdonSharpBehaviour.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class SimpleInteractButton : UdonSharpBehaviour
    {
        [SerializeField] private UdonSharpBehaviour targetBehaviour;
        [SerializeField] private string eventName;
        [SerializeField] private AudioSource clickAudio;

        public override void Interact()
        {
            if (clickAudio != null)
            {
                clickAudio.Play();
            }

            if (targetBehaviour != null && !string.IsNullOrEmpty(eventName))
            {
                targetBehaviour.SendCustomEvent(eventName);
            }
        }
    }
}
