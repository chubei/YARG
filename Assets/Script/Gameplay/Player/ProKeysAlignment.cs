using UnityEngine;

namespace YARG.Gameplay.Player
{
    /// <summary>
    /// Local-only Pro Keys "all keys" alignment mode for physically lining the highway up with a
    /// real keyboard placed at the monitor.
    ///
    /// Two parts, matching the design:
    ///   1. Internal layout: all 25 keys are shown frozen (no range shifting), with key spacing and
    ///      key/note width all derived from the highway width. This is fixed and coherent.
    ///   2. Scale + offset: applied to the highway as a whole via its post-projection matrix
    ///      (horizontal scale + horizontal offset in clip space). This sizes/positions the rendered
    ///      highway to match the physical keyboard, clipping only at the screen edges.
    ///
    /// <see cref="HScale"/>/<see cref="HOffset"/> are tuned live via hotkeys and persisted.
    /// </summary>
    public static class ProKeysAlignment
    {
        private const string KEY_ENABLED = "ProKeys_AllKeys_Enabled";
        private const string KEY_HSCALE  = "ProKeys_AllKeys_HScale";
        private const string KEY_HOFFSET = "ProKeys_AllKeys_HOffset";

        public const float MIN_HSCALE = 0.2f;
        public const float MAX_HSCALE = 5f;
        public const float MIN_HOFFSET = -1.5f;
        public const float MAX_HOFFSET = 1.5f;

        /// <summary>Whether all-keys alignment mode is active.</summary>
        public static bool Enabled;

        /// <summary>Extra horizontal scale applied to the highway's post-projection (1 = unchanged).</summary>
        public static float HScale = 1f;

        /// <summary>Horizontal offset applied to the highway's post-projection, in clip space (NDC).</summary>
        public static float HOffset;

        /// <summary>Bumped whenever a value changes so each player re-applies its layout/transform.</summary>
        public static int Version { get; private set; }

        private static bool _loaded;

        public static void EnsureLoaded()
        {
            if (_loaded)
            {
                return;
            }

            _loaded = true;
            Enabled = PlayerPrefs.GetInt(KEY_ENABLED, 0) != 0;
            HScale = Mathf.Clamp(PlayerPrefs.GetFloat(KEY_HSCALE, 1f), MIN_HSCALE, MAX_HSCALE);
            HOffset = Mathf.Clamp(PlayerPrefs.GetFloat(KEY_HOFFSET, 0f), MIN_HOFFSET, MAX_HOFFSET);
        }

        public static void Save()
        {
            PlayerPrefs.SetInt(KEY_ENABLED, Enabled ? 1 : 0);
            PlayerPrefs.SetFloat(KEY_HSCALE, HScale);
            PlayerPrefs.SetFloat(KEY_HOFFSET, HOffset);
            PlayerPrefs.Save();
        }

        public static void Bump()
        {
            Version++;
        }
    }
}
