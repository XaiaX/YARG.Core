// pattern: Functional Core
using System;
using System.Collections.Generic;
using YARG.Core.Chart;
using YARG.Core.Input;

namespace YARG.Core.Engine.Drums.Engines
{
    public partial class EliteDrumsEngine
    {
        private enum ClosureDecision { Normal, Ignore, PedalFault, Duplicate }
        private readonly Dictionary<long, ClosureDecision> _closureCompanions = new();
        private readonly HashSet<long> _pedalsWithDuplicate = new();
        private long _closureInputSequence;
        private ClosureDecision _closureDecision;
        private GameInput? _ignoredClosureInput;

        private double _lastChartedClosure = double.NegativeInfinity;
        private EliteDrumNote? _lastPedalTarget;
        private int _lastPedalSources;
        private double PhysicalTimeScale => EngineParameters.SongSpeed > 0 ? EngineParameters.SongSpeed : 1;
        private bool ClatterEnabled => EngineParameters.ClatterEarlyMs != 0 || EngineParameters.ClatterLateMs != 0;

        public Action<HiHatClosureObservation>? OnHiHatClosurePair;
        /// <summary>True while the paired open-hat fault's feedback and overhit callbacks execute.</summary>
        public bool IsHiHatClosurePedalOverhit => _closureDecision == ClosureDecision.PedalFault;
        public override double InputProcessingDelay => !IsBot && EngineParameters.HiHatClosureSuppression
            ? Math.Max(EngineParameters.HiHatClosureWindow, EngineParameters.ClatterEarlyMs / 1000d) * PhysicalTimeScale
            : 0;

        private void ResetHiHatClosures()
        {
            _closureCompanions?.Clear();
            _pedalsWithDuplicate?.Clear();
            _lastChartedClosure = double.NegativeInfinity;
            _lastPedalTarget = null;
            _lastPedalSources = 0;
            _closureInputSequence = 0;
            _closureDecision = ClosureDecision.Normal;
            _ignoredClosureInput = null;
        }

        private static bool IsClosureInput(GameInput input, bool pedalClosed)
        {
            var action = ResolveHiHatAction(input.GetAction<EliteDrumsAction>(), pedalClosed);
            if (action is EliteDrumsAction.EliteHiHatPosition or EliteDrumsAction.EliteHiHatPedalHit)
                return input.Integer == 1;
            if (action is not (EliteDrumsAction.EliteStomp or EliteDrumsAction.EliteClosedHiHat)) return false;
            if (action == EliteDrumsAction.EliteStomp && input.Integer == 1) return true;
            return input.Integer != 1 && input.Axis > 0 && !float.IsNaN(input.Axis) && !float.IsInfinity(input.Axis);
        }

        private static bool IsPedalClosure(GameInput input, bool pedalClosed) => IsClosureInput(input, pedalClosed) &&
            ResolveHiHatAction(input.GetAction<EliteDrumsAction>(), pedalClosed) != EliteDrumsAction.EliteClosedHiHat;

        private static int PedalClosureSource(EliteDrumsAction action) => action switch
        {
            EliteDrumsAction.EliteStomp => 1,
            EliteDrumsAction.EliteHiHatPosition => 2,
            EliteDrumsAction.EliteHiHatPedalHit => 4,
            _ => 0
        };

        private bool ReserveDuplicatePedal(GameInput pedal, long pedalSequence, long currentSequence,
            double availableUntil)
        {
            int sources = PedalClosureSource(pedal.GetAction<EliteDrumsAction>());
            int allowedSources = EngineParameters.StompSatisfiesSplash ? 7 : 3;
            bool reserved = false;
            long sequence = currentSequence;
            foreach (var candidate in InputQueue)
            {
                sequence++;
                if (candidate.Time > availableUntil) break;
                int source = PedalClosureSource(candidate.GetAction<EliteDrumsAction>());
                if (sequence <= pedalSequence || (source & allowedSources) == 0 || (source & sources) != 0 ||
                    !IsClosureInput(candidate, _hiHatPedalClosed) || _closureCompanions.ContainsKey(sequence))
                    continue;

                _closureCompanions.Add(sequence, ClosureDecision.Duplicate);
                sources |= source;
                reserved = true;
            }
            return reserved;
        }

        private EliteDrumNote? NearbyTarget(EliteDrumNote.EliteDrumPad pad, double time)
        {
            var window = EngineParameters.HitWindow;
            double first = time - window.GetBackEnd(window.MaxWindow);
            double last = time - window.GetFrontEnd(window.MaxWindow);
            // Include recently judged heads so that a second physical signal from the
            // same closure can still identify its target after the first signal scores.
            int i = NoteIndex;
            while (i > 0 && Notes[i - 1].Time >= first) i--;
            EliteDrumNote? nearest = null;
            for (; i < Notes.Count && Notes[i].Time <= last; i++)
            {
                foreach (var note in Notes[i].AllNotes)
                {
                    if (note.Pad == (int)pad && !note.IsInvisibleTerminator && IsNoteInWindow(note, time) &&
                        (nearest == null || Math.Abs(note.Time - time) < Math.Abs(nearest.Time - time)))
                        nearest = note;
                }
            }
            return nearest;
        }

        private bool ProtectHandStrike(double time) =>
            NearbyTarget(EliteDrumNote.EliteDrumPad.HiHat, time) != null ||
            NearbyTarget(EliteDrumNote.EliteDrumPad.Wildcard, time) != null ||
            (_pendingFlams.TryGetValue((int)EliteDrumNote.EliteDrumPad.HiHat, out var flam) &&
                time >= flam.Start && time <= flam.End) ||
            _authoredLanes.ProtectsPlayableInterval((int)EliteDrumNote.EliteDrumPad.HiHat, time);

        private EliteDrumNote? ClatterPedalTarget(GameInput input)
        {
            var action = input.GetAction<EliteDrumsAction>();
            bool splash = action == EliteDrumsAction.EliteSplash;
            if (splash ? !(input.Integer == 1 || input.Axis > 0) : !IsPedalClosure(input, _hiHatPedalClosed))
                return null;
            var target = NearbyTarget(EliteDrumNote.EliteDrumPad.HatPedal, input.Time);
            return target != null && !target.WasMissed && (!target.WasHit || target == _lastPedalTarget) &&
                Matches(splash ? action : EliteDrumsAction.EliteStomp, target) ? target : null;
        }

        private bool IsChartedClatter(GameInput strike)
        {
            var action = ResolveHiHatAction(strike.GetAction<EliteDrumsAction>(), _hiHatPedalClosed);
            if (action is not (EliteDrumsAction.EliteOpenHiHat or EliteDrumsAction.EliteClosedHiHat) ||
                !(strike.Axis > 0) || ProtectHandStrike(strike.Time)) return false;

            if (EngineParameters.ClatterLateMs > 0 &&
                strike.Time <= _lastChartedClosure + EngineParameters.ClatterLateMs * .001 * PhysicalTimeScale)
                return true;

            if (EngineParameters.ClatterEarlyMs == 0) return false;
            double until = strike.Time + EngineParameters.ClatterEarlyMs * .001 * PhysicalTimeScale;
            foreach (var candidate in InputQueue)
            {
                if (candidate.Time > until) break;
                if (ClatterPedalTarget(candidate) != null)
                    return true;
            }
            return false;
        }

        private ClosureDecision ResolveHiHatClosure(GameInput input)
        {
            if (!EngineParameters.HiHatClosureSuppression || IsBot) return ClosureDecision.Normal;
            long sequence = _closureInputSequence++;
            _closureCompanions.Remove(sequence, out var reserved);
            if (ClatterEnabled && ClatterPedalTarget(input) is { } target)
            {
                var action = input.GetAction<EliteDrumsAction>();
                int source = action == EliteDrumsAction.EliteSplash ? 8 : PedalClosureSource(action);
                // A bound foot note can corroborate closure in either device order.
                // When both can play the same head, score the calibrated CC edge.
                if (action == EliteDrumsAction.EliteStomp && !target.WasHit)
                {
                    foreach (var candidate in InputQueue)
                    {
                        if (candidate.Time > input.Time + InputProcessingDelay) break;
                        if (candidate.GetAction<EliteDrumsAction>() == EliteDrumsAction.EliteHiHatPosition &&
                            ClatterPedalTarget(candidate) == target)
                        {
                            _lastChartedClosure = input.Time;
                            return ClosureDecision.Duplicate;
                        }
                    }
                }
                bool duplicate = target == _lastPedalTarget && (_lastPedalSources & source) == 0 &&
                    input.Time <= _lastChartedClosure + InputProcessingDelay;
                _lastPedalSources = duplicate ? _lastPedalSources | source : source;
                _lastPedalTarget = target;
                _lastChartedClosure = input.Time;
                if (duplicate) reserved = ClosureDecision.Duplicate;
            }
            if (reserved == ClosureDecision.Normal && ClatterEnabled && IsChartedClatter(input))
                return ClosureDecision.Ignore;
            if (reserved == ClosureDecision.Duplicate || !IsClosureInput(input, _hiHatPedalClosed)) return reserved;

            double availableUntil = input.Time + EngineParameters.HiHatClosureWindow * PhysicalTimeScale;
            bool firstIsPedal = IsPedalClosure(input, _hiHatPedalClosed);
            if (firstIsPedal && !_pedalsWithDuplicate.Remove(sequence))
                ReserveDuplicatePedal(input, sequence, sequence, availableUntil);
            if (reserved != ClosureDecision.Normal) return reserved;

            long companionSequence = sequence;
            bool pedalClosed = _hiHatPedalClosed;
            foreach (var companion in InputQueue)
            {
                companionSequence++;
                if (companion.Time > availableUntil) break;
                // Classify a future generic strike using state at its own timestamp,
                // including pedal transitions queued between the current input and it.
                if (companion.GetAction<EliteDrumsAction>() == EliteDrumsAction.EliteHiHatPedalState)
                    pedalClosed = companion.Integer == 1;
                else if (companion.GetAction<EliteDrumsAction>() == EliteDrumsAction.EliteHiHatPedalHit &&
                    companion.Integer == 1)
                    pedalClosed = true;
                if (!IsClosureInput(companion, pedalClosed) || IsPedalClosure(companion, pedalClosed) == firstIsPedal) continue;
                bool alreadyReserved = _closureCompanions.TryGetValue(companionSequence, out var decision);
                if (decision == ClosureDecision.Duplicate) continue;
                // A second strike must skip the redundant pedal source even if the first
                // strike reserved the primary before the redundant event arrived.
                if (!firstIsPedal && !_pedalsWithDuplicate.Contains(companionSequence) &&
                    ReserveDuplicatePedal(companion, companionSequence, sequence, availableUntil))
                    _pedalsWithDuplicate.Add(companionSequence);
                if (alreadyReserved) continue;

                var pedal = firstIsPedal ? input : companion;
                var closed = firstIsPedal ? companion : input;
                var disposition = ClassifyHiHatClosure(pedal.Time, closed.Time);
                // On a pedal-only gem the asymmetric clatter windows own the hand
                // decision; do not also apply the legacy symmetric 30 ms pairing.
                if (ClatterEnabled && disposition == HiHatClosureDisposition.Stomp) continue;
                var pedalDecision = disposition switch {
                    HiHatClosureDisposition.Stomp or HiHatClosureDisposition.Both => ClosureDecision.Normal,
                    HiHatClosureDisposition.OpenHatPedalFault => ClosureDecision.PedalFault,
                    _ => ClosureDecision.Ignore
                };
                var cymbalDecision = disposition is HiHatClosureDisposition.Cymbal or HiHatClosureDisposition.Both
                    ? ClosureDecision.Normal : ClosureDecision.Ignore;
                _closureCompanions.Add(companionSequence, firstIsPedal ? cymbalDecision : pedalDecision);
                OnHiHatClosurePair?.Invoke(new HiHatClosureObservation(pedal, closed, disposition));
                return firstIsPedal ? pedalDecision : cymbalDecision;
            }
            return ClosureDecision.Normal;
        }

        private HiHatClosureDisposition ClassifyHiHatClosure(double pedalTime, double closedTime)
        {
            bool stomp = false, cymbal = false, open = false;
            var window = EngineParameters.HitWindow;
            double latestOnset = Math.Max(pedalTime, closedTime) - window.GetFrontEnd(window.MaxWindow);
            for (int i = NoteIndex; i < Notes.Count; i++)
            {
                if (Notes[i].Time > latestOnset) break;
                foreach (var note in Notes[i].AllNotes)
                {
                    if (note.WasHit || note.WasMissed || note.IsInvisibleTerminator) continue;
                    if (note.Pad == (int)EliteDrumNote.EliteDrumPad.HatPedal &&
                        Matches(EliteDrumsAction.EliteStomp, note) &&
                        IsNoteInWindow(note, out _, pedalTime)) stomp = true;
                    if (!IsNoteInWindow(note, out _, closedTime)) continue;
                    if (Matches(EliteDrumsAction.EliteClosedHiHat, note) ||
                        HiHatArticulationDivisor(EliteDrumsAction.EliteClosedHiHat, note) > 1) cymbal = true;
                    if (note.Pad == (int)EliteDrumNote.EliteDrumPad.HiHat && note.IsOpen) open = true;
                }
            }
            // A valid second flam strike is still a cymbal target after its head was hit.
            if (_pendingFlams.TryGetValue((int)EliteDrumNote.EliteDrumPad.HiHat, out var flam) &&
                closedTime >= flam.Start && closedTime <= flam.End &&
                (Matches(EliteDrumsAction.EliteClosedHiHat, flam.Note) ||
                    HiHatArticulationDivisor(EliteDrumsAction.EliteClosedHiHat, flam.Note) > 1)) cymbal = true;
            if (stomp) return cymbal ? HiHatClosureDisposition.Both : HiHatClosureDisposition.Stomp;
            if (cymbal) return HiHatClosureDisposition.Cymbal;
            if (_authoredLanes.ProtectsPlayableInterval((int)EliteDrumNote.EliteDrumPad.HatPedal, pedalTime))
                return HiHatClosureDisposition.Forgiven;
            return open || WouldBreakHiHatSustain(pedalTime)
                ? HiHatClosureDisposition.OpenHatPedalFault : HiHatClosureDisposition.Forgiven;
        }
    }
}
