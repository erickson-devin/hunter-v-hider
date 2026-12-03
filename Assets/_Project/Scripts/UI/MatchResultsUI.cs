using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using HunterVsHider.Managers;
using HunterVsHider.Player;

namespace HunterVsHider.UI
{
    /// <summary>
    /// End-of-round results overlay. Shown on every client while MatchManager is in MatchEnd:
    /// the winning side, why the round ended, VICTORY/DEFEAT for the local player, and a
    /// host-only "Return to Lobby" button that calls MatchManager.ReturnToLobby().
    /// Builds its own Screen Space - Overlay canvas at runtime, so no scene setup is needed.
    /// </summary>
    public class MatchResultsUI : MonoBehaviour
    {
        private static MatchResultsUI _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || Object.FindAnyObjectByType<MatchResultsUI>() != null) return;
            new GameObject("_MatchResultsUI").AddComponent<MatchResultsUI>();
        }

        private static readonly Color PoliceColor = new Color(0.35f, 0.6f, 1f);
        private static readonly Color AssassinColor = new Color(0.95f, 0.25f, 0.3f);
        private static readonly Color VictoryColor = new Color(0.35f, 1f, 0.55f);
        private static readonly Color DefeatColor = new Color(1f, 0.4f, 0.4f);

        private GameObject root;
        private TextMeshProUGUI titleText;
        private TextMeshProUGUI reasonText;
        private TextMeshProUGUI personalText;
        private TextMeshProUGUI footerText;
        private Button lobbyButton;

        private MatchManager subscribedManager;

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
            if (subscribedManager != null) subscribedManager.OnMatchStateChanged -= HandleMatchStateChanged;
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            // MatchManager is a scene NetworkBehaviour that may not be spawned when this bootstraps.
            if (subscribedManager == null && MatchManager.Instance != null)
            {
                subscribedManager = MatchManager.Instance;
                subscribedManager.OnMatchStateChanged += HandleMatchStateChanged;
            }

            bool shouldShow = subscribedManager != null
                              && subscribedManager.IsSpawned
                              && subscribedManager.CurrentState == MatchState.MatchEnd;

            if (root.activeSelf != shouldShow) root.SetActive(shouldShow);

            // Refresh while visible: the winner NetworkVariable can land a tick after the state change on clients.
            if (shouldShow) Refresh();
        }

        private void HandleMatchStateChanged(MatchState previous, MatchState current)
        {
            if (current == MatchState.MatchEnd) Refresh();
        }

        private void Refresh()
        {
            MatchWinner winner = subscribedManager.Winner;
            MatchEndReason reason = subscribedManager.EndReason;

            switch (winner)
            {
                case MatchWinner.Police:
                    titleText.text = "POLICE WIN";
                    titleText.color = PoliceColor;
                    break;
                case MatchWinner.Assassin:
                    titleText.text = "ASSASSIN WINS";
                    titleText.color = AssassinColor;
                    break;
                default:
                    titleText.text = "MATCH OVER";
                    titleText.color = Color.white;
                    break;
            }

            reasonText.text = DescribeReason(winner, reason);

            PlayerRole localRole = GetLocalRole();
            if (winner == MatchWinner.None || localRole == PlayerRole.Unassigned)
            {
                personalText.text = "";
            }
            else
            {
                bool won = (winner == MatchWinner.Police && localRole == PlayerRole.Police)
                           || (winner == MatchWinner.Assassin && localRole == PlayerRole.Assassin);
                personalText.text = won ? "VICTORY" : "DEFEAT";
                personalText.color = won ? VictoryColor : DefeatColor;
            }

            bool isHost = NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
            lobbyButton.gameObject.SetActive(isHost);
            footerText.gameObject.SetActive(!isHost);
        }

        private static string DescribeReason(MatchWinner winner, MatchEndReason reason)
        {
            if (reason == MatchEndReason.Disconnect)
            {
                return winner == MatchWinner.Police ? "The Assassin left the match." : "All Police left the match.";
            }
            if (reason == MatchEndReason.Elimination)
            {
                return winner == MatchWinner.Police ? "The Assassin was eliminated." : "All Police were eliminated.";
            }
            return "";
        }

        private static PlayerRole GetLocalRole()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.LocalClient == null || nm.LocalClient.PlayerObject == null) return PlayerRole.Unassigned;
            var state = nm.LocalClient.PlayerObject.GetComponent<PlayerNetworkState>();
            return state != null ? state.Role : PlayerRole.Unassigned;
        }

        private void OnReturnToLobbyClicked()
        {
            if (MatchManager.Instance != null) MatchManager.Instance.ReturnToLobby();
        }

        // ───────────────────────────── UI construction ─────────────────────────────

        private void BuildUI()
        {
            var canvasGo = new GameObject("Canvas_MatchResults", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            root = canvasGo;

            // Full-screen dim behind the panel.
            var dim = CreateImage("Dim", canvasGo.transform, new Color(0f, 0f, 0f, 0.65f));
            Stretch(dim.rectTransform);

            var panel = CreateImage("Panel", canvasGo.transform, new Color(0.06f, 0.07f, 0.09f, 0.95f));
            panel.rectTransform.sizeDelta = new Vector2(760f, 440f);

            titleText = CreateText("Title", panel.transform, 84f, FontStyles.Bold, new Vector2(0f, 120f), new Vector2(720f, 110f));
            reasonText = CreateText("Reason", panel.transform, 32f, FontStyles.Normal, new Vector2(0f, 40f), new Vector2(720f, 50f));
            reasonText.color = new Color(0.85f, 0.85f, 0.85f);
            personalText = CreateText("Personal", panel.transform, 48f, FontStyles.Bold, new Vector2(0f, -30f), new Vector2(720f, 60f));

            var buttonImage = CreateImage("Button_ReturnToLobby", panel.transform, new Color(0.15f, 0.35f, 0.75f, 1f));
            buttonImage.rectTransform.anchoredPosition = new Vector2(0f, -140f);
            buttonImage.rectTransform.sizeDelta = new Vector2(360f, 70f);
            lobbyButton = buttonImage.gameObject.AddComponent<Button>();
            lobbyButton.targetGraphic = buttonImage;
            lobbyButton.onClick.AddListener(OnReturnToLobbyClicked);
            var label = CreateText("Label", buttonImage.transform, 30f, FontStyles.Bold, Vector2.zero, Vector2.zero);
            Stretch(label.rectTransform);
            label.text = "RETURN TO LOBBY";

            footerText = CreateText("WaitingForHost", panel.transform, 26f, FontStyles.Italic, new Vector2(0f, -140f), new Vector2(720f, 50f));
            footerText.color = new Color(0.7f, 0.7f, 0.7f);
            footerText.text = "Waiting for the host to return to the lobby...";
        }

        private static Image CreateImage(string name, Transform parent, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color;
            return image;
        }

        private static TextMeshProUGUI CreateText(string name, Transform parent, float size, FontStyles style, Vector2 position, Vector2 dimensions)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) text.font = TMP_Settings.defaultFontAsset;
            text.fontSize = size;
            text.fontStyle = style;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.raycastTarget = false;
            var rect = text.rectTransform;
            rect.anchoredPosition = position;
            rect.sizeDelta = dimensions;
            return text;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
