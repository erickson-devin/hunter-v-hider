using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Player;
using HunterVsHider.UI;

namespace HunterVsHider.Managers
{
    /// <summary>
    /// Assassin stealth rule: the Police only see an Assassin inside a vision cone, but an Assassin who
    /// sprints or attacks is heard. The server sends every Police client a ping at that spot. Walking is
    /// silent. The server decides all of it, from the positions it sees; clients only draw the marker.
    /// </summary>
    public partial class MatchManager
    {
        public enum NoiseKind : byte
        {
            Sprint,
            Attack
        }

        /// <summary>A sprinting Assassin is heard this often.</summary>
        private const float SprintNoiseInterval = 1.0f;

        /// <summary>Shortest gap between two attack pings from one Assassin.</summary>
        private const float AttackNoiseInterval = 0.4f;

        private static readonly Color NoisePingColor = new Color(1f, 0.38f, 0.3f, 1f);

        /// <summary>
        /// Faster than this (m/s, over the sample window) counts as sprinting. Between PlayerMovement's walk
        /// (5) and sprint (8.5) speeds. Measured by the server from the Assassin's position, because the
        /// isSprinting flag is written by its owner and a modified client could simply leave it off.
        /// </summary>
        private const float SprintSpeedThreshold = 6.5f;
        private const float SpeedSampleWindow = 0.25f;

        /// <summary>A jump this long in one sample is a teleport, not a sprint.</summary>
        private const float TeleportDistance = 6f;

        private struct SpeedSample
        {
            public Vector3 position;
            public float time;
            public bool fast;
        }

        private readonly Dictionary<ulong, SpeedSample> speedSamples = new Dictionary<ulong, SpeedSample>();
        private readonly Dictionary<ulong, float> nextSprintNoiseTime = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> nextAttackNoiseTime = new Dictionary<ulong, float>();
        private readonly List<ulong> noiseListeners = new List<ulong>();
        private readonly List<ulong> noiseAssassins = new List<ulong>();

        partial void NoiseServerStateEntered(MatchState state)
        {
            nextSprintNoiseTime.Clear();
            nextAttackNoiseTime.Clear();
            speedSamples.Clear();
        }

        partial void NoiseServerTick()
        {
            if (currentMatchState.Value != MatchState.CombatPhase) return;

            GetClientsWithRole(PlayerRole.Assassin, noiseAssassins);
            float now = Time.time;

            for (int i = 0; i < noiseAssassins.Count; i++)
            {
                ulong clientId = noiseAssassins[i];
                PlayerNetworkState assassin = GetPlayerState(clientId);
                if (assassin == null) continue;

                var health = assassin.GetComponent<HealthComponent>();
                if (health != null && !health.IsAlive.Value) continue;

                if (!ServerIsMovingFast(clientId, assassin.transform.position, now)) continue;

                if (nextSprintNoiseTime.TryGetValue(clientId, out float next) && now < next) continue;
                nextSprintNoiseTime[clientId] = now + SprintNoiseInterval;

                ServerEmitNoise(assassin.transform.position, NoiseKind.Sprint);
            }
        }

        private bool ServerIsMovingFast(ulong clientId, Vector3 position, float now)
        {
            position.y = 0f;
            if (!speedSamples.TryGetValue(clientId, out SpeedSample sample))
            {
                speedSamples[clientId] = new SpeedSample { position = position, time = now, fast = false };
                return false;
            }

            float elapsed = now - sample.time;
            if (elapsed < SpeedSampleWindow) return sample.fast;

            float distance = Vector3.Distance(position, sample.position);
            bool fast = distance < TeleportDistance && distance / elapsed > SprintSpeedThreshold;
            speedSamples[clientId] = new SpeedSample { position = position, time = now, fast = fast };
            return fast;
        }

        /// <summary>Server-only. Called by PlayerWeaponManager for every attack the server accepted.</summary>
        public void ServerReportAttackNoise(PlayerWeaponManager attacker, Vector3 position)
        {
            if (!IsServer || attacker == null) return;
            if (currentMatchState.Value != MatchState.CombatPhase) return;

            var state = attacker.GetComponent<PlayerNetworkState>();
            if (state == null || state.Role != PlayerRole.Assassin) return;

            float now = Time.time;
            ulong clientId = attacker.OwnerClientId;
            if (nextAttackNoiseTime.TryGetValue(clientId, out float next) && now < next) return;
            nextAttackNoiseTime[clientId] = now + AttackNoiseInterval;

            ServerEmitNoise(position, NoiseKind.Attack);
        }

        private void ServerEmitNoise(Vector3 position, NoiseKind kind)
        {
            GetClientsWithRole(PlayerRole.Police, noiseListeners);
            if (noiseListeners.Count == 0) return;

            NoisePingClientRpc(position, kind, RpcTarget.Group(noiseListeners, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void NoisePingClientRpc(Vector3 position, NoiseKind kind, RpcParams rpcParams)
        {
            if (kind == NoiseKind.Attack)
            {
                PingOverlay.Show(position, NoisePingColor, "ATTACK", 2.5f);
            }
            else
            {
                PingOverlay.Show(position, NoisePingColor, "FOOTSTEPS", 1.6f);
            }
        }
    }
}
