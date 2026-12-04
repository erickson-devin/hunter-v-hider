using System.Collections.Generic;
using System.Text;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using HunterVsHider.Managers;
using HunterVsHider.Map;
using HunterVsHider.Player;

namespace HunterVsHider.UI
{
    /// <summary>
    /// The PrepPhase panel, bottom left, for both roles. Builds its own canvas at runtime.
    ///   Police: the breach rooms as buttons. The highlighted room is the one the server holds for you,
    ///           and each button lists the teammates who picked it (MatchManager.BreachPicks).
    ///   Assassin: spawn, trap and cover status in one place, the map seed, and the New Map and
    ///             Start Combat buttons.
    /// It is uGUI, so a click on it is seen by the EventSystem and does not also fire a weapon, move the
    /// spawn marker or grab a crate (those all check for the pointer being over UI).
    /// </summary>
    public class PrepScreen : MonoBehaviour
    {
        private static PrepScreen _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || Object.FindAnyObjectByType<PrepScreen>() != null) return;
            new GameObject("_PrepScreen").AddComponent<PrepScreen>();
        }

        private const int SortingOrder = 110;
        private const float PanelWidth = 600f;
        private const float Padding = 20f;
        private const float RoomButtonHeight = 76f;
        private const float RoomButtonGap = 10f;
        private const int RoomColumns = 2;
        private const float RefreshInterval = 0.15f;
        /// <summary>Clear of the HUD's vitals panel in the same corner.</summary>
        private static readonly Vector2 PanelOffset = new Vector2(24f, 150f);

        private GameObject root;

        private GameObject policePanel;
        private RectTransform policeRect;
        private RectTransform roomGrid;
        private readonly List<Button> roomButtons = new List<Button>();
        private readonly List<string> roomNames = new List<string>();
        private readonly List<string>[] namesByRoom = new List<string>[32];

        private GameObject assassinPanel;
        private TextMeshProUGUI assassinStatus;
        private Button newMapButton;
        private Button startCombatButton;
        private bool askedToStart;

        private readonly StringBuilder builder = new StringBuilder(512);
        private float nextRefresh;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            DontDestroyOnLoad(gameObject);
            BuildUI();
            root.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            MatchManager match = MatchManager.Instance;
            PlayerNetworkState local = PlayerNetworkState.Local;
            bool inPrep = match != null && match.IsSpawned && match.CurrentState == MatchState.PrepPhase && local != null;
            PlayerRole role = inPrep ? local.Role : PlayerRole.Unassigned;

            bool showPolice = role == PlayerRole.Police;
            bool showAssassin = role == PlayerRole.Assassin;
            bool show = showPolice || showAssassin;

            if (root.activeSelf != show) root.SetActive(show);
            if (!show)
            {
                askedToStart = false;
                return;
            }

            if (policePanel.activeSelf != showPolice) policePanel.SetActive(showPolice);
            if (assassinPanel.activeSelf != showAssassin) assassinPanel.SetActive(showAssassin);

            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + RefreshInterval;

            if (showPolice) RefreshPolice(match);
            else RefreshAssassin(match, local);
        }

        // ------------------------------------------------------------------ Police

        private void RefreshPolice(MatchManager match)
        {
            List<string> names = GridManager.GetBreachRoomNames(match.SelectedMapSize);
            if (!SameNames(names)) RebuildRoomButtons(names);

            for (int i = 0; i < roomNames.Count && i < namesByRoom.Length; i++)
            {
                if (namesByRoom[i] == null) namesByRoom[i] = new List<string>();
                namesByRoom[i].Clear();
            }

            ulong localId = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0;
            foreach (KeyValuePair<ulong, int> pick in match.BreachPicks)
            {
                if (pick.Value < 0 || pick.Value >= roomNames.Count || pick.Value >= namesByRoom.Length) continue;
                namesByRoom[pick.Value].Add(pick.Key == localId ? "You" : PlayerNetworkState.GetDisplayName(pick.Key));
            }

            int mine = match.LocalBreachRoom;
            for (int i = 0; i < roomButtons.Count; i++)
            {
                bool selected = i == mine;
                roomButtons[i].targetGraphic.color = selected ? UIKit.Accent : UIKit.ButtonColor;

                builder.Clear();
                builder.Append(roomNames[i].ToUpperInvariant());
                builder.Append("\n<size=17><color=#C8D2E6>");
                List<string> here = i < namesByRoom.Length ? namesByRoom[i] : null;
                if (here == null || here.Count == 0)
                {
                    builder.Append("empty");
                }
                else
                {
                    for (int n = 0; n < here.Count; n++)
                    {
                        if (n > 0) builder.Append(", ");
                        builder.Append(here[n]);
                    }
                }
                builder.Append("</color></size>");
                UIKit.SetLabel(roomButtons[i], builder.ToString());
            }
        }

        private bool SameNames(List<string> names)
        {
            if (names == null || names.Count != roomNames.Count) return false;
            for (int i = 0; i < names.Count; i++)
            {
                if (names[i] != roomNames[i]) return false;
            }
            return true;
        }

        private void RebuildRoomButtons(List<string> names)
        {
            for (int i = 0; i < roomButtons.Count; i++)
            {
                if (roomButtons[i] != null) Destroy(roomButtons[i].gameObject);
            }
            roomButtons.Clear();
            roomNames.Clear();
            if (names != null) roomNames.AddRange(names);

            float buttonWidth = (PanelWidth - Padding * 2f - RoomButtonGap * (RoomColumns - 1)) / RoomColumns;
            for (int i = 0; i < roomNames.Count; i++)
            {
                int index = i;
                Button button = UIKit.CreateButton("Room_" + i, roomGrid, roomNames[i], () => OnRoomClicked(index));
                int column = i % RoomColumns;
                int row = i / RoomColumns;
                UIKit.Place(button, new Vector2(0f, 1f),
                    new Vector2(column * (buttonWidth + RoomButtonGap), -row * (RoomButtonHeight + RoomButtonGap)),
                    new Vector2(buttonWidth, RoomButtonHeight));

                TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                if (label != null)
                {
                    label.fontSize = 22f;
                    label.richText = true;
                    label.textWrappingMode = TextWrappingModes.NoWrap;
                }
                roomButtons.Add(button);
            }

            int rows = Mathf.CeilToInt(roomNames.Count / (float)RoomColumns);
            float gridHeight = rows * RoomButtonHeight + Mathf.Max(0, rows - 1) * RoomButtonGap;
            roomGrid.sizeDelta = new Vector2(PanelWidth - Padding * 2f, gridHeight);
            policeRect.sizeDelta = new Vector2(PanelWidth, 96f + gridHeight + Padding);
        }

        private static void OnRoomClicked(int roomIndex)
        {
            MatchManager match = MatchManager.Instance;
            if (match != null && match.IsSpawned) match.SelectBreachRoomServerRpc(roomIndex);
        }

        // ------------------------------------------------------------------ Assassin

        private void RefreshAssassin(MatchManager match, PlayerNetworkState local)
        {
            builder.Clear();

            builder.Append("<b>SPAWN</b>  ");
            AssassinPlacementController placement = AssassinPlacementController.Instance;
            if (placement == null)
            {
                builder.Append("<color=#AEB5C7>default position</color>");
            }
            else if (placement.IsCandidateValid)
            {
                Vector3 spot = placement.CandidatePosition;
                builder.Append("<color=#4DD980>valid spot</color> <color=#AEB5C7>(")
                       .Append(spot.x.ToString("F0")).Append(", ").Append(spot.z.ToString("F0")).Append(")</color>");
            }
            else
            {
                builder.Append("<color=#FF5A5A>not allowed here</color> <color=#AEB5C7>(north third of the map, clear of walls)</color>");
            }
            builder.Append("\n<size=18><color=#AEB5C7>Drag the floor marker to choose where you start.</color></size>\n");

            ulong localId = local.OwnerClientId;
            builder.Append("<b>TRAPS</b>  Tripwire [Q] ").Append(match.CountTraps(localId, TrapType.Alarm)).Append('/')
                   .Append(MatchManager.MaxAlarmsPerAssassin)
                   .Append("   Snare [E] ").Append(match.CountTraps(localId, TrapType.Snare)).Append('/')
                   .Append(MatchManager.MaxSnaresPerAssassin)
                   .Append("   Remove [X]\n");
            builder.Append("<size=18><color=#AEB5C7>Aim with the cursor. Police cannot see a trap until a snare springs.</color></size>\n");

            builder.Append("<b>COVER</b>  Drag crates with LMB, R rotates, RMB cancels");
            string coverStatus = PropDragController.StatusLine;
            if (!string.IsNullOrEmpty(coverStatus)) builder.Append("\n<size=18>").Append(coverStatus).Append("</size>");
            builder.Append('\n');

            builder.Append("<b>MAP</b>  seed #").Append(match.MapGenerationSeed);
            assassinStatus.text = builder.ToString();

            UIKit.SetLabel(startCombatButton, askedToStart ? "WAITING FOR THE OTHERS" : "START COMBAT");
            startCombatButton.interactable = !askedToStart;
        }

        private void OnNewMapClicked()
        {
            MatchManager match = MatchManager.Instance;
            if (match != null && match.IsSpawned) match.RequestGenerateNewMap();
        }

        private void OnStartCombatClicked()
        {
            MatchManager match = MatchManager.Instance;
            if (match == null || !match.IsSpawned) return;
            askedToStart = true;
            match.RequestStartCombatPhase();
        }

        // ------------------------------------------------------------------ layout

        private void BuildUI()
        {
            Canvas canvas = UIKit.CreateCanvas("Canvas_Prep", transform, SortingOrder, true);
            root = canvas.gameObject;

            // Police
            Image police = UIKit.CreatePanel("PolicePanel", root.transform, UIKit.PanelColor, true);
            policeRect = UIKit.Place(police, Vector2.zero, PanelOffset, new Vector2(PanelWidth, 200f));
            policePanel = police.gameObject;

            TextMeshProUGUI title = UIKit.CreateText("Title", policePanel.transform, "BREACH POINT", 26f,
                TextAlignmentOptions.TopLeft, FontStyles.Bold);
            title.color = UIKit.PoliceColor;
            UIKit.Place(title, new Vector2(0f, 1f), new Vector2(Padding, -Padding + 4f), new Vector2(PanelWidth - Padding * 2f, 34f));

            TextMeshProUGUI hint = UIKit.CreateText("Hint", policePanel.transform,
                "Pick the room you enter from. Your team sees your choice.", 18f, TextAlignmentOptions.TopLeft);
            hint.color = UIKit.TextDim;
            UIKit.Place(hint, new Vector2(0f, 1f), new Vector2(Padding, -52f), new Vector2(PanelWidth - Padding * 2f, 28f));

            var grid = new GameObject("Rooms", typeof(RectTransform));
            grid.transform.SetParent(policePanel.transform, false);
            roomGrid = (RectTransform)grid.transform;
            UIKit.Place(roomGrid, new Vector2(0f, 1f), new Vector2(Padding, -92f), new Vector2(PanelWidth - Padding * 2f, 0f));

            // Assassin
            const float assassinHeight = 372f;
            Image assassin = UIKit.CreatePanel("AssassinPanel", root.transform, UIKit.PanelColor, true);
            UIKit.Place(assassin, Vector2.zero, PanelOffset, new Vector2(PanelWidth, assassinHeight));
            assassinPanel = assassin.gameObject;

            TextMeshProUGUI assassinTitle = UIKit.CreateText("Title", assassinPanel.transform, "SET YOUR AMBUSH", 26f,
                TextAlignmentOptions.TopLeft, FontStyles.Bold);
            assassinTitle.color = UIKit.AssassinColor;
            UIKit.Place(assassinTitle, new Vector2(0f, 1f), new Vector2(Padding, -Padding + 4f), new Vector2(PanelWidth - Padding * 2f, 34f));

            assassinStatus = UIKit.CreateText("Status", assassinPanel.transform, string.Empty, 20f, TextAlignmentOptions.TopLeft);
            assassinStatus.richText = true;
            assassinStatus.lineSpacing = 8f;
            assassinStatus.overflowMode = TextOverflowModes.Overflow;
            UIKit.Place(assassinStatus, new Vector2(0f, 1f), new Vector2(Padding, -58f),
                new Vector2(PanelWidth - Padding * 2f, assassinHeight - 58f - 84f));

            float buttonWidth = (PanelWidth - Padding * 2f - RoomButtonGap) * 0.5f;
            newMapButton = UIKit.CreateButton("NewMap", assassinPanel.transform, "NEW MAP", OnNewMapClicked);
            UIKit.Place(newMapButton, Vector2.zero, new Vector2(Padding, Padding), new Vector2(buttonWidth, 52f));
            startCombatButton = UIKit.CreateButton("StartCombat", assassinPanel.transform, "START COMBAT", OnStartCombatClicked, UIKit.Danger);
            UIKit.Place(startCombatButton, Vector2.zero, new Vector2(Padding + buttonWidth + RoomButtonGap, Padding), new Vector2(buttonWidth, 52f));
            TextMeshProUGUI startLabel = startCombatButton.GetComponentInChildren<TextMeshProUGUI>(true);
            if (startLabel != null) startLabel.enableAutoSizing = true;
            if (startLabel != null) { startLabel.fontSizeMin = 14f; startLabel.fontSizeMax = 24f; }

            policePanel.SetActive(false);
            assassinPanel.SetActive(false);
        }
    }
}
