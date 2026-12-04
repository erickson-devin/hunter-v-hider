using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using HunterVsHider.Managers;
using HunterVsHider.Player;

namespace HunterVsHider.UI
{
    /// <summary>
    /// Top-center PrepPhase countdown shown to every player. Reads MatchManager.PrepTimeRemaining,
    /// which comes from the server's prep end time, so all clients show the same clock.
    /// Builds its own Screen Space - Overlay canvas at runtime, so no scene setup is needed.
    /// </summary>
    public class PrepTimerUI : MonoBehaviour
    {
        private static PrepTimerUI _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || Object.FindAnyObjectByType<PrepTimerUI>() != null) return;
            new GameObject("_PrepTimerUI").AddComponent<PrepTimerUI>();
        }

        private const float WarningThresholdSeconds = 10f;
        private static readonly Color NormalColor = Color.white;
        private static readonly Color WarningColor = new Color(1f, 0.35f, 0.35f);

        private GameObject root;
        private TextMeshProUGUI headingText;
        private TextMeshProUGUI timeText;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            BuildUI();
            root.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            var mm = MatchManager.Instance;
            bool show = mm != null && mm.IsSpawned && mm.CurrentState == MatchState.PrepPhase;

            if (root.activeSelf != show) root.SetActive(show);
            if (!show) return;

            float remaining = mm.PrepTimeRemaining;
            int totalSeconds = Mathf.CeilToInt(remaining);
            timeText.text = $"{totalSeconds / 60}:{totalSeconds % 60:00}";
            timeText.color = remaining <= WarningThresholdSeconds ? WarningColor : NormalColor;

            headingText.text = GetLocalRole() == PlayerRole.Assassin
                ? "POLICE BREACH IN"
                : "BREACH IN";
        }

        private static PlayerRole GetLocalRole()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.LocalClient == null || nm.LocalClient.PlayerObject == null) return PlayerRole.Unassigned;
            var state = nm.LocalClient.PlayerObject.GetComponent<PlayerNetworkState>();
            return state != null ? state.Role : PlayerRole.Unassigned;
        }

        private void BuildUI()
        {
            // Sort order 400: below MatchResultsUI (500).
            Canvas canvas = UIKit.CreateCanvas("Canvas_PrepTimer", transform, 400, false);
            root = canvas.gameObject;

            Image panel = UIKit.CreatePanel("Panel", canvas.transform, new Color(0.06f, 0.07f, 0.09f, 0.85f), false);
            UIKit.Place(panel, new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(320f, 120f));

            headingText = UIKit.CreateText("Heading", panel.transform, string.Empty, 24f, TextAlignmentOptions.Center, FontStyles.Bold);
            headingText.color = new Color(0.8f, 0.8f, 0.8f);
            UIKit.PlaceCentred(headingText, UIKit.Centre, new Vector2(0f, 30f), new Vector2(300f, 36f));

            timeText = UIKit.CreateText("Time", panel.transform, string.Empty, 56f, TextAlignmentOptions.Center, FontStyles.Bold);
            UIKit.PlaceCentred(timeText, UIKit.Centre, new Vector2(0f, -16f), new Vector2(300f, 64f));
        }
    }
}
