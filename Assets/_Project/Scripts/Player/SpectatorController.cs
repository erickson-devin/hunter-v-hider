using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using HunterVsHider.Managers;

namespace HunterVsHider.Player
{
    /// <summary>
    /// Local-only spectating for an eliminated player during CombatPhase. Follows a living teammate with the
    /// camera and hands that teammate to PlayerVisibilityManager as the local viewpoint. No networking.
    /// Builds its own Screen Space - Overlay canvas at runtime, so no scene setup is needed.
    /// </summary>
    public class SpectatorController : MonoBehaviour
    {
        public static SpectatorController Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null || Object.FindAnyObjectByType<SpectatorController>() != null) return;
            new GameObject("_SpectatorController").AddComponent<SpectatorController>();
        }

        private const float CandidateRefreshInterval = 0.25f;
        private static readonly Color EliminatedColor = new Color(1f, 0.35f, 0.35f);
        private static readonly Color HintColor = new Color(0.65f, 0.65f, 0.65f);
        private static readonly System.Comparison<PlayerNetworkState> ByOwnerClientId =
            (a, b) => a.OwnerClientId.CompareTo(b.OwnerClientId);

        public bool IsSpectating { get; private set; }
        public PlayerNetworkState CurrentTarget => currentTarget != null ? currentTarget : null;

        private readonly List<PlayerNetworkState> candidates = new List<PlayerNetworkState>();
        private PlayerNetworkState currentTarget;
        private HealthComponent currentTargetHealth;
        private ulong lastTargetClientId;
        private bool hadTarget;
        private float nextCandidateRefreshTime;

        private GameObject root;
        private TextMeshProUGUI statusText;
        private TextMeshProUGUI hintText;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            BuildUI();
            root.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            if (IsSpectating) StopSpectating(GetLocalPlayer());
            Instance = null;
        }

        private void Update()
        {
            PlayerNetworkState local = GetLocalPlayer();
            bool active = ShouldSpectate(local);

            if (!active)
            {
                if (IsSpectating) StopSpectating(local);
                return;
            }

            if (!IsSpectating)
            {
                IsSpectating = true;
                hadTarget = false;
                currentTarget = null;
                currentTargetHealth = null;
                root.SetActive(true);
                RefreshCandidates(local);
                SetCurrentTarget(candidates.Count > 0 ? candidates[0] : null, local, true);
            }
            else if (!IsCurrentTargetValid(local))
            {
                RefreshCandidates(local);
                SetCurrentTarget(PickNextAfterLastTarget(), local, false);
            }
            else if (Time.unscaledTime >= nextCandidateRefreshTime)
            {
                RefreshCandidates(local);
            }

            int step = 0;
            if (HunterVsHider.UI.GameInput.Blocked || HunterVsHider.UI.UIKit.IsPointerOverUI()) { }
            else if (Input.GetMouseButtonDown(0)) step = 1;
            else if (Input.GetMouseButtonDown(1)) step = -1;

            if (step != 0)
            {
                RefreshCandidates(local);
                if (candidates.Count > 0)
                {
                    int index = currentTarget != null ? candidates.IndexOf(currentTarget) : -1;
                    int next;
                    if (index < 0) next = step > 0 ? 0 : candidates.Count - 1;
                    else next = (index + step + candidates.Count) % candidates.Count;
                    SetCurrentTarget(candidates[next], local, false);
                }
            }

            bool showHint = candidates.Count >= 2;
            if (hintText.gameObject.activeSelf != showHint) hintText.gameObject.SetActive(showHint);

            // Other systems re-point the camera at the local player on role and state callbacks.
            EnsureCameraOn(currentTarget != null ? currentTarget.transform : local.transform);
        }

        private static PlayerNetworkState GetLocalPlayer()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening || nm.LocalClient == null) return null;
            var playerObject = nm.LocalClient.PlayerObject;
            if (playerObject == null || !playerObject.IsSpawned) return null;
            return playerObject.GetComponent<PlayerNetworkState>();
        }

        private static bool ShouldSpectate(PlayerNetworkState local)
        {
            if (local == null) return false;
            var mm = MatchManager.Instance;
            if (mm == null || !mm.IsSpawned || mm.CurrentState != MatchState.CombatPhase) return false;
            var health = local.GetComponent<HealthComponent>();
            return health != null && !health.IsAlive.Value;
        }

        private bool IsCurrentTargetValid(PlayerNetworkState local)
        {
            if (currentTarget == null) return !hadTarget && candidates.Count == 0 && Time.unscaledTime < nextCandidateRefreshTime;
            if (currentTargetHealth == null) return false;
            return currentTarget.IsSpawned
                && currentTarget.Role == local.Role
                && currentTargetHealth.IsAlive.Value;
        }

        private void RefreshCandidates(PlayerNetworkState local)
        {
            nextCandidateRefreshTime = Time.unscaledTime + CandidateRefreshInterval;
            candidates.Clear();

            PlayerNetworkState[] allPlayers = Object.FindObjectsByType<PlayerNetworkState>(FindObjectsInactive.Include);
            for (int i = 0; i < allPlayers.Length; i++)
            {
                PlayerNetworkState other = allPlayers[i];
                if (other == null || other == local || !other.IsSpawned) continue;
                if (other.Role != local.Role) continue;
                var health = other.GetComponent<HealthComponent>();
                if (health == null || !health.IsAlive.Value) continue;
                candidates.Add(other);
            }

            candidates.Sort(ByOwnerClientId);
        }

        private PlayerNetworkState PickNextAfterLastTarget()
        {
            if (candidates.Count == 0) return null;
            if (hadTarget)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (candidates[i].OwnerClientId > lastTargetClientId) return candidates[i];
                }
            }
            return candidates[0];
        }

        private void SetCurrentTarget(PlayerNetworkState newTarget, PlayerNetworkState local, bool force)
        {
            bool unchanged = ReferenceEquals(newTarget, currentTarget) && (newTarget != null || !hadTarget);
            if (unchanged && !force) return;

            currentTarget = newTarget;
            currentTargetHealth = newTarget != null ? newTarget.GetComponent<HealthComponent>() : null;
            hadTarget = newTarget != null;
            if (newTarget != null) lastTargetClientId = newTarget.OwnerClientId;

            PlayerVisibilityManager.SetLocalViewpoint(newTarget);
            EnsureCameraOn(newTarget != null ? newTarget.transform : local.transform);

            statusText.text = newTarget != null
                ? $"SPECTATING {newTarget.DisplayName.ToUpperInvariant()}"
                : "NO TEAMMATES LEFT TO SPECTATE";
        }

        private void StopSpectating(PlayerNetworkState local)
        {
            IsSpectating = false;
            currentTarget = null;
            currentTargetHealth = null;
            hadTarget = false;
            candidates.Clear();
            if (root != null) root.SetActive(false);

            PlayerVisibilityManager.SetLocalViewpoint(null);
            if (local != null) EnsureCameraOn(local.transform);
        }

        private static void EnsureCameraOn(Transform desired)
        {
            if (desired == null) return;
            var follow = HunterVsHider.Cameras.CameraFollow.Instance;
            if (follow == null || follow.IsGodViewActive || follow.target == desired) return;
            follow.SetTarget(desired);
        }

        private void BuildUI()
        {
            // Sort order 350: below PrepTimerUI (400) and MatchResultsUI (500).
            Canvas canvas = HunterVsHider.UI.UIKit.CreateCanvas("Canvas_Spectator", transform, 350, false);
            root = canvas.gameObject;

            Image panel = HunterVsHider.UI.UIKit.CreatePanel("Panel", canvas.transform, new Color(0.06f, 0.07f, 0.09f, 0.85f), false);
            HunterVsHider.UI.UIKit.Place(panel, new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(600f, 136f));

            var eliminatedText = CreateLine("Eliminated", panel.transform, "ELIMINATED", 36f, FontStyles.Bold, 38f, 44f);
            eliminatedText.color = EliminatedColor;

            statusText = CreateLine("Status", panel.transform, "NO TEAMMATES LEFT TO SPECTATE", 24f, FontStyles.Normal, -4f, 32f);

            hintText = CreateLine("Hint", panel.transform, "LMB NEXT   |   RMB PREVIOUS", 16f, FontStyles.Normal, -42f, 24f);
            hintText.color = HintColor;
            hintText.gameObject.SetActive(false);
        }

        private static TextMeshProUGUI CreateLine(string name, Transform parent, string text, float size, FontStyles style, float y, float height)
        {
            var line = HunterVsHider.UI.UIKit.CreateText(name, parent, text, size, TextAlignmentOptions.Center, style);
            HunterVsHider.UI.UIKit.PlaceCentred(line, HunterVsHider.UI.UIKit.Centre, new Vector2(0f, y), new Vector2(580f, height));
            return line;
        }
    }
}
