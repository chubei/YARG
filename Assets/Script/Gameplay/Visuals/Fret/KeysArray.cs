using System.Collections.Generic;
using UnityEngine;
using YARG.Core.Engine.Keys;
using YARG.Core.Game;
using YARG.Gameplay.Player;
using YARG.Themes;

namespace YARG.Gameplay.Visuals
{
    public class KeysArray : MonoBehaviour
    {
        [SerializeField]
        private float _trackWidth = 2f;

        [Space]
        [SerializeField]
        private float _whiteKeyOffset;
        [SerializeField]
        private float _blackKeyOffset;

        // All-keys mode lays out all 15 white keys across the highway width; normal mode the 10-key window.
        public float KeySpacing
        {
            get
            {
                ProKeysAlignment.EnsureLoaded();
                return ProKeysAlignment.Enabled
                    ? _trackWidth / ProKeysPlayer.WHITE_KEY_COUNT
                    : _trackWidth / ProKeysPlayer.WHITE_KEY_VISIBLE_COUNT;
            }
        }

        // Key width relative to the normal 10-key authored width, so keys fill (not overlap) the
        // tighter all-keys spacing. 1 in normal mode, 10/15 in all-keys mode. Derived from highway width.
        public float WidthScale => KeySpacing * ProKeysPlayer.WHITE_KEY_VISIBLE_COUNT / _trackWidth;

        private TrackPlayer _player;

        private readonly List<Fret> _keys = new();
        // Authored (prefab) scales of each key, captured so width scaling is absolute, not cumulative.
        private readonly List<Vector3> _keyBaseScales = new();

        private static readonly int IndexId = Shader.PropertyToID("_Index");

        public void Initialize(TrackPlayer player, ThemePreset themePreset, ColorProfile.ProKeysColors colors)
        {
            _player = player;

            var whiteKeyPrefab = ThemeManager.Instance.CreateFretPrefabFromTheme(themePreset, VisualStyle.ProKeys,
                ThemeManager.WHITE_KEY_PREFAB_NAME);
            var blackKeyPrefab = ThemeManager.Instance.CreateFretPrefabFromTheme(themePreset, VisualStyle.ProKeys,
                ThemeManager.BLACK_KEY_PREFAB_NAME);

            // Pro-keys always starts at C

            _keys.Clear();
            int whitePositionIndex = 0;
            int blackPositionIndex = 0;

            for (int i = 0; i < ProKeysPlayer.TOTAL_KEY_COUNT; i++)
            {
                // The index within the octave (0-11)
                int noteIndex = i % 12;
                int octaveIndex = i / 12;

                if (ProKeysUtilities.IsBlackKey(noteIndex))
                {
                    // Black keys

                    var fret = Instantiate(blackKeyPrefab, transform);
                    fret.SetActive(true);
                    fret.transform.localPosition = new Vector3(
                        blackPositionIndex * KeySpacing + _blackKeyOffset, 0f, 0f);

                    int group = octaveIndex * 2 + (ProKeysUtilities.IsLowerHalfKey(noteIndex) ? 0 : 1);
                    var color = colors.GetBlackKeyColor(group);

                    var fretComp = fret.GetComponent<Fret>();
                    fretComp.Initialize(color, color, color, color);

                    var material = fret.GetComponentInChildren<MeshRenderer>().material;
                    material.SetFloat(IndexId, player.HighwayIndex);

                    _keys.Add(fretComp);

                    blackPositionIndex++;
                    if (ProKeysUtilities.IsGapOnNextBlackKey(noteIndex))
                    {
                        blackPositionIndex++;
                    }
                }
                else
                {
                    // White keys

                    var fret = Instantiate(whiteKeyPrefab, transform);
                    fret.SetActive(true);
                    fret.transform.localPosition = new Vector3(
                        whitePositionIndex * KeySpacing + _whiteKeyOffset, 0f, 0f);

                    var color = colors.WhiteKey;

                    var fretComp = fret.GetComponent<Fret>();
                    fretComp.Initialize(color, color, color, color);

                    var material = fret.GetComponentInChildren<MeshRenderer>().material;
                    material.SetFloat(IndexId, player.HighwayIndex);

                    _keys.Add(fretComp);

                    whitePositionIndex++;
                }
            }

            // Capture authored scales, then apply the derived key width for the current mode.
            _keyBaseScales.Clear();
            foreach (var key in _keys)
            {
                _keyBaseScales.Add(key.transform.localScale);
            }
            ApplyWidth();
        }

        // Reposition + re-width the already-spawned keys for the current mode. Used on a live toggle.
        public void Relayout()
        {
            int whitePositionIndex = 0;
            int blackPositionIndex = 0;

            for (int i = 0; i < _keys.Count; i++)
            {
                int noteIndex = i % 12;

                if (ProKeysUtilities.IsBlackKey(noteIndex))
                {
                    _keys[i].transform.localPosition = new Vector3(
                        blackPositionIndex * KeySpacing + _blackKeyOffset, 0f, 0f);

                    blackPositionIndex++;
                    if (ProKeysUtilities.IsGapOnNextBlackKey(noteIndex))
                    {
                        blackPositionIndex++;
                    }
                }
                else
                {
                    _keys[i].transform.localPosition = new Vector3(
                        whitePositionIndex * KeySpacing + _whiteKeyOffset, 0f, 0f);

                    whitePositionIndex++;
                }
            }

            ApplyWidth();
        }

        private void ApplyWidth()
        {
            float widthScale = WidthScale;
            for (int i = 0; i < _keys.Count; i++)
            {
                var s = _keyBaseScales[i];
                _keys[i].transform.localScale = new Vector3(s.x * widthScale, s.y, s.z);
            }
        }

        public float GetKeyX(int index)
        {
            return _keys[index].transform.localPosition.x;
        }

        public void SetPressed(int index, bool pressed)
        {
            _keys[index].SetPressed(pressed);
        }

        public void PlayHitAnimation(int index)
        {
            _keys[index].PlayHitAnimation();
            _keys[index].PlayHitParticles();
        }

        public void PlayMissAnimation(int index)
        {
            _keys[index].PlayMissAnimation();
            _keys[index].PlayMissParticles();
        }
    }
}
