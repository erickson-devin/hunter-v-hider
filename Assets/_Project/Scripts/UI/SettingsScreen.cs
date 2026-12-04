using TMPro;
using UnityEngine;
using UnityEngine.UI;
using HunterVsHider.Managers;

namespace HunterVsHider.UI
{
    /// <summary>
    /// The settings modal: master volume, resolution, display mode, quality, and a list of the fixed controls.
    /// Opened from the main menu and the pause menu with SettingsScreen.Open(). Builds its own canvas at
    /// runtime and draws above both. Values live in GameSettings and apply as they change. Local only.
    /// </summary>
    public class SettingsScreen : MonoBehaviour
    {
        private const string InputOwner = "settings";
        private const int SortingOrder = 800;

        private static SettingsScreen _instance;
        private static bool _quitting;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
            _quitting = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            EnsureInstance();
        }

        public static bool IsOpen => _instance != null && _instance.isOpen;

        public static void Open()
        {
            if (!EnsureInstance()) return;
            _instance.Show();
        }

        public static void Close()
        {
            if (_instance != null) _instance.Hide();
        }

        private static bool EnsureInstance()
        {
            if (_instance != null) return true;
            if (_quitting) return false;

            _instance = FindAnyObjectByType<SettingsScreen>();
            if (_instance != null) return true;

            var go = new GameObject("_SettingsScreen");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<SettingsScreen>();
            return _instance != null;
        }

        private GameObject root;
        private bool isOpen;
        private int openedFrame = -1;

        private Slider volumeSlider;
        private TextMeshProUGUI volumeValue;
        private TextMeshProUGUI resolutionValue;
        private TextMeshProUGUI displayModeValue;
        private TextMeshProUGUI qualityValue;
        private Button resolutionPrevious;
        private Button resolutionNext;
        private Button qualityPrevious;
        private Button qualityNext;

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
            SessionManager.OnSessionEnded += HandleSessionEnded;
        }

        private void OnDestroy()
        {
            SessionManager.OnSessionEnded -= HandleSessionEnded;
            if (isOpen)
            {
                isOpen = false;
                GameInput.SetBlocked(InputOwner, false);
            }
            if (_instance == this) _instance = null;
        }

        private void OnApplicationQuit()
        {
            _quitting = true;
        }

        private void Update()
        {
            if (!isOpen) return;

            if (Input.GetKeyDown(KeyCode.Escape) && openedFrame != Time.frameCount)
            {
                Hide();
                return;
            }

            // Something else may have cleared every block while this is still up.
            if (!GameInput.IsBlockedBy(InputOwner)) GameInput.SetBlocked(InputOwner, true);
        }

        private void HandleSessionEnded(string message)
        {
            Hide();
        }

        private void Show()
        {
            if (root == null) return;
            GameSettings.RefreshResolutionOptions();
            Refresh();
            if (isOpen) return;

            isOpen = true;
            openedFrame = Time.frameCount;
            root.SetActive(true);
            GameInput.SetBlocked(InputOwner, true);
        }

        private void Hide()
        {
            if (!isOpen) return;
            isOpen = false;
            if (root != null) root.SetActive(false);
            GameInput.SetBlocked(InputOwner, false);
            GameSettings.Save();
        }

        // ───────────────────────────── Changes ─────────────────────────────

        private void HandleVolumeChanged(float value)
        {
            GameSettings.MasterVolume = value;
            RefreshVolumeText();
        }

        private void HandleResolutionStep(int direction)
        {
            GameSettings.StepResolution(direction);
            Refresh();
        }

        private void HandleDisplayModeStep(int direction)
        {
            GameSettings.Fullscreen = !GameSettings.Fullscreen;
            Refresh();
        }

        private void HandleQualityStep(int direction)
        {
            int count = GameSettings.QualityNames.Length;
            if (count == 0) return;
            int next = Mathf.Clamp(GameSettings.QualityLevel + direction, 0, count - 1);
            if (next != GameSettings.QualityLevel) GameSettings.QualityLevel = next;
            Refresh();
        }

        private void Refresh()
        {
            if (volumeSlider == null) return;

            volumeSlider.SetValueWithoutNotify(GameSettings.MasterVolume);
            RefreshVolumeText();

            var resolution = GameSettings.Resolution;
            resolutionValue.text = $"{resolution.x} x {resolution.y}";
            resolutionPrevious.interactable = GameSettings.CanStepResolution(-1);
            resolutionNext.interactable = GameSettings.CanStepResolution(1);

            displayModeValue.text = GameSettings.Fullscreen ? "Fullscreen" : "Windowed";

            string[] names = GameSettings.QualityNames;
            int level = GameSettings.QualityLevel;
            qualityValue.text = level >= 0 && level < names.Length ? names[level] : "-";
            qualityPrevious.interactable = level > 0;
            qualityNext.interactable = level < names.Length - 1;
        }

        private void RefreshVolumeText()
        {
            volumeValue.text = $"{Mathf.RoundToInt(GameSettings.MasterVolume * 100f)}%";
        }

        // ───────────────────────────── Layout ─────────────────────────────

        private void BuildUI()
        {
            var canvas = UIKit.CreateCanvas("Canvas_Settings", transform, SortingOrder, true);
            root = canvas.gameObject;

            UIKit.CreateBackdrop(root.transform);

            var panel = UIKit.CreatePanel("Panel", root.transform, UIKit.PanelColor);
            UIKit.PlaceCentred(panel, UIKit.Centre, Vector2.zero, new Vector2(760f, 800f));
            Transform content = panel.transform;
            var top = new Vector2(0.5f, 1f);

            var title = UIKit.CreateText("Title", content, "SETTINGS", 40f, TextAlignmentOptions.Center, FontStyles.Bold);
            UIKit.Place(title, top, new Vector2(0f, -28f), new Vector2(700f, 56f));

            BuildVolumeRow(content, top, -112f);

            resolutionValue = UIKit.CreateStepper("Row_Resolution", content, "Resolution", HandleResolutionStep,
                out resolutionPrevious, out resolutionNext);
            UIKit.Place(resolutionValue.transform.parent, top, new Vector2(0f, -174f), new Vector2(620f, 52f));

            displayModeValue = UIKit.CreateStepper("Row_DisplayMode", content, "Display mode", HandleDisplayModeStep,
                out _, out _);
            UIKit.Place(displayModeValue.transform.parent, top, new Vector2(0f, -236f), new Vector2(620f, 52f));

            qualityValue = UIKit.CreateStepper("Row_Quality", content, "Quality", HandleQualityStep,
                out qualityPrevious, out qualityNext);
            UIKit.Place(qualityValue.transform.parent, top, new Vector2(0f, -298f), new Vector2(620f, 52f));

            if (Application.isEditor)
            {
                var note = UIKit.CreateText("EditorNote", content,
                    "Resolution and display mode changes apply in a built game.", 18f,
                    TextAlignmentOptions.Center, FontStyles.Italic);
                note.color = UIKit.Warning;
                UIKit.Place(note, top, new Vector2(0f, -356f), new Vector2(660f, 28f));
            }

            var controlsTitle = UIKit.CreateText("ControlsTitle", content, "CONTROLS", 22f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UIKit.Place(controlsTitle, top, new Vector2(0f, -398f), new Vector2(620f, 32f));

            var left = CreateControlsText("Controls_Left", content,
                Binding("Move", "WASD") + "\n" +
                Binding("Sprint", "Shift") + "\n" +
                Binding("Aim", "Mouse") + "\n" +
                Binding("Fire", "LMB") + "\n" +
                Binding("Look ahead", "RMB"));
            UIKit.Place(left, top, new Vector2(-155f, -436f), new Vector2(310f, 150f));

            var right = CreateControlsText("Controls_Right", content,
                Binding("Weapons", "1 / 2 / 3") + "\n" +
                Binding("Reload", "R") + "\n" +
                Binding("Chat", "Enter") + "\n" +
                Binding("Menu", "Esc") + "\n" +
                Binding("Kit", "Tab"));
            UIKit.Place(right, top, new Vector2(155f, -436f), new Vector2(310f, 150f));

            var prep = CreateControlsText("Controls_Prep", content,
                "Prep (Assassin):  " +
                Binding("tripwire", "Q") + ",  " +
                Binding("snare", "E") + ",  " +
                Binding("remove", "X") + ",  " +
                Binding("drag crates", "LMB") + ",  " +
                Binding("rotate", "R"));
            UIKit.Place(prep, top, new Vector2(0f, -592f), new Vector2(620f, 64f));

            var close = UIKit.CreateButton("Button_Close", content, "Close", Hide, UIKit.Accent);
            UIKit.Place(close, new Vector2(0.5f, 0f), new Vector2(0f, 32f), new Vector2(320f, 56f));
        }

        private void BuildVolumeRow(Transform parent, Vector2 anchor, float y)
        {
            // Same proportions as UIKit.CreateStepper, so the rows line up.
            var row = new GameObject("Row_MasterVolume", typeof(RectTransform));
            row.transform.SetParent(parent, false);
            UIKit.Place(row.transform, anchor, new Vector2(0f, y), new Vector2(620f, 52f));

            var caption = UIKit.CreateText("Caption", row.transform, "Master volume", 24f, TextAlignmentOptions.MidlineLeft);
            caption.color = UIKit.TextDim;
            var captionRect = caption.rectTransform;
            captionRect.anchorMin = new Vector2(0f, 0f);
            captionRect.anchorMax = new Vector2(0.4f, 1f);
            captionRect.offsetMin = captionRect.offsetMax = Vector2.zero;

            volumeSlider = UIKit.CreateSlider("Slider", row.transform, 0f, 1f, GameSettings.MasterVolume, HandleVolumeChanged);
            UIKit.PlaceCentred(volumeSlider, new Vector2(0.63f, 0.5f), Vector2.zero, new Vector2(270f, 28f));

            volumeValue = UIKit.CreateText("Value", row.transform, string.Empty, 24f, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            var valueRect = volumeValue.rectTransform;
            valueRect.anchorMin = new Vector2(0.86f, 0f);
            valueRect.anchorMax = new Vector2(1f, 1f);
            valueRect.offsetMin = valueRect.offsetMax = Vector2.zero;
        }

        private static TextMeshProUGUI CreateControlsText(string name, Transform parent, string text)
        {
            var label = UIKit.CreateText(name, parent, text, 20f, TextAlignmentOptions.TopLeft);
            label.color = UIKit.TextDim;
            label.richText = true;
            label.overflowMode = TextOverflowModes.Overflow;
            return label;
        }

        private static string Binding(string action, string key)
        {
            return $"{action} <color=#FFFFFF><b>{key}</b></color>";
        }
    }
}
