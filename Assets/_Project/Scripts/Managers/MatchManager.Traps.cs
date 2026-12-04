using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Player;
using HunterVsHider.Map;

namespace HunterVsHider.Managers
{
    public enum TrapType : byte
    {
        Alarm,
        Snare
    }

    public struct TrapState : INetworkSerializable, IEquatable<TrapState>
    {
        public ushort id;
        public TrapType type;
        public ulong ownerClientId;
        public float x;
        public float z;
        public bool sprung;

        public Vector3 Position => new Vector3(x, 0f, z);

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            byte typeByte = (byte)type;
            serializer.SerializeValue(ref id);
            serializer.SerializeValue(ref typeByte);
            serializer.SerializeValue(ref ownerClientId);
            serializer.SerializeValue(ref x);
            serializer.SerializeValue(ref z);
            serializer.SerializeValue(ref sprung);
            type = (TrapType)typeByte;
        }

        public bool Equals(TrapState other)
        {
            return id == other.id && type == other.type && ownerClientId == other.ownerClientId &&
                   x == other.x && z == other.z && sprung == other.sprung;
        }

        public override bool Equals(object obj) => obj is TrapState other && Equals(other);

        public override int GetHashCode() => id;
    }

    /// <summary>
    /// Assassin traps. Placed in PrepPhase, triggered by living Police in CombatPhase. No damage:
    /// an alarm pings the Assassins, a snare roots the Police player who stepped on it.
    /// </summary>
    public partial class MatchManager
    {
        public const int MaxAlarmsPerAssassin = 3;
        public const int MaxSnaresPerAssassin = 2;

        private const float TrapTriggerRadius = 1.1f;
        private const float TrapMinSpacing = 1.5f;
        private const float TrapBreachClearance = 4f;
        private const float TrapAlarmCooldownSeconds = 4f;
        private const float TrapSnareRootSeconds = 2.5f;
        private const float TrapScanInterval = 0.1f;

        private static readonly Color TrapPingAmber = new Color(1f, 0.75f, 0.1f);
        private static readonly Color TrapPingRed = new Color(1f, 0.25f, 0.2f);

        private NetworkList<TrapState> traps;

        /// <summary>Raised on every peer when the trap list changes.</summary>
        public event Action OnTrapsChanged;

        // Server-only.
        private ushort trapNextId = 1;
        private float trapNextScanTime;
        private readonly Dictionary<ushort, float> trapAlarmReadyTime = new Dictionary<ushort, float>();
        private readonly List<ulong> trapAssassinTargets = new List<ulong>();
        private readonly List<ulong> trapPoliceIds = new List<ulong>();
        private readonly List<Vector3> trapPolicePositions = new List<Vector3>();

        public int TrapCount => traps != null ? traps.Count : 0;

        public TrapState GetTrap(int i) => traps[i];

        public int CountTraps(ulong owner, TrapType type)
        {
            if (traps == null) return 0;
            int count = 0;
            for (int i = 0; i < traps.Count; i++)
            {
                TrapState t = traps[i];
                if (t.ownerClientId == owner && t.type == type) count++;
            }
            return count;
        }

        partial void TrapsAwake()
        {
            traps = new NetworkList<TrapState>(null, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        }

        partial void TrapsNetworkSpawn()
        {
            if (traps != null) traps.OnListChanged += HandleTrapListChanged;

            if (IsServer)
            {
                // This object lives in the scene, so the list outlives a session. Start a new one empty.
                ServerClearTraps();
                // Traps were placed for one map.
                mapGenerationSeed.OnValueChanged += HandleTrapsMapChanged;
                selectedMapSize.OnValueChanged += HandleTrapsMapChanged;
            }
        }

        partial void TrapsNetworkDespawn()
        {
            if (traps != null) traps.OnListChanged -= HandleTrapListChanged;
            mapGenerationSeed.OnValueChanged -= HandleTrapsMapChanged;
            selectedMapSize.OnValueChanged -= HandleTrapsMapChanged;
        }

        private void HandleTrapsMapChanged(int previous, int current)
        {
            if (IsServer && previous != current) ServerClearTraps();
        }

        private void ServerClearTraps()
        {
            if (!IsServer || traps == null) return;
            if (traps.Count > 0) traps.Clear();
            trapAlarmReadyTime.Clear();
        }

        private void HandleTrapListChanged(NetworkListEvent<TrapState> changeEvent)
        {
            OnTrapsChanged?.Invoke();
        }

        partial void TrapsServerStateEntered(MatchState state)
        {
            if (state != MatchState.RoleAssignment && state != MatchState.WaitingForPlayers) return;

            ServerClearTraps();
        }

        [Rpc(SendTo.Server)]
        public void PlaceTrapServerRpc(TrapType type, Vector3 position, RpcParams rpcParams = default)
        {
            ulong senderClientId = rpcParams.Receive.SenderClientId;
            if (traps == null) return;
            if (currentMatchState.Value != MatchState.PrepPhase || !IsAssassin(senderClientId)) return;
            if (type != TrapType.Alarm && type != TrapType.Snare) return;

            float x = position.x;
            float z = position.z;
            if (float.IsNaN(x) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(z)) return;

            int mapSize = selectedMapSize.Value > 0 ? selectedMapSize.Value : 50;
            float limit = mapSize * 0.5f - 1f;
            if (Mathf.Abs(x) > limit || Mathf.Abs(z) > limit) return;

            int max = type == TrapType.Alarm ? MaxAlarmsPerAssassin : MaxSnaresPerAssassin;
            if (CountTraps(senderClientId, type) >= max) return;

            if (Physics.CheckSphere(new Vector3(x, 1f, z), 0.3f, LayerMask.GetMask("Obstacle", "ObstacleHigh", "ObstacleLow"))) return;

            for (int i = 0; i < traps.Count; i++)
            {
                TrapState other = traps[i];
                if (TrapSqrDistanceXZ(other.x, other.z, x, z) < TrapMinSpacing * TrapMinSpacing) return;
            }

            List<Vector3> breachPositions = GridManager.GetBreachSpawnPositions(mapSize);
            if (breachPositions != null)
            {
                for (int i = 0; i < breachPositions.Count; i++)
                {
                    if (TrapSqrDistanceXZ(breachPositions[i].x, breachPositions[i].z, x, z) < TrapBreachClearance * TrapBreachClearance) return;
                }
            }

            traps.Add(new TrapState
            {
                id = AllocateTrapId(),
                type = type,
                ownerClientId = senderClientId,
                x = x,
                z = z,
                sprung = false
            });
        }

        [Rpc(SendTo.Server)]
        public void RemoveTrapServerRpc(ushort id, RpcParams rpcParams = default)
        {
            ulong senderClientId = rpcParams.Receive.SenderClientId;
            if (traps == null) return;
            if (currentMatchState.Value != MatchState.PrepPhase || !IsAssassin(senderClientId)) return;

            for (int i = 0; i < traps.Count; i++)
            {
                TrapState t = traps[i];
                if (t.id != id) continue;
                if (t.ownerClientId != senderClientId) return;

                traps.RemoveAt(i);
                trapAlarmReadyTime.Remove(id);
                return;
            }
        }

        private ushort AllocateTrapId()
        {
            // Ids only have to be unique among live traps; skip any still in use after a wrap.
            while (true)
            {
                ushort candidate = trapNextId;
                trapNextId = (ushort)(trapNextId == ushort.MaxValue ? 1 : trapNextId + 1);

                bool taken = false;
                for (int i = 0; i < traps.Count; i++)
                {
                    if (traps[i].id == candidate) { taken = true; break; }
                }
                if (!taken) return candidate;
            }
        }

        private static float TrapSqrDistanceXZ(float ax, float az, float bx, float bz)
        {
            float dx = ax - bx;
            float dz = az - bz;
            return dx * dx + dz * dz;
        }

        partial void TrapsServerTick()
        {
            if (currentMatchState.Value != MatchState.CombatPhase) return;
            if (Time.time < trapNextScanTime) return;
            trapNextScanTime = Time.time + TrapScanInterval;

            if (traps == null || traps.Count == 0 || NetworkManager.Singleton == null) return;

            trapPoliceIds.Clear();
            trapPolicePositions.Clear();
            foreach (var clientPair in NetworkManager.Singleton.ConnectedClients)
            {
                var playerObj = clientPair.Value.PlayerObject;
                if (playerObj == null) continue;

                var playerState = playerObj.GetComponent<PlayerNetworkState>();
                if (playerState == null || playerState.Role != PlayerRole.Police) continue;

                var health = playerObj.GetComponent<HealthComponent>();
                if (health != null && !health.IsAlive.Value) continue;

                trapPoliceIds.Add(clientPair.Key);
                trapPolicePositions.Add(playerObj.transform.position);
            }
            if (trapPoliceIds.Count == 0) return;

            float radiusSqr = TrapTriggerRadius * TrapTriggerRadius;
            bool assassinsResolved = false;

            // Indexed loop: springing a snare writes the element back in place and never changes the count.
            for (int i = 0; i < traps.Count; i++)
            {
                TrapState trap = traps[i];
                if (trap.sprung) continue;

                int victim = -1;
                for (int p = 0; p < trapPolicePositions.Count; p++)
                {
                    Vector3 pos = trapPolicePositions[p];
                    if (TrapSqrDistanceXZ(pos.x, pos.z, trap.x, trap.z) <= radiusSqr) { victim = p; break; }
                }
                if (victim < 0) continue;

                Vector3 trapPos = new Vector3(trap.x, 0f, trap.z);

                if (trap.type == TrapType.Alarm)
                {
                    if (trapAlarmReadyTime.TryGetValue(trap.id, out float readyAt) && Time.time < readyAt) continue;
                    trapAlarmReadyTime[trap.id] = Time.time + TrapAlarmCooldownSeconds;

                    if (!assassinsResolved)
                    {
                        GetClientsWithRole(PlayerRole.Assassin, trapAssassinTargets);
                        assassinsResolved = true;
                    }
                    if (trapAssassinTargets.Count == 0) continue;

                    TrapAlarmClientRpc(trapPos, RpcTarget.Group(trapAssassinTargets, RpcTargetUse.Temp));
                }
                else
                {
                    trap.sprung = true;
                    traps[i] = trap;
                    SnareSprungClientRpc(trapPoliceIds[victim], trapPos);
                }
            }
        }

        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void TrapAlarmClientRpc(Vector3 pos, RpcParams rpcParams)
        {
            HunterVsHider.UI.PingOverlay.Show(pos, TrapPingAmber, "TRIPWIRE", 3f);
            HunterVsHider.Effects.GameAudio.PlayTrapAlarm(pos);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void SnareSprungClientRpc(ulong victimClientId, Vector3 pos)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.LocalClient == null) return;
            if (currentMatchState.Value != MatchState.CombatPhase) return;

            var localObj = nm.LocalClient.PlayerObject;
            if (localObj == null) return;

            // A sprung snare is no secret: it snaps shut loudly and is drawn for everyone.
            HunterVsHider.Effects.GameAudio.PlaySnare(pos);

            if (nm.LocalClientId == victimClientId)
            {
                var movement = localObj.GetComponent<PlayerMovement>();
                if (movement != null) movement.RootFor(TrapSnareRootSeconds);
                HunterVsHider.UI.PingOverlay.Show(pos, TrapPingRed, "SNARED", 2.5f);
                return;
            }

            var localState = localObj.GetComponent<PlayerNetworkState>();
            if (localState != null && localState.Role == PlayerRole.Assassin)
            {
                HunterVsHider.UI.PingOverlay.Show(pos, TrapPingAmber, "SNARE", 3f);
            }
        }
    }
}
