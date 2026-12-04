using TMPro;
using UnityEngine;
using UnityEngine.UI;
using HunterVsHider.Managers;

namespace HunterVsHider.UI
{
    /// <summary>
    /// The Escape menu, available whenever the player is in a session (lobby, prep, combat, results):
    /// Resume, Settings, Leave Match, Quit to Desktop. It only holds local input; the match keeps running
    /// for everyone, so Time.timeScale is never touched. Builds its own canvas at runtime. Local only.
    /// </summary>
    public class PauseMenu : MonoBehaviour
    {
        private const string InputOwner = "pause";
        private const string ChatInputOwner = "chat";
        private const int SortingOrder = 700;
        private const string LeaveLabel = "Leave Match";
        private const string LeaveConfirmLabel = "Leave? Click again";

        private static PauseMenu _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || FindAnyObjectByType<PauseMenu>() != null) return;
            var go = new GameObject("_PauseMenu");
            DontDestroyOnLoad(go);
            go.AddComponent<PauseMenu>();
        }

        public static bool IsOpen => _instance != null && _instance.isOpen;

        private GameObject root;
        private bool isOpen;
        private Button leaveButton;
        private TextMeshProUGUI leaveNote;
        private bool leaveArmed;

        // Whether something with a prior claim on Escape was up when this last looked. Update order between
        // screens is not fixed, so the screen that closes on Escape may run first in the same frame.
        private bool settingsWasOpen;
        private bool chatWasOpen;
        private bool wasTyping;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            BuildUI();
            root.SetActive(false);
            SessionManager.OnSessionEnded += HandleSessionEnded;
        }

        private void OnDestroy()
        {
            SessionManager.OnSessionEnded -= HandleSessionEnded;
            if (isOpen)
            {
                isOpen = false;
                GameInput.SetBlocked(InputOwner, false);
            }
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            bool settingsOpen = SettingsScreen.IsOpen;
            bool chatOpen = GameInput.IsBlockedBy(ChatInputOwner);
            bool typing = UIKit.IsTypingInField();
            bool escapeTaken = settingsOpen || chatOpen || typing || settingsWasOpen || chatWasOpen || wasTyping;
            settingsWasOpen = settingsOpen;
            chatWasOpen = chatOpen;
            wasTyping = typing;

            if (!IsOnline())
            {
                if (isOpen) Hide();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape) && !escapeTaken)
            {
                if (isOpen) Hide();
                else Show();
                return;
            }

            // Something else may have cleared every block while this is still up.
            if (isOpen && !GameInput.IsBlockedBy(InputOwner)) GameInput.SetBlocked(InputOwner, true);
        }

        private static bool IsOnline()
        {
            var session = SessionManager.Instance;
            return session != null && session.State == SessionState.Online;
        }

        private void HandleSessionEnded(string message)
        {
            Hide();
        }

        private void Show()
        {
            if (isOpen || root == null) return;
            isOpen = true;
            SetLeaveArmed(false);
            root.SetActive(true);
            GameInput.SetBlocked(InputOwner, true);
        }

        private void Hide()
        {
            if (!isOpen) return;
            isOpen = false;
            if (root != null) root.SetActive(false);
            GameInput.SetBlocked(InputOwner, false);
        }

        // ───────────────────────────── Buttons ─────────────────────────────

        private void HandleSettingsClicked()
        {
            SetLeaveArmed(false);
            SettingsScreen.Open();
        }

        private void HandleLeaveClicked()
        {
            if (!leaveArmed)
            {
                SetLeaveArmed(true);
                return;
            }

            Hide();
            if (SessionManager.Instance != null) SessionManager.Instance.Leave();
        }

        private void HandleQuitClicked()
        {
            Hide();
            SessionManager.QuitGame();
        }

        private void SetLeaveArmed(bool armed)
        {
            leaveArmed = armed;
            UIKit.SetLabel(leaveButton, armed ? LeaveConfirmLabel : LeaveLabel);
            if (leaveButton != null && leaveButton.targetGraphic != null)
            {
                leaveButton.targetGraphic.color = armed ? UIKit.Danger : UIKit.ButtonColor;
            }

            if (leaveNote != null)
            {
                bool host = SessionManager.Instance != null && SessionManager.Instance.IsHost;
                leaveNote.text = armed && host ? "This ends the match for everyone" : string.Empty;
            }
        }

        // ───────────────────────────── Layout ─────────────────────────────

        private void BuildUI()
        {
            var canvas = UIKit.CreateCanvas("Canvas_PauseMenu", transform, SortingOrder, true);
            root = canvas.gameObject;

            UIKit.CreateBackdrop(root.transform);

            var panel = UIKit.CreatePanel("Panel", root.transform, UIKit.PanelColor);
            UIKit.PlaceCentred(panel, UIKit.Centre, Vector2.zero, new Vector2(480f, 510f));
            Transform content = panel.transform;
            var top = new Vector2(0.5f, 1f);
            var buttonSize = new Vector2(360f, 56f);

            var title = UIKit.CreateText("Title", content, "PAUSED", 48f, TextAlignmentOptions.Center, FontStyles.Bold);
            UIKit.Place(title, top, new Vector2(0f, -32f), new Vector2(440f, 64f));

            var subtitle = UIKit.CreateText("Subtitle", content, "The match keeps running", 22f);
            subtitle.color = UIKit.TextDim;
            UIKit.Place(subtitle, top, new Vector2(0f, -98f), new Vector2(440f, 32f));

            var resume = UIKit.CreateButton("Button_Resume", content, "Resume", Hide, UIKit.Accent);
            UIKit.Place(resume, top, new Vector2(0f, -158f), buttonSize);

            var settings = UIKit.CreateButton("Button_Settings", content, "Settings", HandleSettingsClicked);
            UIKit.Place(settings, top, new Vector2(0f, -226f), buttonSize);

            leaveButton = UIKit.CreateButton("Button_Leave", content, LeaveLabel, HandleLeaveClicked);
            UIKit.Place(leaveButton, top, new Vector2(0f, -294f), buttonSize);

            leaveNote = UIKit.CreateText("LeaveNote", content, string.Empty, 18f);
            leaveNote.color = UIKit.Warning;
            UIKit.Place(leaveNote, top, new Vector2(0f, -354f), new Vector2(440f, 30f));

            var quit = UIKit.CreateButton("Button_Quit", content, "Quit to Desktop", HandleQuitClicked);
            UIKit.Place(quit, top, new Vector2(0f, -394f), buttonSize);
        }
    }
}
