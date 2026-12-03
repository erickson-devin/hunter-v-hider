using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HunterVsHider.UI
{
    /// <summary>
    /// Short-lived screen markers for things a player hears or is told about but cannot see: an Assassin's
    /// noise (to the Police) and a tripped trap (to the Assassins). A marker sits over a world position and
    /// slides to the screen edge when that position is off screen. Local only; whoever calls Show decides
    /// who gets to know. Builds its own overlay canvas at runtime, so no scene setup is needed.
    /// </summary>
    public class PingOverlay : MonoBehaviour
    {
        private static PingOverlay _instance;
        private static bool _shuttingDown;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
            _shuttingDown = false;
        }

        private const float EdgeMargin = 70f;
        private const float MarkerSize = 96f;
        private const int MaxMarkers = 24;

        private class Marker
        {
            public RectTransform root;
            public Image ring;
            public TextMeshProUGUI label;
            public Vector3 worldPosition;
            public Color color;
            public float startTime;
            public float duration;
            public bool active;
        }

        private readonly List<Marker> markers = new List<Marker>();
        private Canvas canvas;
        private Sprite ringSprite;

        /// <summary>Shows a marker over a world position on this client for a few seconds.</summary>
        public static void Show(Vector3 worldPosition, Color color, string label, float seconds = 2.5f)
        {
            if (!Application.isPlaying || _shuttingDown) return;
            if (_instance == null)
            {
                _instance = new GameObject("_PingOverlay").AddComponent<PingOverlay>();
            }
            _instance.Spawn(worldPosition, color, label, Mathf.Clamp(seconds, 0.2f, 15f));
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            DontDestroyOnLoad(gameObject);

            var canvasGo = new GameObject("Canvas_Pings", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 300; // Above the HUD and minimap, below the spectator and results overlays.
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            ringSprite = Resources.Load<Sprite>("Sprites/Effects/ping_ring");
        }

        private void OnApplicationQuit() => _shuttingDown = true;

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Spawn(Vector3 worldPosition, Color color, string label, float seconds)
        {
            Marker marker = null;
            for (int i = 0; i < markers.Count; i++)
            {
                if (!markers[i].active) { marker = markers[i]; break; }
            }
            if (marker == null)
            {
                if (markers.Count >= MaxMarkers)
                {
                    // Reuse the oldest one instead of growing without limit.
                    marker = markers[0];
                    for (int i = 1; i < markers.Count; i++)
                    {
                        if (markers[i].startTime < marker.startTime) marker = markers[i];
                    }
                }
                else
                {
                    marker = CreateMarker();
                    markers.Add(marker);
                }
            }

            marker.worldPosition = worldPosition;
            marker.color = color;
            marker.startTime = Time.unscaledTime;
            marker.duration = seconds;
            marker.active = true;
            marker.label.text = label ?? string.Empty;
            marker.root.gameObject.SetActive(true);
            Place(marker, 0f);
        }

        private Marker CreateMarker()
        {
            var go = new GameObject("Ping", typeof(RectTransform));
            go.transform.SetParent(canvas.transform, false);
            var root = (RectTransform)go.transform;
            root.anchorMin = root.anchorMax = Vector2.zero;
            root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(MarkerSize, MarkerSize);

            var ringGo = new GameObject("Ring", typeof(RectTransform), typeof(Image));
            ringGo.transform.SetParent(root, false);
            var ring = ringGo.GetComponent<Image>();
            ring.sprite = ringSprite;
            ring.raycastTarget = false;
            ring.rectTransform.sizeDelta = new Vector2(MarkerSize, MarkerSize);

            var labelGo = new GameObject("Label", typeof(RectTransform));
            labelGo.transform.SetParent(root, false);
            var label = labelGo.AddComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) label.font = TMP_Settings.defaultFontAsset;
            label.fontSize = 22f;
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            label.rectTransform.anchoredPosition = new Vector2(0f, -MarkerSize * 0.5f - 16f);
            label.rectTransform.sizeDelta = new Vector2(260f, 30f);

            return new Marker { root = root, ring = ring, label = label };
        }

        private void LateUpdate()
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < markers.Count; i++)
            {
                Marker marker = markers[i];
                if (!marker.active) continue;

                float t = (now - marker.startTime) / marker.duration;
                if (t >= 1f)
                {
                    marker.active = false;
                    marker.root.gameObject.SetActive(false);
                    continue;
                }
                Place(marker, t);
            }
        }

        private static void Place(Marker marker, float t)
        {
            Camera cam = Camera.main;
            Vector3 screen = cam != null
                ? cam.WorldToScreenPoint(marker.worldPosition)
                : new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 1f);

            if (screen.z < 0f)
            {
                // Behind the camera (not expected top-down): mirror it so it lands on the right edge.
                screen.x = Screen.width - screen.x;
                screen.y = Screen.height - screen.y;
            }

            screen.x = Mathf.Clamp(screen.x, EdgeMargin, Mathf.Max(EdgeMargin, Screen.width - EdgeMargin));
            screen.y = Mathf.Clamp(screen.y, EdgeMargin, Mathf.Max(EdgeMargin, Screen.height - EdgeMargin));
            marker.root.position = new Vector3(screen.x, screen.y, 0f);

            // A quick pulse outward, then a slow fade.
            float pulse = 0.6f + 0.4f * Mathf.Clamp01(t * 6f) + 0.08f * Mathf.Sin(t * 18f);
            marker.root.localScale = new Vector3(pulse, pulse, 1f);

            float alpha = t < 0.6f ? 1f : Mathf.InverseLerp(1f, 0.6f, t);
            Color c = marker.color;
            c.a *= alpha;
            marker.ring.color = c;
            marker.label.color = c;
        }
    }
}
