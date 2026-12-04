using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Player;

namespace HunterVsHider.Managers
{
    public class NetworkHUD : MonoBehaviour
    {
        [Header("Legacy UI Configuration (Disabled)")]
        public bool showGUI = false;
        public int guiOffsetX = 15;
        public int guiOffsetY = 15;

        // The old "-mode host|client" switch started networking behind SessionManager's back.
        // Launch switches now live in LaunchArgs (-hvh-host, -hvh-join, ...).
    }
}
