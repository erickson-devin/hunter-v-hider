using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Map;
using HunterVsHider.Player;

namespace HunterVsHider.Managers
{
    /// <summary>
    /// Breach room picks. Every Police player starts prep in room 0, so the room a player sees selected
    /// is the room the server holds for them. The server tells the Police (and only the Police) who has
    /// picked which room whenever that changes; an Assassin's client never receives it.
    /// </summary>
    public partial class MatchManager
    {
        private readonly List<ulong> breachPoliceTargets = new List<ulong>();
        private readonly Dictionary<ulong, int> clientBreachPicks = new Dictionary<ulong, int>();

        /// <summary>Police only: client id to breach room index, as the server last sent it. Empty outside prep.</summary>
        public IReadOnlyDictionary<ulong, int> BreachPicks => clientBreachPicks;

        /// <summary>Raised on a Police client when <see cref="BreachPicks"/> changes.</summary>
        public event Action OnBreachPicksChanged;

        /// <summary>The local player's breach room as the server holds it (0 until the first update arrives).</summary>
        public int LocalBreachRoom
        {
            get
            {
                NetworkManager nm = NetworkManager.Singleton;
                if (nm == null) return 0;
                return clientBreachPicks.TryGetValue(nm.LocalClientId, out int room) ? room : 0;
            }
        }

        partial void BreachNetworkSpawn()
        {
            clientBreachPicks.Clear();
            OnMatchStateChanged += BreachHandleStateChanged;
        }

        partial void BreachNetworkDespawn()
        {
            OnMatchStateChanged -= BreachHandleStateChanged;
            clientBreachPicks.Clear();
        }

        private void BreachHandleStateChanged(MatchState previous, MatchState current)
        {
            // Picks belong to one prep phase. They are kept through the breach itself (the local teleport
            // reads them) and dropped once the round is over or back in the lobby.
            if (current == MatchState.PrepPhase || current == MatchState.CombatPhase) return;
            if (clientBreachPicks.Count == 0) return;
            clientBreachPicks.Clear();
            OnBreachPicksChanged?.Invoke();
        }

        /// <summary>Server-only. Puts every Police player in room 0 at the start of prep and tells the team.</summary>
        private void ServerAssignDefaultBreachRooms()
        {
            if (!IsServer) return;

            GetClientsWithRole(PlayerRole.Police, breachPoliceTargets);
            for (int i = 0; i < breachPoliceTargets.Count; i++)
            {
                ServerSetBreachRoom(breachPoliceTargets[i], 0);
            }
            ServerBroadcastBreachPicks();
        }

        /// <summary>
        /// Server-only. Moves a client into a room and gives them a slot there. Slots are positions in the
        /// room's player list, so two players in one room never share one. Leaving a room re-packs the slots
        /// of whoever stays. Returns false when the map has no breach rooms.
        /// </summary>
        private bool ServerSetBreachRoom(ulong clientId, int roomIndex)
        {
            int mapSize = selectedMapSize.Value > 0 ? selectedMapSize.Value : 50;
            var breachPositions = GridManager.GetBreachSpawnPositions(mapSize);
            if (breachPositions == null || breachPositions.Count == 0) return false;

            int room = Mathf.Clamp(roomIndex, 0, breachPositions.Count - 1);
            ServerRemoveFromBreachRooms(clientId);

            if (!roomToPlayersMap.TryGetValue(room, out List<ulong> occupants))
            {
                occupants = new List<ulong>();
                roomToPlayersMap[room] = occupants;
            }
            occupants.Add(clientId);

            policeSelectedBreachRooms[clientId] = room;
            playerToSlotMap[clientId] = occupants.Count - 1;
            return true;
        }

        /// <summary>Server-only. Takes a client out of every room and closes the gap in the slots they leave.</summary>
        private void ServerRemoveFromBreachRooms(ulong clientId)
        {
            foreach (var pair in roomToPlayersMap)
            {
                List<ulong> occupants = pair.Value;
                if (!occupants.Remove(clientId)) continue;
                for (int i = 0; i < occupants.Count; i++) playerToSlotMap[occupants[i]] = i;
            }
            policeSelectedBreachRooms.Remove(clientId);
            playerToSlotMap.Remove(clientId);
        }

        /// <summary>Server-only. A Police player left during prep: free their slot and tell the team.</summary>
        private void ServerHandleBreachDisconnect(ulong clientId)
        {
            if (!policeSelectedBreachRooms.ContainsKey(clientId)) return;
            ServerRemoveFromBreachRooms(clientId);
            if (currentMatchState.Value == MatchState.PrepPhase) ServerBroadcastBreachPicks();
        }

        /// <summary>Server-only. Sends the current picks to the Police.</summary>
        private void ServerBroadcastBreachPicks()
        {
            GetClientsWithRole(PlayerRole.Police, breachPoliceTargets);
            if (breachPoliceTargets.Count == 0) return;

            int count = 0;
            for (int i = 0; i < breachPoliceTargets.Count; i++)
            {
                if (policeSelectedBreachRooms.ContainsKey(breachPoliceTargets[i])) count++;
            }

            var ids = new ulong[count];
            var rooms = new byte[count];
            int n = 0;
            for (int i = 0; i < breachPoliceTargets.Count; i++)
            {
                ulong id = breachPoliceTargets[i];
                if (!policeSelectedBreachRooms.TryGetValue(id, out int room)) continue;
                ids[n] = id;
                rooms[n] = (byte)Mathf.Clamp(room, 0, 255);
                n++;
            }

            BreachPicksClientRpc(ids, rooms, RpcTarget.Group(breachPoliceTargets, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void BreachPicksClientRpc(ulong[] clientIds, byte[] rooms, RpcParams rpcParams)
        {
            clientBreachPicks.Clear();
            int count = (clientIds != null && rooms != null) ? Mathf.Min(clientIds.Length, rooms.Length) : 0;
            for (int i = 0; i < count; i++) clientBreachPicks[clientIds[i]] = rooms[i];
            OnBreachPicksChanged?.Invoke();
        }
    }
}
