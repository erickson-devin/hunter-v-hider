using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace HunterVsHider.UI
{
    /// <summary>
    /// Shared builders for the runtime-built screens (menus, lobby, HUD, chat, pause, settings), so they look
    /// alike and nobody copies canvas and text setup again. Everything is created in code: no prefabs, no
    /// scene objects. Sizes are in the 1920x1080 reference space the canvases scale from.
    /// </summary>
    public static class UIKit
    {
        public static readonly Color Backdrop = new Color(0.02f, 0.03f, 0.05f, 0.82f);
        public static readonly Color PanelColor = new Color(0.07f, 0.08f, 0.11f, 0.94f);
        public static readonly Color PanelLight = new Color(0.13f, 0.15f, 0.2f, 1f);
        public static readonly Color ButtonColor = new Color(0.2f, 0.24f, 0.32f, 1f);
        public static readonly Color Accent = new Color(0.16f, 0.45f, 0.95f, 1f);
        public static readonly Color Danger = new Color(0.8f, 0.22f, 0.22f, 1f);
        public static readonly Color Good = new Color(0.3f, 0.85f, 0.5f, 1f);
        public static readonly Color Warning = new Color(1f, 0.7f, 0.35f, 1f);
        public static readonly Color TextColor = Color.white;
        public static readonly Color TextDim = new Color(0.68f, 0.71f, 0.78f, 1f);
        public static readonly Color PoliceColor = new Color(0.35f, 0.6f, 1f, 1f);
        public static readonly Color AssassinColor = new Color(0.95f, 0.25f, 0.3f, 1f);

        public static readonly Vector2 Centre = new Vector2(0.5f, 0.5f);

        /// <summary>
        /// A Screen Space - Overlay canvas scaled from 1920x1080. Pass interactive = true when it has buttons
        /// or fields (adds a GraphicRaycaster and makes sure an EventSystem exists).
        /// Sort orders in use: MiniMap 50, lobby 60, PoliceLoadout 100, Prep 110, HUD 150, kill feed 160, chat 320,
        /// pings 300, Spectator 350, PrepTimer 400, MatchResults 500, main menu 600, pause 700,
        /// settings 800, session messages 900.
        /// </summary>
        public static Canvas CreateCanvas(string name, Transform parent, int sortingOrder, bool interactive)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            if (parent != null) go.transform.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            if (interactive)
            {
                go.AddComponent<GraphicRaycaster>();
                EnsureEventSystem();
            }
            return canvas;
        }

        /// <summary>uGUI needs one EventSystem. The scene has one; this covers the case where it does not.</summary>
        public static void EnsureEventSystem()
        {
            if (EventSystem.current != null || Object.FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            Object.DontDestroyOnLoad(go);
        }

        /// <summary>Anchors, pivots and sizes an element around one anchor point. Returns its RectTransform.</summary>
        public static RectTransform Place(Component element, Vector2 anchor, Vector2 anchoredPosition, Vector2 size)
        {
            var rect = (RectTransform)element.transform;
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;
            return rect;
        }

        /// <summary>Like Place, but with the pivot in the element's centre whatever the anchor.</summary>
        public static RectTransform PlaceCentred(Component element, Vector2 anchor, Vector2 anchoredPosition, Vector2 size)
        {
            var rect = Place(element, anchor, anchoredPosition, size);
            rect.pivot = Centre;
            return rect;
        }

        /// <summary>Makes an element fill its parent, inset by a margin.</summary>
        public static RectTransform Stretch(Component element, float margin = 0f)
        {
            var rect = (RectTransform)element.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = Centre;
            rect.offsetMin = new Vector2(margin, margin);
            rect.offsetMax = new Vector2(-margin, -margin);
            return rect;
        }

        /// <summary>A flat coloured rectangle. Blocks clicks behind it when blocksRaycasts is true.</summary>
        public static Image CreatePanel(string name, Transform parent, Color color, bool blocksRaycasts = true)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = blocksRaycasts;
            return image;
        }

        /// <summary>A full-screen dim layer behind a modal. It swallows clicks.</summary>
        public static Image CreateBackdrop(Transform parent)
        {
            var image = CreatePanel("Backdrop", parent, Backdrop, true);
            Stretch(image);
            return image;
        }

        public static TextMeshProUGUI CreateText(string name, Transform parent, string text, float size,
            TextAlignmentOptions alignment = TextAlignmentOptions.Center, FontStyles style = FontStyles.Normal)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var label = go.AddComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) label.font = TMP_Settings.defaultFontAsset;
            label.text = text ?? string.Empty;
            label.fontSize = size;
            label.fontStyle = style;
            label.alignment = alignment;
            label.color = TextColor;
            label.raycastTarget = false;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }

        /// <summary>A button with a centred label, 320x56 unless resized with Place.</summary>
        public static Button CreateButton(string name, Transform parent, string label, UnityAction onClick, Color? color = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color ?? ButtonColor;
            ((RectTransform)go.transform).sizeDelta = new Vector2(320f, 56f);

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.2f, 1.2f, 1.2f, 1f);
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.5f);
            colors.fadeDuration = 0.06f;
            button.colors = colors;
            // Keyboard focus would make Space or Enter press the last-clicked button during play.
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            if (onClick != null) button.onClick.AddListener(onClick);

            var text = CreateText("Label", go.transform, label, 24f, TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(text, 6f);
            return button;
        }

        /// <summary>Changes the caption of a button made by CreateButton.</summary>
        public static void SetLabel(Button button, string label)
        {
            if (button == null) return;
            var text = button.GetComponentInChildren<TextMeshProUGUI>(true);
            if (text != null) text.text = label;
        }

        /// <summary>A single-line text field, 420x52 unless resized with Place.</summary>
        public static TMP_InputField CreateInputField(string name, Transform parent, string placeholder, int characterLimit)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var background = go.GetComponent<Image>();
            background.color = PanelLight;
            ((RectTransform)go.transform).sizeDelta = new Vector2(420f, 52f);

            var viewport = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
            viewport.transform.SetParent(go.transform, false);
            var viewportRect = (RectTransform)viewport.transform;
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = new Vector2(14f, 6f);
            viewportRect.offsetMax = new Vector2(-14f, -6f);

            var hint = CreateText("Placeholder", viewport.transform, placeholder, 24f, TextAlignmentOptions.MidlineLeft, FontStyles.Italic);
            hint.color = new Color(TextDim.r, TextDim.g, TextDim.b, 0.6f);
            hint.textWrappingMode = TextWrappingModes.NoWrap;
            Stretch(hint);

            var text = CreateText("Text", viewport.transform, string.Empty, 24f, TextAlignmentOptions.MidlineLeft);
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            Stretch(text);

            var field = go.AddComponent<TMP_InputField>();
            field.targetGraphic = background;
            field.textViewport = viewportRect;
            field.textComponent = text;
            field.placeholder = hint;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.characterLimit = characterLimit;
            field.richText = false;
            field.navigation = new Navigation { mode = Navigation.Mode.None };
            if (TMP_Settings.defaultFontAsset != null) field.fontAsset = TMP_Settings.defaultFontAsset;
            field.pointSize = 24f;
            return field;
        }

        /// <summary>A horizontal slider, 360x28 unless resized with Place.</summary>
        public static Slider CreateSlider(string name, Transform parent, float min, float max, float value, UnityAction<float> onChanged)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            ((RectTransform)go.transform).sizeDelta = new Vector2(360f, 28f);

            var track = CreatePanel("Track", go.transform, PanelLight, true);
            var trackRect = track.rectTransform;
            trackRect.anchorMin = new Vector2(0f, 0.35f);
            trackRect.anchorMax = new Vector2(1f, 0.65f);
            trackRect.offsetMin = trackRect.offsetMax = Vector2.zero;

            var fillArea = new GameObject("FillArea", typeof(RectTransform));
            fillArea.transform.SetParent(go.transform, false);
            var fillAreaRect = (RectTransform)fillArea.transform;
            fillAreaRect.anchorMin = new Vector2(0f, 0.35f);
            fillAreaRect.anchorMax = new Vector2(1f, 0.65f);
            fillAreaRect.offsetMin = new Vector2(0f, 0f);
            fillAreaRect.offsetMax = new Vector2(-12f, 0f);

            var fill = CreatePanel("Fill", fillArea.transform, Accent, false);
            fill.rectTransform.sizeDelta = Vector2.zero;

            var handleArea = new GameObject("HandleArea", typeof(RectTransform));
            handleArea.transform.SetParent(go.transform, false);
            var handleAreaRect = (RectTransform)handleArea.transform;
            handleAreaRect.anchorMin = Vector2.zero;
            handleAreaRect.anchorMax = Vector2.one;
            handleAreaRect.offsetMin = new Vector2(12f, 0f);
            handleAreaRect.offsetMax = new Vector2(-12f, 0f);

            var handle = CreatePanel("Handle", handleArea.transform, Color.white, true);
            handle.rectTransform.sizeDelta = new Vector2(24f, 0f);

            var slider = go.AddComponent<Slider>();
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            slider.SetValueWithoutNotify(value);
            if (onChanged != null) slider.onValueChanged.AddListener(onChanged);
            return slider;
        }

        /// <summary>
        /// A "label   &lt; value &gt;" row for picking one of a few options (resolution, quality, map size).
        /// Returns the value text; the caller keeps the index and updates the text from onStep(-1 / +1).
        /// The row is 620x52 unless resized with Place.
        /// </summary>
        public static TextMeshProUGUI CreateStepper(string name, Transform parent, string label, UnityAction<int> onStep,
            out Button previous, out Button next)
        {
            var row = new GameObject(name, typeof(RectTransform));
            row.transform.SetParent(parent, false);
            ((RectTransform)row.transform).sizeDelta = new Vector2(620f, 52f);

            var caption = CreateText("Caption", row.transform, label, 24f, TextAlignmentOptions.MidlineLeft);
            caption.color = TextDim;
            var captionRect = caption.rectTransform;
            captionRect.anchorMin = new Vector2(0f, 0f);
            captionRect.anchorMax = new Vector2(0.4f, 1f);
            captionRect.offsetMin = captionRect.offsetMax = Vector2.zero;

            previous = CreateButton("Previous", row.transform, "<", () => onStep?.Invoke(-1));
            PlaceCentred(previous, new Vector2(0.45f, 0.5f), Vector2.zero, new Vector2(48f, 46f));
            next = CreateButton("Next", row.transform, ">", () => onStep?.Invoke(1));
            PlaceCentred(next, new Vector2(0.96f, 0.5f), Vector2.zero, new Vector2(48f, 46f));

            var value = CreateText("Value", row.transform, string.Empty, 24f, TextAlignmentOptions.Center, FontStyles.Bold);
            var valueRect = value.rectTransform;
            valueRect.anchorMin = new Vector2(0.5f, 0f);
            valueRect.anchorMax = new Vector2(0.91f, 1f);
            valueRect.offsetMin = valueRect.offsetMax = Vector2.zero;
            return value;
        }

        /// <summary>True while a text field has keyboard focus, so hotkeys should not fire.</summary>
        public static bool IsTypingInField()
        {
            var es = EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return false;
            var field = es.currentSelectedGameObject.GetComponent<TMP_InputField>();
            return field != null && field.isFocused;
        }

        /// <summary>True when the mouse is over any uGUI element that takes clicks.</summary>
        public static bool IsPointerOverUI()
        {
            return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        }
    }
}
