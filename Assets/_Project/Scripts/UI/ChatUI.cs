using System.Collections.Generic;
using TMPro;
using Unity.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using HunterVsHider.Managers;
using HunterVsHider.Player;

namespace HunterVsHider.UI
{
    /// <summary>
    /// Text chat overlay: a fading log bottom-left and a one-line field opened with Enter. It only sends the
    /// text; the server decides who reads it (MatchManager.Chat.cs). The "to:" hint is a local guess for
    /// display. Builds its own canvas at runtime, so no scene setup is needed.
    /// </summary>
    public class ChatUI : MonoBehaviour
    {
        private const string InputOwner = "chat";
        private const int MaxLines = 8;
        private const float LineVisibleSeconds = 7f;
        private const float LineFadeSeconds = 1f;
        private const float LogWidth = 620f;
        private const float LeftMargin = 24f;
        private const float InputBottom = 220f;
        private const float InputHeight = 44f;
        private const float FieldWidth = 440f;

        private static ChatUI _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || Object.FindAnyObjectByType<ChatUI>() != null) return;
            new GameObject("_ChatUI").AddComponent<ChatUI>();
        }

        /// <summary>True while the local player is typing a chat message.</summary>
        public static bool IsOpen => _instance != null && _instance.isOpen;

        private struct Line
        {
            public TextMeshProUGUI label;
            public float arrivalTime;
        }

        // Rich-text pieces, built once in Awake.
        private string allTag;
        private string teamTag;
        private string deadTag;
        private string spectatorTag;
        private string policeHex;
        private string assassinHex;
        private string systemHex;

        private GameObject root;
        private Image logBackground;
        private Transform logContainer;
        private GameObject inputRow;
        private TMP_InputField inputField;
        private TextMeshProUGUI hintText;

        private readonly List<Line> lines = new List<Line>(MaxLines);
        private readonly Stack<TextMeshProUGUI> freeLabels = new Stack<TextMeshProUGUI>(MaxLines);

        private bool isOpen;
        private int openedFrame = -1;
        private int closedFrame = -1;
        private string shownHint;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;

            allTag = ColourTag("[ALL]", UIKit.TextDim);
            teamTag = ColourTag("[TEAM]", UIKit.Good);
            deadTag = ColourTag("[DEAD]", new Color(0.6f, 0.45f, 0.45f, 1f));
            spectatorTag = ColourTag("[SPEC]", UIKit.Warning);
            policeHex = ColorUtility.ToHtmlStringRGB(UIKit.PoliceColor);
            assassinHex = ColorUtility.ToHtmlStringRGB(UIKit.AssassinColor);
            systemHex = ColorUtility.ToHtmlStringRGB(UIKit.TextDim);

            BuildUI();
            root.SetActive(false);

            MatchManager.OnChatMessage += HandleChatMessage;
            SessionManager.OnSessionEnded += HandleSessionEnded;
        }

        private void OnDestroy()
        {
            if (_instance != this) return;

            MatchManager.OnChatMessage -= HandleChatMessage;
            SessionManager.OnSessionEnded -= HandleSessionEnded;
            GameInput.SetBlocked(InputOwner, false);
            _instance = null;
        }

        private void Update()
        {
            bool online = SessionManager.Instance != null && SessionManager.Instance.State == SessionState.Online;
            if (root.activeSelf != online)
            {
                if (!online)
                {
                    Close();
                    ClearLog();
                }
                root.SetActive(online);
            }
            if (!online) return;

            if (isOpen)
            {
                UpdateOpen();
            }
            else if (EnterPressed() && Time.frameCount != closedFrame && !GameInput.Blocked && !UIKit.IsTypingInField())
            {
                Open();
            }

            UpdateLog();
        }

        private static bool EnterPressed()
        {
            return Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
        }

        // ───────────────────────────── Input line ─────────────────────────────

        private void Open()
        {
            isOpen = true;
            openedFrame = Time.frameCount;
            GameInput.SetBlocked(InputOwner, true);

            inputRow.SetActive(true);
            inputField.SetTextWithoutNotify(string.Empty);
            RefreshHint();
            FocusField();
        }

        private void Close()
        {
            // Always released, even when the field was never opened, so a block can never outlive this screen.
            GameInput.SetBlocked(InputOwner, false);
            if (!isOpen) return;

            isOpen = false;
            closedFrame = Time.frameCount;

            if (inputField != null)
            {
                inputField.DeactivateInputField();
                inputField.SetTextWithoutNotify(string.Empty);
            }
            var es = EventSystem.current;
            if (es != null && inputField != null && es.currentSelectedGameObject == inputField.gameObject)
            {
                es.SetSelectedGameObject(null);
            }
            if (inputRow != null) inputRow.SetActive(false);
        }

        /// <summary>
        /// Keys are polled here and the field's own onSubmit is ignored, so the Enter that opened the field
        /// can never count as a send, whichever of this Update and the EventSystem's runs first.
        /// </summary>
        private void UpdateOpen()
        {
            // Another screen may have dropped every block (GameInput.Clear); take it back while typing.
            if (!GameInput.IsBlockedBy(InputOwner)) GameInput.SetBlocked(InputOwner, true);

            if (Time.frameCount == openedFrame) return;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
                return;
            }

            if (EnterPressed())
            {
                string text = inputField.text;
                Close();
                Send(text);
                return;
            }

            RefreshHint();

            // The field drops focus when it sees Enter or a click lands elsewhere; chat stays open until
            // Enter or Escape, so give it back.
            if (!inputField.isFocused) FocusField();
        }

        private void FocusField()
        {
            UIKit.EnsureEventSystem();
            inputField.Select();
            inputField.ActivateInputField();
        }

        private static void Send(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();

            var mm = MatchManager.Instance;
            if (mm == null || !mm.IsSpawned) return;
            if (PlayerNetworkState.Local == null) return;

            var payload = new FixedString128Bytes();
            payload.CopyFromTruncated(text);
            mm.SendChatServerRpc(payload);
        }

        private void RefreshHint()
        {
            string hint = DescribeDestination();
            if (ReferenceEquals(hint, shownHint)) return;
            shownHint = hint;
            hintText.text = hint;
        }

        /// <summary>Mirrors the server's routing for display only. The server never asks the client.</summary>
        private static string DescribeDestination()
        {
            var mm = MatchManager.Instance;
            if (mm == null || !mm.IsSpawned) return "to: everyone";

            MatchState state = mm.CurrentState;
            if (state != MatchState.PrepPhase && state != MatchState.CombatPhase) return "to: everyone";

            PlayerNetworkState local = PlayerNetworkState.Local;
            if (local == null || local.Role == PlayerRole.Unassigned) return "to: spectators";

            var health = local.GetComponent<HealthComponent>();
            bool alive = health == null || health.IsAlive.Value;
            return alive ? "to: team" : "to: dead teammates";
        }

        // ───────────────────────────── Log ─────────────────────────────

        private void HandleChatMessage(ChatMessage message)
        {
            if (string.IsNullOrEmpty(message.text) || logContainer == null) return;

            TextMeshProUGUI label;
            if (lines.Count >= MaxLines)
            {
                label = lines[0].label;
                lines.RemoveAt(0);
            }
            else if (freeLabels.Count > 0)
            {
                label = freeLabels.Pop();
            }
            else
            {
                return;
            }

            label.text = Format(message);
            label.alpha = 1f;
            label.transform.SetAsLastSibling();
            label.gameObject.SetActive(true);
            lines.Add(new Line { label = label, arrivalTime = Time.unscaledTime });
        }

        private string Format(ChatMessage message)
        {
            if (string.IsNullOrEmpty(message.senderName))
            {
                return $"<color=#{systemHex}>{message.text}</color>";
            }

            string channelTag;
            switch (message.channel)
            {
                case ChatChannel.Team: channelTag = teamTag; break;
                case ChatChannel.Dead: channelTag = deadTag; break;
                case ChatChannel.Spectators: channelTag = spectatorTag; break;
                default: channelTag = allTag; break;
            }

            string senderName;
            switch (message.senderRole)
            {
                case PlayerRole.Police: senderName = $"<color=#{policeHex}>{message.senderName}</color>"; break;
                case PlayerRole.Assassin: senderName = $"<color=#{assassinHex}>{message.senderName}</color>"; break;
                default: senderName = message.senderName; break;
            }

            return $"{channelTag} {senderName}: {message.text}";
        }

        private static string ColourTag(string label, Color color)
        {
            return $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{label}</color>";
        }

        private void UpdateLog()
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < lines.Count; i++)
            {
                float alpha = 1f;
                if (!isOpen)
                {
                    float age = now - lines[i].arrivalTime;
                    alpha = 1f - Mathf.Clamp01((age - LineVisibleSeconds) / LineFadeSeconds);
                }
                if (!Mathf.Approximately(lines[i].label.alpha, alpha)) lines[i].label.alpha = alpha;
            }

            bool showBackground = isOpen && lines.Count > 0;
            if (logBackground.enabled != showBackground) logBackground.enabled = showBackground;
        }

        private void ClearLog()
        {
            for (int i = 0; i < lines.Count; i++)
            {
                TextMeshProUGUI label = lines[i].label;
                if (label == null) continue;
                label.text = string.Empty;
                label.gameObject.SetActive(false);
                freeLabels.Push(label);
            }
            lines.Clear();
        }

        private void HandleSessionEnded(string message)
        {
            Close();
            ClearLog();
        }

        // ───────────────────────────── Construction ─────────────────────────────

        private void BuildUI()
        {
            Canvas canvas = UIKit.CreateCanvas("Canvas_Chat", transform, 320, true);
            root = canvas.gameObject;

            // The log grows upwards from just above the input line; the HUD's health block is below both.
            logBackground = UIKit.CreatePanel("Log", root.transform, new Color(0.02f, 0.03f, 0.05f, 0.55f), false);
            logBackground.enabled = false;
            RectTransform logRect = UIKit.Place(logBackground, Vector2.zero,
                new Vector2(LeftMargin, InputBottom + InputHeight + 6f), new Vector2(LogWidth, 0f));
            logContainer = logRect;

            var layout = logBackground.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(10, 10, 6, 6);
            layout.spacing = 2f;
            layout.childAlignment = TextAnchor.LowerLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var fitter = logBackground.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            for (int i = 0; i < MaxLines; i++)
            {
                TextMeshProUGUI label = UIKit.CreateText("Line", logContainer, string.Empty, 22f, TextAlignmentOptions.TopLeft);
                label.overflowMode = TextOverflowModes.Overflow;
                label.richText = true;
                // A typed backslash-n must stay two characters, not become a line break.
                label.parseCtrlCharacters = false;
                label.gameObject.SetActive(false);
                freeLabels.Push(label);
            }

            inputRow = new GameObject("InputRow", typeof(RectTransform));
            inputRow.transform.SetParent(root.transform, false);
            UIKit.Place(inputRow.transform, Vector2.zero, new Vector2(LeftMargin, InputBottom), new Vector2(LogWidth, InputHeight));

            inputField = UIKit.CreateInputField("ChatInput", inputRow.transform, "Type a message...", MatchManager.ChatMaxLength);
            UIKit.Place(inputField, Vector2.zero, Vector2.zero, new Vector2(FieldWidth, InputHeight));
            inputField.onFocusSelectAll = false;
            inputField.resetOnDeActivation = false;
            inputField.restoreOriginalTextOnEscape = false;

            hintText = UIKit.CreateText("Hint", inputRow.transform, string.Empty, 20f, TextAlignmentOptions.MidlineLeft);
            hintText.color = UIKit.TextDim;
            hintText.textWrappingMode = TextWrappingModes.NoWrap;
            UIKit.Place(hintText, Vector2.zero, new Vector2(FieldWidth + 12f, 0f), new Vector2(LogWidth - FieldWidth - 12f, InputHeight));

            inputRow.SetActive(false);
        }
    }
}
