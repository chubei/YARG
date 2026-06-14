using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Engine.Keys;
using YARG.Core.Engine.Keys.Engines;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Core.Replays;
using YARG.Gameplay.Visuals;

namespace YARG.Gameplay.Player
{
    public class ProKeysPlayer : TrackPlayer<ProKeysEngine, ProKeysNote>
    {
        public struct RangeShift
        {
            public static readonly RangeShift Default = new()
            {
                Time = 0,
                TimeLength = 0,
                Tick = 0,
                TickLength = 0,
                Key = 0,
            };

            public double Time;
            public double TimeLength;

            public uint Tick;
            public uint TickLength;

            public int Key;
        }

        public struct RangeShiftIndicator
        {
            public double Time;
            public bool LeftSide;
        }

        public const int WHITE_KEY_VISIBLE_COUNT = 10;
        public const int TOTAL_KEY_COUNT = 25;
        // White keys across the full 25-key board (used by all-keys alignment mode).
        public const int WHITE_KEY_COUNT = 15;

        private const int SHIFT_INDICATOR_MEASURES_BEFORE = 4;

        public override float[] StarMultiplierThresholds { get; protected set; } =
        {
            0.21f, 0.46f, 0.77f, 1.85f, 3.08f, 4.52f
        };

        public override int[] StarScoreThresholds { get; protected set; }

        public KeysEngineParameters EngineParams { get; private set; }

        public override bool ShouldUpdateInputsOnResume => true;

        public float RangeShiftOffset => _currentOffset;

        // Note width derived from the highway width (matches key width) for all-keys alignment mode.
        public float NoteWidthScale => _keysArray.WidthScale;

        [Header("Pro Keys Specific")]
        [SerializeField]
        private KeysArray _keysArray;
        [SerializeField]
        private ProKeysTrackOverlay _trackOverlay;
        [SerializeField]
        private Pool _shiftIndicatorPool;
        [SerializeField]
        private KeyedPool _chordBarPool;
        [SerializeField]
        private MeshRenderer _leftOutOfRangeFlasher;
        [SerializeField]
        private MeshRenderer _rightOutOfRangeFlasher;

        private List<RangeShift> _rangeShifts;
        private readonly List<RangeShiftIndicator> _shiftIndicators = new();

        private int _rangeShiftIndex;
        private int _shiftIndicatorIndex;

        private bool _isOffsetChanging;

        private double _offsetStartTime;
        private double _offsetEndTime;

        private float _previousOffset;
        private float _currentOffset;
        private float _targetOffset;

        // All-keys alignment state. Input statics ensure hotkeys are read once per frame across players.
        private int _appliedAlignmentVersion = -1;
        private bool _alignmentPushedOnce;
        private HighwayCameraRendering _highwayRenderer;
        private static int _lastAlignmentInputFrame = -1;
        private static bool _wasAdjustingAlignment;

        private Tween _leftOutOfRangeTween => DOTween.Sequence(_leftOutOfRangeFlasher.material)
            .Append(_leftOutOfRangeFlasher.material.DOFade(1.0f, 0.05f))
            .Append(_leftOutOfRangeFlasher.material.DOFade(0.0f, 0.6f))
            .SetAutoKill(false).Pause().SetEase(Ease.Linear);

        private Tween _rightOutOfRangeTween => DOTween.Sequence(_rightOutOfRangeFlasher.material)
            .Append(_rightOutOfRangeFlasher.material.DOFade(1.0f, 0.05f))
            .Append(_rightOutOfRangeFlasher.material.DOFade(0.0f, 0.6f))
            .SetAutoKill(false).Pause().SetEase(Ease.Linear);

        protected override InstrumentDifficulty<ProKeysNote> GetNotes(SongChart chart)
        {
            var track = chart.ProKeys.Clone();
            return track.GetDifficulty(Player.Profile.CurrentDifficulty);
        }

        protected override ProKeysEngine CreateEngine()
        {
            if (!Player.IsReplay)
            {
                // Create the engine params from the engine preset
                EngineParams = Player.EnginePreset.ProKeys.Create(StarMultiplierThresholds, false);
            }
            else
            {
                // Otherwise, get from the replay
                EngineParams = (KeysEngineParameters) Player.EngineParameterOverride;
            }

            var engine = new YargProKeysEngine(NoteTrack, SyncTrack, EngineParams, Player.Profile.IsBot);
            EngineContainer = GameManager.EngineManager.Register(engine, NoteTrack.Instrument, Chart, Player.RockMeterPreset);

            HitWindow = EngineParams.HitWindow;

            YargLogger.LogFormatDebug("Note count: {0}", NoteTrack.Notes.Count);

            engine.OnNoteHit += OnNoteHit;
            engine.OnNoteMissed += OnNoteMissed;
            engine.OnOverhit += OnOverhit;

            engine.OnSustainStart += OnSustainStart;
            engine.OnSustainEnd += OnSustainEnd;

            engine.OnSoloStart += OnSoloStart;
            engine.OnSoloEnd += OnSoloEnd;

            engine.OnStarPowerPhraseHit += OnStarPowerPhraseHit;
            engine.OnStarPowerStatus += OnStarPowerStatus;

            engine.OnKeyStateChange += OnKeyStateChange;

            engine.OnCountdownChange += OnCountdownChange;

            return engine;
        }

        protected override void FinishInitialization()
        {
            base.FinishInitialization();

            GetRangeShifts();

            _keysArray.Initialize(this, Player.ThemePreset, Player.ColorProfile.ProKeys);
            _trackOverlay.Initialize(this, Player.ColorProfile.ProKeys);
            var flasherColor = _leftOutOfRangeFlasher.material.color;
            _leftOutOfRangeFlasher.material.color = new Color(flasherColor.r, flasherColor.g, flasherColor.b, 0.0f);
            _rightOutOfRangeFlasher.material.color = new Color(flasherColor.r, flasherColor.g, flasherColor.b, 0.0f);

            ProKeysAlignment.EnsureLoaded();
            if (ProKeysAlignment.Enabled)
            {
                // All-keys mode: show every key frozen, position/size via the highway post-projection.
                ReapplyAlignment();
            }
            else if (_rangeShifts.Count > 0)
            {
                RangeShiftTo(_rangeShifts[0], 0);
                _rangeShiftIndex++;
            }

            _appliedAlignmentVersion = ProKeysAlignment.Version;
        }

        public override void ResetPracticeSection()
        {
            base.ResetPracticeSection();

            _rangeShiftIndex = 0;
            _shiftIndicatorIndex = 0;

            if (_rangeShifts.Count > 0)
            {
                RangeShiftTo(_rangeShifts[0], 0);
                _rangeShiftIndex++;
            }
        }

        public override void SetPracticeSection(uint start, uint end)
        {
            base.SetPracticeSection(start, end);

            GetRangeShifts();

            // This should never happen unless the chart has no range shifts, which is just bad charting
            if (_rangeShifts.Count == 0)
            {
                YargLogger.LogWarning("No range shifts found in chart. Defaulting to 0.");
                RangeShiftTo(RangeShift.Default, 0);
                _rangeShiftIndex++;

                return;
            }

            _rangeShiftIndex = 0;
            _shiftIndicatorIndex = 0;

            int startIndex = _rangeShifts.FindIndex(r => r.Tick >= start);

            // No range shifts were >= start, so get the one prior.
            if(startIndex == -1)
            {
                startIndex = _rangeShifts.FindLastIndex(r => r.Tick < start);
            }

            // If the range shift is not on the starting tick, get the one before it.
            // This is so that the correct range is used at the start of the section.
            if (_rangeShifts[startIndex].Tick > start && startIndex > 0)
            {
                // Only get the previous range shift if there are notes before the current first range shift.
                // If there are no notes, we can just automatically shift to it at the start of the section like in Quickplay.
                if (Notes.Count > 0 && Notes[0].Tick < _rangeShifts[startIndex].Tick)
                {
                    startIndex--;
                }
            }

            int endIndex = _rangeShifts.FindIndex(r => r.Tick >= end);
            if (endIndex == -1)
            {
                endIndex = _rangeShifts.Count;
            }

            _rangeShifts = _rangeShifts.GetRange(startIndex, endIndex - startIndex);

            if (_rangeShifts.Count > 0)
            {
                RangeShiftTo(_rangeShifts[0], 0);
                _rangeShiftIndex++;
            }
        }

        protected override void OnNoteHit(int index, ProKeysNote note)
        {
            base.OnNoteHit(index, note);

            if (GameManager.Paused) return;

            (NotePool.GetByKey(note) as ProKeysNoteElement)?.HitNote();
            _keysArray.PlayHitAnimation(note.Key);

            // Chord bars are spawned based on the parent element
            var parent = note.ParentOrSelf;
            (_chordBarPool.GetByKey(parent) as ProKeysChordBarElement)?.CheckForChordHit();
        }

        protected override void OnNoteMissed(int index, ProKeysNote chordParent)
        {
            base.OnNoteMissed(index, chordParent);

            (NotePool.GetByKey(chordParent) as ProKeysNoteElement)?.MissNote();
        }

        private void OnOverhit(int key)
        {
            base.OnOverhit();

            _keysArray.PlayMissAnimation(key);
        }

        private void OnSustainStart(ProKeysNote parent)
        {

        }

        private void OnSustainEnd(ProKeysNote parent, double timeEnded, bool finished)
        {
            (NotePool.GetByKey(parent) as ProKeysNoteElement)?.SustainEnd(finished);

            // Mute the stem if you let go of the sustain too early.
            // Leniency is handled by the engine's sustain burst threshold.
            if (!finished)
            {
                // Do we want to check if its part of a chord, and if so, if all sustains were dropped to mute?
                SetStemMuteState(true);
            }
        }

        private void OnKeyStateChange(int key, bool isPressed)
        {
            _trackOverlay.SetKeyHeld(key, isPressed);
            _keysArray.SetPressed(key, isPressed);
            if (isPressed)
            {
                ShowOutOfRangeFlasher(key);
            }
        }

        private void ShowOutOfRangeFlasher(int key)
        {
            // All keys are visible in alignment mode, so there's no out-of-range concept
            // (and no active range shift to read).
            if (ProKeysAlignment.Enabled)
            {
                return;
            }

            var currentRange = _rangeShifts[_rangeShiftIndex-1];

            var (minimumKeyInRange, maximumKeyInRange) = currentRange.Key switch
            {
                ProKeysUtilities.LOW_C => (ProKeysUtilities.LOW_C, ProKeysUtilities.HIGH_E),
                ProKeysUtilities.LOW_D => (ProKeysUtilities.LOW_C_SHARP, ProKeysUtilities.HIGH_F_SHARP),
                ProKeysUtilities.LOW_E => (ProKeysUtilities.LOW_D_SHARP, ProKeysUtilities.HIGH_G_SHARP),
                ProKeysUtilities.LOW_F => (ProKeysUtilities.LOW_F, ProKeysUtilities.HIGH_A_SHARP),
                ProKeysUtilities.LOW_G => (ProKeysUtilities.LOW_F_SHARP, ProKeysUtilities.HIGH_B),
                ProKeysUtilities.LOW_A => (ProKeysUtilities.LOW_G_SHARP, ProKeysUtilities.HIGH_C),
                _ => (currentRange.Key, currentRange.Key + 16) // Should never happen, but might as well have a naive fallback
            };

            if (key < minimumKeyInRange)
            {
                _leftOutOfRangeTween.Restart();
            }
            else if (key > maximumKeyInRange)
            {

                _rightOutOfRangeTween.Restart();
            }
        }

        private void RangeShiftTo(in RangeShift shift, double timeLength = -1)
        {
            if (timeLength < 0)
            {
                timeLength = shift.TimeLength;
            }

            _isOffsetChanging = true;

            _offsetStartTime = shift.Time;
            _offsetEndTime = shift.Time + timeLength;

            _previousOffset = _currentOffset;

            // We need to get the offset relative to the 0th key (as that's the base)
            _targetOffset = _keysArray.GetKeyX(0) - _keysArray.GetKeyX(shift.Key);
        }

        public float GetNoteX(int index)
        {
            return _keysArray.GetKeyX(index) + _currentOffset;
        }

        protected override void UpdateVisuals(double visualTime)
        {
            base.UpdateVisuals(visualTime);

            HandleAlignmentInput();

            if (_appliedAlignmentVersion != ProKeysAlignment.Version)
            {
                ReapplyAlignment();
                _appliedAlignmentVersion = ProKeysAlignment.Version;
            }

            // Ensure the highway transform is pushed once during gameplay, when the camera is
            // guaranteed registered (FinishInitialization may run before that).
            if (ProKeysAlignment.Enabled && !_alignmentPushedOnce)
            {
                PushHighwayAlign(ProKeysAlignment.HScale, ProKeysAlignment.HOffset);
                _alignmentPushedOnce = true;
            }

            // In all-keys mode the keyboard is frozen; skip range shifting and shift indicators.
            if (!ProKeysAlignment.Enabled)
            {
                UpdatePhrases(visualTime);
                UpdateRange(visualTime);
            }
        }

        protected override void ResetVisuals()
        {
            base.ResetVisuals();

            _chordBarPool.ReturnAllObjects();
        }

        private void UpdatePhrases(double visualTime)
        {
            while (_rangeShiftIndex < _rangeShifts.Count && _rangeShifts[_rangeShiftIndex].Time <= visualTime)
            {
                var rangeShift = _rangeShifts[_rangeShiftIndex];

                const double rangeShiftTime = 0.25;
                RangeShiftTo(rangeShift, rangeShiftTime);

                _rangeShiftIndex++;
            }

            while (_shiftIndicatorIndex < _shiftIndicators.Count
                && _shiftIndicators[_shiftIndicatorIndex].Time <= visualTime + SpawnTimeOffset)
            {
                var shiftIndicator = _shiftIndicators[_shiftIndicatorIndex];

                // Skip this frame if the pool is full
                if (!_shiftIndicatorPool.CanSpawnAmount(1))
                {
                    break;
                }

                var poolable = _shiftIndicatorPool.TakeWithoutEnabling();
                if (poolable == null)
                {
                    YargLogger.LogWarning("Attempted to spawn shift indicator, but it's at its cap!");
                    break;
                }

                YargLogger.LogDebug("Shift indicator spawned!");

                ((ProKeysShiftIndicatorElement) poolable).RangeShiftIndicator = shiftIndicator;
                poolable.EnableFromPool();

                _shiftIndicatorIndex++;
            }
        }

        private void UpdateRange(double visualTime)
        {
            if (!_isOffsetChanging)
            {
                return;
            }

            float changePercent = (float) YargMath.InverseLerpD(_offsetStartTime, _offsetEndTime, visualTime);

            // Because the range shift is called when resetting practice mode, the start time
            // will be that of the previous section causing the real time to be less than the start time.
            // In that case, just complete the range shift immediately.
            if (visualTime < _offsetStartTime)
            {
                changePercent = 1f;
            }

            if (changePercent >= 1f)
            {
                // If the change has finished, stop!
                _isOffsetChanging = false;
                _currentOffset = _targetOffset;
            }
            else
            {
                _currentOffset = Mathf.Lerp(_previousOffset, _targetOffset, changePercent);
            }

            // Update the visuals with the new offsets

            var keysTransform = _keysArray.transform;
            keysTransform.localPosition = keysTransform.localPosition.WithX(_currentOffset);

            var overlayTransform = _trackOverlay.transform;
            overlayTransform.localPosition = overlayTransform.localPosition.WithX(_currentOffset);

            foreach (var note in NotePool.AllSpawned)
            {
                (note as ProKeysNoteElement)?.UpdateXPosition();
            }

            foreach (var bar in _chordBarPool.AllSpawned)
            {
                (bar as ProKeysChordBarElement)?.UpdateXPosition();
            }
        }

        // Re-lays out keys/overlay/notes for the current mode and pushes the highway's horizontal
        // scale/offset to the renderer. The world keyboard stays at x=0; positioning is via the
        // post-projection in all-keys mode.
        private void ReapplyAlignment()
        {
            _keysArray.Relayout();
            _trackOverlay.Relayout();

            _isOffsetChanging = false;
            _currentOffset = 0f;
            _keysArray.transform.localPosition = _keysArray.transform.localPosition.WithX(0f);
            _trackOverlay.transform.localPosition = _trackOverlay.transform.localPosition.WithX(0f);

            foreach (var note in NotePool.AllSpawned)
            {
                (note as ProKeysNoteElement)?.UpdateXPosition();
            }
            foreach (var bar in _chordBarPool.AllSpawned)
            {
                (bar as ProKeysChordBarElement)?.UpdateXPosition();
            }

            if (ProKeysAlignment.Enabled)
            {
                PushHighwayAlign(ProKeysAlignment.HScale, ProKeysAlignment.HOffset);
            }
            else
            {
                PushHighwayAlign(1f, 0f);
                // Resume range shifts from the start of the chart.
                _rangeShiftIndex = 0;
                _shiftIndicatorIndex = 0;
            }
        }

        private void PushHighwayAlign(float scale, float offset)
        {
            // The base HighwayCameraRendering field isn't wired up (the renderer is a shared scene
            // object), so resolve it at runtime and cache it.
            if (_highwayRenderer == null)
            {
                _highwayRenderer = HighwayCameraRendering != null
                    ? HighwayCameraRendering
                    : FindAnyObjectByType<HighwayCameraRendering>();
            }

            if (_highwayRenderer != null)
            {
                _highwayRenderer.SetHighwayHorizontalAlign(HighwayIndex, scale, offset);
            }
        }

        // Alignment tuning hotkeys, processed once per frame across all Pro Keys players.
        //   F8        toggle all-keys mode       F9 / F10  highway narrower / wider
        //   F11 / F12 slide highway L / R        Shift     fine adjustment
        private void HandleAlignmentInput()
        {
            if (Time.frameCount == _lastAlignmentInputFrame)
            {
                return;
            }
            _lastAlignmentInputFrame = Time.frameCount;

            var keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            ProKeysAlignment.EnsureLoaded();

            if (keyboard.f8Key.wasPressedThisFrame)
            {
                ProKeysAlignment.Enabled = !ProKeysAlignment.Enabled;
                ProKeysAlignment.Bump();
                ProKeysAlignment.Save();
                YargLogger.LogFormatInfo("Pro Keys all-keys mode: {0}", ProKeysAlignment.Enabled);
            }

            if (!ProKeysAlignment.Enabled)
            {
                _wasAdjustingAlignment = false;
                return;
            }

            bool fine = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            float dt = Time.unscaledDeltaTime;
            float scaleRate = fine ? 0.15f : 0.6f;
            float offsetRate = fine ? 0.1f : 0.4f;

            bool adjusting = false;
            if (keyboard.f9Key.isPressed)  { ProKeysAlignment.HScale -= scaleRate * dt; adjusting = true; }
            if (keyboard.f10Key.isPressed) { ProKeysAlignment.HScale += scaleRate * dt; adjusting = true; }
            if (keyboard.f11Key.isPressed) { ProKeysAlignment.HOffset -= offsetRate * dt; adjusting = true; }
            if (keyboard.f12Key.isPressed) { ProKeysAlignment.HOffset += offsetRate * dt; adjusting = true; }

            if (adjusting)
            {
                ProKeysAlignment.HScale = Mathf.Clamp(ProKeysAlignment.HScale,
                    ProKeysAlignment.MIN_HSCALE, ProKeysAlignment.MAX_HSCALE);
                ProKeysAlignment.HOffset = Mathf.Clamp(ProKeysAlignment.HOffset,
                    ProKeysAlignment.MIN_HOFFSET, ProKeysAlignment.MAX_HOFFSET);
                ProKeysAlignment.Bump();
                _wasAdjustingAlignment = true;
            }
            else if (_wasAdjustingAlignment)
            {
                ProKeysAlignment.Save();
                _wasAdjustingAlignment = false;
                YargLogger.LogFormatInfo("Pro Keys alignment saved: hScale={0}, hOffset={1}",
                    ProKeysAlignment.HScale, ProKeysAlignment.HOffset);
            }
        }

        public override void SetStemMuteState(bool muted)
        {
            if (IsStemMuted != muted)
            {
                GameManager.ChangeStemMuteState(SongStem.Keys, muted);
                IsStemMuted = muted;
            }
        }

        protected override void InitializeSpawnedNote(IPoolable poolable, ProKeysNote note)
        {
            ((ProKeysNoteElement) poolable).NoteRef = note;
        }

        protected override void OnNoteSpawned(ProKeysNote parentNote)
        {
            if (parentNote.WasHit || parentNote.ChildNotes.Count <= 0)
            {
                return;
            }

            if (!_chordBarPool.CanSpawnAmount(1))
            {
                return;
            }

            var poolable = _chordBarPool.KeyedTakeWithoutEnabling(parentNote);
            if (poolable == null)
            {
                YargLogger.LogWarning("Attempted to spawn shift indicator, but it's at its cap!");
                return;
            }

            ((ProKeysChordBarElement) poolable).NoteRef = parentNote;
            poolable.EnableFromPool();
        }

        protected override bool InterceptInput(ref GameInput input)
        {
            var action = input.GetAction<ProKeysAction>();

            // Ignore SP in practice mode
            if (action == ProKeysAction.StarPower && GameManager.IsPractice) return true;

            return false;
        }

        private void GetRangeShifts()
        {
            // Get the range shifts from the phrases

            _rangeShifts = NoteTrack.Phrases
                .Where(phrase => phrase.Type is >= PhraseType.ProKeys_RangeShift0 and <= PhraseType.ProKeys_RangeShift5)
                .Select(phrase =>
                {
                    return new RangeShift
                    {
                        Time = phrase.Time,
                        TimeLength = phrase.TimeLength,

                        Tick = phrase.Tick,
                        TickLength = phrase.TickLength,

                        Key = phrase.Type switch
                        {
                            PhraseType.ProKeys_RangeShift0 => 0,
                            PhraseType.ProKeys_RangeShift1 => 2,
                            PhraseType.ProKeys_RangeShift2 => 4,
                            PhraseType.ProKeys_RangeShift3 => 5,
                            PhraseType.ProKeys_RangeShift4 => 7,
                            PhraseType.ProKeys_RangeShift5 => 9,
                            _                              => throw new Exception("Unreachable")
                        }
                    };
                })
                .ToList();

            // Get the range shift change indicator times based on the strong beatlines

            var beatlines = Beatlines
                .Where(i => i.Type is BeatlineType.Measure or BeatlineType.Strong)
                .ToList();

            _shiftIndicators.Clear();
            int lastShiftKey = 0;
            int beatlineIndex = 0;

            foreach (var shift in _rangeShifts)
            {
                if (shift.Key == lastShiftKey)
                {
                    continue;
                }

                var shiftLeft = shift.Key > lastShiftKey;
                lastShiftKey = shift.Key;

                // Look for the closest beatline index. Since the range shifts are
                // in order, we can just continuously look for the correct beatline
                for (; beatlineIndex < beatlines.Count; beatlineIndex++)
                {
                    if (beatlines[beatlineIndex].Time > shift.Time)
                    {
                        break;
                    }
                }

                // Add the indicators before the range shift
                for (int i = SHIFT_INDICATOR_MEASURES_BEFORE; i >= 1; i--)
                {
                    var realIndex = beatlineIndex - i;

                    // If the indicator is before any measures, skip
                    if (realIndex < 0)
                    {
                        break;
                    }

                    _shiftIndicators.Add(new RangeShiftIndicator
                    {
                        Time = beatlines[realIndex].Time,
                        LeftSide = shiftLeft
                    });
                }
            }
        }

        public override (ReplayFrame Frame, ReplayStats Stats) ConstructReplayData()
        {
            var frame = new ReplayFrame(Player.Profile, EngineParams, Engine.EngineStats, ReplayInputs.ToArray());
            return (frame, Engine.EngineStats.ConstructReplayStats(Player.Profile.Name));
        }

        protected override void FinishDestruction()
        {
            _leftOutOfRangeTween.Kill();
            _rightOutOfRangeTween.Kill();
            base.FinishDestruction();
        }
    }
}