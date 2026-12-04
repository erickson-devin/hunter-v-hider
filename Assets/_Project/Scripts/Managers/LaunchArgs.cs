using System;
using System.Collections;
using Unity.Collections;
using UnityEngine;
using HunterVsHider.Player;

namespace HunterVsHider.Managers
{
    /// <summary>
    /// Command-line switches for a built game, so a test or a shortcut can drop a player straight into a
    /// session without touching the menu. Everything goes through SessionManager, like the menu does.
    ///
    ///   -hvh-name "Some Name"     display name for this run (not saved)
    ///   -hvh-host                 host an online (Relay) session
    ///   -hvh-join ABC123          join an online session by code
    ///   -hvh-host-lan             host on this machine's network
    ///   -hvh-join-lan [address]   join a LAN host (this PC when the address is left out)
    ///   -hvh-ready                ready up in the lobby whenever possible (join only)
    ///   -hvh-profile name         separate online identity for this run (read by RelayManager); use it
    ///                             when two copies run on one PC
    ///   -hvh-relay-transport udp  Relay connection type for this run (udp or dtls; read by RelayManager)
    ///
    /// Example: HunterVsHider.exe -hvh-name Bot -hvh-join-lan 127.0.0.1 -hvh-ready -screen-fullscreen 0
    /// </summary>
    public class LaunchArgs : MonoBehaviour
    {
        private string runName;
        private bool autoReady;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Application.isEditor) return;

            string[] args = Environment.GetCommandLineArgs();
            bool any = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith("-hvh-", StringComparison.OrdinalIgnoreCase)) { any = true; break; }
            }
            if (!any) return;

            var go = new GameObject("_LaunchArgs");
            DontDestroyOnLoad(go);
            go.AddComponent<LaunchArgs>().StartCoroutine_Run(args);
        }

        private void StartCoroutine_Run(string[] args)
        {
            StartCoroutine(Run(args));
        }

        private IEnumerator Run(string[] args)
        {
            string action = null;
            string value = string.Empty;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i].ToLowerInvariant();
                string next = (i + 1 < args.Length && !args[i + 1].StartsWith("-")) ? args[i + 1] : string.Empty;
                switch (arg)
                {
                    case "-hvh-name": runName = PlayerProfile.Sanitize(next); break;
                    case "-hvh-ready": autoReady = true; break;
                    case "-hvh-host":
                    case "-hvh-host-lan":
                        action = arg;
                        break;
                    case "-hvh-join":
                    case "-hvh-join-lan":
                        action = arg;
                        value = next;
                        break;
                }
            }

            // Let the scene's own start-up (and the menu) settle first.
            yield return null;
            yield return null;

            SessionManager session = SessionManager.Instance;
            if (session != null && action != null)
            {
                switch (action)
                {
                    case "-hvh-host": _ = session.HostRelay(); break;
                    case "-hvh-host-lan": _ = session.HostLan(); break;
                    case "-hvh-join": _ = session.JoinRelay(value); break;
                    case "-hvh-join-lan": _ = session.JoinLan(value); break;
                }
            }

            // Name and ready are kept up for the whole run: the player object comes and goes with sessions.
            var wait = new WaitForSecondsRealtime(1.5f);
            while (true)
            {
                yield return wait;

                PlayerNetworkState local = PlayerNetworkState.Local;
                if (local == null || !local.IsSpawned) continue;

                if (!string.IsNullOrEmpty(runName) && local.DisplayName != runName)
                {
                    var name = new FixedString32Bytes();
                    name.CopyFromTruncated(runName);
                    local.SubmitNameServerRpc(name);
                }

                MatchManager match = MatchManager.Instance;
                bool inLobby = match != null && match.IsSpawned && match.CurrentState == MatchState.WaitingForPlayers;
                if (autoReady && inLobby && !local.IsReady && !session.IsHost)
                {
                    local.SetReadyServerRpc(true);
                }
            }
        }
    }
}
