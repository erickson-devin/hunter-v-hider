using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using HunterVsHider.Managers;
using HunterVsHider.Player;
using HunterVsHider.Weapons;

namespace HunterVsHider.UI
{
    /// <summary>
    /// The local player's in-round HUD: a role banner in PrepPhase, and in CombatPhase health (bottom-left),
    /// the held weapon with ammo and reload state (bottom-right) and a red flash when hit.
    /// Builds its own non-interactive overlay canvas at runtime and polls the local player each frame,
    /// because the player object comes and goes with the session. Nothing here is networked.
    /// </summary>
    public class GameHUD : MonoBehaviour
    {
        private static GameHUD _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || Object.FindAnyObjectByType<GameHUD>() != null) return;
            new GameObject("_GameHUD").AddComponent<GameHUD>();
        }

        private const int SortingOrder = 150;
        private const int SlotCount = 3;
        private const float FlashDuration = 0.4f;
        private const float FlashPeakAlpha = 0.38f;
        private const float ShakeDuration = 0.3f;
        private const float ShakeAmplitude = 5f;
        private const float LowAmmoFraction = 0.25f;
        private const float NameRefreshInterval = 0.5f;

        private static readonly Vector2 TopLeft = new Vector2(0f, 1f);
        private static readonly Vector2 TopRight = new Vector2(1f, 1f);
        private static readonly Vector2 BottomLeft = new Vector2(0f, 0f);
        private static readonly Vector2 BottomRight = new Vector2(1f, 0f);
        private static readonly Vector2 HealthTextPosition = new Vector2(-16f, 10f);

        private enum AmmoMode { Unknown, None, Ready, Magazine, Count, Reloading }

        // Built once.
        private GameObject root;
        private Image damageFlash;
        private GameObject prepBanner;
        private TextMeshProUGUI prepRoleText;
        private TextMeshProUGUI prepHintText;
        private GameObject vitalsPanel;
        private TextMeshProUGUI roleText;
        private TextMeshProUGUI nameText;
        private Image healthFill;
        private TextMeshProUGUI healthText;
        private GameObject weaponPanel;
        private GameObject weaponBlock;
        private TextMeshProUGUI weaponLabel;
        private TextMeshProUGUI ammoText;
        private TextMeshProUGUI ammoHint;
        private GameObject reloadBar;
        private Image reloadFill;
        private Image slotHighlight;
        private readonly TextMeshProUGUI[] slotLabels = new TextMeshProUGUI[SlotCount];
        private GameObject eliminatedText;

        // The local player's components, looked up once per player object.
        private NetworkObject cachedPlayerObject;
        private PlayerNetworkState localState;
        private HealthComponent localHealth;
        private PlayerWeaponManager localWeapons;

        // What the labels currently show, so text is only rebuilt when something changed.
        private PlayerRole shownBannerRole;
        private PlayerRole shownRole;
        private int shownHp;
        private int shownMaxHp;
        private float nextNameRefreshTime;
        private Weapon shownWeapon;
        private WeaponData shownWeaponData;
        private int shownSlot;
        private AmmoMode shownMode;
        private int shownAmmo;
        private int shownMaxAmmo;
        private int shownSlotsActive;
        private readonly Weapon[] shownSlotWeapons = new Weapon[SlotCount];
        private readonly WeaponData[] shownSlotData = new WeaponData[SlotCount];

        private float lastHealth = -1f;
        private float flashTimer;
        private float shakeTimer;
        private Weapon reloadingWeapon;
        private float reloadStartTime;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            BuildUI();
            InvalidateShownValues();
            root.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            var mm = MatchManager.Instance;
            MatchState state = (mm != null && mm.IsSpawned) ? mm.CurrentState : MatchState.WaitingForPlayers;
            bool prep = state == MatchState.PrepPhase;
            bool combat = state == MatchState.CombatPhase;

            ResolveLocalPlayer();
            TrackDamage(combat);

            // A parked late joiner keeps the Unassigned role, so the role test covers IsLocalPlayerParked.
            bool show = (prep || combat) && localState != null && localState.IsSpawned &&
                        localState.Role != PlayerRole.Unassigned;

            if (root.activeSelf != show) root.SetActive(show);
            if (!show)
            {
                flashTimer = 0f;
                shakeTimer = 0f;
                return;
            }

            if (prepBanner.activeSelf != prep) prepBanner.SetActive(prep);
            if (vitalsPanel.activeSelf != combat) vitalsPanel.SetActive(combat);
            if (weaponPanel.activeSelf != combat) weaponPanel.SetActive(combat);

            if (prep) RefreshPrepBanner();
            if (combat)
            {
                RefreshVitals();
                bool alive = localHealth == null || localHealth.IsAlive.Value;
                if (weaponBlock.activeSelf != alive) weaponBlock.SetActive(alive);
                if (eliminatedText.activeSelf == alive) eliminatedText.SetActive(!alive);
                if (alive) RefreshWeapon();
            }

            UpdateDamageFeedback();
        }

        private void ResolveLocalPlayer()
        {
            var nm = NetworkManager.Singleton;
            NetworkObject playerObject = (nm != null && nm.LocalClient != null) ? nm.LocalClient.PlayerObject : null;

            // A dead player watching a teammate gets that teammate's vitals and weapon.
            viewingOther = false;
            var spectator = SpectatorController.Instance;
            if (playerObject != null && spectator != null && spectator.IsSpectating &&
                spectator.CurrentTarget != null && spectator.CurrentTarget.NetworkObject != null)
            {
                playerObject = spectator.CurrentTarget.NetworkObject;
                viewingOther = true;
            }

            if (playerObject == null)
            {
                if (!ReferenceEquals(cachedPlayerObject, null))
                {
                    cachedPlayerObject = null;
                    localState = null;
                    localHealth = null;
                    localWeapons = null;
                    lastHealth = -1f;
                    InvalidateShownValues();
                }
                return;
            }

            if (ReferenceEquals(playerObject, cachedPlayerObject)) return;

            cachedPlayerObject = playerObject;
            localState = playerObject.GetComponent<PlayerNetworkState>();
            localHealth = playerObject.GetComponent<HealthComponent>();
            localWeapons = playerObject.GetComponent<PlayerWeaponManager>();
            lastHealth = localHealth != null ? localHealth.CurrentHealth.Value : -1f;
            InvalidateShownValues();
        }

        private void InvalidateShownValues()
        {
            shownBannerRole = PlayerRole.Unassigned;
            shownRole = PlayerRole.Unassigned;
            shownHp = -1;
            shownMaxHp = -1;
            nextNameRefreshTime = 0f;
            shownWeapon = null;
            shownWeaponData = null;
            shownSlot = -2;
            shownMode = AmmoMode.Unknown;
            shownAmmo = -1;
            shownMaxAmmo = -1;
            shownSlotsActive = -2;
            for (int i = 0; i < SlotCount; i++)
            {
                shownSlotWeapons[i] = null;
                shownSlotData[i] = null;
                if (slotLabels[i] != null) slotLabels[i].text = string.Empty;
            }
            reloadingWeapon = null;
        }

        /// <summary>Runs even while the HUD is hidden, so a heal or revive in between is not read as a hit later.</summary>
        private void TrackDamage(bool combat)
        {
            if (localHealth == null) return;

            float hp = localHealth.CurrentHealth.Value;
            if (combat && lastHealth >= 0f && hp < lastHealth - 0.01f)
            {
                flashTimer = FlashDuration;
                shakeTimer = ShakeDuration;
            }
            lastHealth = hp;
        }

        private void RefreshPrepBanner()
        {
            PlayerRole role = localState.Role;
            if (role == shownBannerRole) return;
            shownBannerRole = role;

            if (role == PlayerRole.Assassin)
            {
                prepRoleText.text = "YOU ARE THE ASSASSIN";
                prepRoleText.color = UIKit.AssassinColor;
                prepHintText.text = "Set traps, move cover, pick your spawn";
            }
            else
            {
                prepRoleText.text = "YOU ARE POLICE";
                prepRoleText.color = UIKit.PoliceColor;
                prepHintText.text = "Pick a breach room";
            }
        }

        private void RefreshVitals()
        {
            PlayerRole role = localState.Role;
            if (role != shownRole)
            {
                shownRole = role;
                bool assassin = role == PlayerRole.Assassin;
                roleText.text = assassin ? "ASSASSIN" : "POLICE OFFICER";
                roleText.color = assassin ? UIKit.AssassinColor : UIKit.PoliceColor;
            }

            // DisplayName builds a string each call, and the name only changes when the server accepts a new one.
            if (Time.unscaledTime >= nextNameRefreshTime)
            {
                nextNameRefreshTime = Time.unscaledTime + NameRefreshInterval;
                string displayName = localState.DisplayName;
                if (nameText.text != displayName) nameText.text = displayName;
            }

            float hp = localHealth != null ? Mathf.Max(0f, localHealth.CurrentHealth.Value) : 0f;
            float maxHp = localHealth != null ? localHealth.MaxHealth.Value : 0f;
            int hpShown = Mathf.CeilToInt(hp);
            int maxShown = Mathf.CeilToInt(maxHp);
            if (hpShown == shownHp && maxShown == shownMaxHp) return;
            shownHp = hpShown;
            shownMaxHp = maxShown;

            float fraction = Mathf.Clamp01(hp / Mathf.Max(1f, maxHp));
            SetFill(healthFill, fraction);
            healthFill.color = fraction > 0.5f ? UIKit.Good : (fraction > 0.25f ? UIKit.Warning : UIKit.Danger);
            healthText.text = $"HP {hpShown} / {maxShown}";
        }

        /// <summary>True while the HUD shows a spectated teammate instead of the local player.</summary>
        private bool viewingOther;

        private void RefreshWeapon()
        {
            Weapon weapon = localWeapons != null ? localWeapons.ActiveWeapon : null;
            WeaponData data = weapon != null ? weapon.weaponData : null;
            int slot = -1;
            if (weapon != null)
            {
                slot = localWeapons.GetSlotIndex(weapon);
                if (slot < 0) slot = localWeapons.ActiveSlotIndex;
            }

            RefreshSlots(slot);

            // Ammunition and reloads are local to the owner, so for a teammate only the weapon is shown.
            bool reloading = data != null && !viewingOther && weapon.IsReloading;
            if (!reloading)
            {
                reloadingWeapon = null;
            }
            else if (reloadingWeapon != weapon)
            {
                // Weapon exposes no reload timing, so the bar runs from the frame the reload was first seen.
                reloadingWeapon = weapon;
                reloadStartTime = Time.time;
            }

            AmmoMode mode;
            int ammo = 0;
            int maxAmmo = 0;
            if (data == null)
            {
                mode = AmmoMode.None;
            }
            else if (reloading)
            {
                mode = AmmoMode.Reloading;
            }
            else if (viewingOther)
            {
                mode = AmmoMode.None;
            }
            else if (data.weaponType == WeaponType.Melee || data.isInfiniteAmmo || data.maxAmmo <= 0)
            {
                mode = AmmoMode.Ready;
            }
            else
            {
                ammo = Mathf.Max(0, weapon.CurrentAmmo);
                maxAmmo = data.maxAmmo;
                mode = weapon.CanReload ? AmmoMode.Magazine : AmmoMode.Count;
            }

            if (reloadBar.activeSelf != reloading) reloadBar.SetActive(reloading);
            if (reloading)
            {
                float duration = Mathf.Max(0.01f, data.reloadTime);
                SetFill(reloadFill, Mathf.Clamp01((Time.time - reloadStartTime) / duration));
            }

            if (weapon == shownWeapon && data == shownWeaponData && slot == shownSlot &&
                mode == shownMode && ammo == shownAmmo && maxAmmo == shownMaxAmmo)
            {
                return;
            }
            shownWeapon = weapon;
            shownWeaponData = data;
            shownSlot = slot;
            shownMode = mode;
            shownAmmo = ammo;
            shownMaxAmmo = maxAmmo;

            weaponLabel.text = data != null ? $"{slot + 1}  {WeaponName(weapon, data)}" : "NO WEAPON";

            bool empty = ammo <= 0;
            bool low = !empty && ammo <= maxAmmo * LowAmmoFraction;
            Color ammoColor = empty ? UIKit.Danger : (low ? UIKit.Warning : UIKit.TextColor);

            switch (mode)
            {
                case AmmoMode.Reloading:
                    ammoText.text = "RELOADING";
                    ammoText.fontSize = 40f;
                    ammoText.color = UIKit.Warning;
                    ammoHint.text = string.Empty;
                    break;

                case AmmoMode.Ready:
                    ammoText.text = "READY";
                    ammoText.fontSize = 40f;
                    ammoText.color = UIKit.TextColor;
                    ammoHint.text = string.Empty;
                    break;

                case AmmoMode.Magazine:
                    ammoText.text = $"{ammo} / {maxAmmo}";
                    ammoText.fontSize = 50f;
                    ammoText.color = ammoColor;
                    ammoHint.text = empty ? "R to reload" : string.Empty;
                    ammoHint.color = UIKit.Danger;
                    break;

                case AmmoMode.Count:
                    ammoText.text = data.weaponType == WeaponType.Throwable ? $"KNIVES {ammo}" : ammo.ToString();
                    ammoText.fontSize = 44f;
                    ammoText.color = ammoColor;
                    ammoHint.text = empty ? "None left" : string.Empty;
                    ammoHint.color = UIKit.Danger;
                    break;

                default:
                    ammoText.text = viewingOther ? string.Empty : "--";
                    ammoText.fontSize = 40f;
                    ammoText.color = UIKit.TextDim;
                    ammoHint.text = string.Empty;
                    break;
            }
        }

        private void RefreshSlots(int activeSlot)
        {
            Weapon[] slots = localWeapons != null ? localWeapons.weaponSlots : null;

            bool changed = activeSlot != shownSlotsActive;
            for (int i = 0; i < SlotCount && !changed; i++)
            {
                Weapon weapon = (slots != null && i < slots.Length) ? slots[i] : null;
                WeaponData data = weapon != null ? weapon.weaponData : null;
                changed = weapon != shownSlotWeapons[i] || data != shownSlotData[i];
            }
            if (!changed) return;

            shownSlotsActive = activeSlot;
            bool highlightShown = false;
            for (int i = 0; i < SlotCount; i++)
            {
                Weapon weapon = (slots != null && i < slots.Length) ? slots[i] : null;
                WeaponData data = weapon != null ? weapon.weaponData : null;
                shownSlotWeapons[i] = weapon;
                shownSlotData[i] = data;

                TextMeshProUGUI label = slotLabels[i];
                if (weapon == null)
                {
                    label.text = string.Empty;
                    continue;
                }

                bool active = i == activeSlot;
                label.text = $"{i + 1} {WeaponName(weapon, data)}";
                label.color = active ? UIKit.TextColor : UIKit.TextDim;
                label.fontStyle = active ? FontStyles.Bold : FontStyles.Normal;
                if (active)
                {
                    slotHighlight.rectTransform.anchoredPosition = label.rectTransform.anchoredPosition;
                    highlightShown = true;
                }
            }
            if (slotHighlight.gameObject.activeSelf != highlightShown) slotHighlight.gameObject.SetActive(highlightShown);
        }

        private static string WeaponName(Weapon weapon, WeaponData data)
        {
            string weaponName = (data != null && !string.IsNullOrEmpty(data.weaponName)) ? data.weaponName : weapon.name;
            return weaponName.ToUpperInvariant();
        }

        private void UpdateDamageFeedback()
        {
            if (flashTimer > 0f)
            {
                flashTimer = Mathf.Max(0f, flashTimer - Time.deltaTime);
                SetFlashAlpha(FlashPeakAlpha * (flashTimer / FlashDuration));
            }
            else if (damageFlash.color.a > 0f)
            {
                SetFlashAlpha(0f);
            }

            if (shakeTimer > 0f)
            {
                shakeTimer = Mathf.Max(0f, shakeTimer - Time.deltaTime);
                float strength = shakeTimer / ShakeDuration;
                float phase = Time.unscaledTime;
                var offset = new Vector2(Mathf.Sin(phase * 95f), Mathf.Cos(phase * 71f)) * (ShakeAmplitude * strength);
                healthText.rectTransform.anchoredPosition = HealthTextPosition + offset;
                healthText.color = Color.Lerp(UIKit.TextColor, UIKit.Danger, strength);
            }
            else if (healthText.rectTransform.anchoredPosition != HealthTextPosition)
            {
                healthText.rectTransform.anchoredPosition = HealthTextPosition;
                healthText.color = UIKit.TextColor;
            }
        }

        private void SetFlashAlpha(float alpha)
        {
            Color c = UIKit.Danger;
            c.a = alpha;
            damageFlash.color = c;
        }

        private static void SetFill(Image fill, float fraction)
        {
            RectTransform rect = fill.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = new Vector2(Mathf.Clamp01(fraction), 1f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private void BuildUI()
        {
            Canvas canvas = UIKit.CreateCanvas("Canvas_GameHUD", transform, SortingOrder, false);
            root = canvas.gameObject;

            damageFlash = UIKit.CreatePanel("DamageFlash", root.transform, UIKit.Danger, false);
            UIKit.Stretch(damageFlash);
            SetFlashAlpha(0f);

            BuildPrepBanner();
            BuildVitals();
            BuildWeaponPanel();
        }

        private void BuildPrepBanner()
        {
            // Top-left: the Assassin's prep hint panels own the bottom-left during prep.
            Image banner = UIKit.CreatePanel("PrepBanner", root.transform, UIKit.PanelColor, false);
            UIKit.Place(banner, TopLeft, new Vector2(24f, -24f), new Vector2(520f, 84f));
            prepBanner = banner.gameObject;

            prepRoleText = UIKit.CreateText("Role", banner.transform, string.Empty, 26f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            prepRoleText.textWrappingMode = TextWrappingModes.NoWrap;
            UIKit.Place(prepRoleText, TopLeft, new Vector2(18f, -8f), new Vector2(484f, 36f));

            prepHintText = UIKit.CreateText("Hint", banner.transform, string.Empty, 20f, TextAlignmentOptions.MidlineLeft);
            prepHintText.color = UIKit.TextDim;
            prepHintText.textWrappingMode = TextWrappingModes.NoWrap;
            UIKit.Place(prepHintText, TopLeft, new Vector2(18f, -44f), new Vector2(484f, 30f));
        }

        private void BuildVitals()
        {
            // Stays under y = 200, where the chat starts.
            Image panel = UIKit.CreatePanel("Vitals", root.transform, UIKit.PanelColor, false);
            UIKit.Place(panel, BottomLeft, new Vector2(24f, 24f), new Vector2(400f, 124f));
            vitalsPanel = panel.gameObject;

            roleText = UIKit.CreateText("Role", panel.transform, string.Empty, 22f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            roleText.textWrappingMode = TextWrappingModes.NoWrap;
            UIKit.Place(roleText, TopLeft, new Vector2(16f, -10f), new Vector2(368f, 30f));

            nameText = UIKit.CreateText("Name", panel.transform, string.Empty, 20f, TextAlignmentOptions.MidlineLeft);
            nameText.color = UIKit.TextDim;
            nameText.richText = false; // player-chosen text
            nameText.textWrappingMode = TextWrappingModes.NoWrap;
            UIKit.Place(nameText, TopLeft, new Vector2(16f, -40f), new Vector2(368f, 28f));

            Image barBackground = UIKit.CreatePanel("HealthBar", panel.transform, UIKit.PanelLight, false);
            UIKit.Place(barBackground, BottomLeft, new Vector2(16f, 18f), new Vector2(220f, 16f));
            healthFill = UIKit.CreatePanel("Fill", barBackground.transform, UIKit.Good, false);
            SetFill(healthFill, 1f);

            healthText = UIKit.CreateText("HealthText", panel.transform, string.Empty, 22f, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            healthText.textWrappingMode = TextWrappingModes.NoWrap;
            healthText.overflowMode = TextOverflowModes.Overflow;
            UIKit.Place(healthText, BottomRight, HealthTextPosition, new Vector2(140f, 32f));
        }

        private void BuildWeaponPanel()
        {
            Image panel = UIKit.CreatePanel("Weapon", root.transform, UIKit.PanelColor, false);
            UIKit.Place(panel, BottomRight, new Vector2(-24f, 24f), new Vector2(460f, 190f));
            weaponPanel = panel.gameObject;

            weaponBlock = new GameObject("WeaponBlock", typeof(RectTransform));
            weaponBlock.transform.SetParent(panel.transform, false);
            UIKit.Stretch(weaponBlock.transform);

            weaponLabel = UIKit.CreateText("WeaponName", weaponBlock.transform, string.Empty, 22f, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            weaponLabel.color = UIKit.TextDim;
            weaponLabel.textWrappingMode = TextWrappingModes.NoWrap;
            UIKit.Place(weaponLabel, TopRight, new Vector2(-16f, -10f), new Vector2(428f, 30f));

            ammoText = UIKit.CreateText("Ammo", weaponBlock.transform, string.Empty, 50f, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            ammoText.textWrappingMode = TextWrappingModes.NoWrap;
            ammoText.overflowMode = TextOverflowModes.Overflow;
            UIKit.Place(ammoText, TopRight, new Vector2(-16f, -40f), new Vector2(428f, 60f));

            ammoHint = UIKit.CreateText("AmmoHint", weaponBlock.transform, string.Empty, 18f, TextAlignmentOptions.MidlineRight);
            ammoHint.textWrappingMode = TextWrappingModes.NoWrap;
            UIKit.Place(ammoHint, TopRight, new Vector2(-16f, -102f), new Vector2(428f, 24f));

            Image reloadBackground = UIKit.CreatePanel("ReloadBar", weaponBlock.transform, UIKit.PanelLight, false);
            UIKit.Place(reloadBackground, TopRight, new Vector2(-16f, -110f), new Vector2(428f, 10f));
            reloadBar = reloadBackground.gameObject;
            reloadFill = UIKit.CreatePanel("Fill", reloadBackground.transform, UIKit.Warning, false);
            SetFill(reloadFill, 0f);
            reloadBar.SetActive(false);

            var slotSize = new Vector2(139f, 26f);
            slotHighlight = UIKit.CreatePanel("SlotHighlight", weaponBlock.transform,
                new Color(UIKit.Accent.r, UIKit.Accent.g, UIKit.Accent.b, 0.4f), false);
            UIKit.Place(slotHighlight, BottomLeft, new Vector2(16f, 12f), slotSize);
            slotHighlight.gameObject.SetActive(false);

            for (int i = 0; i < SlotCount; i++)
            {
                TextMeshProUGUI label = UIKit.CreateText($"Slot{i + 1}", weaponBlock.transform, string.Empty, 14f);
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.enableAutoSizing = true;
                label.fontSizeMin = 9f;
                label.fontSizeMax = 14f;
                UIKit.Place(label, BottomLeft, new Vector2(16f + i * 143f, 12f), slotSize);
                slotLabels[i] = label;
            }

            TextMeshProUGUI eliminated = UIKit.CreateText("Eliminated", panel.transform, "ELIMINATED", 40f, TextAlignmentOptions.Center, FontStyles.Bold);
            eliminated.color = UIKit.Danger;
            UIKit.Stretch(eliminated);
            eliminatedText = eliminated.gameObject;
            eliminatedText.SetActive(false);
        }
    }
}
