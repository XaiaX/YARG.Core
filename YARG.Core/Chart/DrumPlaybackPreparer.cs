// pattern: Functional Core
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YARG.Core.Game;
using YARG.Core.Engine.Drums;
using static YARG.Core.Chart.EliteDrumNote;

namespace YARG.Core.Chart
{
    /// <summary>Player-owned playable notes reconstructed from the exact recorded authored source.</summary>
    public sealed class PreparedDrumPlayback
    {
        public InstrumentDifficulty<DrumNote>? Classic { get; }
        public InstrumentDifficulty<EliteDrumNote>? Elite { get; }
        /// <summary>Available when prepared through PrepareForScore.</summary>
        public DrumScoreIdentity? ScoreIdentity { get; internal set; }
        internal PreparedDrumPlayback(InstrumentDifficulty<DrumNote> classic) => Classic = classic;
        internal PreparedDrumPlayback(InstrumentDifficulty<EliteDrumNote> elite) => Elite = elite;
    }

    public static class DrumPlaybackPreparer
    {
        /// <summary>
        /// Prepares selected playback and compares it with extra kicks disabled on the same source
        /// and tier. Transforms must be deterministic and mutate only the supplied notes: they run
        /// once per variant, never against shared chart or profile state. Keep global setup outside.
        /// The recorded EffectiveExtraContent and replay reconstruction state are not changed.
        /// </summary>
        public static PreparedDrumPlayback PrepareForScore(SongChart chart, ResolvedDrumPlayback playback,
            Action<InstrumentDifficulty<DrumNote>>? pureClassicModifiers = null,
            Action<InstrumentDifficulty<EliteDrumNote>>? pureEliteModifiers = null,
            byte classicArticulationRuleset = DrumsEngineParameters.CURRENT_CLASSIC_ARTICULATIONS,
            EliteDrumsLayoutPreset? eliteCymbalLayout = null,
            byte eliteCymbalMergePolicy = EliteDrumsCymbalProjection.CURRENT_POLICY,
            bool correctedDrumStemRouting = true)
        {
            var selected = Prepare(chart, playback, pureClassicModifiers, pureEliteModifiers, classicArticulationRuleset,
                eliteCymbalLayout, eliteCymbalMergePolicy, correctedDrumStemRouting);
            bool contributes = false;
            if (playback.ExtraKickPolicy == DrumExtraKickPolicy.Include)
            {
                chart.AuthoredDrumSources.TryGetTier(playback.SourceFormat, playback.SourceDifficulty, out var source);
                var disabled = new ResolvedDrumPlayback(playback.RequestedOutput, playback.SourceFormat,
                    playback.BaseDifficulty, playback.SourceDifficulty, source!.Facts.KickPolicy(false),
                    false, playback.ScoreCategory, playback.PolicyVersion);
                var baseline = Prepare(chart, disabled, pureClassicModifiers, pureEliteModifiers, classicArticulationRuleset,
                    eliteCymbalLayout, eliteCymbalMergePolicy, correctedDrumStemRouting);
                contributes = CountScoringUnits(selected, classicArticulationRuleset, kickOnly: true) > CountScoringUnits(baseline, classicArticulationRuleset, kickOnly: true);
            }
            selected.ScoreIdentity = new DrumScoreIdentity(playback.BaseDifficulty, contributes, playback.ScoreCategory);
            return selected;
        }

        /// <summary>Whether this prepared chart has any ordinary playable scoring obligations.</summary>
        public static bool IsPlayable(PreparedDrumPlayback playback) => CountScoringUnits(playback) > 0;

        // Contribution requires kick obligations in the final prepared chart. Beginner collapses
        // kicks to neutral wildcards, whose added total score does not require playing a kick.
        private static int CountScoringUnits(PreparedDrumPlayback playback, byte ruleset = DrumsEngineParameters.CURRENT_CLASSIC_ARTICULATIONS, bool kickOnly = false)
        {
            if (playback is null) throw new ArgumentNullException(nameof(playback));
            int units = 0;
            if (playback.Elite is { } elite)
            {
                foreach (var parent in elite.Notes)
                    foreach (var note in parent.AllNotes)
                        if (!note.IsInvisibleTerminator && !note.IsBigRockEnding &&
                            (!kickOnly || note.Pad == (int)EliteDrumPad.Kick))
                            units += note.IsHandFlam || note.IsKickFlam && ruleset >= DrumsEngineParameters.CLASSIC_ARTICULATIONS_V2 ? 2 : 1;
            }
            else if (playback.Classic is { } classic)
            {
                foreach (var parent in classic.Notes)
                    if (!parent.IsBigRockEnding)
                        foreach (var note in parent.AllNotes)
                            if (!kickOnly || note.Pad == (int)FourLaneDrumPad.Kick)
                                units += note.IsHandFlam || note.IsKickFlam && ruleset >= DrumsEngineParameters.CLASSIC_ARTICULATIONS_V2 ? 2 : 1;
            }
            return units;
        }

        /// <summary>
        /// Applies recorded kick policy, converts locally, applies usual player modifiers, rebuilds
        /// controls and links, then derives Beginner. Use this order for both live and replay.
        /// </summary>
        public static PreparedDrumPlayback Prepare(SongChart chart, ResolvedDrumPlayback playback,
            Action<InstrumentDifficulty<DrumNote>>? classicModifiers = null,
            Action<InstrumentDifficulty<EliteDrumNote>>? eliteModifiers = null,
            byte classicArticulationRuleset = DrumsEngineParameters.CURRENT_CLASSIC_ARTICULATIONS,
            EliteDrumsLayoutPreset? eliteCymbalLayout = null,
            byte eliteCymbalMergePolicy = EliteDrumsCymbalProjection.CURRENT_POLICY,
            bool correctedDrumStemRouting = true)
        {
            if (classicArticulationRuleset > DrumsEngineParameters.CURRENT_CLASSIC_ARTICULATIONS)
                throw new InvalidDataException($"Unsupported classic drum articulation ruleset: {classicArticulationRuleset}");
            EliteDrumsCymbalProjection.ValidatePolicy(eliteCymbalMergePolicy);
            if (chart is null) throw new ArgumentNullException(nameof(chart));
            if (playback is null) throw new ArgumentNullException(nameof(playback));
            if (!chart.AuthoredDrumSources.TryGetTier(playback.SourceFormat, playback.SourceDifficulty, out var source))
                throw new InvalidDataException("The recorded authored drum source tier is missing.");
            bool beginner = playback.BaseDifficulty == Difficulty.Beginner;
            if (playback.SourceFormat == DrumSourceFormat.Elite)
            {
                var elite = source!.CloneEliteDifficulty();
                ApplyEliteExtraKickRuleset(elite, classicArticulationRuleset);
                Filter(elite, n => !(n.Pad == (int)EliteDrumPad.Kick && n.IsDoubleKick && playback.ExtraKickPolicy == DrumExtraKickPolicy.Remove), n =>
                {
                    if (n.Pad != (int)EliteDrumPad.Kick) return n;
                    bool simplify = playback.ExtraKickPolicy != DrumExtraKickPolicy.Include;
                    bool flam = simplify && source.PairedKickTicks.Contains(n.Tick) ? false : n.IsFlam;
                    return new EliteDrumNote((EliteDrumPad)n.Pad, n.Dynamics, n.HatState, n.HatPedalType,
                        flam, n.DrumFlags, n.Flags, n.ChannelFlag, n.Time, n.Tick,
                        playback.ExtraKickPolicy == DrumExtraKickPolicy.NormalizeExtraOnly ? false : n.IsDoubleKick,
                        n.SourceDefinition, n.IsFlatFlam, simplify && source.PairedKickTicks.Contains(n.Tick) ? false : n.IsAuthoredFlam,
                        drumStem: n.Stem);
                });
                Rebuild(elite);
                if (playback.RequestedOutput == Instrument.EliteDrums)
                    return FinishElite(elite, beginner, chart, eliteModifiers, eliteCymbalLayout, eliteCymbalMergePolicy);
                var classic = MoonSongLoader.ConvertPlaybackElite(elite, playback.RequestedOutput, chart.Resolution,
                    classicArticulationRuleset != DrumsEngineParameters.LEGACY_CLASSIC_ARTICULATIONS,
                    correctedDrumStemRouting);
                foreach (var note in classic.Notes.SelectMany(n => n.ChildNotes.Prepend(n)))
                    note.Time = chart.SyncTrack.TickToTime(note.Tick);
                return FinishClassic(classic, beginner, chart, classicModifiers, classicArticulationRuleset);
            }
            else
            {
                var classic = source!.CloneClassicDifficulty();
                Filter(classic, n => !(n.IsDoubleKick && playback.ExtraKickPolicy == DrumExtraKickPolicy.Remove), n =>
                {
                    var flags = n.DrumFlags;
                    if (n.Pad == (int)FourLaneDrumPad.Kick && playback.ExtraKickPolicy != DrumExtraKickPolicy.Include &&
                        source.PairedKickTicks.Contains(n.Tick))
                        flags &= ~(DrumNoteFlags.Flam | DrumNoteFlags.FlatFlam);
                    return new DrumNote(n.Pad, n.Type, flags, n.Flags, n.Time, n.Tick,
                        playback.ExtraKickPolicy == DrumExtraKickPolicy.NormalizeExtraOnly ? false : n.IsDoubleKick,
                        n.Stem, n.ConversionOrigin);
                });
                Rebuild(classic);
                ApplyClassicArticulationRuleset(classic, classicArticulationRuleset);
                if (playback.RequestedOutput == Instrument.EliteDrums)
                    return FinishElite(classic.ConvertToEliteDrums(), beginner, chart, eliteModifiers, eliteCymbalLayout, eliteCymbalMergePolicy);
                var converted = MoonSongLoader.ConvertPlaybackClassic(classic, playback.RequestedOutput, false, chart.Resolution);
                foreach (var note in converted.Notes.SelectMany(n => n.ChildNotes.Prepend(n)))
                    note.Time = chart.SyncTrack.TickToTime(note.Tick);
                return FinishClassic(converted, beginner, chart, classicModifiers, classicArticulationRuleset);
            }
        }

        private static PreparedDrumPlayback FinishClassic(InstrumentDifficulty<DrumNote> notes, bool beginner,
            SongChart chart, Action<InstrumentDifficulty<DrumNote>>? modifiers, byte ruleset)
        {
            var sync = chart.SyncTrack;
            ApplyClassicArticulationRuleset(notes, ruleset);
            ApplyModifiers(notes, modifiers);
            chart.GeneratePlaybackActivationPhrases(notes);
            Rebuild(notes);
            if (beginner)
            {
                notes = MoonSongLoader.ConvertPlaybackClassic(notes, notes.Instrument, true, sync.Resolution);
                foreach (var note in notes.Notes.SelectMany(n => n.ChildNotes.Prepend(n)))
                    note.Time = sync.TickToTime(note.Tick);
                Rebuild(notes);
            }
            return new(notes);
        }

        private static PreparedDrumPlayback FinishElite(InstrumentDifficulty<EliteDrumNote> notes, bool beginner,
            SongChart chart, Action<InstrumentDifficulty<EliteDrumNote>>? modifiers,
            EliteDrumsLayoutPreset? cymbalLayout, byte cymbalPolicy)
        {
            ApplyModifiers(notes, modifiers);
            var controls = new InstrumentDifficulty<DrumNote>(Instrument.ProDrums, notes.Difficulty);
            controls.Phrases.AddRange(notes.Phrases.Select(p => p.Clone()));
            foreach (var onset in notes.Notes)
                controls.Notes.Add(new DrumNote(FourLaneDrumPad.RedDrum, DrumNoteType.Neutral,
                    DrumNoteFlags.None, onset.Flags, onset.Time, onset.Tick));
            chart.GeneratePlaybackActivationPhrases(controls);
            foreach (var phrase in controls.Phrases.Where(p => p.Type == PhraseType.DrumFill))
                if (!notes.Phrases.Any(p => p.Type == phrase.Type && p.Tick == phrase.Tick && p.TickEnd == phrase.TickEnd))
                    notes.Phrases.Add(phrase.Clone());
            Rebuild(notes);
            if (beginner) notes = EliteDrumsBeginner.Collapse(notes);
            EliteDrumsCymbalProjection.Apply(notes, cymbalLayout, cymbalPolicy);
            return new(notes);
        }

        private static void ApplyModifiers<T>(InstrumentDifficulty<T> notes, Action<InstrumentDifficulty<T>>? modifiers)
            where T : Note<T>
        {
            var starts = notes.Notes.SelectMany(n => n.ChildNotes.Prepend(n)).Where(n => n.IsCodaStart).Select(n => n.Tick).Distinct().ToList();
            var ends = notes.Notes.SelectMany(n => n.ChildNotes.Prepend(n)).Where(n => n.IsCodaEnd).Select(n => n.Tick).Distinct().ToList();
            modifiers?.Invoke(notes);
            foreach (var tick in starts)
            {
                var target = notes.Notes.FirstOrDefault(n => n.Tick >= tick);
                if (target is not null) foreach (var member in target.AllNotes) member.ActivateFlag(NoteFlags.CodaStart);
            }
            foreach (var tick in ends)
            {
                var target = notes.Notes.LastOrDefault(n => n.Tick <= tick);
                if (target is not null) foreach (var member in target.AllNotes) member.ActivateFlag(NoteFlags.CodaEnd);
            }
        }

        private static void Filter<T>(InstrumentDifficulty<T> notes, Func<T, bool> keep, Func<T, T> transform)
            where T : Note<T>
        {
            var codaStarts = notes.Notes.Where(n => n.IsCodaStart).Select(n => n.Tick).ToList();
            var codaEnds = notes.Notes.Where(n => n.IsCodaEnd).Select(n => n.Tick).ToList();
            var chords = new List<T>();
            foreach (var chord in notes.Notes)
            {
                T? parent = null;
                foreach (var member in chord.ChildNotes.Prepend(chord).Where(keep))
                {
                    var note = transform(member).CloneWithoutChildNotes();
                    if (parent is null) parent = note;
                    else parent.AddChildNote(note);
                }
                if (parent is not null) chords.Add(parent);
            }
            notes.Notes.Clear();
            notes.Notes.AddRange(chords);
            foreach (var tick in codaStarts)
            {
                var target = chords.FirstOrDefault(n => n.Tick >= tick);
                if (target is not null) foreach (var member in target.AllNotes) member.ActivateFlag(NoteFlags.CodaStart);
            }
            foreach (var tick in codaEnds)
            {
                var target = chords.LastOrDefault(n => n.Tick <= tick);
                if (target is not null) foreach (var member in target.AllNotes) member.ActivateFlag(NoteFlags.CodaEnd);
            }
        }

        /// <summary>
        /// Resolves a pre-source-selection playback copy using recorded rules. Old generated
        /// tracks are rebuilt from authored Elite data, retaining historical collision policy.
        /// </summary>
        public static InstrumentDifficulty<DrumNote> PrepareClassicRuleset(SongChart chart,
            InstrumentDifficulty<DrumNote> selected, byte ruleset, bool correctedDrumStemRouting = true)
        {
            if (ruleset > DrumsEngineParameters.CURRENT_CLASSIC_ARTICULATIONS)
                throw new InvalidDataException($"Unsupported classic drum articulation ruleset: {ruleset}");
            var result = selected.Clone();
            if ((ruleset == DrumsEngineParameters.LEGACY_CLASSIC_ARTICULATIONS || !correctedDrumStemRouting) &&
                (selected.IsEliteDrumDownchart ||
                    selected.Notes.SelectMany(n => n.ChildNotes.Prepend(n)).Any(n => n.ConversionOrigin is not null)))
            {
                bool beginner = selected.Difficulty == Difficulty.Beginner ||
                    selected.Notes.All(n => n.Pad == (int)FourLaneDrumPad.Wildcard);
                var tier = beginner ? Difficulty.Easy :
                    selected.Difficulty == Difficulty.ExpertPlus ? Difficulty.Expert : selected.Difficulty;
                if (!chart.AuthoredDrumSources.TryGetTier(DrumSourceFormat.Elite, tier, out var source))
                    throw new InvalidDataException("Historical generated drums require their authored Elite source.");
                var elite = source!.CloneEliteDifficulty();
                ApplyEliteExtraKickRuleset(elite, ruleset);
                if (selected.Difficulty != Difficulty.ExpertPlus)
                    Filter(elite, n => !n.IsDoubleKick, n => n);
                result = MoonSongLoader.ConvertPlaybackElite(elite, selected.Instrument, chart.Resolution,
                    ruleset != DrumsEngineParameters.LEGACY_CLASSIC_ARTICULATIONS, correctedDrumStemRouting);
                if (beginner)
                    result = MoonSongLoader.ConvertPlaybackClassic(result, result.Instrument, true, chart.Resolution);
                if (result.Difficulty != selected.Difficulty)
                {
                    var retagged = new InstrumentDifficulty<DrumNote>(result.Instrument, selected.Difficulty,
                        result.Notes, result.Phrases, result.TextEvents);
                    retagged.RangeShiftEvents.AddRange(result.RangeShiftEvents);
                    retagged.IsEliteDrumDownchart = result.IsEliteDrumDownchart;
                    retagged.SetEliteDrumVisualDescriptors(result.EliteDrumVisualDescriptors);
                    retagged.SetEliteDrumAuthoredLanePhraseRecords(result.EliteDrumAuthoredLanePhraseRecords);
                    result = retagged;
                }
                foreach (var note in result.Notes.SelectMany(n => n.ChildNotes.Prepend(n)))
                    note.Time = chart.SyncTrack.TickToTime(note.Tick);
            }
            ApplyClassicArticulationRuleset(result, ruleset);
            return result;
        }

        // The old Elite extra-key handler discarded velocity, whereas ordinary Elite
        // kicks already supported it. Apply this before NormalizeExtraOnly clears 2x identity.
        internal static void ApplyEliteExtraKickRuleset(InstrumentDifficulty<EliteDrumNote> notes, byte ruleset)
        {
            if (ruleset != DrumsEngineParameters.LEGACY_CLASSIC_ARTICULATIONS) return;
            foreach (var parent in notes.Notes)
                foreach (var note in parent.AllNotes)
                    if (note.Pad == (int)EliteDrumPad.Kick && note.IsDoubleKick)
                        note.Dynamics = DrumNoteType.Neutral;
        }

        private static void ApplyClassicArticulationRuleset(InstrumentDifficulty<DrumNote> notes, byte ruleset)
        {
            if (ruleset != DrumsEngineParameters.LEGACY_CLASSIC_ARTICULATIONS)
            {
                NormalizeClassicFlams(notes, ruleset >= DrumsEngineParameters.CLASSIC_ARTICULATIONS_V2);
                if (ruleset >= DrumsEngineParameters.CLASSIC_ARTICULATIONS_V2) notes.RemoveKickDynamics();
                return;
            }
            foreach (var parent in notes.Notes)
                foreach (var note in parent.AllNotes)
                {
                    note.IsFlam = false;
                    note.IsFlatFlam = false;
                    // Old native classic parsing deliberately ignored kick velocities;
                    // generated Elite tracks already retained their kick dynamics.
                    if (note.Pad == (int)FourLaneDrumPad.Kick && note.ConversionOrigin is null)
                        note.Type = DrumNoteType.Neutral;
                }
        }

        /// <summary>
        /// Repairs only the uniquely reversible legacy adjacent-pad expansions. Ambiguous
        /// hand chords remain intact and ordinary; feet never consume a flam hand.
        /// Must run on a player-owned copy before engine construction.
        /// </summary>
        public static void NormalizeClassicFlams(InstrumentDifficulty<DrumNote> notes, bool includeKickFlams = true)
        {
            var replacements = new List<DrumNote>();
            foreach (var chord in notes.Notes)
            {
                var members = chord.ChildNotes.Prepend(chord).ToList();
                var hands = members.Where(n => n.Pad != (int)FourLaneDrumPad.Kick &&
                    n.Pad != (int)FourLaneDrumPad.Wildcard).ToList();
                var marked = hands.Where(n => n.IsHandFlam).ToList();
                if (marked.Count > 0 && hands.Count > 1)
                {
                    int Color(DrumNote n) => notes.Instrument == Instrument.FiveLaneDrums || n.Pad < 5 ? n.Pad : n.Pad - 3;
                    var ordered = hands.OrderBy(Color).ToArray();
                    bool repair = hands.Count == 2 && marked.Count == 2 &&
                        hands.All(n => n.ConversionOrigin is null && !n.IsAnyLane) &&
                        ((Color(ordered[0]), Color(ordered[1])) is (1, 2) ||
                         (Color(ordered[0]), Color(ordered[1])) is (2, 3) &&
                         ordered[0].Type == ordered[1].Type &&
                         ordered[0].IsFlatFlam == ordered[1].IsFlatFlam &&
                         (notes.Instrument == Instrument.FiveLaneDrums || (ordered[0].Pad >= 5) == (ordered[1].Pad >= 5)));
                    if (repair) members.Remove(ordered[1]);
                    else foreach (var hand in hands) { hand.IsFlam = false; hand.IsFlatFlam = false; }
                }
                foreach (var member in members)
                {
                    if (member.IsAnyLane || member.Pad == (int)FourLaneDrumPad.Wildcard)
                    { member.IsFlam = false; member.IsFlatFlam = false; }
                    else if (member.Pad == (int)FourLaneDrumPad.Kick)
                    {
                        bool flam = includeKickFlams && member.IsKickFlam;
                        member.IsFlatFlam = false;
                        member.IsFlam = flam;
                    }
                }
                DrumNote? parent = null;
                foreach (var member in members)
                {
                    var note = member.CloneWithoutChildNotes();
                    if (parent is null) parent = note;
                    else parent.AddChildNote(note);
                }
                if (parent is not null) replacements.Add(parent);
            }
            notes.Notes.Clear();
            notes.Notes.AddRange(replacements);
            Rebuild(notes);
        }

        /// <summary>
        /// Clears effective flam flags in same-pad authored lanes on a player-owned playback copy.
        /// Call before engine construction, including direct Clone playback without resolved source records.
        /// Authored intent and source identity are unchanged; activation DrumFill phrases are ignored.
        /// </summary>
        public static void NormalizeEliteFlams(InstrumentDifficulty<EliteDrumNote> difficulty)
        {
            foreach (var note in difficulty.Notes.SelectMany(n => n.ChildNotes.Prepend(n)))
            {
                bool inLane = difficulty.EliteDrumNativeAuthoredLaneRecords.Count > 0
                    ? difficulty.EliteDrumNativeAuthoredLaneRecords.Any(r =>
                        (int) r.AuthoredPad == note.OriginalPad && r.ContainsTick(note.Tick) &&
                        note.SourceDefinition is not null && r.MemberSources.Contains(note.SourceDefinition))
                    : difficulty.Phrases.Any(p =>
                        EliteDrumNativeAuthoredLaneRecord.TryGetNativePad(p.Type, out var pad) &&
                        (int) pad == note.OriginalPad && note.Tick >= p.Tick && (note.Tick < p.TickEnd || note.Tick == p.TickEnd &&
                            EliteDrumNativeAuthoredLaneRecord.IncludesEnd(p, difficulty.Phrases)));
                if (inLane) { note.IsFlam = false; note.IsFlatFlam = false; }
                else if (note.IsKickFlam) { note.IsFlam = true; note.IsFlatFlam = false; }
            }
        }

        /// <summary>Re-establishes control boundaries and chord links after player-local filtering.</summary>
        public static void Rebuild<T>(InstrumentDifficulty<T> difficulty) where T : Note<T>
        {
            for (int i = 0; i < difficulty.Notes.Count; i++)
                foreach (var note in difficulty.Notes[i].AllNotes)
                {
                    note.PreviousNote = i > 0 ? difficulty.Notes[i - 1] : null;
                    note.NextNote = i + 1 < difficulty.Notes.Count ? difficulty.Notes[i + 1] : null;
                    if (note is DrumNote drum) drum.ClearFlag(DrumNoteFlags.StarPowerActivator | DrumNoteFlags.KickLaneStart | DrumNoteFlags.KickLaneEnd);
                    if (note is EliteDrumNote eliteDrum)
                        eliteDrum.ClearFlag(DrumNoteFlags.StarPowerActivator | DrumNoteFlags.KickLaneStart | DrumNoteFlags.KickLaneEnd);
                    note.ClearFlag(NoteFlags.StarPower | NoteFlags.StarPowerStart | NoteFlags.StarPowerEnd |
                        NoteFlags.Solo | NoteFlags.SoloStart | NoteFlags.SoloEnd | NoteFlags.BigRockEnding |
                        NoteFlags.LaneStart | NoteFlags.LaneEnd);
                }
            if (difficulty is InstrumentDifficulty<DrumNote> generatedDifficulty && generatedDifficulty.EliteDrumAuthoredLanePhraseRecords.Count > 0)
            {
                var gems = generatedDifficulty.Notes.SelectMany(n => n.ChildNotes.Prepend(n)).ToList();
                foreach (var record in generatedDifficulty.EliteDrumAuthoredLanePhraseRecords)
                {
                    var lane = gems.Where(n => n.ConversionOrigin is not null && record.Origins.Contains(n.ConversionOrigin) && n.IsLane).ToList();
                    if (lane.Count >= 2)
                    {
                        lane[0].ActivateFlag(NoteFlags.LaneStart);
                        lane[lane.Count - 1].ActivateFlag(NoteFlags.LaneEnd);
                    }
                }
            }
            if (difficulty is InstrumentDifficulty<EliteDrumNote> eliteDifficulty)
            {
                NormalizeEliteFlams(eliteDifficulty);
                var survivors = eliteDifficulty.Notes.SelectMany(n => n.ChildNotes.Prepend(n))
                    .Where(n => n.SourceDefinition is not null).ToList();
                var records = new List<EliteDrumNativeAuthoredLaneRecord>();
                foreach (var record in eliteDifficulty.EliteDrumNativeAuthoredLaneRecords)
                {
                    var members = survivors.Where(n => record.MemberSources.Contains(n.SourceDefinition!)).ToList();
                    records.Add(new EliteDrumNativeAuthoredLaneRecord(record.PhraseOrdinal, record.LaneType,
                        record.StartTick, record.EndTick, members.Select(n => n.SourceDefinition!), record.EndInclusive));
                    if (members.Count >= 2)
                    {
                        foreach (var member in members) member.ActivateFlag(NoteFlags.Tremolo);
                        members[0].ActivateFlag(NoteFlags.LaneStart);
                        members[members.Count - 1].ActivateFlag(NoteFlags.LaneEnd);
                    }
                }
                eliteDifficulty.SetEliteDrumNativeAuthoredLaneRecords(records);
            }
            foreach (var phrase in difficulty.Phrases)
            {
                bool inclusive = phrase.Type == PhraseType.BigRockEnding;
                var chords = difficulty.Notes.Where(n => n.Tick >= phrase.Tick &&
                    (inclusive ? n.Tick <= phrase.TickEnd : n.Tick < phrase.TickEnd)).ToList();
                if (chords.Count == 0) continue;
                var control = phrase.Type switch
                {
                    PhraseType.StarPower => (NoteFlags.StarPower, NoteFlags.StarPowerStart, NoteFlags.StarPowerEnd),
                    PhraseType.Solo => (NoteFlags.Solo, NoteFlags.SoloStart, NoteFlags.SoloEnd),
                    PhraseType.BigRockEnding => (NoteFlags.BigRockEnding, NoteFlags.None, NoteFlags.None),
                    _ => (NoteFlags.None, NoteFlags.None, NoteFlags.None)
                };
                foreach (var chord in chords)
                    foreach (var note in chord.AllNotes) note.ActivateFlag(control.Item1);
                foreach (var note in chords[0].AllNotes) note.ActivateFlag(control.Item2);
                foreach (var note in chords[chords.Count - 1].AllNotes) note.ActivateFlag(control.Item3);
                if (phrase.Type is PhraseType.TremoloLane or PhraseType.TrillLane)
                {
                    var lane = chords.SelectMany(n => n.ChildNotes.Prepend(n)).Where(n => phrase.Type == PhraseType.TremoloLane ? n.IsTremolo : n.IsTrill).ToList();
                    if (lane.Count >= 2)
                    {
                        lane[0].ActivateFlag(NoteFlags.LaneStart);
                        lane[lane.Count - 1].ActivateFlag(NoteFlags.LaneEnd);
                    }
                    else
                    {
                        foreach (var member in lane) member.ClearFlag(NoteFlags.Tremolo | NoteFlags.Trill);
                    }
                }
                if (phrase.Type == PhraseType.KickLane)
                {
                    var kicks = chords.SelectMany(n => n.ChildNotes.Prepend(n)).OfType<DrumNote>().Where(n => n.IsKickLane).ToList();
                    if (kicks.Count >= 2)
                    {
                        kicks[0].ActivateFlag(DrumNoteFlags.KickLaneStart);
                        kicks[kicks.Count - 1].ActivateFlag(DrumNoteFlags.KickLaneEnd);
                    }
                }
                if (phrase.Type == PhraseType.DrumFill)
                {
                    var activator = chords[chords.Count - 1].ChildNotes.Prepend(chords[chords.Count - 1]).Last();
                    if (activator is DrumNote classic) classic.ActivateFlag(DrumNoteFlags.StarPowerActivator);
                    // Native Elite activation is selected at/after the fill boundary
                    // by SetDrumActivationFlags using the player's setting. Marking
                    // an interior note here creates an additional, premature trigger.
                }
            }
        }
    }
}
