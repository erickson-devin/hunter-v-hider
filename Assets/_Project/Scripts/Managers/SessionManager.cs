using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using HunterVsHider.Player;
using HunterVsHider.UI;

namespace HunterVsHider.Managers
{
    public enum SessionState
    {
        Offline,
        Connecting,
        Online
    }

    /// <summary>
    /// The one place that starts, leaves and cleans up a network session. The menus call Host / Join / Leave
    /// here and listen to the events; nothing else should call NetworkManager.StartHost, StartClient or
    /// Shutdown. It also turns every way a session can end (left on purpose, host gone, could not connect,
    /// timed out) into one OnSessionEnded event with a message for the player.
    /// Local, not networked. Creates itself at startup.
    /// </summary>
    public class SessionManager : MonoBehaviour
    {
        public const ushort DefaultPort = 7777;
        public const int RelayCodeLength = 6;
        private const float ConnectTimeoutSeconds = 12f;

        public static SessionManager Instance { get; private set; }

        /// <summary>Raised on every state change.</summary>
        public static event Action<SessionState> OnStateChanged;

        /// <summary>
        /// Raised once when a session is over and the player is back offline. The argument is what to tell
        /// them ("The host ended the session."), or null when they left on purpose.
        /// </summary>
        public static event Action<string> OnSessionEnded;

        /// <summary>Progress text while hosting or joining ("Signing in...", "Connecting...").</summary>
        public static event Action<string> OnStatus;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Instance = null;
            OnStateChanged = null;
            OnSessionEnded = null;
            OnStatus = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null || FindAnyObjectByType<SessionManager>() != null) return;
            var go = new GameObject("_SessionManager");
            DontDestroyOnLoad(go);
            go.AddComponent<SessionManager>();
        }

        public SessionState State { get; private set; } = SessionState.Offline;

        /// <summary>True for a direct-address session, false for Relay.</summary>
        public bool IsLan { get; private set; }

        /// <summary>What a host tells friends: the Relay join code, or "address:port" for LAN. Empty when offline.</summary>
        public string InviteText { get; private set; } = string.Empty;

        /// <summary>Why the last Host / Join call failed. Empty after a success.</summary>
        public string LastError { get; private set; } = string.Empty;

        public bool IsHost => NetworkManager.Singleton != null && NetworkManager.Singleton.IsHost;

        private NetworkManager hooked;
        private bool leavingOnPurpose;
        private float connectDeadline;
        private string lastRelayStatus = string.Empty;
        private bool busy;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            Unhook();
            if (RelayManager.Instance != null) RelayManager.Instance.OnStatusMessageChanged -= HandleRelayStatus;
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            Hook();

            if (State == SessionState.Connecting && Time.unscaledTime > connectDeadline)
            {
                Debug.LogWarning("[SessionManager] Connection attempt timed out.");
                End("Could not reach the host. Check the code or address and try again.");
            }
        }

        // ───────────────────────────── Starting a session ─────────────────────────────

        /// <summary>Hosts through Unity Relay. On success InviteText is the join code.</summary>
        public async Task<bool> HostRelay()
        {
            if (!await BeginStart()) return false;
            try
            {
                if (RelayManager.Instance == null) return Fail("Online play is not available (no Relay manager in the scene).");

                Status("Creating an online lobby...");
                string code = await RelayManager.Instance.CreateRelayHost();
                if (string.IsNullOrEmpty(code)) return Fail(DescribeRelayFailure("Could not create an online lobby."));

                IsLan = false;
                InviteText = code;
                SetState(SessionState.Online);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SessionManager] HostRelay failed: {ex.Message}");
                return Fail("Could not create an online lobby.");
            }
            finally
            {
                busy = false;
            }
        }

        /// <summary>Joins a Relay lobby by its code. Returns true once the client has started connecting.</summary>
        public async Task<bool> JoinRelay(string joinCode)
        {
            joinCode = (joinCode ?? string.Empty).Trim().ToUpperInvariant();
            if (joinCode.Length != RelayCodeLength || !IsAlphanumeric(joinCode))
            {
                LastError = $"A join code is {RelayCodeLength} letters or digits.";
                return false;
            }

            if (!await BeginStart()) return false;
            try
            {
                if (RelayManager.Instance == null) return Fail("Online play is not available (no Relay manager in the scene).");

                Status($"Looking up lobby {joinCode}...");
                bool started = await RelayManager.Instance.JoinRelayClient(joinCode);
                if (!started) return Fail(DescribeRelayFailure($"No lobby found for code {joinCode}."));

                IsLan = false;
                InviteText = joinCode;
                BeginConnecting();
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SessionManager] JoinRelay failed: {ex.Message}");
                return Fail($"Could not join lobby {joinCode}.");
            }
            finally
            {
                busy = false;
            }
        }

        /// <summary>Hosts on this machine for players on the same network. InviteText is "address:port".</summary>
        public async Task<bool> HostLan(ushort port = DefaultPort)
        {
            if (!await BeginStart()) return false;
            try
            {
                var nm = NetworkManager.Singleton;
                var transport = nm != null ? nm.GetComponent<UnityTransport>() : null;
                if (transport == null) return Fail("Networking is not set up in this scene.");

                // Listen on every interface, so other machines on the network can reach it.
                transport.SetConnectionData("127.0.0.1", port, "0.0.0.0");
                if (!nm.StartHost()) return Fail($"Could not host on port {port}. Is another game already using it?");

                IsLan = true;
                InviteText = $"{GetLocalAddress()}:{port}";
                SetState(SessionState.Online);
                return true;
            }
            finally
            {
                busy = false;
            }
        }

        /// <summary>Joins a LAN host by address ("192.168.1.20" or "192.168.1.20:7777"). Empty means this machine.</summary>
        public async Task<bool> JoinLan(string address)
        {
            if (!TryParseAddress(address, out string host, out ushort port))
            {
                LastError = "Enter the host's address, like 192.168.1.20 or 192.168.1.20:7777.";
                return false;
            }

            if (!await BeginStart()) return false;
            try
            {
                var nm = NetworkManager.Singleton;
                var transport = nm != null ? nm.GetComponent<UnityTransport>() : null;
                if (transport == null) return Fail("Networking is not set up in this scene.");

                transport.SetConnectionData(host, port);
                if (!nm.StartClient()) return Fail($"Could not start connecting to {host}:{port}.");

                IsLan = true;
                InviteText = $"{host}:{port}";
                BeginConnecting();
                return true;
            }
            finally
            {
                busy = false;
            }
        }

        /// <summary>
        /// Accepts "host", "host:port" or nothing (this machine). Only dotted IPv4 addresses and "localhost"
        /// are taken, because the transport does not resolve names.
        /// </summary>
        public static bool TryParseAddress(string input, out string host, out ushort port)
        {
            host = "127.0.0.1";
            port = DefaultPort;
            input = (input ?? string.Empty).Trim();
            if (input.Length == 0) return true;

            string hostPart = input;
            int colon = input.LastIndexOf(':');
            if (colon >= 0)
            {
                hostPart = input.Substring(0, colon);
                if (!ushort.TryParse(input.Substring(colon + 1), out port) || port == 0) return false;
            }

            if (string.Equals(hostPart, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                host = "127.0.0.1";
                return true;
            }

            if (!IPAddress.TryParse(hostPart, out IPAddress parsed) || parsed.AddressFamily != AddressFamily.InterNetwork) return false;
            host = parsed.ToString();
            return true;
        }

        public const int MaxPlayers = 10;

        /// <summary>
        /// Server: turns away an eleventh player, and puts someone who joins mid-round straight into the
        /// lobby room so they never stand in the arena, even for a frame.
        /// </summary>
        private static void ApproveConnection(NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            var nm = NetworkManager.Singleton;
            bool isHost = nm != null && request.ClientNetworkId == NetworkManager.ServerClientId;
            if (!isHost && nm != null && nm.ConnectedClientsIds.Count >= MaxPlayers)
            {
                response.Approved = false;
                response.Reason = $"The session is full ({MaxPlayers} players).";
                return;
            }

            response.Approved = true;
            response.CreatePlayerObject = true;
            response.Pending = false;

            MatchManager match = MatchManager.Instance;
            if (match != null && match.IsSpawned && match.CurrentState != MatchState.WaitingForPlayers)
            {
                response.Position = MatchManager.GetParkingPosition(request.ClientNetworkId);
                response.Rotation = Quaternion.identity;
            }
        }

        private async Task<bool> BeginStart()
        {
            LastError = string.Empty;
            if (busy || State != SessionState.Offline)
            {
                LastError = "Already connecting or in a session.";
                return false;
            }

            var nm = NetworkManager.Singleton;
            if (nm == null)
            {
                LastError = "Networking is not set up in this scene.";
                return false;
            }

            busy = true;
            leavingOnPurpose = false;
            Hook();
            if (RelayManager.Instance != null)
            {
                RelayManager.Instance.OnStatusMessageChanged -= HandleRelayStatus;
                RelayManager.Instance.OnStatusMessageChanged += HandleRelayStatus;
            }

            // A previous session may still be shutting down.
            float giveUp = Time.unscaledTime + 5f;
            while (nm != null && (nm.ShutdownInProgress || nm.IsListening) && Time.unscaledTime < giveUp)
            {
                await Task.Yield();
            }

            if (nm == null || nm.IsListening)
            {
                busy = false;
                LastError = "The previous session is still closing. Try again in a moment.";
                return false;
            }

            // Both sides must agree on this flag, so it is set for hosts and clients alike.
            nm.NetworkConfig.ConnectionApproval = true;
            nm.ConnectionApprovalCallback = ApproveConnection;
            return true;
        }

        private void BeginConnecting()
        {
            connectDeadline = Time.unscaledTime + ConnectTimeoutSeconds;
            SetState(SessionState.Connecting);
            Status("Connecting to the host...");
        }

        private bool Fail(string message)
        {
            LastError = message;
            InviteText = string.Empty;
            var nm = NetworkManager.Singleton;
            if (nm != null && (nm.IsListening || nm.IsClient)) nm.Shutdown();
            SetState(SessionState.Offline);
            return false;
        }

        private string DescribeRelayFailure(string fallback)
        {
            // RelayManager reports the specific reason ("Invalid Code...", "Auth Error...") through its status event.
            if (string.IsNullOrEmpty(lastRelayStatus)) return fallback;
            string lower = lastRelayStatus.ToLowerInvariant();
            bool looksLikeError = lower.Contains("error") || lower.Contains("invalid") || lower.Contains("fail") || lower.Contains("not found");
            return looksLikeError ? lastRelayStatus : fallback;
        }

        private void HandleRelayStatus(string message)
        {
            lastRelayStatus = message ?? string.Empty;
            if (busy) Status(lastRelayStatus);
        }

        private static void Status(string message) => OnStatus?.Invoke(message);

        // ───────────────────────────── Leaving ─────────────────────────────

        /// <summary>Leaves the lobby or match on purpose. A host leaving ends it for everyone.</summary>
        public void Leave()
        {
            var nm = NetworkManager.Singleton;
            if (State == SessionState.Offline && (nm == null || !nm.IsListening)) return;

            leavingOnPurpose = true;
            if (nm != null && (nm.IsListening || nm.IsClient)) nm.Shutdown();
            End(null);
        }

        public static void QuitGame()
        {
            if (Instance != null) Instance.Leave();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void End(string message)
        {
            if (State == SessionState.Offline && message == null && !leavingOnPurpose) return;

            var nm = NetworkManager.Singleton;
            if (nm != null && (nm.IsListening || nm.IsClient) && !nm.ShutdownInProgress) nm.Shutdown();

            bool wasInSession = State != SessionState.Offline;
            InviteText = string.Empty;
            CleanUpLocalState();
            SetState(SessionState.Offline);

            if (wasInSession || message != null)
            {
                Debug.Log($"[SessionManager] Session ended. {(message ?? "Left on purpose.")}");
                OnSessionEnded?.Invoke(leavingOnPurpose ? null : message);
            }
            leavingOnPurpose = false;
        }

        /// <summary>Things one session must not leave behind for the next: held input, a spectated viewpoint, the god camera.</summary>
        private static void CleanUpLocalState()
        {
            GameInput.Clear();
            PlayerVisibilityManager.SetLocalViewpoint(null);

            var follow = HunterVsHider.Cameras.CameraFollow.Instance;
            if (follow != null)
            {
                follow.SetGodView(false);
                follow.SetTarget(null);
            }
        }

        // ───────────────────────────── NetworkManager events ─────────────────────────────

        private void Hook()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || ReferenceEquals(nm, hooked)) return;

            Unhook();
            hooked = nm;
            nm.OnClientConnectedCallback += HandleClientConnected;
            nm.OnClientDisconnectCallback += HandleClientDisconnected;
            nm.OnClientStopped += HandleClientStopped;
            nm.OnServerStopped += HandleServerStopped;
            nm.OnTransportFailure += HandleTransportFailure;
        }

        private void Unhook()
        {
            if (hooked != null)
            {
                hooked.OnClientConnectedCallback -= HandleClientConnected;
                hooked.OnClientDisconnectCallback -= HandleClientDisconnected;
                hooked.OnClientStopped -= HandleClientStopped;
                hooked.OnServerStopped -= HandleServerStopped;
                hooked.OnTransportFailure -= HandleTransportFailure;
            }
            hooked = null;
        }

        private void HandleClientConnected(ulong clientId)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || clientId != nm.LocalClientId) return;

            if (State == SessionState.Offline)
            {
                // Started by something other than this class (a test driving NetworkManager directly).
                IsLan = true;
                InviteText = string.Empty;
            }
            SetState(SessionState.Online);
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.IsServer) return;          // the host hears about other people leaving here
            if (clientId != nm.LocalClientId) return;
            EndFromNetwork(nm);
        }

        private void HandleClientStopped(bool wasHost)
        {
            if (wasHost) return;                             // HandleServerStopped covers the host
            EndFromNetwork(NetworkManager.Singleton);
        }

        private void HandleServerStopped(bool wasHost)
        {
            if (State == SessionState.Offline) return;
            End(leavingOnPurpose ? null : "The session was closed.");
        }

        private void HandleTransportFailure()
        {
            if (State == SessionState.Offline) return;
            End("The network connection failed.");
        }

        private void EndFromNetwork(NetworkManager nm)
        {
            if (State == SessionState.Offline) return;
            if (leavingOnPurpose)
            {
                End(null);
                return;
            }

            string reason = nm != null ? nm.DisconnectReason : null;
            string message;
            if (!string.IsNullOrEmpty(reason))
            {
                // NGO's own wording for the common case is terse; say it in the game's words.
                message = reason.IndexOf("shutting down", System.StringComparison.OrdinalIgnoreCase) >= 0
                    ? "The host ended the session."
                    : reason;
            }
            else if (State == SessionState.Connecting)
            {
                message = "Could not connect to the host. Check the code or address and try again.";
            }
            else
            {
                message = "The host ended the session, or the connection was lost.";
            }
            End(message);
        }

        private void SetState(SessionState newState)
        {
            if (State == newState) return;
            State = newState;
            OnStateChanged?.Invoke(newState);
        }

        // ───────────────────────────── Helpers ─────────────────────────────

        private static bool IsAlphanumeric(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                if (!char.IsLetterOrDigit(value[i]) || value[i] > 127) return false;
            }
            return true;
        }

        /// <summary>This machine's address on the local network, for the host to read out. Falls back to loopback.</summary>
        public static string GetLocalAddress()
        {
            try
            {
                // No packet is sent: connecting a UDP socket only makes the OS pick the outgoing interface.
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    socket.Connect("10.255.255.255", 9);
                    if (socket.LocalEndPoint is IPEndPoint endPoint) return endPoint.Address.ToString();
                }
            }
            catch (Exception)
            {
                // No network: fall through.
            }
            return "127.0.0.1";
        }
    }
}
