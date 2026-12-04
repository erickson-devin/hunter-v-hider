using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Player;

namespace HunterVsHider.Managers
{
    public enum ChatChannel : byte
    {
        All,
        Team,
        Dead,
        Spectators
    }

    /// <summary>One chat line as the UI gets it. Local only, never serialized.</summary>
    public struct ChatMessage
    {
        public ulong senderClientId;
        /// <summary>Empty for a local system message.</summary>
        public string senderName;
        public ChatChannel channel;
        public PlayerRole senderRole;
        public string text;
    }

    /// <summary>
    /// Text chat. A client sends only the text; the server limits the rate, cleans the text and picks the
    /// channel and the recipients from its own state, so one team can never be sent the other team's chat.
    /// </summary>
    public partial class MatchManager
    {
        public const int ChatMaxLength = 120;

        private const float ChatBucketSize = 5f;
        private const float ChatSecondsPerToken = 2f;

        /// <summary>Raised on the receiving peer for every chat line it is allowed to read.</summary>
        public static event Action<ChatMessage> OnChatMessage;

        private struct ChatBucket
        {
            public float tokens;
            public float lastRefillTime;
        }

        // Server-only.
        private readonly Dictionary<ulong, ChatBucket> chatBuckets = new Dictionary<ulong, ChatBucket>();
        private readonly List<ulong> chatRecipients = new List<ulong>();
        private static readonly StringBuilder chatBuilder = new StringBuilder(ChatMaxLength);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ChatResetStaticState()
        {
            OnChatMessage = null;
        }

        partial void ChatNetworkSpawn()
        {
            chatBuckets.Clear();
            if (IsServer && NetworkManager != null)
            {
                NetworkManager.OnClientDisconnectCallback += ChatHandleClientDisconnected;
            }
        }

        partial void ChatNetworkDespawn()
        {
            chatBuckets.Clear();
            if (NetworkManager != null)
            {
                NetworkManager.OnClientDisconnectCallback -= ChatHandleClientDisconnected;
            }
        }

        partial void ChatServerStateEntered(MatchState state)
        {
            if (state == MatchState.WaitingForPlayers) chatBuckets.Clear();
        }

        private void ChatHandleClientDisconnected(ulong clientId)
        {
            chatBuckets.Remove(clientId);
        }

        /// <summary>Raises OnChatMessage on this peer only, with no sender. Nothing is sent over the network.</summary>
        public static void RaiseLocalSystemMessage(string text)
        {
            if (string.IsNullOrEmpty(text)) return;

            OnChatMessage?.Invoke(new ChatMessage
            {
                senderClientId = ulong.MaxValue,
                senderName = string.Empty,
                channel = ChatChannel.All,
                senderRole = PlayerRole.Unassigned,
                text = text
            });
        }

        [Rpc(SendTo.Server)]
        public void SendChatServerRpc(FixedString128Bytes text, RpcParams rpcParams = default)
        {
            if (!IsServer) return;

            ulong senderClientId = rpcParams.Receive.SenderClientId;
            PlayerNetworkState sender = GetPlayerState(senderClientId);
            if (sender == null) return;

            // Charged before the text is looked at, so empty or junk messages cannot be spammed for free.
            if (!ChatTryConsumeToken(senderClientId)) return;

            string clean = ChatSanitize(text.ToString());
            if (clean.Length == 0) return;

            ChatResolveRoute(senderClientId, sender, out ChatChannel channel, out PlayerRole shownRole);
            if (!chatRecipients.Contains(senderClientId)) chatRecipients.Add(senderClientId);
            if (chatRecipients.Count == 0) return;

            var payload = new FixedString128Bytes();
            payload.CopyFromTruncated(clean);

            ReceiveChatClientRpc(senderClientId, channel, shownRole, payload, RpcTarget.Group(chatRecipients, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void ReceiveChatClientRpc(ulong senderClientId, ChatChannel channel, PlayerRole senderRole, FixedString128Bytes text, RpcParams rpcParams)
        {
            OnChatMessage?.Invoke(new ChatMessage
            {
                senderClientId = senderClientId,
                senderName = PlayerNetworkState.GetDisplayName(senderClientId),
                channel = channel,
                senderRole = senderRole,
                text = text.ToString()
            });
        }

        private bool ChatTryConsumeToken(ulong clientId)
        {
            float now = Time.unscaledTime;
            if (!chatBuckets.TryGetValue(clientId, out ChatBucket bucket))
            {
                bucket = new ChatBucket { tokens = ChatBucketSize, lastRefillTime = now };
            }

            bucket.tokens = Mathf.Min(ChatBucketSize, bucket.tokens + (now - bucket.lastRefillTime) / ChatSecondsPerToken);
            bucket.lastRefillTime = now;

            bool allowed = bucket.tokens >= 1f;
            if (allowed) bucket.tokens -= 1f;
            chatBuckets[clientId] = bucket;
            return allowed;
        }

        /// <summary>Server-only. Fills chatRecipients and picks the channel for a message from this sender.</summary>
        private void ChatResolveRoute(ulong senderClientId, PlayerNetworkState sender, out ChatChannel channel, out PlayerRole shownRole)
        {
            chatRecipients.Clear();
            MatchState state = currentMatchState.Value;

            if (state != MatchState.PrepPhase && state != MatchState.CombatPhase)
            {
                channel = ChatChannel.All;
                // Roles are being handed out during RoleAssignment; a name colour there would give the Assassin away.
                shownRole = state == MatchState.MatchEnd ? sender.Role : PlayerRole.Unassigned;

                if (NetworkManager.Singleton == null) return;
                var everyone = NetworkManager.Singleton.ConnectedClientsIds;
                for (int i = 0; i < everyone.Count; i++) chatRecipients.Add(everyone[i]);
                return;
            }

            PlayerRole role = sender.Role;
            shownRole = role;
            GetClientsWithRole(role, chatRecipients);

            if (role == PlayerRole.Unassigned)
            {
                channel = ChatChannel.Spectators;
                return;
            }

            if (ChatIsAlive(sender))
            {
                channel = ChatChannel.Team;
                return;
            }

            channel = ChatChannel.Dead;
            for (int i = chatRecipients.Count - 1; i >= 0; i--)
            {
                PlayerNetworkState teammate = GetPlayerState(chatRecipients[i]);
                if (teammate == null || ChatIsAlive(teammate)) chatRecipients.RemoveAt(i);
            }
        }

        private static bool ChatIsAlive(PlayerNetworkState player)
        {
            var health = player.GetComponent<HealthComponent>();
            return health == null || health.IsAlive.Value;
        }

        /// <summary>
        /// Drops control and invisible formatting characters and angle brackets (so no TextMeshPro tag can be
        /// built), turns every run of whitespace into one space, trims, and caps the length.
        /// </summary>
        private static string ChatSanitize(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;

            chatBuilder.Clear();
            bool pendingSpace = false;
            for (int i = 0; i < raw.Length && chatBuilder.Length < ChatMaxLength; i++)
            {
                char c = raw[i];

                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = chatBuilder.Length > 0;   // drops leading whitespace
                    continue;
                }

                if (c == '<' || c == '>' || char.IsControl(c)) continue;

                UnicodeCategory category = char.GetUnicodeCategory(c);
                if (category == UnicodeCategory.Format || category == UnicodeCategory.PrivateUse ||
                    category == UnicodeCategory.OtherNotAssigned) continue;

                if (pendingSpace)
                {
                    pendingSpace = false;
                    if (chatBuilder.Length + 1 >= ChatMaxLength) break;
                    chatBuilder.Append(' ');
                }
                chatBuilder.Append(c);
            }

            // The cap may have cut a surrogate pair in half.
            if (chatBuilder.Length > 0 && char.IsHighSurrogate(chatBuilder[chatBuilder.Length - 1]))
            {
                chatBuilder.Length -= 1;
            }

            return chatBuilder.ToString();
        }
    }
}
