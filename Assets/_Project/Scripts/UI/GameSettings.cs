using System.Collections.Generic;
using UnityEngine;

namespace HunterVsHider.UI
{
    /// <summary>
    /// The player's local options: master volume, display and quality. Saved in PlayerPrefs and applied
    /// before the first scene loads. Setting a property applies and saves it at once. Local only.
    /// </summary>
    public static class GameSettings
    {
        private const string KeyPrefix = "hvh.settings.";
        private const string VolumeKey = KeyPrefix + "masterVolume";
        private const string FullscreenKey = KeyPrefix + "fullscreen";
        private const string WidthKey = KeyPrefix + "resolutionWidth";
        private const string HeightKey = KeyPrefix + "resolutionHeight";
        private const string QualityKey = KeyPrefix + "qualityLevel";

        public const float DefaultMasterVolume = 0.8f;

        private static readonly List<Vector2Int> resolutionOptions = new List<Vector2Int>();
        private static bool loaded;
        private static float masterVolume = DefaultMasterVolume;
        private static bool fullscreen;
        private static Vector2Int resolution;
        private static int qualityLevel;
        // False until the player has chosen a display setting, so a first run leaves the window alone.
        private static bool displayChosen;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            loaded = false;
            displayChosen = false;
            resolutionOptions.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplyAtStartup()
        {
            Load();
            Apply();
        }

        /// <summary>0..1, drives AudioListener.volume.</summary>
        public static float MasterVolume
        {
            get
            {
                EnsureLoaded();
                return masterVolume;
            }
            set
            {
                EnsureLoaded();
                masterVolume = Mathf.Clamp01(value);
                AudioListener.volume = masterVolume;
                // Not flushed here: a dragged slider sets this every frame. Save() flushes.
                PlayerPrefs.SetFloat(VolumeKey, masterVolume);
            }
        }

        public static bool Fullscreen
        {
            get
            {
                EnsureLoaded();
                return fullscreen;
            }
            set
            {
                EnsureLoaded();
                fullscreen = value;
                displayChosen = true;
                SaveDisplay();
                ApplyDisplay();
            }
        }

        /// <summary>Width x height in pixels.</summary>
        public static Vector2Int Resolution
        {
            get
            {
                EnsureLoaded();
                return resolution;
            }
            set
            {
                EnsureLoaded();
                if (value.x <= 0 || value.y <= 0) return;
                resolution = value;
                displayChosen = true;
                SaveDisplay();
                ApplyDisplay();
            }
        }

        /// <summary>Index into QualityNames.</summary>
        public static int QualityLevel
        {
            get
            {
                EnsureLoaded();
                return qualityLevel;
            }
            set
            {
                EnsureLoaded();
                qualityLevel = ClampQuality(value);
                PlayerPrefs.SetInt(QualityKey, qualityLevel);
                PlayerPrefs.Save();
                ApplyQuality();
            }
        }

        public static string[] QualityNames => QualitySettings.names;

        /// <summary>What the display offers, one entry per width x height, smallest first.</summary>
        public static IReadOnlyList<Vector2Int> ResolutionOptions
        {
            get
            {
                EnsureLoaded();
                return resolutionOptions;
            }
        }

        /// <summary>Position of Resolution in ResolutionOptions, or -1 when it is not one of them (a resized window).</summary>
        public static int ResolutionIndex
        {
            get
            {
                EnsureLoaded();
                return resolutionOptions.IndexOf(resolution);
            }
        }

        /// <summary>
        /// Moves Resolution one option down (-1) or up (+1). Returns false at either end of the list.
        /// Works from the nearest option when the current size is not in the list.
        /// </summary>
        public static bool StepResolution(int direction)
        {
            EnsureLoaded();
            if (direction == 0 || resolutionOptions.Count == 0) return false;

            int target = -1;
            if (direction > 0)
            {
                for (int i = 0; i < resolutionOptions.Count; i++)
                {
                    if (CompareResolutions(resolutionOptions[i], resolution) > 0)
                    {
                        target = i;
                        break;
                    }
                }
            }
            else
            {
                for (int i = resolutionOptions.Count - 1; i >= 0; i--)
                {
                    if (CompareResolutions(resolutionOptions[i], resolution) < 0)
                    {
                        target = i;
                        break;
                    }
                }
            }

            if (target < 0) return false;
            Resolution = resolutionOptions[target];
            return true;
        }

        /// <summary>True when StepResolution(direction) would change something.</summary>
        public static bool CanStepResolution(int direction)
        {
            EnsureLoaded();
            if (direction == 0 || resolutionOptions.Count == 0) return false;
            return direction > 0
                ? CompareResolutions(resolutionOptions[resolutionOptions.Count - 1], resolution) > 0
                : CompareResolutions(resolutionOptions[0], resolution) < 0;
        }

        /// <summary>Reads the saved values, or the current state of the game for anything never saved. Applies nothing.</summary>
        public static void Load()
        {
            loaded = true;

            masterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, DefaultMasterVolume));

            RefreshResolutionOptions();
            var current = new Vector2Int(Screen.width, Screen.height);
            bool hasFullscreen = PlayerPrefs.HasKey(FullscreenKey);
            bool hasResolution = PlayerPrefs.HasKey(WidthKey) && PlayerPrefs.HasKey(HeightKey);

            fullscreen = hasFullscreen ? PlayerPrefs.GetInt(FullscreenKey) != 0 : Screen.fullScreen;

            resolution = current;
            if (hasResolution)
            {
                var saved = new Vector2Int(PlayerPrefs.GetInt(WidthKey), PlayerPrefs.GetInt(HeightKey));
                if (resolutionOptions.Contains(saved)) resolution = saved;
            }
            displayChosen = hasFullscreen || hasResolution;

            qualityLevel = ClampQuality(PlayerPrefs.GetInt(QualityKey, QualitySettings.GetQualityLevel()));
        }

        /// <summary>Pushes the loaded values to the engine.</summary>
        public static void Apply()
        {
            EnsureLoaded();
            AudioListener.volume = masterVolume;
            ApplyQuality();
            ApplyDisplay();
        }

        /// <summary>Flushes PlayerPrefs to disk. The values themselves are written as they change.</summary>
        public static void Save()
        {
            PlayerPrefs.Save();
        }

        /// <summary>Rebuilds ResolutionOptions from the display the game is on now.</summary>
        public static void RefreshResolutionOptions()
        {
            resolutionOptions.Clear();
            var offered = Screen.resolutions;
            if (offered != null)
            {
                for (int i = 0; i < offered.Length; i++)
                {
                    var size = new Vector2Int(offered[i].width, offered[i].height);
                    if (size.x <= 0 || size.y <= 0) continue;
                    if (!resolutionOptions.Contains(size)) resolutionOptions.Add(size);
                }
            }

            if (resolutionOptions.Count == 0 && Screen.width > 0 && Screen.height > 0)
            {
                resolutionOptions.Add(new Vector2Int(Screen.width, Screen.height));
            }
            resolutionOptions.Sort(CompareResolutions);
        }

        private static void EnsureLoaded()
        {
            if (!loaded) Load();
        }

        private static int CompareResolutions(Vector2Int a, Vector2Int b)
        {
            int byWidth = a.x.CompareTo(b.x);
            return byWidth != 0 ? byWidth : a.y.CompareTo(b.y);
        }

        private static int ClampQuality(int level)
        {
            int count = QualitySettings.names.Length;
            return count > 0 ? Mathf.Clamp(level, 0, count - 1) : 0;
        }

        private static void SaveDisplay()
        {
            PlayerPrefs.SetInt(FullscreenKey, fullscreen ? 1 : 0);
            PlayerPrefs.SetInt(WidthKey, resolution.x);
            PlayerPrefs.SetInt(HeightKey, resolution.y);
            PlayerPrefs.Save();
        }

        private static void ApplyDisplay()
        {
            // The Editor's Game view is not a real window; the value is still saved for the built game.
            if (Application.isEditor || !displayChosen) return;
            if (resolution.x <= 0 || resolution.y <= 0) return;

            var mode = fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            if (Screen.width == resolution.x && Screen.height == resolution.y && Screen.fullScreenMode == mode) return;
            Screen.SetResolution(resolution.x, resolution.y, mode);
        }

        private static void ApplyQuality()
        {
            if (QualitySettings.names.Length == 0) return;
            if (QualitySettings.GetQualityLevel() != qualityLevel) QualitySettings.SetQualityLevel(qualityLevel, true);
        }
    }
}
