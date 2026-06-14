using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using YARG.Core.Engine.Keys;
using YARG.Core.Game;
using YARG.Gameplay.Player;
using YARG.Helpers.Extensions;

namespace YARG.Gameplay.Visuals
{
    public class ProKeysTrackOverlay : MonoBehaviour
    {
        [SerializeField]
        private GameObject _keyOverlayPrefabBig;
        [SerializeField]
        private GameObject _keyOverlayPrefabSmall;

        [Space]
        [SerializeField]
        private Texture2D _edgeGradientTexture;
        [SerializeField]
        private Texture2D _heldGradientTexture;

        [SerializeField]
        private float _trackWidth = 2f;

        [Space]
        [SerializeField]
        private float _whiteKeyOffset;
        [SerializeField]
        private float _blackKeyOffset;

        // Mirror KeysArray: all-keys mode lays out all 15 white keys, normal mode the 10-key window.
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

        public float WidthScale => KeySpacing * ProKeysPlayer.WHITE_KEY_VISIBLE_COUNT / _trackWidth;

        private readonly List<GameObject> _highlights = new();
        // White-key overlay quads, in white-key order, tracked so they can be re-laid-out live.
        private readonly List<GameObject> _overlays = new();
        private readonly List<Vector3> _highlightBaseScales = new();
        private readonly List<Vector3> _overlayBaseScales = new();

        private static readonly int IsHighlight = Shader.PropertyToID("_IsHighlight");
        private static readonly int BaseMap     = Shader.PropertyToID("_BaseMap");
        private static readonly int Index       = Shader.PropertyToID("_Index");

        public void Initialize(TrackPlayer player, ColorProfile.ProKeysColors colors)
        {
            int overlayPositionIndex = 0;

            _highlights.Clear();
            _overlays.Clear();
            int whitePositionIndex = 0;
            int blackPositionIndex = 0;

            for (int i = 0; i < ProKeysPlayer.TOTAL_KEY_COUNT; i++)
            {
                int noteIndex = i % 12;
                int octaveIndex = i / 12;

                // Get the group index (two groups per octave)
                int group = octaveIndex * 2 + (ProKeysUtilities.IsLowerHalfKey(noteIndex) ? 0 : 1);
                var groupColor = colors.GetOverlayColor(group).ToUnityColor();

                if (ProKeysUtilities.IsBlackKey(noteIndex))
                {
                    SpawnHighlight(true, blackPositionIndex, player, groupColor);
                    blackPositionIndex++;

                    if (ProKeysUtilities.IsGapOnNextBlackKey(noteIndex))
                    {
                        blackPositionIndex++;
                    }
                }
                else
                {
                    SpawnHighlight(false, whitePositionIndex, player, groupColor);
                    whitePositionIndex++;

                    SpawnOverlay(overlayPositionIndex, noteIndex, player, groupColor);
                    overlayPositionIndex++;
                }
            }

            // Capture authored scales, then apply the derived width for the current mode.
            _highlightBaseScales.Clear();
            foreach (var h in _highlights)
            {
                _highlightBaseScales.Add(h.transform.localScale);
            }
            _overlayBaseScales.Clear();
            foreach (var o in _overlays)
            {
                _overlayBaseScales.Add(o.transform.localScale);
            }
            ApplyWidth();
        }

        // Reposition + re-width the highlights and overlay quads for the current mode. Used on a live toggle.
        public void Relayout()
        {
            int whitePositionIndex = 0;
            int blackPositionIndex = 0;
            int overlayIndex = 0;

            for (int i = 0; i < ProKeysPlayer.TOTAL_KEY_COUNT; i++)
            {
                int noteIndex = i % 12;

                if (ProKeysUtilities.IsBlackKey(noteIndex))
                {
                    _highlights[i].transform.localPosition = _highlights[i].transform.localPosition
                        .WithX(blackPositionIndex * KeySpacing + _blackKeyOffset);

                    blackPositionIndex++;
                    if (ProKeysUtilities.IsGapOnNextBlackKey(noteIndex))
                    {
                        blackPositionIndex++;
                    }
                }
                else
                {
                    _highlights[i].transform.localPosition = _highlights[i].transform.localPosition
                        .WithX(whitePositionIndex * KeySpacing + _whiteKeyOffset);
                    whitePositionIndex++;

                    _overlays[overlayIndex].transform.localPosition = _overlays[overlayIndex].transform.localPosition
                        .WithX(overlayIndex * KeySpacing + _whiteKeyOffset);
                    overlayIndex++;
                }
            }

            ApplyWidth();
        }

        private void ApplyWidth()
        {
            float widthScale = WidthScale;
            for (int i = 0; i < _highlights.Count; i++)
            {
                var s = _highlightBaseScales[i];
                _highlights[i].transform.localScale = new Vector3(s.x * widthScale, s.y, s.z);
            }
            for (int i = 0; i < _overlays.Count; i++)
            {
                var s = _overlayBaseScales[i];
                _overlays[i].transform.localScale = new Vector3(s.x * widthScale, s.y, s.z);
            }
        }

        private void SpawnHighlight(bool isBlackKey, int index, TrackPlayer player, Color color)
        {
            var prefab = isBlackKey
                ? _keyOverlayPrefabSmall
                : _keyOverlayPrefabBig;
            var offset = isBlackKey
                ? _blackKeyOffset
                : _whiteKeyOffset;

            var highlight = Instantiate(prefab, transform);
            highlight.transform.localPosition = new Vector3(index * KeySpacing + offset, 0f, 0f);

            var meshRenderer = highlight.GetComponentInChildren<MeshRenderer>();

            var htPlane = meshRenderer.gameObject.transform;
            htPlane.localPosition = htPlane.localPosition.WithZ(0.5f);
            htPlane.localScale = htPlane.localScale.WithY(35f);

            var material = meshRenderer.material;
            material.color = color.WithAlpha(0.3f);
            material.SetTexture(BaseMap, _heldGradientTexture);
            material.SetFloat(Index, player.HighwayIndex);
            material.SetKeyword(new LocalKeyword(material.shader, "_ISHIGHLIGHT"), true);

            highlight.SetActive(false);
            _highlights.Add(highlight);
        }

        private void SpawnOverlay(int index, int noteIndex, TrackPlayer player, Color color)
        {
            // Spawn overlay

            var overlay = Instantiate(_keyOverlayPrefabBig, transform);
            overlay.transform.localPosition = new Vector3(index * KeySpacing + _whiteKeyOffset, 0f, 0f);
            _overlays.Add(overlay);

            var material = overlay.GetComponentInChildren<MeshRenderer>().material;
            material.color = color.WithAlpha(0.05f);
            material.SetFloat(Index, player.HighwayIndex);

            // Set up the correct texture

            var (edge, flip) = noteIndex switch
            {
                0 or 5  => (true, false),
                4 or 11 => (true, true),
                _       => (false, false)
            };

            if (edge)
            {
                material.SetTexture(BaseMap, _edgeGradientTexture);
            }

            if (flip)
            {
                material.SetTextureScale(BaseMap, new Vector2(-1f, 1f));
                material.SetTextureOffset(BaseMap, new Vector2(1f, 0f));
            }
        }

        public void SetKeyHeld(int keyIndex, bool held)
        {
            if (keyIndex < 0 || keyIndex >= _highlights.Count) return;

            _highlights[keyIndex].SetActive(held);
        }
    }
}
