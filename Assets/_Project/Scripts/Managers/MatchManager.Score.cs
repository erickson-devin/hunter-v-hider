using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Player;

namespace HunterVsHider.Managers
{
    /// <summary>One row of the end-of-round scoreboard.</summary>
    public struct ScoreEntry : INetworkSerializable
    {
        public ulong clientId;
        public FixedString32Bytes name;
        public PlayerRole role;
        public int eliminations;
        public int deaths;
        public float damage;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            byte roleByte = (byte)role;
            serializer.SerializeValue(ref clientId);
            serializer.SerializeValue(ref name);
            serializer.SerializeValue(ref roleByte);
            serializer.SerializeValue(ref eliminations);
            serializer.SerializeValue(ref deaths);
            serializer.SerializeValue(ref damage);
            role = (PlayerRole)roleByte;
        }
    }

    /// <summary>What this client was told about an elimination. The killer is only known to the killer's own team.</summary>
    public struct EliminationInfo
    {
        public ulong victimClientId;
        public string victimName;
        public PlayerRole victimRole;
        public bool killerKnown;
        public ulong killerClientId;
        public string killerName;
    }

    /// <summary>
    /// Round score and the kill feed. The server keeps the totals to itself until the round is over, then
    /// sends the whole table. During the round clients only get elimination notices.
    /// </summary>
    public partial class MatchManager
    {
        /// <summary>Raised on a client for every elimination it is told about.</summary>
        public static event Action<EliminationInfo> OnElimination;

        /// <summary>Raised on every peer when the end-of-round table arrives.</summary>
        public static event Action OnScoreboardReceived;

        /// <summary>The table for the round that just ended. Empty until it arrives and after MatchEnd is left.</summary>
        public static IReadOnlyList<ScoreEntry> LastScoreboard => scoreLastScoreboard;

        private static ScoreEntry[] scoreLastScoreboard = Array.Empty<ScoreEntry>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ScoreResetStaticState()
        {
            OnElimination = null;
            OnScoreboardReceived = null;
            scoreLastScoreboard = Array.Empty<ScoreEntry>();
        }

        private sealed class ScoreRecord
        {
            public ulong clientId;
            public string name;
            public PlayerRole role;
            public int eliminations;
            public int deaths;
            public float damage;
        }

        // Server-only.
        private readonly Dictionary<ulong, ScoreRecord> scoreRecords = new Dictionary<ulong, ScoreRecord>();
        private readonly List<ulong> scoreKillerTeam = new List<ulong>();
        private readonly List<ulong> scoreEveryoneElse = new List<ulong>();
        private readonly List<ScoreEntry> scoreSortBuffer = new List<ScoreEntry>();

        partial void ScoreNetworkSpawn()
        {
            OnMatchStateChanged -= ScoreHandleMatchStateChanged;
            OnMatchStateChanged += ScoreHandleMatchStateChanged;
            scoreLastScoreboard = Array.Empty<ScoreEntry>();

            if (IsServer)
            {
                scoreRecords.Clear();
                HealthComponent.OnAnyPlayerDamagedServer -= ScoreHandleDamageServer;
                HealthComponent.OnAnyPlayerDamagedServer += ScoreHandleDamageServer;
            }
        }

        partial void ScoreNetworkDespawn()
        {
            OnMatchStateChanged -= ScoreHandleMatchStateChanged;
            HealthComponent.OnAnyPlayerDamagedServer -= ScoreHandleDamageServer;
            scoreRecords.Clear();
            scoreLastScoreboard = Array.Empty<ScoreEntry>();
        }

        private void ScoreHandleMatchStateChanged(MatchState previous, MatchState current)
        {
            if (previous == MatchState.MatchEnd && current != MatchState.MatchEnd)
            {
                scoreLastScoreboard = Array.Empty<ScoreEntry>();
            }
        }

        partial void ScoreServerStateEntered(MatchState state)
        {
            switch (state)
            {
                case MatchState.RoleAssignment:
                    scoreRecords.Clear();
                    break;

                case MatchState.PrepPhase:
                    // Roles were assigned just before this state was entered.
                    if (NetworkManager.Singleton == null) break;
                    foreach (ulong clientId in NetworkManager.Singleton.ConnectedClientsIds)
                    {
                        ScoreGetOrCreateRecord(clientId);
                    }
                    break;

                case MatchState.MatchEnd:
                    ScoreSendScoreboard();
                    break;
            }
        }

        /// <summary>Server-only. Null for a client that has no role (or is gone and never had an entry).</summary>
        private ScoreRecord ScoreGetOrCreateRecord(ulong clientId)
        {
            if (scoreRecords.TryGetValue(clientId, out ScoreRecord record)) return record;

            PlayerNetworkState player = GetPlayerState(clientId);
            if (player == null || player.Role == PlayerRole.Unassigned) return null;

            record = new ScoreRecord
            {
                clientId = clientId,
                name = player.DisplayName,
                role = player.Role
            };
            scoreRecords[clientId] = record;
            return record;
        }

        private void ScoreHandleDamageServer(HealthComponent victim, float damageTaken, ulong? attackerClientId, bool eliminated)
        {
            if (!IsServer || !IsSpawned || victim == null) return;
            if (currentMatchState.Value != MatchState.CombatPhase) return;

            ulong victimId = victim.OwnerClientId;
            ScoreRecord victimRecord = ScoreGetOrCreateRecord(victimId);

            // Hurting yourself is not an attack.
            ScoreRecord attackerRecord = attackerClientId.HasValue && attackerClientId.Value != victimId
                ? ScoreGetOrCreateRecord(attackerClientId.Value)
                : null;

            // Friendly fire is on, but a team hit earns nothing.
            bool enemyHit = victimRecord != null && attackerRecord != null && attackerRecord.role != victimRecord.role;

            if (enemyHit && damageTaken > 0f) attackerRecord.damage += damageTaken;

            if (!eliminated) return;

            if (victimRecord != null) victimRecord.deaths++;
            if (enemyHit) attackerRecord.eliminations++;

            PlayerRole victimRole = PlayerRole.Unassigned;
            if (victimRecord != null)
            {
                victimRole = victimRecord.role;
            }
            else
            {
                var victimState = victim.GetComponent<PlayerNetworkState>();
                if (victimState != null) victimRole = victimState.Role;
            }

            ScoreSendElimination(victimId, victimRole, attackerRecord);
        }

        /// <summary>
        /// Everyone learns who went down. Who did it goes only to the killer's own team, in a separate
        /// message, so the kill feed never names the killer to the other team. This is a display rule,
        /// not a secret: AttackEffectsClientRpc still tells every client which player fired and hit.
        /// </summary>
        private void ScoreSendElimination(ulong victimId, PlayerRole victimRole, ScoreRecord killer)
        {
            if (NetworkManager.Singleton == null) return;

            scoreKillerTeam.Clear();
            if (killer != null) GetClientsWithRole(killer.role, scoreKillerTeam);

            scoreEveryoneElse.Clear();
            foreach (ulong clientId in NetworkManager.Singleton.ConnectedClientsIds)
            {
                if (!scoreKillerTeam.Contains(clientId)) scoreEveryoneElse.Add(clientId);
            }

            if (killer != null && scoreKillerTeam.Count > 0)
            {
                EliminationClientRpc(victimId, victimRole, true, killer.clientId, RpcTarget.Group(scoreKillerTeam, RpcTargetUse.Temp));
            }

            if (scoreEveryoneElse.Count > 0)
            {
                EliminationClientRpc(victimId, victimRole, false, 0UL, RpcTarget.Group(scoreEveryoneElse, RpcTargetUse.Temp));
            }
        }

        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void EliminationClientRpc(ulong victimClientId, PlayerRole victimRole, bool killerKnown, ulong killerClientId, RpcParams rpcParams)
        {
            var info = new EliminationInfo
            {
                victimClientId = victimClientId,
                victimName = PlayerNetworkState.GetDisplayName(victimClientId),
                victimRole = victimRole,
                killerKnown = killerKnown,
                killerClientId = killerKnown ? killerClientId : 0UL,
                killerName = killerKnown ? PlayerNetworkState.GetDisplayName(killerClientId) : string.Empty
            };
            OnElimination?.Invoke(info);
        }

        private void ScoreSendScoreboard()
        {
            scoreSortBuffer.Clear();
            foreach (var pair in scoreRecords)
            {
                ScoreRecord record = pair.Value;

                // Still here: use the name they have now. Gone: the one captured when the entry was made.
                PlayerNetworkState player = GetPlayerState(record.clientId);
                if (player != null) record.name = player.DisplayName;

                var entry = new ScoreEntry
                {
                    clientId = record.clientId,
                    role = record.role,
                    eliminations = record.eliminations,
                    deaths = record.deaths,
                    damage = record.damage
                };
                entry.name.CopyFromTruncated(record.name ?? string.Empty);
                scoreSortBuffer.Add(entry);
            }

            // A total order (client id last), so the dictionary's order never shows.
            scoreSortBuffer.Sort(ScoreCompareEntries);
            ScoreboardClientRpc(scoreSortBuffer.ToArray());
        }

        private static int ScoreRoleOrder(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.Assassin: return 0;
                case PlayerRole.Police: return 1;
                default: return 2;
            }
        }

        private static int ScoreCompareEntries(ScoreEntry a, ScoreEntry b)
        {
            int byRole = ScoreRoleOrder(a.role).CompareTo(ScoreRoleOrder(b.role));
            if (byRole != 0) return byRole;
            int byEliminations = b.eliminations.CompareTo(a.eliminations);
            if (byEliminations != 0) return byEliminations;
            int byDamage = b.damage.CompareTo(a.damage);
            if (byDamage != 0) return byDamage;
            return a.clientId.CompareTo(b.clientId);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void ScoreboardClientRpc(ScoreEntry[] entries)
        {
            scoreLastScoreboard = entries ?? Array.Empty<ScoreEntry>();
            OnScoreboardReceived?.Invoke();
        }
    }
}
