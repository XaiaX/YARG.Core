using System.Collections.Generic;
using System.Linq;
using MoonscraperChartEditor.Song;
using YARG.Core.Parsing;
using static YARG.Core.Chart.EliteDrumNote;

namespace YARG.Core.Chart
{
    internal partial class MoonSongLoader
    {
        private readonly Dictionary<(Instrument, Difficulty), Dictionary<MoonNote, DrumStem>> _generatedDrumStems = new();

        private DrumStem GetGeneratedDrumStem(MoonNote note, DrumStem fallback) =>
            _correctedDrumStemRouting &&
            _generatedDrumStems.TryGetValue((_currentInstrument, _currentDifficulty), out var stems) &&
            stems.TryGetValue(note, out var stem) ? stem : fallback;

        private static bool IsSnareStemEventForDifficulty(TextEvent text, Difficulty difficulty,
            out EliteDrumsSnareStemSetting setting)
        {
            if (!TextEvents.TryParseEliteDrumsSnareStemEvent(text.Text, out setting, out var eventDifficulty))
                return false;
            return eventDifficulty == (difficulty == Difficulty.ExpertPlus ? Difficulty.Expert : difficulty);
        }

        private static bool IsEliteDiscoFlipActive(List<Phrase> phrases, uint tick) =>
            phrases.Any(phrase => phrase.Type == PhraseType.EliteDrums_DiscoFlip &&
                phrase.Tick <= tick && tick < phrase.TickEnd);

        private static MoonNote.DrumPad SnareColumnForSetting(EliteDrumsSnareStemSetting setting) => setting switch
        {
            EliteDrumsSnareStemSetting.Yellow => MoonNote.DrumPad.Yellow,
            EliteDrumsSnareStemSetting.Blue => MoonNote.DrumPad.Blue,
            EliteDrumsSnareStemSetting.Green => MoonNote.DrumPad.Green,
            _ => MoonNote.DrumPad.Red
        };

        private static MoonNote.DrumPad FlipSnareColumn(MoonNote.DrumPad column, bool disco) => !disco ? column : column switch
        {
            MoonNote.DrumPad.Red => MoonNote.DrumPad.Yellow,
            MoonNote.DrumPad.Yellow => MoonNote.DrumPad.Blue,
            _ => column
        };

        private MoonNote.DrumPad GetGeneratedDrumColumn(MoonNote note, Instrument target)
        {
            if (target != Instrument.FiveLaneDrums) return note.drumPad;

            // Five-lane tom/cymbal mapping and chord shunts determine the final column.
            // Elite disco applies only to Standard 4L, independently of loader mix state.
            return GetFiveLaneFromFourLane(note, DrumsType.FourLane, applyDiscoFlip: false) switch
            {
                FiveLaneDrumPad.Kick => MoonNote.DrumPad.Kick,
                FiveLaneDrumPad.Red => MoonNote.DrumPad.Red,
                FiveLaneDrumPad.Yellow => MoonNote.DrumPad.Yellow,
                FiveLaneDrumPad.Blue => MoonNote.DrumPad.Blue,
                FiveLaneDrumPad.Orange => MoonNote.DrumPad.Orange,
                _ => MoonNote.DrumPad.Green
            };
        }

        private void BuildGeneratedDrumStems(InstrumentDifficulty<EliteDrumNote> source, Instrument target,
            List<MoonNote> notes, Dictionary<MoonNote, EliteDrumNote> origins,
            Dictionary<MoonNote, MoonNote.DrumPad> preDiscoPads)
        {
            var changes = new List<(uint Tick, int Priority, MoonNote.DrumPad Column, bool Absolute)>();
            foreach (var text in source.TextEvents)
            {
                if (IsSnareStemEventForDifficulty(text, source.Difficulty, out var setting))
                    changes.Add((text.Tick, 0, SnareColumnForSetting(setting), true));
            }

            // The surviving Snare sets the assignment for its entire chord, including
            // siblings parsed before it. Priority makes this independent of MIDI event order.
            foreach (var group in origins.Where(pair => pair.Value.Pad == (int)EliteDrumPad.Snare)
                .GroupBy(pair => pair.Value))
            {
                var note = group.First().Key;
                var column = preDiscoPads[note];
                bool disco = target == Instrument.FourLaneDrums && IsEliteDiscoFlipActive(source.Phrases, note.tick);
                var finalColumn = GetGeneratedDrumColumn(note, target);
                if (target == Instrument.FiveLaneDrums || FlipSnareColumn(column, disco) != finalColumn)
                    column = finalColumn;
                changes.Add((note.tick, 1, column, false));
            }

            var orderedChanges = changes.OrderBy(change => change.Tick).ThenBy(change => change.Priority).ToArray();
            var stems = new Dictionary<MoonNote, DrumStem>(notes.Count);
            var snareColumn = MoonNote.DrumPad.Red;
            bool absoluteColumn = false;
            int nextChange = 0;
            foreach (var note in notes)
            {
                while (nextChange < orderedChanges.Length && orderedChanges[nextChange].Tick <= note.tick)
                {
                    var change = orderedChanges[nextChange++];
                    snareColumn = change.Column;
                    absoluteColumn = change.Absolute;
                }

                bool disco = target == Instrument.FourLaneDrums && IsEliteDiscoFlipActive(source.Phrases, note.tick);
                var effectiveColumn = absoluteColumn ? snareColumn : FlipSnareColumn(snareColumn, disco);
                var origin = (EliteDrumPad)origins[note].Pad;
                var column = GetGeneratedDrumColumn(note, target);
                stems[note] = column == MoonNote.DrumPad.Kick ? DrumStem.Kick
                    : column == effectiveColumn ? DrumStem.Snare
                    : origin is EliteDrumPad.HiHat or EliteDrumPad.HatPedal or EliteDrumPad.LeftCrash or
                        EliteDrumPad.Ride or EliteDrumPad.RightCrash ? DrumStem.Else
                    : DrumStem.Toms;
            }
            _generatedDrumStems[(target, source.Difficulty)] = stems;
        }

        private List<DownchartNote> ApplyStandardDiscoFlip(List<DownchartNote> notes)
        {
            MoonNote? pushedTom = null;
            foreach (var generated in notes)
            {
                var note = generated.MoonNote;
                if (note.drumPad == MoonNote.DrumPad.Red)
                    note.drumPad = MoonNote.DrumPad.Yellow;
                else if (note.drumPad == MoonNote.DrumPad.Yellow)
                {
                    if ((note.flags & MoonNote.Flags.ProDrums_Cymbal) != 0)
                    {
                        note.drumPad = MoonNote.DrumPad.Red;
                        note.flags &= ~MoonNote.Flags.ProDrums_Cymbal;
                    }
                    else
                    {
                        note.drumPad = MoonNote.DrumPad.Blue;
                        pushedTom = note;
                    }
                }
            }

            var hands = notes.Where(note => note.MoonNote.drumPad != MoonNote.DrumPad.Kick).ToArray();
            if (pushedTom is not null && hands.Length == 2 && hands[0].MoonNote.drumPad == hands[1].MoonNote.drumPad)
            {
                var other = hands.Single(note => note.MoonNote != pushedTom);
                if ((other.MoonNote.flags & MoonNote.Flags.ProDrums_Cymbal) == 0)
                {
                    // The newly pushed Yellow Tom owns Blue; the existing Blue Tom moves to Green.
                    other.MoonNote.drumPad = MoonNote.DrumPad.Green;
                }
                else
                {
                    var kick = notes.Where(note => note.MoonNote.drumPad == MoonNote.DrumPad.Kick)
                        .Select(note => (DownchartNote?)note).FirstOrDefault();
                    return ResolveDownchartCollision(new DownchartChord(kick, hands[0], hands[1]));
                }
            }
            return notes;
        }
    }
}