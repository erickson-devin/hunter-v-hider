using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace HunterVsHider.Managers
{
    /// <summary>
    /// Retired. UI/MainMenuScreen and UI/LobbyScreen replace it, and SessionManager is the only thing that
    /// starts networking. This class stays because the RelayLobbyUI object in the scene and SetupTaskRelay
    /// refer to it and its fields; at runtime it keeps its panels hidden and its handlers do nothing.
    /// </summary>
    public class RelayLobbyUI : MonoBehaviour
    {
        public static RelayLobbyUI Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Instance = null;
        }

        [Header("Panels")]
        [Tooltip("Main menu panel containing Host/Join buttons and join code input.")]
        public GameObject mainMenuPanel;

        [Tooltip("Waiting room panel displayed while players gather in Zone_Lobby.")]
        public GameObject waitingRoomPanel;

        [Tooltip("Button to host a Relay match.")]
        public Button buttonHostGame;

        [Tooltip("Input field for the client to type a Join Code.")]
        public InputField inputJoinCode;

        [Tooltip("Button for the client to join using the typed code.")]
        public Button buttonJoinGame;

        [Tooltip("Button to host a local LAN match (bypassing Unity Services).")]
        public Button buttonHostLan;

        [Tooltip("Button to join a local LAN match on 127.0.0.1 (bypassing Unity Services).")]
        public Button buttonJoinLan;

        [Tooltip("Status notification text on the main menu.")]
        public Text textStatus;

        [Header("Waiting Room Elements")]
        [Tooltip("Dedicated persistent Join Code text (TMP_Text).")]
        public TMP_Text txtPersistentJoinCode;

        [Tooltip("Text displaying the real-time list of connected players in lobby.")]
        public TMP_Text txtConnectedPlayers;

        [Tooltip("Button to start the match (Server/Host only).")]
        public Button buttonStartMatch;

        [Tooltip("Button to copy the persistent Join Code to clipboard.")]
        public Button buttonCopyPersistentCode;

        [Tooltip("Dropdown to select the arena map size (Host only).")]
        public TMP_Dropdown dropdownMapSize;

        [Tooltip("Sub-status or instructions in the waiting room.")]
        public TMP_Text txtWaitingStatus;

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
            }
            else if (Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            HideAllPanels();

            // The legacy canvas sits on this object. Other things may live under it, so it is switched
            // off as a component and the GameObject stays active.
            var canvas = GetComponent<Canvas>();
            if (canvas != null) canvas.enabled = false;
            var raycaster = GetComponent<GraphicRaycaster>();
            if (raycaster != null) raycaster.enabled = false;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void OnHostLanButtonClicked() { }

        public void OnJoinLanButtonClicked() { }

        public void OnHostButtonClicked() { }

        public void OnJoinButtonClicked() { }

        public void OnCopyPersistentCodeClicked() { }

        public void OnStartMatchClicked() { }

        public void OnMapSizeDropdownChanged(int index) { }

        /// <summary>Kept for callers; the legacy panels are never shown again.</summary>
        public void ShowMainMenu() => HideAllPanels();

        public void ShowMainMenuPanel() => HideAllPanels();

        public void ShowWaitingRoomPanel() => HideAllPanels();

        public void ShowWaitingRoom(string joinCode) => HideAllPanels();

        public void HideAllPanels()
        {
            if (mainMenuPanel != null) mainMenuPanel.SetActive(false);
            if (waitingRoomPanel != null) waitingRoomPanel.SetActive(false);
        }

        public void SetMainMenuInteractable(bool interactable) { }

        public void UpdateStatus(string message) { }
    }
}
