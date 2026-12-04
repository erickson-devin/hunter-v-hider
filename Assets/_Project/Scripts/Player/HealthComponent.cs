using System;
using Unity.Netcode;
using UnityEngine;

namespace HunterVsHider.Player
{
    /// <summary>
    /// Server-authoritative player health component.
    /// Manages networked health variables (MaxHealth, CurrentHealth, IsAlive) and client-side
    /// elimination state visuals. Damage is only ever applied by server code through
    /// ApplyDamageServerSide: there is deliberately no RPC a client can call to hurt someone.
    /// Attacks reach the server as intent (PlayerWeaponManager.RequestAttackServerRpc).
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    public class HealthComponent : NetworkBehaviour
    {
        [Header("Synchronized Health State")]
        [Tooltip("Maximum health value synchronized from Server to all clients.")]
        public NetworkVariable<float> MaxHealth = new NetworkVariable<float>(
            100f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        [Tooltip("Current health value synchronized from Server to all clients.")]
        public NetworkVariable<float> CurrentHealth = new NetworkVariable<float>(
            100f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        [Tooltip("Alive status synchronized from Server to all clients.")]
        public NetworkVariable<bool> IsAlive = new NetworkVariable<bool>(
            true,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        // Public query properties
        public float HealthValue => CurrentHealth.Value;
        public float MaxHealthValue => MaxHealth.Value;
        public bool IsPlayerAlive => IsAlive.Value;

        /// <summary>
        /// Event dispatched on clients when the synchronized health value changes (current, max).
        /// </summary>
        public event Action<float, float> OnHealthChanged;

        /// <summary>
        /// Server-only: raised once when any player is eliminated. MatchManager uses it to evaluate win conditions.
        /// </summary>
        public static event Action<HealthComponent> OnAnyPlayerEliminatedServer;

        /// <summary>
        /// Server-only. Raised for every hit that landed: victim, damage actually taken, the attacker's
        /// client id (null when there is none) and whether it was the killing blow. On a kill it runs before
        /// OnAnyPlayerEliminatedServer, so scores are up to date when the match-end check runs.
        /// </summary>
        public static event Action<HealthComponent, float, ulong?, bool> OnAnyPlayerDamagedServer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            OnAnyPlayerEliminatedServer = null;
            OnAnyPlayerDamagedServer = null;
        }

        // Local presentation state. Death arrives twice (the ClientRpc and the IsAlive change), so it must apply once.
        private bool deathStateApplied;
        private readonly System.Collections.Generic.Dictionary<Renderer, Color> originalColors =
            new System.Collections.Generic.Dictionary<Renderer, Color>();

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            CurrentHealth.OnValueChanged += HandleHealthValueChanged;
            IsAlive.OnValueChanged += HandleAliveValueChanged;

            if (IsServer)
            {
                CurrentHealth.Value = MaxHealth.Value;
                IsAlive.Value = true;
            }
            else if (!IsAlive.Value)
            {
                // Late joiner: OnValueChanged does not fire for the initial value.
                ApplyDeathState();
            }
        }

        public override void OnNetworkDespawn()
        {
            CurrentHealth.OnValueChanged -= HandleHealthValueChanged;
            IsAlive.OnValueChanged -= HandleAliveValueChanged;
            deathStateApplied = false;
            originalColors.Clear();
            base.OnNetworkDespawn();
        }

        private void HandleHealthValueChanged(float previousValue, float newValue)
        {
            OnHealthChanged?.Invoke(newValue, MaxHealth.Value);
        }

        private void HandleAliveValueChanged(bool previousValue, bool isAlive)
        {
            if (!isAlive)
            {
                ApplyDeathState();
            }
            else
            {
                ApplyReviveState();
            }
        }

        /// <summary>
        /// Returns the normalized health percentage (0.0 to 1.0) without allowing external mutation.
        /// </summary>
        public float GetHealthNormalized()
        {
            return Mathf.Clamp01(CurrentHealth.Value / Mathf.Max(1f, MaxHealth.Value));
        }

        /// <summary>
        /// Applies damage directly on the server to CurrentHealth and triggers death if health reaches 0.
        /// </summary>
        public void ApplyDamageServerSide(float amount, ulong? attackerClientId = null)
        {
            if (!IsServer || !IsAlive.Value || amount <= 0f) return;

            // Players can only be hurt during combat. Win conditions are only evaluated there, so a kill in the
            // lobby or prep phase would leave someone dead for the whole round with no way for it to end.
            var matchMgr = HunterVsHider.Managers.MatchManager.Instance;
            if (matchMgr != null && matchMgr.CurrentState != HunterVsHider.Managers.MatchState.CombatPhase) return;

            float previousHealth = CurrentHealth.Value;
            float newHealth = Mathf.Max(0f, previousHealth - amount);
            CurrentHealth.Value = newHealth;
            Debug.Log($"[DAMAGE APPLIED] Target current health: {CurrentHealth.Value} HP");

            bool eliminated = newHealth <= 0f;
            OnAnyPlayerDamagedServer?.Invoke(this, previousHealth - newHealth, attackerClientId, eliminated);

            if (eliminated && IsAlive.Value)
            {
                CurrentHealth.Value = 0f;
                IsAlive.Value = false;

                Debug.Log($"[HealthComponent] Player ClientId {OwnerClientId} eliminated!");
                OnDeathClientRpc();
                OnAnyPlayerEliminatedServer?.Invoke(this);
            }
        }

        /// <summary>
        /// Server-only: restores full health and revives the player if they were eliminated (used when returning to the lobby).
        /// Only flips IsAlive when it actually changes, because ApplyReviveState undoes the death tint and must not run on living players.
        /// </summary>
        public void ServerRestoreFullHealth()
        {
            if (!IsServer) return;

            CurrentHealth.Value = MaxHealth.Value;
            if (!IsAlive.Value)
            {
                IsAlive.Value = true;
            }
        }

        /// <summary>
        /// Invoked across all clients and host when this player entity dies.
        /// </summary>
        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void OnDeathClientRpc()
        {
            ApplyDeathState();
        }

        public void ApplyDeathState()
        {
            if (deathStateApplied) return;
            deathStateApplied = true;

            // 1. Disable local movement inputs
            var playerMovement = GetComponent<PlayerMovement>();
            if (playerMovement != null)
            {
                playerMovement.SetMovementEnabled(false);
                playerMovement.enabled = false;
            }
            var playerController = GetComponent<PlayerController>();
            if (playerController != null)
            {
                playerController.enabled = false;
            }

            // 2. Disable local weapon firing and hide active weapon visuals
            var weaponManager = GetComponent<PlayerWeaponManager>();
            if (weaponManager != null)
            {
                weaponManager.enabled = false;
                weaponManager.HideAllWeaponVisuals();
            }

            // 3. Freeze the body where it died. The collider is about to go, and a dynamic Rigidbody
            //    without one falls through the floor (the owner then syncs that fall to everyone).
            var rb = GetComponent<Rigidbody>();
            if (rb != null)
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = true;
            }

            // 4. Disable main character collider so dead entities do not block bullets or movement
            var playerCollider = GetComponent<Collider>();
            if (playerCollider != null)
            {
                playerCollider.enabled = false;
            }

            // 5. Dim the character to indicate elimination, remembering the original colours for revive
            originalColors.Clear();
            var renderers = GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                // The character sprite shows death with its own "down" pose (PlayerSpriteVisual).
                if (r == null || r is SpriteRenderer || r.material == null) continue;

                if (r.material.HasProperty("_Color"))
                {
                    Color c = r.material.color;
                    originalColors[r] = c;
                    r.material.color = new Color(c.r * 0.3f, c.g * 0.3f, c.b * 0.3f, 0.3f);
                }
            }

            Debug.Log($"[HealthComponent] Applied death state on ClientId {OwnerClientId}");
        }

        public void ApplyReviveState()
        {
            if (!deathStateApplied) return;
            deathStateApplied = false;

            var playerMovement = GetComponent<PlayerMovement>();
            if (playerMovement != null)
            {
                playerMovement.enabled = true;
                playerMovement.SetMovementEnabled(true);
            }
            var playerController = GetComponent<PlayerController>();
            if (playerController != null)
            {
                playerController.enabled = true;
            }
            var weaponManager = GetComponent<PlayerWeaponManager>();
            if (weaponManager != null)
            {
                weaponManager.enabled = true;
                weaponManager.ShowActiveWeaponVisual();
            }
            var playerCollider = GetComponent<Collider>();
            if (playerCollider != null)
            {
                playerCollider.enabled = true;
            }

            var cc = GetComponent<CharacterController>();
            if (cc != null) cc.enabled = true;

            // Only the owner simulates physics; remote clones stay kinematic (see PlayerMovement.OnNetworkSpawn).
            var rb = GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = !IsOwner;
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
            }

            foreach (var pair in originalColors)
            {
                if (pair.Key != null && pair.Key.material != null && pair.Key.material.HasProperty("_Color"))
                {
                    pair.Key.material.color = pair.Value;
                }
            }
            originalColors.Clear();
        }
    }
}
