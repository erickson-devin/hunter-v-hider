using System.Collections.Generic;
using UnityEngine;

namespace HunterVsHider.UI
{
    /// <summary>
    /// One switch for "the player is in a menu or typing, so the game must ignore the keyboard and mouse".
    /// A screen calls SetBlocked("pause", true) when it opens and SetBlocked("pause", false) when it closes;
    /// gameplay code (movement, weapons, prep tools, spectating, camera) checks GameInput.Blocked.
    /// Several screens can block at once; input comes back when the last one lets go. Local only.
    /// </summary>
    public static class GameInput
    {
        private static readonly HashSet<string> blockers = new HashSet<string>();
        private static int unblockedFrame = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            blockers.Clear();
            unblockedFrame = -1;
        }

        /// <summary>
        /// True while any screen holds input, and for the rest of the frame in which the last one let go, so
        /// the click or key that closed a menu does not also fire a weapon.
        /// </summary>
        public static bool Blocked => blockers.Count > 0 || unblockedFrame == Time.frameCount;

        public static bool IsBlockedBy(string owner) => blockers.Contains(owner);

        public static void SetBlocked(string owner, bool blocked)
        {
            if (string.IsNullOrEmpty(owner)) return;
            if (blocked)
            {
                blockers.Add(owner);
            }
            else if (blockers.Remove(owner) && blockers.Count == 0)
            {
                unblockedFrame = Time.frameCount;
            }
        }

        /// <summary>Drops every block. Used when a session ends, so a closed-by-force screen cannot leave input dead.</summary>
        public static void Clear()
        {
            blockers.Clear();
        }
    }
}
