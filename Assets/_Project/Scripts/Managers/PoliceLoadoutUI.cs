using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using HunterVsHider.Player;
using HunterVsHider.UI;
using HunterVsHider.Weapons;

namespace HunterVsHider.Managers
{
    /// <summary>
    /// Read-only kit panel, toggled with Tab during PrepPhase and CombatPhase by either role. It lists the
    /// local player's weapons with numbers read from the live WeaponData, and the players on their own side.
    /// There is nothing to choose and nothing is sent to the server. It does not block gameplay input.
    /// The name is historical: the scene object and its setup script still call it PoliceLoadoutUI.
    /// </summary>
    public class PoliceLoadoutUI : MonoBehaviour
    {
        public static PoliceLoadoutUI Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null || Object.FindAnyObjectByType<PoliceLoadoutUI>() != null) return;
            new GameObject("_KitPanelUI").AddComponent<PoliceLoadoutUI>();
        }

        [Tooltip("Legacy container from the old loadout screen. Kept hidden; the panel is built at runtime.")]
        public GameObject loadoutContainer;

        private const int SortingOrder = 100;
        private const int SlotCount = 3;
        private const int MaxSquadRows = 10;
        private const float RefreshInterval = 0.25f;

        private static readonly Vector2 TopLeft = new Vector2(0f, 1f);

        private bool isOpen;
        private MatchState openedInState;
        private float nextRefreshTime;

        private GameObject root;
        private TextMeshProUGUI titleText;
        private readonly GameObject[] weaponRows = new GameObject[SlotCount];
        private readonly TextMeshProUGUI[] weaponNames = new TextMeshProUGUI[SlotCount];
        private readonly TextMeshProUGUI[] weaponStats = new TextMeshProUGUI[SlotCount];
        private readonly TextMeshProUGUI[] squadNames = new TextMeshProUGUI[MaxSquadRows];
        private readonly TextMeshProUGUI[] squadStatuses = new TextMeshProUGUI[MaxSquadRows];

        private readonly List<PlayerNetworkState> squad = new List<PlayerNetworkState>();
        private readonly StringBuilder builder = new StringBuilder(256);
        private string dimColorTag;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                enabled = false;
                Destroy(this);
                return;
            }
            Instance = this;

            // The scene object carries a Canvas (and possibly children) from the old screen; none of it is used.
            var legacyCanvas = GetComponent<Canvas>();
            if (legacyCanvas != null) legacyCanvas.enabled = false;
            if (loadoutContainer != null && loadoutContainer != gameObject) loadoutContainer.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (root != null) Destroy(root);
        }

        private void Update()
        {
            var mm = MatchManager.Instance;
            MatchState state = (mm != null && mm.IsSpawned) ? mm.CurrentState : MatchState.WaitingForPlayers;
            bool inRound = state == MatchState.PrepPhase || state == MatchState.CombatPhase;

            PlayerNetworkState local = inRound ? PlayerNetworkState.Local : null;
            bool hasRole = local != null && local.IsSpawned && local.Role != PlayerRole.Unassigned;

            if (!hasRole || (isOpen && state != openedInState))
            {
                if (isOpen) SetUIActive(false);
                if (!hasRole) return;
            }

            if (Input.GetKeyDown(KeyCode.Tab) && !GameInput.Blocked)
            {
                openedInState = state;
                SetUIActive(!isOpen);
            }

            if (isOpen && Time.unscaledTime >= nextRefreshTime)
            {
                Refresh(local);
            }
        }

        public void SetUIActive(bool active)
        {
            isOpen = active;
            if (active && root == null) BuildUI();
            if (root != null && root.activeSelf != active) root.SetActive(active);
            if (active) nextRefreshTime = 0f;
        }

        /// <summary>Rebuilds the squad list now. The open panel also does this by itself a few times a second.</summary>
        public void UpdateSquadSync()
        {
            if (!isOpen || root == null) return;
            PlayerNetworkState local = PlayerNetworkState.Local;
            if (local != null) RefreshSquad(local);
        }

        private void Refresh(PlayerNetworkState local)
        {
            nextRefreshTime = Time.unscaledTime + RefreshInterval;

            bool assassin = local.Role == PlayerRole.Assassin;
            titleText.text = assassin ? "ASSASSIN KIT" : "POLICE KIT";
            titleText.color = assassin ? UIKit.AssassinColor : UIKit.PoliceColor;

            RefreshWeapons(local);
            RefreshSquad(local);
        }

        private void RefreshWeapons(PlayerNetworkState local)
        {
            var weapons = local.GetComponent<PlayerWeaponManager>();
            Weapon[] slots = weapons != null ? weapons.weaponSlots : null;
            bool police = local.Role == PlayerRole.Police;

            for (int i = 0; i < SlotCount; i++)
            {
                Weapon weapon = (slots != null && i < slots.Length) ? slots[i] : null;
                WeaponData data = weapon != null ? weapon.weaponData : null;

                bool present = data != null;
                if (weaponRows[i].activeSelf != present) weaponRows[i].SetActive(present);
                if (!present) continue;

                string weaponName = string.IsNullOrEmpty(data.weaponName) ? weapon.name : data.weaponName;
                weaponNames[i].text = $"{i + 1}  {weaponName.ToUpperInvariant()}";
                weaponStats[i].text = BuildStats(data, police);
            }
        }

        private string BuildStats(WeaponData data, bool showVision)
        {
            bool melee = data.weaponType == WeaponType.Melee;
            builder.Clear();

            AppendStat("Damage", Number(data.baseDamage));
            if (data.pellets > 1) AppendStat("Pellets", data.pellets.ToString(CultureInfo.InvariantCulture));
            if (data.fireRate > 0.0001f) AppendStat("Rate", Number(1f / data.fireRate) + " /s");
            // The server measures a slash with meleeRange and everything else with maxRange.
            AppendStat("Range", Number(melee ? data.meleeRange : data.maxRange) + " m");

            builder.Append('\n');

            if (melee)
            {
                AppendStat("Ammo", "melee");
            }
            else if (data.isInfiniteAmmo || data.maxAmmo <= 0)
            {
                AppendStat("Ammo", "unlimited");
            }
            else if (data.canReload)
            {
                AppendStat("Magazine", data.maxAmmo.ToString(CultureInfo.InvariantCulture));
                AppendStat("Reload", data.reloadTime.ToString("0.0", CultureInfo.InvariantCulture) + " s");
            }
            else
            {
                AppendStat("Carried", data.maxAmmo.ToString(CultureInfo.InvariantCulture) + ", no reload");
            }

            if (showVision)
            {
                AppendStat("Vision", Number(data.viewAngle) + "° / " + Number(data.viewDistance) + " m");
            }

            return builder.ToString();
        }

        private void AppendStat(string label, string value)
        {
            int length = builder.Length;
            if (length > 0 && builder[length - 1] != '\n') builder.Append("     ");
            builder.Append(dimColorTag).Append(label).Append("</color> ").Append(value);
        }

        private static string Number(float value)
        {
            return value.ToString("0.#", CultureInfo.InvariantCulture);
        }

        private void RefreshSquad(PlayerNetworkState local)
        {
            // FindObjectsByType, not NetworkManager.ConnectedClients: on a client that list holds only itself.
            squad.Clear();
            PlayerRole role = local.Role;
            var players = FindObjectsByType<PlayerNetworkState>(FindObjectsInactive.Exclude);
            for (int i = 0; i < players.Length; i++)
            {
                PlayerNetworkState player = players[i];
                if (player != null && player.IsSpawned && player.Role == role) squad.Add(player);
            }
            squad.Sort((a, b) => a.OwnerClientId.CompareTo(b.OwnerClientId));

            for (int i = 0; i < MaxSquadRows; i++)
            {
                bool used = i < squad.Count;
                if (squadNames[i].gameObject.activeSelf != used) squadNames[i].gameObject.SetActive(used);
                if (squadStatuses[i].gameObject.activeSelf != used) squadStatuses[i].gameObject.SetActive(used);
                if (!used) continue;

                PlayerNetworkState player = squad[i];
                bool isLocal = player == local;
                squadNames[i].text = isLocal ? player.DisplayName + " (you)" : player.DisplayName;
                squadNames[i].fontStyle = isLocal ? FontStyles.Bold : FontStyles.Normal;

                var health = player.GetComponent<HealthComponent>();
                bool alive = health == null || health.IsAlive.Value;
                squadStatuses[i].text = alive ? "ALIVE" : "DOWN";
                squadStatuses[i].color = alive ? UIKit.Good : UIKit.Danger;
            }
            squad.Clear();
        }

        private void BuildUI()
        {
            dimColorTag = "<color=#" + ColorUtility.ToHtmlStringRGB(UIKit.TextDim) + ">";

            // Its own root canvas: the scene object's Canvas stays disabled, and a canvas nested under it would not draw.
            Canvas canvas = UIKit.CreateCanvas("Canvas_KitPanel", null, SortingOrder, false);
            root = canvas.gameObject;

            Image panel = UIKit.CreatePanel("Panel", root.transform, UIKit.PanelColor, false);
            UIKit.PlaceCentred(panel, UIKit.Centre, Vector2.zero, new Vector2(1120f, 620f));
            Transform parent = panel.transform;

            titleText = UIKit.CreateText("Title", parent, string.Empty, 34f, TextAlignmentOptions.Center, FontStyles.Bold);
            UIKit.Place(titleText, new Vector2(0.5f, 1f), new Vector2(0f, -18f), new Vector2(1064f, 48f));

            TextMeshProUGUI weaponsHeader = UIKit.CreateText("WeaponsHeader", parent, "WEAPONS", 18f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            weaponsHeader.color = UIKit.TextDim;
            UIKit.Place(weaponsHeader, TopLeft, new Vector2(28f, -78f), new Vector2(700f, 24f));

            for (int i = 0; i < SlotCount; i++)
            {
                Image row = UIKit.CreatePanel($"Weapon{i + 1}", parent, UIKit.PanelLight, false);
                UIKit.Place(row, TopLeft, new Vector2(28f, -108f - i * 142f), new Vector2(700f, 132f));
                weaponRows[i] = row.gameObject;

                weaponNames[i] = UIKit.CreateText("Name", row.transform, string.Empty, 24f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                weaponNames[i].textWrappingMode = TextWrappingModes.NoWrap;
                UIKit.Place(weaponNames[i], TopLeft, new Vector2(16f, -10f), new Vector2(668f, 32f));

                weaponStats[i] = UIKit.CreateText("Stats", row.transform, string.Empty, 18f, TextAlignmentOptions.TopLeft);
                weaponStats[i].richText = true;
                weaponStats[i].overflowMode = TextOverflowModes.Overflow;
                UIKit.Place(weaponStats[i], TopLeft, new Vector2(16f, -48f), new Vector2(668f, 76f));
            }

            TextMeshProUGUI squadHeader = UIKit.CreateText("SquadHeader", parent, "SQUAD", 18f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            squadHeader.color = UIKit.TextDim;
            UIKit.Place(squadHeader, TopLeft, new Vector2(760f, -78f), new Vector2(332f, 24f));

            for (int i = 0; i < MaxSquadRows; i++)
            {
                float y = -108f - i * 34f;

                squadNames[i] = UIKit.CreateText($"SquadName{i + 1}", parent, string.Empty, 20f, TextAlignmentOptions.MidlineLeft);
                squadNames[i].richText = false; // player-chosen text
                squadNames[i].textWrappingMode = TextWrappingModes.NoWrap;
                UIKit.Place(squadNames[i], TopLeft, new Vector2(760f, y), new Vector2(232f, 30f));

                squadStatuses[i] = UIKit.CreateText($"SquadStatus{i + 1}", parent, string.Empty, 18f, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                squadStatuses[i].textWrappingMode = TextWrappingModes.NoWrap;
                UIKit.Place(squadStatuses[i], TopLeft, new Vector2(996f, y), new Vector2(96f, 30f));
            }

            TextMeshProUGUI footer = UIKit.CreateText("Footer", parent, "Tab to close", 18f);
            footer.color = UIKit.TextDim;
            UIKit.Place(footer, new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(600f, 28f));
        }
    }
}
