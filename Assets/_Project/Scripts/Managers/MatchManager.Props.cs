using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Map;
using HunterVsHider.Player;

namespace HunterVsHider.Managers
{
    /// <summary>Where one prop was moved to. <see cref="index"/> is the prop's index in MapProps for the current seed.</summary>
    public struct PropPose : INetworkSerializable, System.IEquatable<PropPose>
    {
        public ushort index;
        public float x;
        public float z;
        public short yaw;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref index);
            serializer.SerializeValue(ref x);
            serializer.SerializeValue(ref z);
            serializer.SerializeValue(ref yaw);
        }

        public bool Equals(PropPose other)
        {
            return index == other.index && x.Equals(other.x) && z.Equals(other.z) && yaw == other.yaw;
        }

        public override bool Equals(object obj) => obj is PropPose other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = index;
                hash = hash * 397 ^ x.GetHashCode();
                hash = hash * 397 ^ z.GetHashCode();
                hash = hash * 397 ^ yaw;
                return hash;
            }
        }
    }

    // Movable cover: the Assassin drags props during PrepPhase. Every peer builds the default layout from
    // the seed (MapProps); only the moved poses are networked, as a server-written list keyed by prop index.
    public partial class MatchManager
    {
        private const float PropMinDistanceFromConfirmedSpawn = 1.5f;
        private const float PropMinDistanceFromDefaultSpawnCentre = 3f;
        private const float PropMinDistanceFromBreachSpawn = 4f;
        private const float PropMoveMinIntervalSeconds = 0.3f;

        private NetworkList<PropPose> propOverrides;

        // Server-only: the connectivity check is not free, so one client cannot ask for it every frame.
        private readonly Dictionary<ulong, float> propMoveLastRequestTime = new Dictionary<ulong, float>();
        private readonly List<ulong> propAssassinBuffer = new List<ulong>();

        partial void PropsAwake()
        {
            propOverrides = new NetworkList<PropPose>();
        }

        partial void PropsNetworkSpawn()
        {
            if (propOverrides != null) propOverrides.OnListChanged += HandlePropOverridesChanged;

            if (IsServer)
            {
                // This object lives in the scene, so the list outlives a session. Start a new one empty.
                if (propOverrides != null && propOverrides.Count > 0) propOverrides.Clear();
                propMoveLastRequestTime.Clear();

                // Prop indices belong to one generated map.
                mapGenerationSeed.OnValueChanged += HandlePropsMapChanged;
                selectedMapSize.OnValueChanged += HandlePropsMapChanged;
            }

            // A late joiner gets the list with the spawn, without a change event.
            ApplyPropOverridesLocal();
        }

        partial void PropsNetworkDespawn()
        {
            if (propOverrides != null) propOverrides.OnListChanged -= HandlePropOverridesChanged;
            mapGenerationSeed.OnValueChanged -= HandlePropsMapChanged;
            selectedMapSize.OnValueChanged -= HandlePropsMapChanged;
            propMoveLastRequestTime.Clear();
        }

        partial void PropsServerStateEntered(MatchState state)
        {
            if (state == MatchState.RoleAssignment)
            {
                ServerClearPropOverrides();
                propMoveLastRequestTime.Clear();
            }
        }

        private void HandlePropsMapChanged(int previous, int current)
        {
            if (IsServer && previous != current) ServerClearPropOverrides();
        }

        private void ServerClearPropOverrides()
        {
            if (!IsServer || !IsSpawned || propOverrides == null) return;
            if (propOverrides.Count > 0) propOverrides.Clear();
        }

        private void HandlePropOverridesChanged(NetworkListEvent<PropPose> changeEvent)
        {
            ApplyPropOverridesLocal();
        }

        /// <summary>
        /// Puts every prop on this peer where the networked list says: defaults first, then each override.
        /// Safe to call at any time; does nothing before the MatchManager is spawned.
        /// </summary>
        public void ApplyPropOverridesLocal()
        {
            if (!IsSpawned || propOverrides == null) return;

            MapProps.ResetAllToDefault();
            if (propOverrides.Count == 0) return;

            for (int i = 0; i < propOverrides.Count; i++)
            {
                PropPose pose = propOverrides[i];
                MapProps.ApplyPose(pose.index, pose.x, pose.z, pose.yaw, false);
            }
            Physics.SyncTransforms();
        }

        /// <summary>
        /// An Assassin asks to drop a prop at a new pose during prep. The server checks everything; the
        /// prop moves on every peer when the list change arrives.
        /// </summary>
        [Rpc(SendTo.Server)]
        public void MovePropServerRpc(int index, Vector3 position, float yawDegrees, RpcParams rpcParams = default)
        {
            ulong senderClientId = rpcParams.Receive.SenderClientId;

            if (propOverrides == null) return;
            if (currentMatchState.Value != MatchState.PrepPhase) return;
            if (!IsAssassin(senderClientId))
            {
                Debug.LogWarning($"[MatchManager] Ignored prop move from ClientId {senderClientId}: only an Assassin can move cover.");
                return;
            }

            if (propMoveLastRequestTime.TryGetValue(senderClientId, out float lastTime) &&
                Time.unscaledTime - lastTime < PropMoveMinIntervalSeconds)
            {
                RejectPropMove(senderClientId, index, "too many requests");
                return;
            }
            propMoveLastRequestTime[senderClientId] = Time.unscaledTime;

            MapProp prop = MapProps.Get(index);
            if (prop == null || index > ushort.MaxValue)
            {
                RejectPropMove(senderClientId, index, "no such prop");
                return;
            }

            if (float.IsNaN(position.x) || float.IsNaN(position.z) || float.IsInfinity(position.x) || float.IsInfinity(position.z) ||
                float.IsNaN(yawDegrees) || float.IsInfinity(yawDegrees))
            {
                RejectPropMove(senderClientId, index, "invalid numbers");
                return;
            }

            int mapSize = MapGenerator.ClampMapSize(selectedMapSize.Value > 0 ? selectedMapSize.Value : 50);
            float yaw = MapProps.SnapYaw(yawDegrees);
            Vector3 target = new Vector3(position.x, MapProps.PropCentreY, position.z);
            Vector2 half = MapProps.HalfExtents(prop.Footprint, yaw);

            if (!MapProps.IsInsideArena(prop.Footprint, target, yaw, mapSize))
            {
                RejectPropMove(senderClientId, index, "outside the arena");
                return;
            }

            if (!MapProps.IsPoseClear(prop, target, yaw))
            {
                RejectPropMove(senderClientId, index, "overlaps a wall or another prop");
                return;
            }

            foreach (Vector3 confirmed in ServerConfirmedAssassinSpawns)
            {
                if (MapProps.DistanceToFootprint(target, half, confirmed) < PropMinDistanceFromConfirmedSpawn)
                {
                    RejectPropMove(senderClientId, index, "on an Assassin's chosen spawn");
                    return;
                }
            }

            if (MapProps.DistanceToFootprint(target, half, MapGenerator.GetSafeAssassinSpawnPosition(mapSize)) < PropMinDistanceFromDefaultSpawnCentre)
            {
                RejectPropMove(senderClientId, index, "too close to the Assassin spawn");
                return;
            }

            // With several Assassins the default spots are spread sideways from that centre.
            GetClientsWithRole(PlayerRole.Assassin, propAssassinBuffer);
            for (int i = 0; i < propAssassinBuffer.Count; i++)
            {
                Vector3 defaultSpawn = GetDefaultAssassinSpawn(i, propAssassinBuffer.Count, mapSize);
                if (MapProps.DistanceToFootprint(target, half, defaultSpawn) < PropMinDistanceFromConfirmedSpawn)
                {
                    RejectPropMove(senderClientId, index, "on an Assassin's default spawn");
                    return;
                }
            }

            List<Vector3> breachSpawns = GridManager.GetBreachSpawnPositions(mapSize);
            if (breachSpawns != null)
            {
                for (int i = 0; i < breachSpawns.Count; i++)
                {
                    if (MapProps.DistanceToFootprint(target, half, breachSpawns[i]) < PropMinDistanceFromBreachSpawn)
                    {
                        RejectPropMove(senderClientId, index, "too close to a breach room");
                        return;
                    }
                }
            }

            if (!MapProps.MoveKeepsMapConnected(prop, target, yaw, mapSize))
            {
                RejectPropMove(senderClientId, index, "would wall off part of the map");
                return;
            }

            PropPose pose = new PropPose { index = (ushort)index, x = target.x, z = target.z, yaw = (short)yaw };
            for (int i = 0; i < propOverrides.Count; i++)
            {
                if (propOverrides[i].index != pose.index) continue;
                propOverrides[i] = pose;
                return;
            }
            propOverrides.Add(pose);
        }

        private void RejectPropMove(ulong senderClientId, int index, string reason)
        {
            Debug.Log($"[MatchManager] Rejected prop move (prop {index}) from ClientId {senderClientId}: {reason}.");
            PropMoveRejectedClientRpc(index, RpcTarget.Single(senderClientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void PropMoveRejectedClientRpc(int index, RpcParams rpcParams)
        {
            PropDragController.NotifyRejected(index);
        }
    }
}
