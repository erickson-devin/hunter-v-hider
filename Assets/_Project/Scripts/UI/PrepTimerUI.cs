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
            var canvasGo = new GameObject("Canvas_PrepTimer", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 400; // Below MatchResultsUI (500).
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            root = canvasGo;

            var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panelGo.transform.SetParent(canvasGo.transform, false);
            var panel = panelGo.GetComponent<Image>();
            panel.color = new Color(0.06f, 0.07f, 0.09f, 0.85f);
            panel.raycastTarget = false;
            var panelRect = panel.rectTransform;
            panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 1f);
            panelRect.pivot = new Vector2(0.5f, 1f);
            panelRect.anchoredPosition = new Vector2(0f, -24f);
            panelRect.sizeDelta = new Vector2(320f, 120f);

            headingText = CreateText("Heading", panelGo.transform, 24f, FontStyles.Bold, new Vector2(0f, 30f), new Vector2(300f, 36f));
            headingText.color = new Color(0.8f, 0.8f, 0.8f);
            timeText = CreateText("Time", panelGo.transform, 56f, FontStyles.Bold, new Vector2(0f, -16f), new Vector2(300f, 64f));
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
            text.rectTransform.anchoredPosition = position;
            text.rectTransform.sizeDelta = dimensions;
            return text;
        }
    }
}
