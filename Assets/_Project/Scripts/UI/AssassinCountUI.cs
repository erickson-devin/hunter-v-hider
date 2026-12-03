using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using HunterVsHider.Managers;

namespace HunterVsHider.UI
{
    /// <summary>
    /// Lobby control for how many Assassins the next round has. The host changes it with the - / + buttons;
    /// everyone else sees the value. The limit is half the players in the lobby, so the panel also shows
    /// what the round will really use right now. Builds its own overlay canvas at runtime.
    /// </summary>
    public class AssassinCountUI : MonoBehaviour
    {
        private static AssassinCountUI _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || Object.FindAnyObjectByType<AssassinCountUI>() != null) return;
            new GameObject("_AssassinCountUI").AddComponent<AssassinCountUI>();
        }

        private GameObject root;
        private TextMeshProUGUI valueText;
        private TextMeshProUGUI noteText;
        private Button minusButton;
        private Button plusButton;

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
            var nm = NetworkManager.Singleton;
            bool show = mm != null && mm.IsSpawned && nm != null && nm.IsListening &&
                        mm.CurrentState == MatchState.WaitingForPlayers;

            if (root.activeSelf != show) root.SetActive(show);
            if (!show) return;

            int requested = mm.requestedAssassinCount.Value;
            int players = mm.ConnectedPlayerCount;
            int limit = MatchManager.MaxAssassinsFor(players);
            int effective = mm.EffectiveAssassinCount;
            bool isHost = nm.IsServer;

            valueText.text = requested.ToString();
            minusButton.interactable = isHost && requested > 1;
            plusButton.interactable = isHost && requested < MatchManager.MaxAssassins;
            minusButton.gameObject.SetActive(isHost);
            plusButton.gameObject.SetActive(isHost);

            if (requested > limit)
            {
                noteText.text = $"Only {effective} with {players} player{(players == 1 ? "" : "s")} (max half the lobby)";
                noteText.color = new Color(1f, 0.7f, 0.35f);
            }
            else
            {
                noteText.text = isHost ? "Up to half the lobby" : "Set by the host";
                noteText.color = new Color(0.7f, 0.72f, 0.78f);
            }
        }

        private void Change(int delta)
        {
            var mm = MatchManager.Instance;
            if (mm == null || !mm.IsSpawned || !mm.IsServer) return;
            mm.ServerSetAssassinCount(mm.requestedAssassinCount.Value + delta);
        }

        private void BuildUI()
        {
            var canvasGo = new GameObject("Canvas_AssassinCount", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60; // Just above the lobby canvas (50), below the main menu (200).
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            root = canvasGo;

            var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panelGo.transform.SetParent(canvasGo.transform, false);
            var panel = panelGo.GetComponent<Image>();
            panel.color = new Color(0.06f, 0.07f, 0.09f, 0.88f);
            var panelRect = panel.rectTransform;
            panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 0f);
            panelRect.pivot = new Vector2(0.5f, 0f);
            panelRect.anchoredPosition = new Vector2(0f, 28f);
            panelRect.sizeDelta = new Vector2(440f, 120f);

            var heading = CreateText("Heading", panelGo.transform, 22f, new Vector2(0f, 38f), new Vector2(420f, 30f));
            heading.text = "ASSASSINS";
            heading.color = new Color(0.8f, 0.8f, 0.8f);

            valueText = CreateText("Value", panelGo.transform, 44f, new Vector2(0f, -2f), new Vector2(120f, 54f));
            noteText = CreateText("Note", panelGo.transform, 18f, new Vector2(0f, -42f), new Vector2(430f, 26f));
            noteText.fontStyle = FontStyles.Normal;

            minusButton = CreateButton("Minus", panelGo.transform, "-", new Vector2(-90f, -2f));
            minusButton.onClick.AddListener(() => Change(-1));
            plusButton = CreateButton("Plus", panelGo.transform, "+", new Vector2(90f, -2f));
            plusButton.onClick.AddListener(() => Change(1));
        }

        private static Button CreateButton(string name, Transform parent, string label, Vector2 position)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = new Color(0.22f, 0.25f, 0.32f, 1f);
            var rect = image.rectTransform;
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(52f, 46f);

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.45f);
            button.colors = colors;

            var text = CreateText("Label", go.transform, 34f, Vector2.zero, new Vector2(52f, 46f));
            text.text = label;
            return button;
        }

        private static TextMeshProUGUI CreateText(string name, Transform parent, float size, Vector2 position, Vector2 dimensions)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) text.font = TMP_Settings.defaultFontAsset;
            text.fontSize = size;
            text.fontStyle = FontStyles.Bold;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.raycastTarget = false;
            text.rectTransform.anchoredPosition = position;
            text.rectTransform.sizeDelta = dimensions;
            return text;
        }
    }
}
