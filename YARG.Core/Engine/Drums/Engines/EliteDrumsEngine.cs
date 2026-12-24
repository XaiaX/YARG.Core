// pattern: Functional Core
using System;
using System.Collections.Generic;
using YARG.Core.Chart;
using YARG.Core.Diagnostics;
using YARG.Core.Input;
using YARG.Core.Game;
using YARG.Core.Utility;

namespace YARG.Core.Engine.Drums.Engines
{
    /// <summary>Scores native Elite drum notes without converting them to four- or five-lane notes.</summary>
    public partial class EliteDrumsEngine : BaseEngine<EliteDrumNote, DrumsEngineParameters, DrumsStats>
    {
        public delegate void PadHitEvent(EliteDrumsAction action, bool noteWasHit, bool wereBonusPointsAwarded,
            bool wasOverhitInLane, DrumNoteType type, float velocity);

        public PadHitEvent? OnPadHit;
        public Action? OnOverhit;
        /// <summary>One optional second flam strike, without another note lifecycle or dynamics award.</summary>
        public Action<EliteDrumNote, EliteDrumsAction, float, bool>? OnFlamFollowUp;

        private readonly FlamDynamics _flamDynamics;
        private readonly Dictionary<int, (EliteDrumNote Note, double Start, double End)> _pendingFlams = new();

        private bool IsScoringFlam(EliteDrumNote note) => note.IsHandFlam ||
            note.IsKickFlam && EngineParameters.ClassicArticulationRuleset >= DrumsEngineParameters.CLASSIC_ARTICULATIONS_V2;

        private static bool IsFlatHandFlam(EliteDrumNote note) => note.IsHandFlam && note.IsFlatFlam;

        private bool TryFlamFollowUp(EliteDrumsAction action, bool allowMisarticulated = true)
        {
            if (!TryAuthoredPad(action, out int pad) || !_pendingFlams.TryGetValue(pad, out var pending))
                return false;
            var note = pending.Note;
            if (CurrentTime > pending.End)
            {
                _pendingFlams.Remove(pad);
                return false;
            }
            int divisor = HiHatArticulationDivisor(action, note);
            if (CurrentTime < pending.Start ||
                (divisor > 1 ? !allowMisarticulated : !Matches(action, note))) return false;
            _pendingFlams.Remove(pad);
            _flamDynamics.FollowUp(pad, ref note.HitVelocity, _velocity);
            bool bonus = !IsFlatHandFlam(note);
            if (bonus)
            {
                AwardFlamUnit(POINTS_PER_NOTE / divisor);
                if (divisor > 1) EngineStats.MisarticulatedHiHats++;
            }
            EngineStats.RecordFlamFollowUp(!bonus);
            IsJudgingMisarticulatedHiHat = bonus && divisor > 1;
            try { OnFlamFollowUp?.Invoke(note, action, _velocity.GetValueOrDefault(), bonus); }
            finally { IsJudgingMisarticulatedHiHat = false; }
            return true;
        }

        private void AwardFlamUnit(int points = POINTS_PER_NOTE)
        {
            AddScore(points);
            EngineStats.NoteScore += points;
        }
        /// <summary>Raised for a visible pedal resolved by accessibility assistance, not a physical strike.</summary>
        public Action<EliteDrumNote>? OnPedalAssisted;

        private readonly bool _autoHiHatPedal;
        private readonly EliteDrumsCymbalPair? _cymbalPair;
        private readonly NativeEliteAuthoredLaneMap _authoredLanes;
        public IReadOnlyList<EliteDrumsPlayableLaneSegment> PlayableLaneSegments => _authoredLanes.Segments;
        // Preserve chart parent/child order and identity, including projected/chord members.
        // Only membership is prepared at load; deadlines and coverage are evaluated live.
        private readonly List<(EliteDrumNote Note, double ParentTime)> _rollCandidates = new();
        // Array-backed unresolved chain: removal is O(1), with no gameplay allocations.
        private int[] _nextRollCandidate = Array.Empty<int>();
        private double[] _earliestRemainingRollTime = Array.Empty<double>();
        private int _firstRollCandidate;
        private EliteDrumsAction? _action;
        private float? _velocity;
        private bool _hiHatPedalClosed;

        public EliteDrumsEngine(InstrumentDifficulty<EliteDrumNote> chart, SyncTrack syncTrack,
            DrumsEngineParameters engineParameters, bool isBot, bool isMidiDrumsInput,
            bool autoHiHatPedal = false, EliteDrumsLayoutPreset? cymbalLayout = null)
            : base(PrepareCymbals(chart, cymbalLayout, engineParameters.EliteCymbalMergePolicy), syncTrack, engineParameters, true, isBot)
        {
            _flamDynamics = new FlamDynamics(EngineStats, AddScore);
            _autoHiHatPedal = autoHiHatPedal;
            if (EliteDrumsCymbalProjection.TryGetPair(cymbalLayout, engineParameters.EliteCymbalMergePolicy, out var pair))
                _cymbalPair = pair;
            _authoredLanes = new NativeEliteAuthoredLaneMap(chart, syncTrack, engineParameters.HitWindow.LaneAutohitWindow,
                engineParameters.HitWindow.LaneProximityProtectionWindow, note =>
                {
                    double window = EngineParameters.HitWindow.CalculateHitWindow(GetAverageNoteDistance(note));
                    return (EngineParameters.HitWindow.GetFrontEnd(window), EngineParameters.HitWindow.GetBackEnd(window));
                }, _cymbalPair != null && engineParameters.EliteCymbalMergePolicy >= EliteDrumsCymbalProjection.PHYSICAL_UNION_POLICY,
                engineParameters.LaneRules != DrumsEngineParameters.NativeLaneRules.RequireOpener,
                engineParameters.EnableLanes && engineParameters.LaneRules == DrumsEngineParameters.NativeLaneRules.ProtectPlayableInterval);
            EngineStats.OptionalPedalAccuracyEnabled = autoHiHatPedal;
            // Invisible pedal terminators are chart control events, not playable notes.
            var indexed = new HashSet<EliteDrumNote>();
            foreach (var parent in Notes)
            {
                foreach (var note in parent.AllNotes)
                {
                    if (_authoredLanes.Contains(note) && indexed.Add(note))
                        _rollCandidates.Add((note, parent.Time));
                    if (!parent.IsBigRockEnding && !note.IsBigRockEnding && !note.IsInvisibleTerminator &&
                        !(_autoHiHatPedal && IsPlayablePedal(note)) && IsScoringFlam(note))
                        EngineStats.CountFlam(IsFlatHandFlam(note));
                    if (note.IsInvisibleTerminator)
                    {
                        // BaseEngine already excludes BRE parents from the denominator.
                        if (!parent.IsBigRockEnding) EngineStats.TotalNotes--;
                    }
                    else if (_autoHiHatPedal && IsPlayablePedal(note))
                    {
                        if (!note.IsBigRockEnding) EngineStats.TotalNotes--;
                        EngineStats.OptionalPedalNotes++;
                    }
                    else if (note.IsAccent)
                    {
                        EngineStats.TotalAccents++;
                    }
                    else if (note.IsGhost)
                    {
                        EngineStats.TotalGhosts++;
                    }
                }
            }
            _nextRollCandidate = new int[_rollCandidates.Count];
            _earliestRemainingRollTime = new double[_rollCandidates.Count];
            double earliest = double.PositiveInfinity;
            for (int i = _rollCandidates.Count - 1; i >= 0; i--)
            {
                // Use a suffix minimum rather than assuming every child's seconds
                // match its parent. No continuation deadline precedes its note time.
                earliest = Math.Min(earliest, _rollCandidates[i].Note.Time);
                _earliestRemainingRollTime[i] = earliest;
            }
            ResetRollCandidates();
            EngineStats.TotalChords = EngineStats.TotalNotes;
            InitializeHiHatSustains(chart, syncTrack);
            GetWaitCountdowns(Notes, note => _hiHatGenerators.TryGetValue(note, out var sustain)
                ? (sustain.EndTime, sustain.EndTick) : (note.TimeEnd, note.TickEnd));
        }

        private static InstrumentDifficulty<EliteDrumNote> PrepareCymbals(
            InstrumentDifficulty<EliteDrumNote> chart, EliteDrumsLayoutPreset? layout, byte policy)
        {
            EliteDrumsCymbalProjection.Apply(chart, layout, policy);
            return chart;
        }

        public override void Reset(bool keepCurrentButtons = false)
        {
            _action = null;
            _velocity = null;
            _hiHatPedalClosed = false;
            _processingPhysicalInput = false;
            _faultInInputGroup = false;
            _resolvingAuthoredContinuation = false;
            _authoredLanes?.Reset();
            ResetRollCandidates();
            _flamDynamics?.Reset();
            _pendingFlams?.Clear();
            ResetHiHatClosures();
            ResetHiHatSustains();
            base.Reset(keepCurrentButtons);
        }

        private void ResetRollCandidates()
        {
            _firstRollCandidate = 0;
            // Base construction calls Reset before the derived fields exist.
            if (_nextRollCandidate is null) return;
            for (int i = 0; i < _nextRollCandidate.Length; i++) _nextRollCandidate[i] = i + 1;
        }

        private void RetireRollCandidate(int previous, int index)
        {
            if (previous < 0) _firstRollCandidate = _nextRollCandidate[index];
            else _nextRollCandidate[previous] = _nextRollCandidate[index];
        }

        protected override bool DrainSameTimestampInputs => true;

        protected override void GenerateQueuedUpdates(double nextTime)
        {
            using var timing = TargetedPerformance.Measure(TargetedOperation.RollSchedule);
            var diagnostics = TargetedPerformance.Current;
            long examined = 0, queued = 0;
            base.GenerateQueuedUpdates(nextTime);
            if (_authoredLanes is null) return;
            for (int index = _firstRollCandidate, previous = -1; index < _rollCandidates.Count;
                index = _nextRollCandidate[index])
            {
                if (_earliestRemainingRollTime[index] >= nextTime) break;
                var note = _rollCandidates[index].Note;
                if (diagnostics != null) examined++;
                if (note.WasHit || note.WasMissed || note.IsInvisibleTerminator)
                {
                    RetireRollCandidate(previous, index);
                    continue;
                }
                previous = index;
                var deadline = AuthoredContinuationDeadline(note);
                if (deadline is { } when && when > CurrentTime && when < nextTime)
                {
                    QueueUpdateTime(when, "native authored-lane cadence");
                    if (diagnostics != null) queued++;
                }
            }
            diagnostics?.RecordScheduling(examined, queued);
        }

        private double? AuthoredContinuationDeadline(EliteDrumNote note)
        {
            double window = EngineParameters.HitWindow.CalculateHitWindow(GetAverageNoteDistance(note));
            return _authoredLanes.NextContinuationDeadline(note,
                MathUtil.BitIncrement(note.Time + EngineParameters.HitWindow.GetBackEnd(window)));
        }

        private bool _faultInInputGroup;
        protected override void AfterInputTimestamp(double time)
        {
            _processingPhysicalInput = false;
            // Earlier faults suppress earlier cadence but not an already entered
            // new phrase; defer their barrier until exact-T physical priority ends.
            ResolveAuthoredCadence(time);
            if (_faultInInputGroup)
            {
                _authoredLanes.LatchBarrier(time);
                _faultInInputGroup = false;
            }
        }
        protected override void AfterFrameUpdate(double time)
        {
            ResolveAuthoredCadence(time);
            ResolvePedalsThrough(time);
            _flamDynamics.Expire(time);
        }

        private void ResolveAuthoredCadenceBefore(double time)
        {
            if (NoteIndex >= Notes.Count) return;
            // Exact-T cadence waits until all physical inputs at T are drained;
            // this first input must not steal a matching later strike in the group.
            ResolveAuthoredCadence(MathUtil.BitDecrement(time));
        }

        private void ResolveAuthoredCadence(double time, EliteDrumsAction? physicalAction = null)
        {
            using var timing = TargetedPerformance.Measure(TargetedOperation.RollResolve);
            var diagnostics = TargetedPerformance.Current;
            long examined = 0;
            if (NoteIndex >= Notes.Count) return;
            for (int index = _firstRollCandidate, previous = -1; index < _rollCandidates.Count;
                index = _nextRollCandidate[index])
            {
                var candidate = _rollCandidates[index];
                if (candidate.ParentTime > time) break;
                var note = candidate.Note;
                if (diagnostics != null) examined++;
                if (note.WasHit || note.WasMissed || note.IsInvisibleTerminator)
                {
                    RetireRollCandidate(previous, index);
                    continue;
                }
                previous = index;
                if ((IsBot && note.Time <= time && IsNoteInWindow(note, time)) ||
                    (_autoHiHatPedal && IsPlayablePedal(note)) ||
                    AuthoredContinuationDeadline(note) is not { } cadence ||
                    (physicalAction is { } action && Matches(action, note) &&
                        IsNoteInWindow(note, time)) ||
                    time < cadence || !_authoredLanes.CanContinue(note, time)) continue;
                _resolvingAuthoredContinuation = true;
                try
                {
                    HitNote(note);
                }
                finally { _resolvingAuthoredContinuation = false; }
            }
            diagnostics?.RecordResolution(examined);
        }

        private static bool IsPlayablePedal(EliteDrumNote note) =>
            note.Pad == (int) EliteDrumNote.EliteDrumPad.HatPedal && !note.IsInvisibleTerminator;

        // BaseEngine drains every queued physical/replay input at a timestamp before this
        // finalizer runs. A same-time hand strike therefore cannot steal a later pedal strike.
        // The frame barrier finalizes a group after every physical input at T.
        private void ResolvePedalsThrough(double time) => ResolvePedals(time);

        private void ResolvePedals(double time)
        {
            if (!_autoHiHatPedal) return;
            foreach (var parent in Notes)
            {
                if (parent.Time > time) break;
                foreach (var note in parent.AllNotes)
                {
                    if (!IsPlayablePedal(note) || note.WasHit || note.WasMissed) continue;
                    // Do not leapfrog a still-hittable required parent. Its remaining
                    // ordinary window takes precedence over the optional deadline.
                    bool blocked = false;
                    for (int preceding = NoteIndex; preceding < Notes.Count &&
                        !ReferenceEquals(Notes[preceding], parent); preceding++)
                    {
                        foreach (var required in Notes[preceding].AllNotes)
                        {
                            if (required.WasHit || required.WasMissed || required.IsInvisibleTerminator ||
                                (_autoHiHatPedal && IsPlayablePedal(required))) continue;
                            if (IsNoteInWindow(required, out _, time) || required.Time > time)
                                blocked = true;
                        }
                    }
                    if (blocked) continue;
                    // Once earlier windows expire, journal their misses before
                    // advancing the optional source through the base lifecycle.
                    for (int preceding = NoteIndex; preceding < Notes.Count &&
                        !ReferenceEquals(Notes[preceding], parent); preceding++)
                    {
                        foreach (var required in Notes[preceding].AllNotes)
                        {
                            if (!required.WasHit && !required.WasMissed && !required.IsInvisibleTerminator &&
                                !IsPlayablePedal(required))
                                MissNote(required);
                        }
                    }
                    // A note's own time is the deadline; assisted hits are distinct from
                    // ordinary hit paths and leave score, combo and accuracy untouched.
                    // The bot has already judged the hand members in frame hit logic.
                    // Finalize preceding required members before the optional chord
                    // parent can advance the base lifecycle.
                    if (NoteIndex < Notes.Count && ReferenceEquals(parent, Notes[NoteIndex]))
                    {
                        foreach (var sibling in parent.AllNotes)
                        {
                            if (ReferenceEquals(sibling, note) || sibling.WasHit || sibling.WasMissed ||
                                IsPlayablePedal(sibling) || sibling.IsInvisibleTerminator) continue;
                            if (IsNoteInWindow(sibling, out _, time) || sibling.Time > time)
                                blocked = true;
                            else if (sibling.Time < time) MissNote(sibling);
                        }
                        if (blocked) continue;
                    }
                    note.SetHitState(true, false);
                    _authoredLanes.Refresh(note, note.Time);
                    // Assistance cannot earn a phrase on its own. If every other
                    // member of the ending chord was hit physically, however, this
                    // optional pedal must not prevent that completed chord's award.
                    if (note.IsStarPower && note.IsStarPowerEnd && note.ParentOrSelf.WasFullyHit())
                    {
                        bool hasPhysicalSibling = false;
                        foreach (var member in note.ParentOrSelf.AllNotes)
                        {
                            if (member.IsStarPowerEnd && !ReferenceEquals(member, note) &&
                                member.WasHit && !IsPlayablePedal(member))
                                hasPhysicalSibling = true;
                        }
                        if (hasPhysicalSibling)
                        {
                            AwardStarPower(note);
                            EngineStats.StarPowerPhrasesHit++;
                        }
                    }
                    EngineStats.AssistedPedalNotes++;
                    if (CodaHasStarted && note.IsBigRockEnding)
                        Codas[CurrentCodaIndex].HitLane(note.Time, note.Pad);
                    OnPedalAssisted?.Invoke(note);
                    base.HitNote(note);
                }
            }
        }

        protected override void MutateStateWithInput(GameInput input)
        {
            // Settle checkpoints strictly before this input, but leave exact-T
            // continuation for the complete physical timestamp group.
            ResolveAuthoredCadenceBefore(input.Time);
            _processingPhysicalInput = true;
            var action = EliteDrumsCymbalProjection.NormalizeAction(input.GetAction<EliteDrumsAction>(), _cymbalPair);
            if (action == EliteDrumsAction.EliteHiHatPedalHit && input.Integer == 1)
                _hiHatPedalClosed = true;
            _closureDecision = ResolveHiHatClosure(input);
            if (_closureDecision == ClosureDecision.Duplicate) return;
            if (action == EliteDrumsAction.EliteHiHatPedalState)
            {
                _hiHatPedalClosed = input.Integer == 1;
                return;
            }
            action = ResolveHiHatAction(action, _hiHatPedalClosed);
            if (action == EliteDrumsAction.EliteHiHatPedalHit)
            {
                if (input.Integer != 1) return;
                action = EliteDrumsAction.EliteStomp;
                input = GameInput.Create(input.Time, action, true);
            }
            else if (action == EliteDrumsAction.EliteHiHatPosition)
            {
                if ((!EngineParameters.StompSatisfiesSplash && !EngineParameters.HiHatClosureSuppression) ||
                    input.Integer != 1) return;
                action = EliteDrumsAction.EliteStomp;
                input = GameInput.Create(input.Time, action, true);
            }
            // Pair decisions may have been reserved before an intervening open
            // hit activated a tail. Reconsider the pedal when it is consumed.
            if (_closureDecision == ClosureDecision.Ignore && action == EliteDrumsAction.EliteStomp &&
                EngineParameters.EliteHiHatSustains >= 2 && ActiveHiHatSustain != null)
                _closureDecision = ClosureDecision.Normal;
            if (_closureDecision == ClosureDecision.Ignore)
            {
                _ignoredClosureInput = input;
                return;
            }
            if (!IsStrikeAction(action)) return;
            // Pedals are buttons, but historical callers also send positive axes.
            // GameInput is an untagged union: use the action's declared value type.
            bool pedal = action is EliteDrumsAction.EliteStomp or EliteDrumsAction.EliteSplash;
            bool buttonPress = pedal && input.Integer == 1;
            if (buttonPress || (input.Integer != 1 && input.Axis > 0 && !float.IsInfinity(input.Axis)))
            {
                _action = action;
                if (TryAuthoredPad(action, out int pad)) _authoredLanes.Input(pad, input.Time);
                _velocity = buttonPress ? 1f : input.Axis;
            }
        }

        private static EliteDrumsAction ResolveHiHatAction(EliteDrumsAction action, bool pedalClosed) =>
            action == EliteDrumsAction.EliteHiHat
                ? pedalClosed ? EliteDrumsAction.EliteClosedHiHat : EliteDrumsAction.EliteOpenHiHat
                : action;

        protected override void UpdateHitLogic(double time)
        {
            AdvanceHiHatSustain(time);
            UpdateBot(time);
            if (_ignoredClosureInput is { } ignored)
                OnPadHit?.Invoke(ignored.GetAction<EliteDrumsAction>(), false, false, true,
                    DrumNoteType.Neutral, ignored.Integer == 1 ? 1f : ignored.Axis);
            if (IsHiHatClosurePedalOverhit && _action is { } fault)
            {
                if (!TryBreakHiHatSustain(fault))
                {
                    OnPadHit?.Invoke(fault, false, false, false, DrumNoteType.Neutral, _velocity.GetValueOrDefault());
                    Overhit();
                }
            }
            else if (NoteIndex < Notes.Count)
            {
                CheckForNoteHit();
            }
            else if (_action is { } action && !TryFlamFollowUp(action) && !TryBreakHiHatSustain(action))
            {
                // Preserve harmless freestyle feedback after the final note (and
                // on an empty chart); there is no note left to adjudicate or overhit.
                OnPadHit?.Invoke(action, false, false, false, DrumNoteType.Neutral, _velocity.GetValueOrDefault());
            }
            _action = null;
            _velocity = null;
            _ignoredClosureInput = null;
            _closureDecision = ClosureDecision.Normal;
            // Scheduled updates run hit logic, not AfterFrameUpdate. A cadence
            // checkpoint therefore resolves here, but never while a physical
            // input is still being adjudicated at the same timestamp.
            if (!_processingPhysicalInput)
                ResolveAuthoredCadence(time);
        }

        private bool _processingPhysicalInput;
        private bool _resolvingAuthoredContinuation;

        protected override void CheckForNoteHit()
        {
            EliteDrumNote? partialHat = null;
            int partialDivisor = 1;
            for (int i = NoteIndex; i < Notes.Count; i++)
            {
                var parent = Notes[i];
                bool first = i == NoteIndex;
                bool stop = false;
                // Resolve the requested pad before judging unrelated chord members:
                // MIDI parent order is not physical input priority.
                if (_action is { } physicalAction)
                {
                    foreach (var candidate in parent.AllNotes)
                    {
                        if (candidate.WasHit || candidate.WasMissed) continue;
                        int divisor = HiHatArticulationDivisor(physicalAction, candidate);
                        if ((divisor == 1 && !CanNoteBeHit(candidate)) || !IsNoteInWindow(candidate) ||
                            (_autoHiHatPedal && IsPlayablePedal(candidate) &&
                                candidate.Time < CurrentTime)) continue;
                        if (divisor > 1)
                        {
                            // Keep the first partial target while looking for an ordinary
                            // matching hit within the existing timing windows.
                            if (partialHat == null)
                            {
                                partialHat = candidate;
                                partialDivisor = divisor;
                            }
                            continue;
                        }
                        ScorePhysicalHit(candidate, physicalAction, 1);
                        return;
                    }
                }
                // Resolve control-only members before playable hits, regardless of MIDI
                // chord order. They cannot consume an input or block activation completion.
                if (CurrentTime >= parent.Time)
                {
                    foreach (var control in parent.AllNotes)
                    {
                        if (control.IsInvisibleTerminator && !control.WasHit && !control.WasMissed)
                        {
                            control.SetHitState(true, false);
                            base.HitNote(control);
                        }
                    }
                }
                foreach (var note in parent.AllNotes)
                {
                    if (note.WasHit || note.WasMissed)
                    {
                        continue;
                    }
                    if (note.IsInvisibleTerminator) continue;
                    if (_autoHiHatPedal && IsPlayablePedal(note) &&
                        (!_action.HasValue || !Matches(_action.Value, note) ||
                            note.Time < CurrentTime))
                    {
                        // An optional pedal does not obstruct a same-tick hand strike.
                        continue;
                    }
                    if (!IsNoteInWindow(note, out bool missed))
                    {
                        if (_autoHiHatPedal && IsPlayablePedal(note) && CurrentTime > note.Time)
                            continue;
                        if (first && missed)
                        {
                            foreach (var sibling in parent.AllNotes)
                            {
                                if (!sibling.WasHit && !sibling.WasMissed && !sibling.IsInvisibleTerminator &&
                                    !(_autoHiHatPedal && IsPlayablePedal(sibling)))
                                {
                                    MissNote(sibling);
                                }
                            }
                        }
                        stop = true;
                        break;
                    }
                    // Matching input was already adjudicated before the chord-order
                    // miss scan above. No second scoring path is permitted here.
                }
                if (stop) break;
            }
            if (_action is { } action)
            {
                bool canScorePartialHat = partialHat is { WasHit: false, WasMissed: false };
                if (TryFlamFollowUp(action, allowMisarticulated: !canScorePartialHat)) return;
                if (canScorePartialHat)
                {
                    ScorePhysicalHit(partialHat!, action, partialDivisor);
                    return;
                }
                // Roll proximity can forgive an overhit, but a real pedal closure
                // outside the playable roll still stops the remaining sustain score.
                if (EngineParameters.EliteHiHatSustains >= 2 && TryBreakHiHatSustain(action)) return;
                if (TryAuthoredPad(action, out int pad) &&
                    _authoredLanes.ProtectStrike(pad, CurrentTime))
                {
                    OnPadHit?.Invoke(action, false, false, true, DrumNoteType.Neutral, _velocity.GetValueOrDefault());
                    return;
                }
                // Only unmatched inputs can break a sustain: actual note judging,
                // including optional-pedal eligibility, has already had priority.
                if (TryBreakHiHatSustain(action)) return;
                OnPadHit?.Invoke(action, false, false, false, DrumNoteType.Neutral, _velocity.GetValueOrDefault());
                // Pedal motion is free outside an active hi-hat sustain. A charted
                // pedal gem still misses normally if no matching strike arrives.
                if (action is EliteDrumsAction.EliteStomp or EliteDrumsAction.EliteSplash) return;
                Overhit();
            }
        }

        private void ScorePhysicalHit(EliteDrumNote note, EliteDrumsAction action, int articulationDivisor)
        {
            bool bonus = !note.IsBigRockEnding && ApplyVelocity(note);
            HitNote(note, false, articulationDivisor);
            int points = POINTS_PER_NOTE / 2 / articulationDivisor;
            OnPadHit?.Invoke(action, true, bonus, false, note.Dynamics, _velocity.GetValueOrDefault());
            if (note.HitVelocity.HasValue &&
                FlamDynamics.CanFollowUpChangeBonus(note.IsGhost, bonus) &&
                _pendingFlams.TryGetValue(note.Pad, out var pending) && pending.Note == note)
            {
                _flamDynamics.Defer(note.Pad, pending.End, note.IsGhost, EngineParameters.VelocityThreshold, points);
            }
            else if (bonus)
            {
                AddScore(points);
                EngineStats.DynamicsBonus += points;
                if (note.IsAccent) EngineStats.AccentsHit++;
                if (note.IsGhost) EngineStats.GhostsHit++;
            }
            _action = null;
        }

        private static bool TryAuthoredPad(EliteDrumsAction action, out int pad)
        {
            pad = action switch
            {
                EliteDrumsAction.Kick => (int) EliteDrumNote.EliteDrumPad.Kick,
                EliteDrumsAction.EliteStomp or EliteDrumsAction.EliteSplash => (int) EliteDrumNote.EliteDrumPad.HatPedal,
                EliteDrumsAction.EliteSnare => (int) EliteDrumNote.EliteDrumPad.Snare,
                EliteDrumsAction.EliteClosedHiHat or EliteDrumsAction.EliteOpenHiHat or
                    EliteDrumsAction.EliteSizzleHiHat => (int) EliteDrumNote.EliteDrumPad.HiHat,
                EliteDrumsAction.EliteLeftCrash => (int) EliteDrumNote.EliteDrumPad.LeftCrash,
                EliteDrumsAction.EliteTom1 => (int) EliteDrumNote.EliteDrumPad.Tom1,
                EliteDrumsAction.EliteTom2 => (int) EliteDrumNote.EliteDrumPad.Tom2,
                EliteDrumsAction.EliteTom3 => (int) EliteDrumNote.EliteDrumPad.Tom3,
                EliteDrumsAction.EliteRide => (int) EliteDrumNote.EliteDrumPad.Ride,
                EliteDrumsAction.EliteRightCrash => (int) EliteDrumNote.EliteDrumPad.RightCrash,
                _ => -1
            };
            return pad >= 0;
        }

        private static bool IsStrikeAction(EliteDrumsAction action) =>
            action is >= EliteDrumsAction.Kick and <= EliteDrumsAction.WildcardPad or
                >= EliteDrumsAction.FourLaneRedDrum and <= EliteDrumsAction.FiveLaneOrangeCymbal;

        private bool Matches(EliteDrumsAction action, EliteDrumNote note)
        {
            return (EliteDrumNote.EliteDrumPad) note.Pad switch
            {
                EliteDrumNote.EliteDrumPad.Wildcard => IsStrikeAction(action),
                EliteDrumNote.EliteDrumPad.Kick => action == EliteDrumsAction.Kick,
                EliteDrumNote.EliteDrumPad.HatPedal => note.HatPedalType switch
                {
                    EliteDrumNote.EliteDrumsHatPedalType.Stomp => action == EliteDrumsAction.EliteStomp,
                    EliteDrumNote.EliteDrumsHatPedalType.Splash => action == EliteDrumsAction.EliteSplash ||
                        EngineParameters.StompSatisfiesSplash && action == EliteDrumsAction.EliteStomp,
                    _ => false
                },
                EliteDrumNote.EliteDrumPad.Snare => action == EliteDrumsAction.EliteSnare,
                EliteDrumNote.EliteDrumPad.HiHat => note.HatState switch
                {
                    EliteDrumNote.EliteDrumsHatState.Open => action is EliteDrumsAction.EliteOpenHiHat or EliteDrumsAction.EliteSizzleHiHat,
                    EliteDrumNote.EliteDrumsHatState.Closed => action is EliteDrumsAction.EliteClosedHiHat or EliteDrumsAction.EliteSizzleHiHat,
                    _ => action is EliteDrumsAction.EliteClosedHiHat or EliteDrumsAction.EliteOpenHiHat or EliteDrumsAction.EliteSizzleHiHat
                },
                EliteDrumNote.EliteDrumPad.LeftCrash => action == EliteDrumsAction.EliteLeftCrash,
                EliteDrumNote.EliteDrumPad.Tom1 => action == EliteDrumsAction.EliteTom1,
                EliteDrumNote.EliteDrumPad.Tom2 => action == EliteDrumsAction.EliteTom2,
                EliteDrumNote.EliteDrumPad.Tom3 => action == EliteDrumsAction.EliteTom3,
                EliteDrumNote.EliteDrumPad.Ride => action == EliteDrumsAction.EliteRide,
                EliteDrumNote.EliteDrumPad.RightCrash => action == EliteDrumsAction.EliteRightCrash,
                _ => false
            };
        }

        protected override bool CanNoteBeHit(EliteDrumNote note) =>
            !note.IsInvisibleTerminator && _action is { } action && Matches(action, note);

        protected override void UpdateBot(double time)
        {
            if (!IsBot || NoteIndex >= Notes.Count || time < Notes[NoteIndex].Time) return;
            foreach (var note in Notes[NoteIndex].AllNotes)
            {
                if (note.WasHit || note.WasMissed || note.IsInvisibleTerminator ||
                    (_autoHiHatPedal && IsPlayablePedal(note))) continue;
                _action = (EliteDrumNote.EliteDrumPad) note.Pad switch
                {
                    EliteDrumNote.EliteDrumPad.HatPedal => note.IsStomp ? EliteDrumsAction.EliteStomp : EliteDrumsAction.EliteSplash,
                    EliteDrumNote.EliteDrumPad.Wildcard => EliteDrumsAction.WildcardPad,
                    EliteDrumNote.EliteDrumPad.Kick => EliteDrumsAction.Kick,
                    EliteDrumNote.EliteDrumPad.Snare => EliteDrumsAction.EliteSnare,
                    EliteDrumNote.EliteDrumPad.HiHat => note.IsOpen ? EliteDrumsAction.EliteOpenHiHat : EliteDrumsAction.EliteClosedHiHat,
                    EliteDrumNote.EliteDrumPad.LeftCrash => EliteDrumsAction.EliteLeftCrash,
                    EliteDrumNote.EliteDrumPad.Tom1 => EliteDrumsAction.EliteTom1,
                    EliteDrumNote.EliteDrumPad.Tom2 => EliteDrumsAction.EliteTom2,
                    EliteDrumNote.EliteDrumPad.Tom3 => EliteDrumsAction.EliteTom3,
                    EliteDrumNote.EliteDrumPad.Ride => EliteDrumsAction.EliteRide,
                    EliteDrumNote.EliteDrumPad.RightCrash => EliteDrumsAction.EliteRightCrash,
                    _ => null
                };
                CheckForNoteHit();
            }
        }

        public void Overhit()
        {
            if ((!IsHiHatSustainOverhit && (NoteIndex == 0 || NoteIndex >= Notes.Count || IsWaitCountdownActive)) ||
                IsCodaActive) return;
            if (CodaHasStarted) Codas[CurrentCodaIndex].Overhit();
            if (NoteIndex < Notes.Count && !Notes[NoteIndex].IsStarPowerStart) StripStarPower(Notes[NoteIndex]);
            ResetCombo();
            if (_processingPhysicalInput) _faultInInputGroup = true;
            else _authoredLanes.LatchBarrier(CurrentTime);
            EngineStats.RecordOverhit((int?) _action);
            UpdateMultiplier();
            OnOverhit?.Invoke();
        }

        protected override void HitNote(EliteDrumNote note) => HitNote(note, false);

        private void HitNote(EliteDrumNote note, bool activationAutoHit, int articulationDivisor = 1)
        {
            if (note.WasHit || note.WasMissed || note.IsInvisibleTerminator) return;
            note.SetHitState(true, false);
            if (_resolvingAuthoredContinuation) TargetedPerformance.Current?.RecordContinuation();
            bool misarticulated = articulationDivisor > 1;
            bool closedAsOpen = misarticulated && note.IsOpen && _action == EliteDrumsAction.EliteClosedHiHat;
            var startedHiHatSustain = closedAsOpen ? null : HitHiHatSustain(note);
            if (closedAsOpen) ForfeitHiHatSustain(note);
            // Every real hit consumes this pad exclusively, including score-free coda
            // notes which return before the ordinary note lifecycle below.
            _flamDynamics.Resolve(note.Pad);
            _pendingFlams.Remove(note.Pad);
            if (CodaHasStarted && note.IsBigRockEnding)
            {
                SkipPreviousNotes(note.ParentOrSelf);
                base.HitNote(note);
                return;
            }
            SkipPreviousNotes(note.ParentOrSelf);
            // A skipped miss must reset visual inheritance before this new
            // activation starts it again. Skip handling may also replace the active interval.
            if (startedHiHatSustain != null && ReferenceEquals(ActiveHiHatSustain, startedHiHatSustain))
                OnHiHatSustainStarted?.Invoke(startedHiHatSustain, CurrentTime);
            if (note.IsStarPower && EngineStats.IsStarPowerActive && EngineParameters.NoStarPowerOverlap)
                StripStarPower(note);
            if (note.IsStarPower && note.IsStarPowerEnd && note.ParentOrSelf.WasFullyHit())
            {
                AwardStarPower(note);
                EngineStats.StarPowerPhrasesHit++;
            }
            if (!activationAutoHit && _action.HasValue && !_resolvingAuthoredContinuation)
                _authoredLanes.Refresh(note, CurrentTime);
            if (!activationAutoHit && note.IsStarPowerActivator && CanStarPowerActivate)
            {
                bool complete = true;
                foreach (var sibling in note.ParentOrSelf.AllNotes)
                {
                    if (sibling.IsStarPowerActivator && !sibling.WasHit) complete = false;
                }
                if (complete) ActivateStarPower();
            }
            if (misarticulated) EngineStats.MisarticulatedHiHats++;
            else IncrementCombo();
            if (_autoHiHatPedal && IsPlayablePedal(note))
                EngineStats.OptionalPedalHits++;
            else
                EngineStats.IncrementNotesHit(note, CurrentTime);
            UpdateMultiplier();
            AddGemScore(note, articulationDivisor, closedAsOpen);
            if (!activationAutoHit && IsScoringFlam(note) && !IsBot && !_resolvingAuthoredContinuation)
            {
                double window = EngineParameters.HitWindow.CalculateHitWindow(GetAverageNoteDistance(note));
                _pendingFlams[note.Pad] = (note, note.Time + EngineParameters.HitWindow.GetFrontEnd(window),
                    note.Time + EngineParameters.HitWindow.GetBackEnd(window));
            }
            if (!activationAutoHit)
            {
                IsJudgingMisarticulatedHiHat = misarticulated;
                IsJudgingClosedAsOpen = closedAsOpen;
                try { OnNoteHit?.Invoke(NoteIndex, note); }
                finally
                {
                    IsJudgingMisarticulatedHiHat = false;
                    IsJudgingClosedAsOpen = false;
                }
            }
            base.HitNote(note);
        }

        protected override void MissNote(EliteDrumNote note)
        {
            if (note.WasHit || note.WasMissed || (_autoHiHatPedal && IsPlayablePedal(note))) return;
            // Judge against the actual engine clock: a late frame or skip must not
            // retroactively score an authored member after its continuation deadline.
            if (_authoredLanes.CanContinue(note, CurrentTime))
            {
                _resolvingAuthoredContinuation = true;
                try { HitNote(note); }
                finally { _resolvingAuthoredContinuation = false; }
                return;
            }
            if (note.IsInvisibleTerminator)
            {
                note.SetHitState(true, false);
                base.HitNote(note);
                return;
            }
            if (CodaHasStarted && note.IsBigRockEnding)
            {
                note.SetHitState(true, true);
                base.HitNote(note);
                return;
            }
            // Like classic drums, an eligible activation gem is optional. Account
            // for its score/combo without deploying SP or simulating a physical hit.
            if (note.IsStarPowerActivator && CanStarPowerActivate)
            {
                HitNote(note, true);
                return;
            }
            note.SetMissState(true, false);
            _authoredLanes.Miss(note);
            if (note.IsStarPower) StripStarPower(note);
            if (!EngineParameters.AlternateGhostScoring || !note.IsGhost)
                ResetCombo();
            UpdateMultiplier();
            OnNoteMissed?.Invoke(NoteIndex, note);
            base.MissNote(note);
        }

        private bool ApplyVelocity(EliteDrumNote note)
        {
            if (note.IsNeutral) return false;
            if (IsBot) return true;
            if (_velocity is not { } velocity) return false;
            note.HitVelocity = velocity;
            return note.IsGhost ? velocity < EngineParameters.VelocityThreshold
                : velocity > 1 - EngineParameters.VelocityThreshold;
        }

        protected override void AddScore(EliteDrumNote note) => AddGemScore(note, 1, false);

        private void AddGemScore(EliteDrumNote note, int articulationDivisor, bool closedAsOpen)
        {
            int unit = POINTS_PER_NOTE / articulationDivisor;
            if (!StartHiHatSustainScore(note, articulationDivisor, closedAsOpen)) AwardFlamUnit(unit);
            // Bot completion is deliberately not a synthetic physical follow-up.
            if (IsScoringFlam(note) && (IsFlatHandFlam(note) || IsBot)) AwardFlamUnit(unit);
        }

        protected override (int baseScore, int noteScore) CalculateChartScores()
        {
            int score = 0, noteScore = 0, combo = 0;
            foreach (var parent in Notes)
            {
                foreach (var note in parent.AllNotes)
                {
                    if (note.IsInvisibleTerminator || note.IsBigRockEnding) continue;
                    int units = IsScoringFlam(note) ? 2 : 1;
                    score += units * POINTS_PER_NOTE * Math.Min(combo / 10 + 1, BaseParameters.MaxMultiplier);
                    noteScore += units * POINTS_PER_NOTE;
                    combo++;
                }
            }
            return (score, noteScore);
        }

        protected override List<CodaSection> GetCodaSections()
        {
            var sections = new List<CodaSection>();
            foreach (var phrase in Chart.Phrases)
            {
                if (phrase.Type == PhraseType.BigRockEnding)
                    sections.Add(new CodaSection(1, phrase.Time, phrase.TimeEnd));
            }
            return sections;
        }

        protected override bool CanSustainHold(EliteDrumNote note) => false;
        protected override bool ProximalLaneForgivesInput(int inputNote, EliteDrumNote laneNote) => false;
    }
}
