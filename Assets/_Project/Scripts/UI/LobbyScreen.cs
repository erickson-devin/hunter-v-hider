using System;
using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using HunterVsHider.Managers;
using HunterVsHider.Player;

namespace HunterVsHider.UI
{
    /// <summary>
    /// The lobby panel on the right of the screen while a session is waiting for players: invite code,
    /// player list with ready state, match settings (host), ready / start, leave. It reads networked
    /// values by polling a few times a second and only changes state through MatchManager's host calls
    /// and the player's own ready RPC. Also shows the "match in progress" banner to a player who joined
    /// mid-round. Builds itself at runtime; needs nothing in the scene.
    /// </summary>
    public class LobbyScreen : MonoBehaviour
    {
        private const string InputOwner = "lobby";
        private const float RefreshInterval = 0.2f;
        private const int MaxRows = 10;
        private const float PanelWidth = 560f;
        private const float Margin = 20f;
        private const float ContentWidth = PanelWidth - Margin * 2f;

        private static readonly int[] MapSizes = { 50, 100, 150 };
        private static readonly Vector2 TopLeft = new Vector2(0f, 1f);
        private static readonly Vector2 BottomLeft = new Vector2(0f, 0f);
        private static readonly Comparison<PlayerNetworkState> ByOwner =
            (a, b) => a.OwnerClientId.CompareTo(b.OwnerClientId);

        private static LobbyScreen _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || FindAnyObjectByType<LobbyScreen>() != null) return;
            var go = new GameObject("_LobbyScreen");
            DontDestroyOnLoad(go);
            go.AddComponent<LobbyScreen>();
        }

        private GameObject lobbyRoot;
        private GameObject bannerRoot;

        private TextMeshProUGUI inviteText;
        private Button copyButton;
        private TextMeshProUGUI playerCountText;
        private readonly GameObject[] rowRoots = new GameObject[MaxRows];
        private readonly TextMeshProUGUI[] rowNames = new TextMeshProUGUI[MaxRows];
        private readonly TextMeshProUGUI[] rowTags = new TextMeshProUGUI[MaxRows];

        private TextMeshProUGUI mapSizeValue;
        private Button mapSizePrevious;
        private Button mapSizeNext;
        private TextMeshProUGUI assassinValue;
        private Button assassinPrevious;
        private Button assassinNext;
        private TextMeshProUGUI assassinNote;
        private TextMeshProUGUI hostControlsText;

        private TextMeshProUGUI seedText;
        private GameObject seedHostRow;
        private TMP_InputField seedField;

        private Button primaryButton;
        private TextMeshProUGUI primaryNote;
        private Button leaveButton;

        private readonly List<PlayerNetworkState> players = new List<PlayerNetworkState>(MaxRows);
        private float nextRefreshTime;
        private float copiedUntil;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                enabled = false;
                Destroy(gameObject);
                return;
            }
            _instance = this;

            BuildLobby();
            BuildBanner();
            lobbyRoot.SetActive(false);
            bannerRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
                GameInput.SetBlocked(InputOwner, false);
            }
        }

        private void Update()
        {
            SessionManager session = SessionManager.Instance;
            MatchManager match = MatchManager.Instance;
            bool online = session != null && session.State == SessionState.Online;
            bool matchReady = online && match != null && match.IsSpawned;

            bool parked = matchReady && match.IsLocalPlayerParked;
            if (bannerRoot.activeSelf != parked) bannerRoot.SetActive(parked);

            bool show = matchReady && match.CurrentState == MatchState.WaitingForPlayers;
            if (lobbyRoot.activeSelf != show)
            {
                lobbyRoot.SetActive(show);
                nextRefreshTime = 0f;
                copiedUntil = 0f;
                if (!show) seedField.SetTextWithoutNotify(string.Empty);
            }

            // Typing a seed must not also switch weapons or move the player standing in the lobby room.
            bool typing = show && seedField.isFocused;
            if (typing != GameInput.IsBlockedBy(InputOwner)) GameInput.SetBlocked(InputOwner, typing);

            if (!show) return;

            if (Time.unscaledTime >= nextRefreshTime)
            {
                nextRefreshTime = Time.unscaledTime + RefreshInterval;
                RefreshContents(session, match);
            }
        }

        // ───────────────────────────── Refresh ─────────────────────────────

        private static bool LocalIsHost()
        {
            var nm = NetworkManager.Singleton;
            return nm != null && nm.IsServer;
        }

        /// <summary>The spawned MatchManager while it is in the lobby state, otherwise null.</summary>
        private static MatchManager LobbyMatch()
        {
            MatchManager match = MatchManager.Instance;
            if (match == null || !match.IsSpawned || match.CurrentState != MatchState.WaitingForPlayers) return null;
            return match;
        }

        private void RefreshContents(SessionManager session, MatchManager match)
        {
            var nm = NetworkManager.Singleton;
            bool isHost = nm != null && nm.IsServer;
            bool haveLocalId = nm != null && nm.IsListening;
            ulong localId = haveLocalId ? nm.LocalClientId : 0UL;

            // Invite
            string invite = session.InviteText;
            bool hasInvite = !string.IsNullOrEmpty(invite);
            SetText(inviteText, !hasInvite ? "Local session" : (session.IsLan ? "LAN ADDRESS  " : "JOIN CODE  ") + invite);
            if (copyButton.gameObject.activeSelf != hasInvite) copyButton.gameObject.SetActive(hasInvite);
            UIKit.SetLabel(copyButton, Time.unscaledTime < copiedUntil ? "Copied" : "Copy");

            // Players
            players.Clear();
            var found = FindObjectsByType<PlayerNetworkState>(FindObjectsInactive.Exclude);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null && found[i].IsSpawned) players.Add(found[i]);
            }
            players.Sort(ByOwner);

            int playerCount = match.ConnectedPlayerCount;
            SetText(playerCountText, $"PLAYERS  {playerCount} / min {match.MinPlayersToStart}");

            for (int i = 0; i < MaxRows; i++)
            {
                bool used = i < players.Count;
                if (rowRoots[i].activeSelf != used) rowRoots[i].SetActive(used);
                if (!used) continue;

                PlayerNetworkState player = players[i];
                ulong owner = player.OwnerClientId;
                bool isLocal = haveLocalId && owner == localId;
                SetText(rowNames[i], isLocal ? player.DisplayName + "  (you)" : player.DisplayName);

                if (owner == NetworkManager.ServerClientId)
                {
                    SetText(rowTags[i], "HOST");
                    rowTags[i].color = UIKit.Accent;
                }
                else if (player.IsReady)
                {
                    SetText(rowTags[i], "READY");
                    rowTags[i].color = UIKit.Good;
                }
                else
                {
                    SetText(rowTags[i], "NOT READY");
                    rowTags[i].color = UIKit.TextDim;
                }
            }

            // Match settings
            int size = match.SelectedMapSize;
            int sizeIndex = Array.IndexOf(MapSizes, size);
            SetText(mapSizeValue, $"{size} x {size}");
            mapSizePrevious.interactable = isHost && sizeIndex != 0;
            mapSizeNext.interactable = isHost && sizeIndex != MapSizes.Length - 1;

            int requested = match.requestedAssassinCount.Value;
            SetText(assassinValue, requested.ToString());
            assassinPrevious.interactable = isHost && requested > 1;
            assassinNext.interactable = isHost && requested < MatchManager.MaxAssassins;

            int cap = MatchManager.MaxAssassinsFor(playerCount);
            SetText(assassinNote, requested > cap
                ? $"Only {cap} with {playerCount} {(playerCount == 1 ? "player" : "players")} (max half the lobby)"
                : string.Empty);

            if (hostControlsText.gameObject.activeSelf == isHost) hostControlsText.gameObject.SetActive(!isHost);

            // Seed
            int seed = match.MapGenerationSeed;
            SetText(seedText, seed == 0 ? "MAP SEED  Random at match start" : $"MAP SEED  {seed}");
            if (seedHostRow.activeSelf != isHost) seedHostRow.SetActive(isHost);

            // Ready / start
            if (isHost)
            {
                bool canStart = match.CanStartMatch(out string reason);
                UIKit.SetLabel(primaryButton, "Start Match");
                SetButtonColor(primaryButton, UIKit.Accent);
                primaryButton.interactable = canStart;
                SetText(primaryNote, canStart ? string.Empty : reason ?? string.Empty);
                primaryNote.color = UIKit.Warning;
            }
            else
            {
                PlayerNetworkState local = PlayerNetworkState.Local;
                bool hasLocal = local != null && local.IsSpawned;
                bool ready = hasLocal && local.IsReady;
                UIKit.SetLabel(primaryButton, ready ? "Not ready" : "Ready");
                SetButtonColor(primaryButton, ready ? UIKit.ButtonColor : UIKit.Good);
                primaryButton.interactable = hasLocal;
                SetText(primaryNote, ready
                    ? "You are ready. Waiting for the host to start."
                    : "Press Ready when you are set.");
                primaryNote.color = ready ? UIKit.Good : UIKit.TextDim;
            }

            UIKit.SetLabel(leaveButton, isHost ? "Close Lobby" : "Leave");
        }

        private static void SetText(TextMeshProUGUI label, string value)
        {
            if (label.text != value) label.text = value;
        }

        private static void SetButtonColor(Button button, Color color)
        {
            Graphic graphic = button.targetGraphic;
            if (graphic != null && graphic.color != color) graphic.color = color;
        }

        // ───────────────────────────── Actions ─────────────────────────────

        private void CopyInvite()
        {
            SessionManager session = SessionManager.Instance;
            if (session == null || string.IsNullOrEmpty(session.InviteText)) return;
            GUIUtility.systemCopyBuffer = session.InviteText;
            copiedUntil = Time.unscaledTime + 1.5f;
            nextRefreshTime = 0f;
        }

        private void StepMapSize(int direction)
        {
            MatchManager match = LobbyMatch();
            if (match == null || !LocalIsHost()) return;

            int index = Array.IndexOf(MapSizes, match.SelectedMapSize);
            if (index < 0) index = 0;
            index = Mathf.Clamp(index + direction, 0, MapSizes.Length - 1);
            match.CmdSetMapSize(MapSizes[index]);
            nextRefreshTime = 0f;
        }

        private void StepAssassins(int direction)
        {
            MatchManager match = LobbyMatch();
            if (match == null || !LocalIsHost()) return;

            int wanted = Mathf.Clamp(match.requestedAssassinCount.Value + direction, 1, MatchManager.MaxAssassins);
            match.ServerSetAssassinCount(wanted);
            nextRefreshTime = 0f;
        }

        private void ApplySeed()
        {
            MatchManager match = LobbyMatch();
            if (match == null || !LocalIsHost()) return;

            if (int.TryParse(seedField.text, out int seed) && seed >= 1)
            {
                match.ServerSetMapSeed(seed);
                seedField.SetTextWithoutNotify(string.Empty);
            }
            nextRefreshTime = 0f;
        }

        private void RandomSeed()
        {
            MatchManager match = LobbyMatch();
            if (match == null || !LocalIsHost()) return;

            match.CmdGenerateNewMap();
            seedField.SetTextWithoutNotify(string.Empty);
            nextRefreshTime = 0f;
        }

        private void PrimaryClicked()
        {
            MatchManager match = LobbyMatch();
            if (match == null) return;

            if (LocalIsHost())
            {
                if (match.CanStartMatch(out _)) match.StartMatch();
            }
            else
            {
                PlayerNetworkState local = PlayerNetworkState.Local;
                if (local != null && local.IsSpawned) local.SetReadyServerRpc(!local.IsReady);
            }
            nextRefreshTime = 0f;
        }

        private void LeaveClicked()
        {
            SessionManager session = SessionManager.Instance;
            if (session != null) session.Leave();
        }

        private static char ValidateDigit(string text, int charIndex, char addedChar)
        {
            return addedChar >= '0' && addedChar <= '9' ? addedChar : '\0';
        }

        // ───────────────────────────── Building ─────────────────────────────

        private static void PlaceTop(Component element, float x, float y, float width, float height)
        {
            UIKit.Place(element, TopLeft, new Vector2(x, -y), new Vector2(width, height));
        }

        private static void PlaceBottom(Component element, float x, float y, float width, float height)
        {
            UIKit.Place(element, BottomLeft, new Vector2(x, y), new Vector2(width, height));
        }

        private void BuildLobby()
        {
            Canvas canvas = UIKit.CreateCanvas("Canvas_Lobby", transform, 60, true);
            lobbyRoot = canvas.gameObject;

            // Full height minus a margin, so the bottom buttons stay on screen at any aspect ratio.
            Image panelImage = UIKit.CreatePanel("Panel", lobbyRoot.transform, UIKit.PanelColor, true);
            RectTransform panelRect = panelImage.rectTransform;
            panelRect.anchorMin = new Vector2(1f, 0f);
            panelRect.anchorMax = new Vector2(1f, 1f);
            panelRect.pivot = new Vector2(1f, 0.5f);
            panelRect.offsetMin = new Vector2(-24f - PanelWidth, 24f);
            panelRect.offsetMax = new Vector2(-24f, -24f);
            Transform panel = panelImage.transform;

            var header = UIKit.CreateText("Header", panel, "LOBBY", 32f, TextAlignmentOptions.Left, FontStyles.Bold);
            PlaceTop(header, Margin, 16f, ContentWidth, 40f);

            inviteText = UIKit.CreateText("Invite", panel, string.Empty, 26f, TextAlignmentOptions.Left, FontStyles.Bold);
            inviteText.richText = false;
            inviteText.textWrappingMode = TextWrappingModes.NoWrap;
            inviteText.enableAutoSizing = true;
            inviteText.fontSizeMin = 14f;
            inviteText.fontSizeMax = 26f;
            PlaceTop(inviteText, Margin, 64f, 390f, 44f);
            copyButton = UIKit.CreateButton("Copy", panel, "Copy", CopyInvite);
            PlaceTop(copyButton, Margin + 400f, 64f, 120f, 44f);

            playerCountText = UIKit.CreateText("PlayerCount", panel, string.Empty, 20f, TextAlignmentOptions.Left, FontStyles.Bold);
            playerCountText.color = UIKit.TextDim;
            PlaceTop(playerCountText, Margin, 120f, ContentWidth, 28f);

            for (int i = 0; i < MaxRows; i++)
            {
                var row = new GameObject($"PlayerRow{i}", typeof(RectTransform));
                row.transform.SetParent(panel, false);
                PlaceTop(row.transform, Margin, 150f + i * 28f, ContentWidth, 28f);
                rowRoots[i] = row;

                // Names come over the network; no rich text.
                var nameLabel = UIKit.CreateText("Name", row.transform, string.Empty, 22f, TextAlignmentOptions.Left);
                nameLabel.richText = false;
                nameLabel.textWrappingMode = TextWrappingModes.NoWrap;
                PlaceTop(nameLabel, 0f, 0f, 360f, 28f);
                rowNames[i] = nameLabel;

                var tagLabel = UIKit.CreateText("Tag", row.transform, string.Empty, 20f, TextAlignmentOptions.Right, FontStyles.Bold);
                tagLabel.textWrappingMode = TextWrappingModes.NoWrap;
                PlaceTop(tagLabel, 360f, 0f, 160f, 28f);
                rowTags[i] = tagLabel;

                row.SetActive(false);
            }

            mapSizeValue = UIKit.CreateStepper("MapSize", panel, "Map size", StepMapSize, out mapSizePrevious, out mapSizeNext);
            PlaceTop(mapSizeValue.transform.parent, Margin, 440f, ContentWidth, 46f);

            assassinValue = UIKit.CreateStepper("Assassins", panel, "Assassins", StepAssassins, out assassinPrevious, out assassinNext);
            PlaceTop(assassinValue.transform.parent, Margin, 490f, ContentWidth, 46f);

            assassinNote = UIKit.CreateText("AssassinNote", panel, string.Empty, 18f, TextAlignmentOptions.Left);
            assassinNote.color = UIKit.Warning;
            PlaceTop(assassinNote, Margin, 538f, ContentWidth, 24f);

            hostControlsText = UIKit.CreateText("HostControls", panel, "The host controls the match settings", 18f, TextAlignmentOptions.Left, FontStyles.Italic);
            hostControlsText.color = UIKit.TextDim;
            PlaceTop(hostControlsText, Margin, 562f, ContentWidth, 24f);

            seedText = UIKit.CreateText("Seed", panel, string.Empty, 22f, TextAlignmentOptions.Left);
            PlaceTop(seedText, Margin, 594f, ContentWidth, 30f);

            seedHostRow = new GameObject("SeedHostRow", typeof(RectTransform));
            seedHostRow.transform.SetParent(panel, false);
            PlaceTop(seedHostRow.transform, Margin, 628f, ContentWidth, 44f);

            seedField = UIKit.CreateInputField("SeedField", seedHostRow.transform, "Seed", 6);
            seedField.onValidateInput = ValidateDigit;
            seedField.onSubmit.AddListener(_ => ApplySeed());
            PlaceTop(seedField, 0f, 0f, 210f, 44f);
            Button setSeed = UIKit.CreateButton("SetSeed", seedHostRow.transform, "Set", ApplySeed);
            PlaceTop(setSeed, 220f, 0f, 120f, 44f);
            Button randomSeed = UIKit.CreateButton("RandomSeed", seedHostRow.transform, "Random", RandomSeed);
            PlaceTop(randomSeed, 350f, 0f, 170f, 44f);

            primaryButton = UIKit.CreateButton("Primary", panel, "Ready", PrimaryClicked, UIKit.Accent);
            PlaceBottom(primaryButton, Margin, 120f, ContentWidth, 56f);

            primaryNote = UIKit.CreateText("PrimaryNote", panel, string.Empty, 18f);
            primaryNote.richText = false;
            PlaceBottom(primaryNote, Margin, 72f, ContentWidth, 44f);

            leaveButton = UIKit.CreateButton("Leave", panel, "Leave", LeaveClicked, UIKit.Danger);
            PlaceBottom(leaveButton, Margin, 16f, ContentWidth, 50f);
        }

        private void BuildBanner()
        {
            // Same layer as the prep timer, which sits just above it.
            Canvas canvas = UIKit.CreateCanvas("Canvas_LateJoinBanner", transform, 400, false);
            bannerRoot = canvas.gameObject;

            Image panel = UIKit.CreatePanel("Panel", bannerRoot.transform, UIKit.PanelColor, false);
            UIKit.Place(panel, new Vector2(0.5f, 1f), new Vector2(0f, -160f), new Vector2(860f, 56f));

            var label = UIKit.CreateText("Label", panel.transform,
                "MATCH IN PROGRESS — you will join the next round", 24f, TextAlignmentOptions.Center, FontStyles.Bold);
            label.color = UIKit.Warning;
            UIKit.Stretch(label, 8f);
        }
    }
}
