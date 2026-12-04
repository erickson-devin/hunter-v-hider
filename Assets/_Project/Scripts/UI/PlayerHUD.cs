using UnityEngine;
using Unity.Netcode;

namespace HunterVsHider.UI
{
    /// <summary>
    /// Draws nothing: the local player's HUD is UI/GameHUD. The class stays because Player.prefab carries it
    /// (PlayerNetworkState requires it), and it stays a NetworkBehaviour so the prefab's behaviour order is unchanged.
    /// </summary>
    public class PlayerHUD : NetworkBehaviour
    {
        public static PlayerHUD LocalInstance { get; private set; }

        [SerializeField] private Canvas hudCanvas;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            LocalInstance = null;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsOwner) LocalInstance = this;
            HideLegacyCanvas();
        }

        public override void OnNetworkDespawn()
        {
            if (LocalInstance == this) LocalInstance = null;
            base.OnNetworkDespawn();
        }

        // PlayerNetworkState.ForceEnableAllPlayerRenderers re-enables every Canvas under a player, so a
        // canvas wired on the prefab is deactivated as an object, not just disabled.
        private void HideLegacyCanvas()
        {
            if (hudCanvas == null) return;
            if (hudCanvas.gameObject != gameObject) hudCanvas.gameObject.SetActive(false);
            else hudCanvas.enabled = false;
        }
    }
}
