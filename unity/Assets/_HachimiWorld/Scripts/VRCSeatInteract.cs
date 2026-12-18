using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Standard VRChat SDK3 Udon seat trigger wrapper for VRCStation.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VRCSeatInteract : UdonSharpBehaviour
    {
        [SerializeField] private VRC.SDK3.Components.VRCStation station;

        public override void Interact()
        {
            if (station != null && Networking.LocalPlayer != null)
            {
                station.UseStation(Networking.LocalPlayer);
            }
        }
    }
}
