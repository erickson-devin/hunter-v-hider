using System.Text;
using UnityEngine;

namespace HunterVsHider.Player
{
    /// <summary>
    /// The local player's saved identity (just a display name for now), kept in PlayerPrefs.
    /// Sanitize is the one set of name rules: the menu applies it when saving and the server applies it
    /// again to whatever a client sends (PlayerNetworkState.SubmitNameServerRpc).
    /// </summary>
    public static class PlayerProfile
    {
        public const int MaxNameLength = 16;
        private const string NameKey = "hvh.playerName";

        /// <summary>The saved name, already clean. Empty when the player never set one.</summary>
        public static string Name
        {
            get => Sanitize(PlayerPrefs.GetString(NameKey, string.Empty));
            set
            {
                PlayerPrefs.SetString(NameKey, Sanitize(value));
                PlayerPrefs.Save();
            }
        }

        /// <summary>
        /// Letters, digits, spaces and a few marks only, single-spaced, trimmed, at most MaxNameLength
        /// characters. Angle brackets are dropped so a name cannot carry TextMeshPro rich-text tags.
        /// </summary>
        public static string Sanitize(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;

            var sb = new StringBuilder(MaxNameLength);
            bool lastWasSpace = true; // drops leading spaces
            for (int i = 0; i < raw.Length && sb.Length < MaxNameLength; i++)
            {
                char c = raw[i];
                bool allowed = char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' || c == '\'';
                if (allowed)
                {
                    sb.Append(c);
                    lastWasSpace = false;
                }
                else if (c == ' ' && !lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
            }

            return sb.ToString().TrimEnd();
        }
    }
}
