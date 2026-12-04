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
    /// End-of-round results overlay. Shown on every client while MatchManager is in MatchEnd:
    /// the winning side, why the round ended, VICTORY/DEFEAT for the local player, the round's
    /// scoreboard (MatchManager.LastScoreboard), a host-only "Return to Lobby" button that calls
    /// MatchManager.ReturnToLobby(), and a Leave button for everyone.
    /// Builds its own Screen Space - Overlay canvas at runtime, so no scene setup is needed.
    /// </summary>
    public class MatchResultsUI : MonoBehaviour
    {
        private static MatchResultsUI _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || Object.FindAnyObjectByType<MatchResultsUI>() != null) return;
            new GameObject("_MatchResultsUI").AddComponent<MatchResultsUI>();
        }

        private static readonly Color VictoryColor = new Color(0.35f, 1f, 0.55f);
        private static readonly Color DefeatColor = new Color(1f, 0.4f, 0.4f);

        private const float PanelWidth = 760f;
        private const float PanelWidthWithTable = 1000f;
        private const float PanelBaseHeight = 450f;
        private const float TableTop = 285f;
        private const float TableWidth = 900f;
        private const float TableHeaderHeight = 36f;
        private const float TableRowHeight = 32f;
        private const float TableBottomGap = 20f;
        private const int MaxTableRows = 12;

        private const float ColumnNameX = 20f;
        private const float ColumnNameWidth = 330f;
        private const float ColumnRoleX = 430f;
        private const float ColumnEliminationsX = 580f;
        private const float ColumnDeathsX = 720f;
        private const float ColumnDamageX = 830f;

        private sealed class ScoreRow
        {
            public Image background;
            public TextMeshProUGUI playerName;
            public TextMeshProUGUI role;
            public TextMeshProUGUI eliminations;
            public TextMeshProUGUI deaths;
            public TextMeshProUGUI damage;
        }

        private GameObject root;
        private RectTransform panelRect;
        private TextMeshProUGUI titleText;
        private TextMeshProUGUI reasonText;
        private TextMeshProUGUI personalText;
        private TextMeshProUGUI footerText;
        private Button lobbyButton;
        private Button leaveButton;

        private RectTransform tableRect;
        private readonly List<ScoreRow> tableRows = new List<ScoreRow>();
        private IReadOnlyList<ScoreEntry> shownScoreboard;
        private ulong shownLocalClientId;
        private bool tableDirty = true;
        private bool shownAsHost;
        private bool buttonsLaidOut;

        private MatchManager subscribedManager;
        private bool subscribedToScoreboard;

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

            MatchManager.OnScoreboardReceived += HandleScoreboardReceived;
            subscribedToScoreboard = true;
        }

        private void OnDestroy()
        {
            if (subscribedManager != null) subscribedManager.OnMatchStateChanged -= HandleMatchStateChanged;
            if (subscribedToScoreboard) MatchManager.OnScoreboardReceived -= HandleScoreboardReceived;
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            // MatchManager is a scene NetworkBehaviour that may not be spawned when this bootstraps.
            if (subscribedManager == null && MatchManager.Instance != null)
            {
                subscribedManager = MatchManager.Instance;
                subscribedManager.OnMatchStateChanged += HandleMatchStateChanged;
            }

            bool shouldShow = subscribedManager != null
                              && subscribedManager.IsSpawned
                              && subscribedManager.CurrentState == MatchState.MatchEnd;

            if (root.activeSelf != shouldShow)
            {
                root.SetActive(shouldShow);
                if (shouldShow) tableDirty = true;
            }

            // Refresh while visible: the winner NetworkVariable can land a tick after the state change on clients.
            if (shouldShow) Refresh();
        }

        private void HandleMatchStateChanged(MatchState previous, MatchState current)
        {
            if (current == MatchState.MatchEnd && subscribedManager != null) Refresh();
        }

        private void HandleScoreboardReceived()
        {
            tableDirty = true;
        }

        private void Refresh()
        {
            MatchWinner winner = subscribedManager.Winner;
            MatchEndReason reason = subscribedManager.EndReason;

            switch (winner)
            {
                case MatchWinner.Police:
                    titleText.text = "POLICE WIN";
                    titleText.color = UIKit.PoliceColor;
                    break;
                case MatchWinner.Assassin:
                    titleText.text = "ASSASSIN WINS";
                    titleText.color = UIKit.AssassinColor;
                    break;
                default:
                    titleText.text = "MATCH OVER";
                    titleText.color = Color.white;
                    break;
            }

            reasonText.text = DescribeReason(winner, reason);

            PlayerRole localRole = GetLocalRole();
            if (winner == MatchWinner.None || localRole == PlayerRole.Unassigned)
            {
                personalText.text = "";
            }
            else
            {
                bool won = (winner == MatchWinner.Police && localRole == PlayerRole.Police)
                           || (winner == MatchWinner.Assassin && localRole == PlayerRole.Assassin);
                personalText.text = won ? "VICTORY" : "DEFEAT";
                personalText.color = won ? VictoryColor : DefeatColor;
            }

            bool isHost = NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
            if (!buttonsLaidOut || isHost != shownAsHost)
            {
                buttonsLaidOut = true;
                shownAsHost = isHost;
                lobbyButton.gameObject.SetActive(isHost);
                footerText.gameObject.SetActive(!isHost);
                // Side by side for the host, Leave alone in the middle for everyone else.
                ((RectTransform)leaveButton.transform).anchoredPosition = new Vector2(isHost ? 190f : 0f, 40f);
            }

            RefreshScoreboard();
        }

        // The scoreboard RPC can arrive just after the state change, so this is checked every frame the
        // screen is up. LastScoreboard is replaced, never edited, so a reference check is enough.
        private void RefreshScoreboard()
        {
            IReadOnlyList<ScoreEntry> scoreboard = MatchManager.LastScoreboard;
            ulong localClientId = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

            if (!tableDirty && ReferenceEquals(scoreboard, shownScoreboard) && localClientId == shownLocalClientId) return;
            tableDirty = false;
            shownScoreboard = scoreboard;
            shownLocalClientId = localClientId;

            int count = scoreboard != null ? Mathf.Min(scoreboard.Count, MaxTableRows) : 0;
            if (count == 0)
            {
                tableRect.gameObject.SetActive(false);
                panelRect.sizeDelta = new Vector2(PanelWidth, PanelBaseHeight);
                return;
            }

            while (tableRows.Count < count) tableRows.Add(CreateTableRow(tableRows.Count));

            for (int i = 0; i < tableRows.Count; i++)
            {
                ScoreRow row = tableRows[i];
                bool used = i < count;
                row.background.gameObject.SetActive(used);
                if (!used) continue;

                ScoreEntry entry = scoreboard[i];
                bool isLocal = entry.clientId == localClientId;
                Color roleColor = RoleColor(entry.role);
                FontStyles style = isLocal ? FontStyles.Bold : FontStyles.Normal;

                row.background.color = new Color(roleColor.r, roleColor.g, roleColor.b, isLocal ? 0.5f : 0.16f);

                string entryName = entry.name.ToString();
                if (string.IsNullOrEmpty(entryName)) entryName = $"Player {entry.clientId + 1}";
                row.playerName.text = isLocal ? entryName + "  (you)" : entryName;
                row.role.text = RoleLabel(entry.role);
                row.role.color = isLocal ? Color.white : roleColor;
                row.eliminations.text = entry.eliminations.ToString();
                row.deaths.text = entry.deaths.ToString();
                row.damage.text = Mathf.RoundToInt(entry.damage).ToString();

                row.playerName.fontStyle = style;
                row.role.fontStyle = style;
                row.eliminations.fontStyle = style;
                row.deaths.fontStyle = style;
                row.damage.fontStyle = style;
            }

            float tableHeight = TableHeaderHeight + count * TableRowHeight;
            tableRect.sizeDelta = new Vector2(TableWidth, tableHeight);
            tableRect.gameObject.SetActive(true);
            panelRect.sizeDelta = new Vector2(PanelWidthWithTable, PanelBaseHeight + tableHeight + TableBottomGap);
        }

        private static Color RoleColor(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.Police: return UIKit.PoliceColor;
                case PlayerRole.Assassin: return UIKit.AssassinColor;
                default: return UIKit.TextDim;
            }
        }

        private static string RoleLabel(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.Police: return "Police";
                case PlayerRole.Assassin: return "Assassin";
                default: return "-";
            }
        }

        private static string DescribeReason(MatchWinner winner, MatchEndReason reason)
        {
            if (reason == MatchEndReason.Disconnect)
            {
                return winner == MatchWinner.Police ? "The Assassin left the match." : "All Police left the match.";
            }
            if (reason == MatchEndReason.Elimination)
            {
                return winner == MatchWinner.Police ? "The Assassin was eliminated." : "All Police were eliminated.";
            }
            return "";
        }

        private static PlayerRole GetLocalRole()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.LocalClient == null || nm.LocalClient.PlayerObject == null) return PlayerRole.Unassigned;
            var state = nm.LocalClient.PlayerObject.GetComponent<PlayerNetworkState>();
            return state != null ? state.Role : PlayerRole.Unassigned;
        }

        private void OnReturnToLobbyClicked()
        {
            if (MatchManager.Instance != null) MatchManager.Instance.ReturnToLobby();
        }

        private void OnLeaveClicked()
        {
            if (SessionManager.Instance != null) SessionManager.Instance.Leave();
        }

        // ───────────────────────────── UI construction ─────────────────────────────

        private void BuildUI()
        {
            // Interactive in every case: clients have the Leave button too.
            Canvas canvas = UIKit.CreateCanvas("Canvas_MatchResults", transform, 500, true);
            root = canvas.gameObject;

            // Full-screen dim behind the panel.
            var dim = UIKit.CreatePanel("Dim", root.transform, new Color(0f, 0f, 0f, 0.65f), true);
            UIKit.Stretch(dim);

            var panel = UIKit.CreatePanel("Panel", root.transform, new Color(0.06f, 0.07f, 0.09f, 0.95f), true);
            panelRect = UIKit.PlaceCentred(panel, UIKit.Centre, Vector2.zero, new Vector2(PanelWidth, PanelBaseHeight));

            // The headline hangs from the top edge and the buttons sit on the bottom edge, so the panel can
            // grow for the scoreboard between them.
            Vector2 top = new Vector2(0.5f, 1f);
            Vector2 bottom = new Vector2(0.5f, 0f);

            titleText = UIKit.CreateText("Title", panel.transform, string.Empty, 84f, TextAlignmentOptions.Center, FontStyles.Bold);
            titleText.textWrappingMode = TextWrappingModes.NoWrap;
            titleText.overflowMode = TextOverflowModes.Overflow;
            UIKit.Place(titleText, top, new Vector2(0f, -30f), new Vector2(720f, 110f));

            reasonText = UIKit.CreateText("Reason", panel.transform, string.Empty, 32f);
            reasonText.color = new Color(0.85f, 0.85f, 0.85f);
            UIKit.Place(reasonText, top, new Vector2(0f, -145f), new Vector2(720f, 50f));

            personalText = UIKit.CreateText("Personal", panel.transform, string.Empty, 48f, TextAlignmentOptions.Center, FontStyles.Bold);
            UIKit.Place(personalText, top, new Vector2(0f, -205f), new Vector2(720f, 60f));

            BuildTable(panel.transform, top);

            footerText = UIKit.CreateText("WaitingForHost", panel.transform, "Waiting for the host to return to the lobby...", 26f,
                TextAlignmentOptions.Center, FontStyles.Italic);
            footerText.color = new Color(0.7f, 0.7f, 0.7f);
            UIKit.Place(footerText, bottom, new Vector2(0f, 112f), new Vector2(720f, 44f));

            lobbyButton = UIKit.CreateButton("Button_ReturnToLobby", panel.transform, "RETURN TO LOBBY", OnReturnToLobbyClicked, UIKit.Accent);
            UIKit.Place(lobbyButton, bottom, new Vector2(-190f, 40f), new Vector2(340f, 64f));

            leaveButton = UIKit.CreateButton("Button_Leave", panel.transform, "LEAVE", OnLeaveClicked, UIKit.Danger);
            UIKit.Place(leaveButton, bottom, new Vector2(190f, 40f), new Vector2(340f, 64f));
        }

        private void BuildTable(Transform panel, Vector2 top)
        {
            var tableGo = new GameObject("Scoreboard", typeof(RectTransform));
            tableGo.transform.SetParent(panel, false);
            tableRect = UIKit.Place(tableGo.transform, top, new Vector2(0f, -TableTop), new Vector2(TableWidth, TableHeaderHeight));

            var header = new GameObject("Header", typeof(RectTransform));
            header.transform.SetParent(tableGo.transform, false);
            UIKit.Place(header.transform, top, Vector2.zero, new Vector2(TableWidth, TableHeaderHeight));

            CreateCell(header.transform, "Player", "PLAYER", ColumnNameX, ColumnNameWidth, true, true);
            CreateCell(header.transform, "Role", "ROLE", ColumnRoleX, 140f, false, true);
            CreateCell(header.transform, "Eliminations", "ELIMINATIONS", ColumnEliminationsX, 180f, false, true);
            CreateCell(header.transform, "Deaths", "DEATHS", ColumnDeathsX, 120f, false, true);
            CreateCell(header.transform, "Damage", "DAMAGE", ColumnDamageX, 120f, false, true);

            tableGo.SetActive(false);
        }

        private ScoreRow CreateTableRow(int index)
        {
            var background = UIKit.CreatePanel($"Row_{index}", tableRect, Color.clear, false);
            UIKit.Place(background, new Vector2(0.5f, 1f),
                new Vector2(0f, -(TableHeaderHeight + index * TableRowHeight)),
                new Vector2(TableWidth, TableRowHeight - 2f));

            Transform parent = background.transform;
            return new ScoreRow
            {
                background = background,
                playerName = CreateCell(parent, "Player", string.Empty, ColumnNameX, ColumnNameWidth, true, false),
                role = CreateCell(parent, "Role", string.Empty, ColumnRoleX, 140f, false, false),
                eliminations = CreateCell(parent, "Eliminations", string.Empty, ColumnEliminationsX, 180f, false, false),
                deaths = CreateCell(parent, "Deaths", string.Empty, ColumnDeathsX, 120f, false, false),
                damage = CreateCell(parent, "Damage", string.Empty, ColumnDamageX, 120f, false, false)
            };
        }

        /// <summary>A table cell. x is the left edge for a left-aligned cell and the centre otherwise.</summary>
        private static TextMeshProUGUI CreateCell(Transform parent, string name, string text, float x, float width, bool leftAligned, bool header)
        {
            var cell = UIKit.CreateText(name, parent, text, header ? 18f : 22f,
                leftAligned ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center,
                header ? FontStyles.Bold : FontStyles.Normal);
            cell.textWrappingMode = TextWrappingModes.NoWrap;
            if (header) cell.color = UIKit.TextDim;

            // Fill the row's height, at a fixed distance from its left edge.
            RectTransform rect = cell.rectTransform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(leftAligned ? 0f : 0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(x, 0f);
            rect.sizeDelta = new Vector2(width, 0f);
            return cell;
        }
    }
}
