using System;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using HunterVsHider.Managers;
using HunterVsHider.Player;

namespace HunterVsHider.UI
{
    /// <summary>
    /// The main menu: name entry, host / join (online or LAN), settings, quit. Opaque and full-screen,
    /// because the world behind it can be in any state after a session ends. Shown whenever
    /// SessionManager is Offline or Connecting, whoever started or ended the session, and it holds game
    /// input while it is up. Also owns the message box that tells the player why a session ended.
    /// Builds itself at runtime; needs nothing in the scene.
    /// </summary>
    public class MainMenuScreen : MonoBehaviour
    {
        private const string InputOwner = "mainmenu";

        private static MainMenuScreen _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || FindAnyObjectByType<MainMenuScreen>() != null) return;
            var go = new GameObject("_MainMenuScreen");
            DontDestroyOnLoad(go);
            go.AddComponent<MainMenuScreen>();
        }

        private enum View
        {
            Home,
            JoinOnline,
            JoinLan
        }

        private static readonly Color BackgroundColor = new Color(0.04f, 0.05f, 0.07f, 1f);

        private GameObject menuRoot;
        private GameObject homePanel;
        private GameObject joinOnlinePanel;
        private GameObject joinLanPanel;
        private GameObject connectingPanel;

        private TMP_InputField nameField;
        private TMP_InputField codeField;
        private TMP_InputField addressField;
        private TextMeshProUGUI statusText;
        private Selectable[] lockedWhileBusy;

        private GameObject modalRoot;
        private TextMeshProUGUI modalText;

        private View view = View.Home;
        private bool callInFlight;
        private bool shown;
        private bool builtOnce;
        private SessionState lastState = SessionState.Offline;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                enabled = false;
                Destroy(gameObject);
                return;
            }
            _instance = this;

            BuildMenu();
            BuildModal();
            modalRoot.SetActive(false);

            SessionManager.OnStatus += HandleStatus;
            SessionManager.OnSessionEnded += HandleSessionEnded;

            Refresh();
        }

        private void Start()
        {
            RetireLegacyMenus();
        }

        private void OnDestroy()
        {
            SessionManager.OnStatus -= HandleStatus;
            SessionManager.OnSessionEnded -= HandleSessionEnded;
            if (_instance == this)
            {
                _instance = null;
                GameInput.SetBlocked(InputOwner, false);
            }
        }

        private void Update()
        {
            // Polled, not event-driven: tests start sessions through NetworkManager directly, and
            // SessionManager clears every input block when a session ends.
            Refresh();

            if (modalRoot.activeSelf)
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Escape))
                {
                    CloseModal();
                }
                return;
            }

            if (shown && !callInFlight && view != View.Home && CurrentState() == SessionState.Offline
                && Input.GetKeyDown(KeyCode.Escape))
            {
                ShowView(View.Home);
            }
        }

        private static SessionState CurrentState()
        {
            var session = SessionManager.Instance;
            return session != null ? session.State : SessionState.Offline;
        }

        // ───────────────────────────── State ─────────────────────────────

        private void Refresh()
        {
            SessionState state = CurrentState();
            bool show = state != SessionState.Online;

            if (!builtOnce || show != shown)
            {
                builtOnce = true;
                shown = show;
                menuRoot.SetActive(show);
                if (show)
                {
                    nameField.SetTextWithoutNotify(PlayerProfile.Name);
                }
                else
                {
                    view = View.Home;
                    SetStatus(string.Empty, false);
                }
            }

            if (show != GameInput.IsBlockedBy(InputOwner)) GameInput.SetBlocked(InputOwner, show);
            if (!show) return;

            if (state != lastState)
            {
                // Leaving Connecting without going online: the reason arrives through the message box.
                if (lastState == SessionState.Connecting && state == SessionState.Offline && !callInFlight)
                {
                    SetStatus(string.Empty, false);
                }
                if (state == SessionState.Connecting && string.IsNullOrEmpty(statusText.text))
                {
                    SetStatus("Connecting to the host...", false);
                }
            }
            lastState = state;

            bool connecting = state == SessionState.Connecting;
            SetActive(connectingPanel, connecting);
            SetActive(homePanel, !connecting && view == View.Home);
            SetActive(joinOnlinePanel, !connecting && view == View.JoinOnline);
            SetActive(joinLanPanel, !connecting && view == View.JoinLan);

            bool canAct = !callInFlight && state == SessionState.Offline;
            for (int i = 0; i < lockedWhileBusy.Length; i++)
            {
                if (lockedWhileBusy[i].interactable != canAct) lockedWhileBusy[i].interactable = canAct;
            }
        }

        private static void SetActive(GameObject go, bool active)
        {
            if (go.activeSelf != active) go.SetActive(active);
        }

        private void ShowView(View newView)
        {
            view = newView;
            SetStatus(string.Empty, false);
            Refresh();

            TMP_InputField focus = newView == View.JoinOnline ? codeField : newView == View.JoinLan ? addressField : null;
            if (focus != null && focus.gameObject.activeInHierarchy)
            {
                focus.Select();
                focus.ActivateInputField();
            }
        }

        private void SetStatus(string message, bool isError)
        {
            statusText.text = message ?? string.Empty;
            statusText.color = isError ? UIKit.Warning : UIKit.TextDim;
        }

        // ───────────────────────────── Session calls ─────────────────────────────

        private void HostOnline() => RunSessionCall(session => session.HostRelay(), "Creating an online lobby...");

        private void HostLan() => RunSessionCall(session => session.HostLan(), "Starting a LAN game...");

        private void JoinOnline()
        {
            string code = (codeField.text ?? string.Empty).Trim().ToUpperInvariant();
            RunSessionCall(session => session.JoinRelay(code), "Joining...");
        }

        private void JoinLan()
        {
            string address = addressField.text ?? string.Empty;
            RunSessionCall(session => session.JoinLan(address), "Joining...");
        }

        private async void RunSessionCall(Func<SessionManager, Task<bool>> call, string startText)
        {
            if (callInFlight || CurrentState() != SessionState.Offline) return;

            var session = SessionManager.Instance;
            if (session == null)
            {
                SetStatus("Networking is not ready yet. Try again in a moment.", true);
                return;
            }

            CommitName(nameField.text);
            callInFlight = true;
            SetStatus(startText, false);
            Refresh();

            bool ok = false;
            string error = null;
            try
            {
                ok = await call(session);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MainMenuScreen] Session call failed: {ex}");
                error = "Something went wrong. Try again.";
            }

            // Play mode may have stopped, or the screen been destroyed, while this was waiting.
            if (this == null) return;

            callInFlight = false;
            if (ok)
            {
                view = View.Home;
                // Connecting keeps its progress line; Online hides the menu.
                if (CurrentState() == SessionState.Offline) SetStatus(string.Empty, false);
            }
            else
            {
                if (error == null) error = session.LastError;
                if (string.IsNullOrEmpty(error)) error = "Could not start the session.";
                SetStatus(error, true);
            }
            Refresh();
        }

        private void CancelConnecting()
        {
            var session = SessionManager.Instance;
            if (session != null) session.Leave();
            SetStatus(string.Empty, false);
            Refresh();
        }

        private void HandleStatus(string message)
        {
            if (this == null || !shown) return;
            if (!callInFlight && CurrentState() != SessionState.Connecting) return;
            SetStatus(message, false);
        }

        private void HandleSessionEnded(string message)
        {
            if (this == null) return;
            view = View.Home;
            if (!callInFlight) SetStatus(string.Empty, false);
            if (!string.IsNullOrEmpty(message)) ShowModal(message);
        }

        // ───────────────────────────── Name ─────────────────────────────

        private void CommitName(string raw)
        {
            PlayerProfile.Name = raw;
            nameField.SetTextWithoutNotify(PlayerProfile.Name);
        }

        // ───────────────────────────── Message box ─────────────────────────────

        private void ShowModal(string message)
        {
            modalText.text = message;
            modalRoot.SetActive(true);
        }

        private void CloseModal()
        {
            modalRoot.SetActive(false);
        }

        // ───────────────────────────── Legacy menus ─────────────────────────────

        /// <summary>
        /// The scene still holds the two old menus. Their scripts hide themselves on waking; this is the
        /// second lock, in case something re-enabled one before this screen started.
        /// </summary>
        private static void RetireLegacyMenus()
        {
            var legacyMenu = FindAnyObjectByType<MainMenuUI>();
            if (legacyMenu != null) legacyMenu.HideMainMenu();

            var legacyLobby = FindAnyObjectByType<RelayLobbyUI>();
            if (legacyLobby != null) legacyLobby.HideAllPanels();
        }

        // ───────────────────────────── Building ─────────────────────────────

        private void BuildMenu()
        {
            Canvas canvas = UIKit.CreateCanvas("Canvas_MainMenuScreen", transform, 600, true);
            menuRoot = canvas.gameObject;

            Image background = UIKit.CreatePanel("Background", menuRoot.transform, BackgroundColor, true);
            UIKit.Stretch(background);

            var title = UIKit.CreateText("Title", menuRoot.transform, "HUNTER v HIDER", 84f, TextAlignmentOptions.Center, FontStyles.Bold);
            title.overflowMode = TextOverflowModes.Overflow;
            UIKit.PlaceCentred(title, new Vector2(0.5f, 1f), new Vector2(0f, -170f), new Vector2(1400f, 120f));

            statusText = UIKit.CreateText("Status", menuRoot.transform, string.Empty, 24f);
            statusText.color = UIKit.TextDim;
            statusText.richText = false;
            statusText.overflowMode = TextOverflowModes.Overflow;
            UIKit.PlaceCentred(statusText, new Vector2(0.5f, 0f), new Vector2(0f, 120f), new Vector2(1200f, 90f));

            BuildHomePanel();
            BuildJoinOnlinePanel();
            BuildJoinLanPanel();
            BuildConnectingPanel();
        }

        private GameObject CreateGroup(string name, float height)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(menuRoot.transform, false);
            // Top edge fixed under the title, whatever the group's height.
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = UIKit.Centre;
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, 250f);
            rect.sizeDelta = new Vector2(520f, height);
            return go;
        }

        private static readonly Vector2 TopCentre = new Vector2(0.5f, 1f);

        private void BuildHomePanel()
        {
            homePanel = CreateGroup("Home", 560f);
            Transform parent = homePanel.transform;

            var nameLabel = UIKit.CreateText("NameLabel", parent, "YOUR NAME", 20f, TextAlignmentOptions.Left, FontStyles.Bold);
            nameLabel.color = UIKit.TextDim;
            UIKit.Place(nameLabel, TopCentre, new Vector2(0f, 0f), new Vector2(420f, 30f));

            nameField = UIKit.CreateInputField("NameField", parent, "Enter a name", PlayerProfile.MaxNameLength);
            UIKit.Place(nameField, TopCentre, new Vector2(0f, -34f), new Vector2(420f, 52f));
            nameField.SetTextWithoutNotify(PlayerProfile.Name);
            nameField.onEndEdit.AddListener(CommitName);

            const float firstY = -122f;
            const float step = 68f;
            Vector2 size = new Vector2(420f, 56f);

            Button hostOnline = UIKit.CreateButton("HostOnline", parent, "Host Online", HostOnline, UIKit.Accent);
            UIKit.Place(hostOnline, TopCentre, new Vector2(0f, firstY), size);
            Button joinOnline = UIKit.CreateButton("JoinOnline", parent, "Join Online", () => ShowView(View.JoinOnline));
            UIKit.Place(joinOnline, TopCentre, new Vector2(0f, firstY - step), size);
            Button hostLan = UIKit.CreateButton("HostLan", parent, "Host LAN", HostLan);
            UIKit.Place(hostLan, TopCentre, new Vector2(0f, firstY - step * 2f), size);
            Button joinLan = UIKit.CreateButton("JoinLan", parent, "Join LAN", () => ShowView(View.JoinLan));
            UIKit.Place(joinLan, TopCentre, new Vector2(0f, firstY - step * 3f), size);
            Button settings = UIKit.CreateButton("Settings", parent, "Settings", OpenSettings);
            UIKit.Place(settings, TopCentre, new Vector2(0f, firstY - step * 4f), size);
            Button quit = UIKit.CreateButton("Quit", parent, "Quit", SessionManager.QuitGame, UIKit.Danger);
            UIKit.Place(quit, TopCentre, new Vector2(0f, firstY - step * 5f), size);

            homeLocked = new Selectable[] { nameField, hostOnline, joinOnline, hostLan, joinLan };
        }

        private Selectable[] homeLocked;
        private Selectable[] joinOnlineLocked;
        private Selectable[] joinLanLocked;

        private void BuildJoinOnlinePanel()
        {
            joinOnlinePanel = CreateGroup("JoinOnline", 360f);
            Transform parent = joinOnlinePanel.transform;

            var heading = UIKit.CreateText("Heading", parent, "JOIN ONLINE", 34f, TextAlignmentOptions.Center, FontStyles.Bold);
            UIKit.Place(heading, TopCentre, new Vector2(0f, 0f), new Vector2(520f, 48f));

            var hint = UIKit.CreateText("Hint", parent, "Enter the 6-character code from the host", 20f);
            hint.color = UIKit.TextDim;
            UIKit.Place(hint, TopCentre, new Vector2(0f, -56f), new Vector2(520f, 30f));

            codeField = UIKit.CreateInputField("CodeField", parent, "ABC123", SessionManager.RelayCodeLength);
            UIKit.Place(codeField, TopCentre, new Vector2(0f, -100f), new Vector2(420f, 56f));
            codeField.onValidateInput = ValidateCodeCharacter;
            codeField.onSubmit.AddListener(_ => JoinOnline());

            Button join = UIKit.CreateButton("Join", parent, "Join", JoinOnline, UIKit.Accent);
            UIKit.Place(join, TopCentre, new Vector2(0f, -176f), new Vector2(420f, 56f));
            Button back = UIKit.CreateButton("Back", parent, "Back", () => ShowView(View.Home));
            UIKit.Place(back, TopCentre, new Vector2(0f, -244f), new Vector2(420f, 56f));

            joinOnlineLocked = new Selectable[] { codeField, join, back };
        }

        private static char ValidateCodeCharacter(string text, int charIndex, char addedChar)
        {
            if (addedChar > 127 || !char.IsLetterOrDigit(addedChar)) return '\0';
            return char.ToUpperInvariant(addedChar);
        }

        private void BuildJoinLanPanel()
        {
            joinLanPanel = CreateGroup("JoinLan", 360f);
            Transform parent = joinLanPanel.transform;

            var heading = UIKit.CreateText("Heading", parent, "JOIN LAN", 34f, TextAlignmentOptions.Center, FontStyles.Bold);
            UIKit.Place(heading, TopCentre, new Vector2(0f, 0f), new Vector2(520f, 48f));

            var hint = UIKit.CreateText("Hint", parent, "Enter the address shown in the host's lobby", 20f);
            hint.color = UIKit.TextDim;
            UIKit.Place(hint, TopCentre, new Vector2(0f, -56f), new Vector2(520f, 30f));

            addressField = UIKit.CreateInputField("AddressField", parent, "192.168.1.20 — empty for this PC", 64);
            UIKit.Place(addressField, TopCentre, new Vector2(0f, -100f), new Vector2(520f, 56f));
            addressField.onSubmit.AddListener(_ => JoinLan());

            Button join = UIKit.CreateButton("Join", parent, "Join", JoinLan, UIKit.Accent);
            UIKit.Place(join, TopCentre, new Vector2(0f, -176f), new Vector2(420f, 56f));
            Button back = UIKit.CreateButton("Back", parent, "Back", () => ShowView(View.Home));
            UIKit.Place(back, TopCentre, new Vector2(0f, -244f), new Vector2(420f, 56f));

            joinLanLocked = new Selectable[] { addressField, join, back };
        }

        private void BuildConnectingPanel()
        {
            connectingPanel = CreateGroup("Connecting", 240f);
            Transform parent = connectingPanel.transform;

            var heading = UIKit.CreateText("Heading", parent, "Connecting…", 40f, TextAlignmentOptions.Center, FontStyles.Bold);
            UIKit.Place(heading, TopCentre, new Vector2(0f, -40f), new Vector2(520f, 56f));

            Button cancel = UIKit.CreateButton("Cancel", parent, "Cancel", CancelConnecting);
            UIKit.Place(cancel, TopCentre, new Vector2(0f, -130f), new Vector2(320f, 56f));

            // The Cancel button is never locked: it is the way out of a connection that hangs.
            int count = homeLocked.Length + joinOnlineLocked.Length + joinLanLocked.Length;
            lockedWhileBusy = new Selectable[count];
            int index = 0;
            for (int i = 0; i < homeLocked.Length; i++) lockedWhileBusy[index++] = homeLocked[i];
            for (int i = 0; i < joinOnlineLocked.Length; i++) lockedWhileBusy[index++] = joinOnlineLocked[i];
            for (int i = 0; i < joinLanLocked.Length; i++) lockedWhileBusy[index++] = joinLanLocked[i];
        }

        private static void OpenSettings()
        {
            SettingsScreen.Open();
        }

        private void BuildModal()
        {
            Canvas canvas = UIKit.CreateCanvas("Canvas_SessionMessage", transform, 900, true);
            modalRoot = canvas.gameObject;

            UIKit.CreateBackdrop(modalRoot.transform);

            Image panel = UIKit.CreatePanel("Panel", modalRoot.transform, UIKit.PanelColor, true);
            UIKit.PlaceCentred(panel, UIKit.Centre, Vector2.zero, new Vector2(820f, 340f));

            modalText = UIKit.CreateText("Message", panel.transform, string.Empty, 28f);
            // The text can be a disconnect reason sent by the host.
            modalText.richText = false;
            UIKit.PlaceCentred(modalText, new Vector2(0.5f, 1f), new Vector2(0f, -120f), new Vector2(740f, 180f));

            Button ok = UIKit.CreateButton("OK", panel.transform, "OK", CloseModal, UIKit.Accent);
            UIKit.PlaceCentred(ok, new Vector2(0.5f, 0f), new Vector2(0f, 58f), new Vector2(240f, 56f));
        }
    }
}
