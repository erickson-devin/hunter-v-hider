using UnityEngine;
using UnityEngine.UI;

namespace HunterVsHider.UI
{
    /// <summary>
    /// Retired. MainMenuScreen is the main menu now and SessionManager is the only thing that starts
    /// networking. This class stays because Canvas_MainMenu in the scene and SetupTaskMainMenuUI refer to
    /// it and its fields; at runtime it only hides its canvas, and its button handlers do nothing.
    /// </summary>
    public class MainMenuUI : MonoBehaviour
    {
        public static MainMenuUI Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Instance = null;
        }

        [Header("Main Menu Panels")]
        [Tooltip("Root Main Panel containing game title and primary buttons.")]
        [SerializeField] public GameObject mainPanel;

        [Tooltip("Network Type Modal Panel (Initially hidden).")]
        [SerializeField] public GameObject networkTypeModalPanel;

        [Header("Main Buttons")]
        [SerializeField] public Button hostButton;
        [SerializeField] public Button joinButton;
        [SerializeField] public Button settingsButton;
        [SerializeField] public Button quitButton;

        [Header("Network Modal Buttons")]
        [SerializeField] public Button localConnectionButton;
        [SerializeField] public Button publicConnectionButton;
        [SerializeField] public Button modalCancelButton;

        [Header("Optional Canvas Reference")]
        [SerializeField] public GameObject canvasMainMenu;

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

            if (canvasMainMenu == null)
            {
                canvasMainMenu = gameObject;
            }

            // Not drawn or clickable from the first frame; the GameObject itself goes inactive in Start,
            // outside the activation pass.
            var canvas = canvasMainMenu.GetComponent<Canvas>();
            if (canvas != null) canvas.enabled = false;
            var raycaster = canvasMainMenu.GetComponent<GraphicRaycaster>();
            if (raycaster != null) raycaster.enabled = false;
        }

        private void Start()
        {
            HideMainMenu();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void OnHostButtonClicked() { }

        public void OnJoinButtonClicked() { }

        public void OnModalCancelClicked() { }

        public void OnLocalConnectionClicked() { }

        public void OnPublicConnectionClicked() { }

        public void OnSettingsButtonClicked() { }

        public void OnQuitButtonClicked() { }

        public void HideMainMenu()
        {
            if (networkTypeModalPanel != null)
            {
                networkTypeModalPanel.SetActive(false);
            }

            if (canvasMainMenu != null)
            {
                canvasMainMenu.SetActive(false);
            }
            else
            {
                gameObject.SetActive(false);
            }
        }

        /// <summary>Kept for callers; the legacy menu is never shown again.</summary>
        public void ShowMainMenu()
        {
            HideMainMenu();
        }
    }
}
