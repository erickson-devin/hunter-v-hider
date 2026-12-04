using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace HunterVsHider.Player
{
    /// <summary>
    /// Manages client-side visibility culling. Hides enemy meshes and UI when blocked by
    /// walls or outside the local player's field of view, preventing silhouette leaks in memory fog.
    /// </summary>
    [RequireComponent(typeof(PlayerNetworkState))]
    public class PlayerVisibilityManager : NetworkBehaviour
    {
        [Header("Occlusion Layer")]
        public LayerMask obstacleMask = 1 << 7; // Layer 7: Obstacle

        private PlayerNetworkState localState;
        private int visionMaskLayer;

        private void Awake()
        {
            localState = GetComponent<PlayerNetworkState>();
            visionMaskLayer = LayerMask.NameToLayer("VisionMask");
        }

        // Local-only spectating state: whose vision this client sees through. Never networked.
        private static PlayerNetworkState localViewpoint;
        private static HunterVsHider.Vision.DynamicFOV viewpointFov;
        private static HunterVsHider.Vision.DynamicFOV overriddenOwnFov;
        private static bool viewpointProfileApplied;
        private static PlayerRole appliedViewpointRole;
        private static int appliedViewpointWeaponId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            localViewpoint = null;
            viewpointFov = null;
            overriddenOwnFov = null;
            viewpointProfileApplied = false;
            appliedViewpointRole = PlayerRole.Unassigned;
            appliedViewpointWeaponId = 0;
        }

        /// The player whose vision this client currently sees through. Null = the local player's own.
        public static PlayerNetworkState LocalViewpoint => localViewpoint != null ? localViewpoint : null;

        /// Pass a living teammate to see through their vision; pass null to return to the local player's own vision.
        public static void SetLocalViewpoint(PlayerNetworkState viewpoint)
        {
            if (viewpoint != null && (viewpoint.IsLocalPlayer || !viewpoint.IsSpawned)) viewpoint = null;
            if (viewpoint != null && ReferenceEquals(viewpoint, localViewpoint)) return;

            // Turn the previous viewpoint's local vision off (it may already be destroyed).
            if (viewpointFov != null) viewpointFov.SetSpectatedLocally(false);
            viewpointFov = null;
            localViewpoint = null;
            viewpointProfileApplied = false;

            if (viewpoint == null)
            {
                if (overriddenOwnFov != null) overriddenOwnFov.SetLocalVisionOverridden(false);
                overriddenOwnFov = null;
                return;
            }

            localViewpoint = viewpoint;
            viewpointFov = viewpoint.GetComponentInChildren<HunterVsHider.Vision.DynamicFOV>(true);
            if (viewpointFov != null) viewpointFov.SetSpectatedLocally(true);
            SyncViewpointVisionProfile();

            if (overriddenOwnFov == null)
            {
                var nm = NetworkManager.Singleton;
                var localPlayerObject = (nm != null && nm.LocalClient != null) ? nm.LocalClient.PlayerObject : null;
                if (localPlayerObject != null)
                {
                    OverrideOwnVision(localPlayerObject.GetComponentInChildren<HunterVsHider.Vision.DynamicFOV>(true));
                }
            }
        }

        private static void OverrideOwnVision(HunterVsHider.Vision.DynamicFOV ownFov)
        {
            if (ownFov == null || overriddenOwnFov != null) return;
            ownFov.SetLocalVisionOverridden(true);
            overriddenOwnFov = ownFov;
        }

        /// <summary>
        /// A clone's DynamicFOV never receives the owner's weapon/role profile, so derive it from what is
        /// networked (role + selectedWeaponID) and the clone's locally built weapon slots.
        /// </summary>
        private static void SyncViewpointVisionProfile()
        {
            if (localViewpoint == null || viewpointFov == null) return;

            PlayerRole role = localViewpoint.Role;
            int weaponId = localViewpoint.SelectedWeaponID;
            if (viewpointProfileApplied && role == appliedViewpointRole && weaponId == appliedViewpointWeaponId) return;

            // Same fallbacks PlayerNetworkState uses for the owner on entering CombatPhase.
            float angle = 45f;
            float radius = 24f;
            float proximity = 2.5f;

            if (role == PlayerRole.Assassin)
            {
                angle = 360f;
                radius = 12f;
                proximity = 12f;
            }
            else
            {
                var weaponManager = localViewpoint.GetComponent<PlayerWeaponManager>();
                var slots = weaponManager != null ? weaponManager.weaponSlots : null;
                if (slots != null && weaponId >= 0 && weaponId < slots.Length &&
                    slots[weaponId] != null && slots[weaponId].weaponData != null)
                {
                    angle = slots[weaponId].weaponData.viewAngle;
                    radius = slots[weaponId].weaponData.viewDistance;
                }
            }

            if (viewpointProfileApplied && role == appliedViewpointRole)
            {
                // Weapon swap while spectating: same smooth transition the owner sees.
                viewpointFov.UpdateWeaponVisionProfile(angle, radius, 0.2f);
            }
            else
            {
                viewpointFov.SetRoleFOV(role);
                viewpointFov.SnapVisionProfile(angle, radius, proximity);
            }

            viewpointProfileApplied = true;
            appliedViewpointRole = role;
            appliedViewpointWeaponId = weaponId;
        }

        public override void OnNetworkDespawn()
        {
            // Local player leaving the session: do not leave a clone's vision running into the next one.
            if (IsOwner) SetLocalViewpoint(null);
            base.OnNetworkDespawn();
        }

        private void Update()
        {
            // Only the local player calculates line-of-sight against remote players
            if (!IsOwner) return;

            var matchMgr = HunterVsHider.Managers.MatchManager.Instance ?? HunterVsHider.Managers.MatchManager.Singleton;
            bool isNonCombatState = matchMgr == null ||
                                    matchMgr.CurrentState == HunterVsHider.Managers.MatchState.WaitingForPlayers ||
                                    matchMgr.CurrentState == HunterVsHider.Managers.MatchState.PrepPhase ||
                                    matchMgr.CurrentState == HunterVsHider.Managers.MatchState.RoleAssignment;

            // Spectating: see through the viewpoint player instead of the local one.
            PlayerNetworkState viewState = localState;
            Transform viewTransform = transform;
            if (!ReferenceEquals(localViewpoint, null))
            {
                if (localViewpoint == null || !localViewpoint.IsSpawned || isNonCombatState)
                {
                    // Viewpoint destroyed/despawned, or the round is over: fall back to own vision.
                    SetLocalViewpoint(null);
                }
                else
                {
                    OverrideOwnVision(GetComponentInChildren<HunterVsHider.Vision.DynamicFOV>(true));
                    SyncViewpointVisionProfile();
                    viewState = localViewpoint;
                    viewTransform = localViewpoint.transform;
                }
            }

            var dynFov = viewTransform.GetComponentInChildren<HunterVsHider.Vision.DynamicFOV>(true);
            bool isSuppressed = isNonCombatState || (dynFov != null && dynFov.isVisionMaskSuppressed);

            // Find all active player characters in the scene
            PlayerNetworkState[] allPlayers = Object.FindObjectsByType<PlayerNetworkState>(FindObjectsInactive.Include);

            if (isSuppressed)
            {
                // In Lobby & PrepPhase: full 360 degree 100% mutual visibility bypass
                for (int i = 0; i < allPlayers.Length; i++)
                {
                    PlayerNetworkState other = allPlayers[i];
                    if (other == null) continue;
                    SetPlayerVisualsVisible(other.gameObject, true);
                }
                return;
            }

            // In CombatPhase: evaluate dynamic vision cones and line-of-sight
            float viewRadius = (dynFov != null) ? dynFov.viewRadius : 15f;
            float viewAngle = (dynFov != null) ? dynFov.viewAngle : 90f;
            float proximityRadius = (dynFov != null) ? dynFov.proximityRadius : 2.5f;

            if (viewState != null && viewState.Role == PlayerRole.Assassin)
            {
                viewRadius = (dynFov != null) ? dynFov.viewRadius : 12f;
                viewAngle = 360f;
                proximityRadius = (dynFov != null) ? dynFov.proximityRadius : 12f;
            }

            Vector3 localEye = viewTransform.position + Vector3.up * 1.0f;
            Vector3 forward = viewTransform.forward;

            for (int i = 0; i < allPlayers.Length; i++)
            {
                PlayerNetworkState other = allPlayers[i];
                if (other == null || other == localState) continue;

                if (other == viewState)
                {
                    // The spectated player is always visible.
                    SetPlayerVisualsVisible(other.gameObject, true);
                    continue;
                }

                if (viewState != null && viewState.Role == PlayerRole.Assassin && other.Role == PlayerRole.Assassin)
                {
                    // Assassins always know where their partners are.
                    SetPlayerVisualsVisible(other.gameObject, true);
                    continue;
                }

                Vector3 targetPos = other.transform.position;
                Vector3 targetEye = targetPos + Vector3.up * 1.0f;
                Vector3 diff = targetPos - viewTransform.position;
                float dist = diff.magnitude;

                bool isVisible = false;

                if (dist <= proximityRadius)
                {
                    // Within immediate 360-degree proximity radius: check line-of-sight
                    if (!Physics.Linecast(localEye, targetEye, obstacleMask))
                    {
                        isVisible = true;
                    }
                }
                else if (dist <= viewRadius)
                {
                    // Within view cone: check angle then line-of-sight
                    Vector3 flatDiff = diff;
                    flatDiff.y = 0f;
                    float angle = Vector3.Angle(forward, flatDiff);

                    if (angle <= viewAngle * 0.5f)
                    {
                        if (!Physics.Linecast(localEye, targetEye, obstacleMask))
                        {
                            isVisible = true;
                        }
                    }
                }

                // Apply visibility state to the other player's visible renderers & UI
                SetPlayerVisualsVisible(other.gameObject, isVisible);
            }
        }

        private void SetPlayerVisualsVisible(GameObject targetPlayer, bool isVisible)
        {
            PlayerVisibilityMarker targetVis = targetPlayer.GetComponent<PlayerVisibilityMarker>();
            if (targetVis != null)
            {
                targetVis.IsVisible = isVisible;
            }

            Renderer[] renderers = targetPlayer.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                // Do not interfere with VisionMask layer objects (like the FOV mesh)
                if (r.gameObject.layer == visionMaskLayer) continue;

                if (r.enabled != isVisible)
                {
                    r.enabled = isVisible;
                }
            }

            Canvas[] canvases = targetPlayer.GetComponentsInChildren<Canvas>(true);
            for (int i = 0; i < canvases.Length; i++)
            {
                if (canvases[i].enabled != isVisible)
                {
                    canvases[i].enabled = isVisible;
                }
            }
        }
    }
}
