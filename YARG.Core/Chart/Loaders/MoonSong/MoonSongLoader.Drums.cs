// pattern: Functional Core
using System;
using System.Collections.Generic;
using MoonscraperChartEditor.Song;
using MoonscraperChartEditor.Song.IO;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Core.Engine.Drums;
using YARG.Core.Logging;
using YARG.Core.Parsing;
using static MoonscraperChartEditor.Song.MoonNote;

namespace YARG.Core.Chart
{
    internal partial class MoonSongLoader : ISongLoader
    {
        private DrumsMixSetting _mixSetting = DrumsMixSetting.None;

        public InstrumentTrack<DrumNote> LoadDrumsTrack(Instrument instrument, InstrumentTrack<EliteDrumNote>? eliteDrumsFallback)
        {
            ResetDrumMixState();
            return instrument.ToNativeGameMode() switch
            {
                GameMode.FourLaneDrums => LoadDrumsTrack(instrument, CreateFourLaneDrumNote, eliteDrumsFallback),
                GameMode.FiveLaneDrums => LoadDrumsTrack(instrument, CreateFiveLaneDrumNote, eliteDrumsFallback),
                _ => throw new ArgumentException($"Instrument {instrument} is not a drums instrument!", nameof(instrument))
            };
        }

        private void ResetDrumMixState()
        {
            _mixSetting = DrumsMixSetting.None;
        }

        private InstrumentDifficulty<DrumNote> LoadDrumDifficulty(Instrument instrument, Difficulty difficulty,
            CreateNoteDelegate<DrumNote> createNote, ProcessTextDelegate processText, FinalPassDelegate<DrumNote> finalPass)
        {
            ResetDrumMixState();
            return LoadDifficulty(instrument, difficulty, createNote, processText, finalPassDelegate: finalPass);
        }

        private InstrumentTrack<DrumNote> LoadDrumsTrack(Instrument instrument, CreateNoteDelegate<DrumNote> createNote, InstrumentTrack<EliteDrumNote>? eliteDrumsFallback)
        {
            CreateNoteDelegate<DrumNote> beginnerNoteDelegate = instrument is Instrument.FourLaneDrums
                ? CreateFourLaneDrumBeginnerNote
                : CreateFiveLaneDrumBeginnerNote;

            var difficulties = new Dictionary<Difficulty, InstrumentDifficulty<DrumNote>>()
            {
                { Difficulty.Beginner, LoadDrumDifficulty(instrument, Difficulty.Beginner, beginnerNoteDelegate, HandleTextEvent, DrumsFinalPass) },
                { Difficulty.Easy, LoadDrumDifficulty(instrument, Difficulty.Easy, createNote, HandleTextEvent, DrumsFinalPass) }, // Drum lanes on Easy are possible in .chart, so we do need the final pass
                { Difficulty.Medium, LoadDrumDifficulty(instrument, Difficulty.Medium, createNote, HandleTextEvent, DrumsFinalPass) }, // Drum lanes on Medium are possible in .chart, so we do need the final pass
                { Difficulty.Hard, LoadDrumDifficulty(instrument, Difficulty.Hard, createNote, HandleTextEvent, DrumsFinalPass) },
                { Difficulty.Expert, LoadDrumDifficulty(instrument, Difficulty.Expert, createNote, HandleTextEvent, DrumsFinalPass) },
                { Difficulty.ExpertPlus, LoadDrumDifficulty(instrument, Difficulty.ExpertPlus, createNote, HandleTextEvent, DrumsFinalPass) },
            };

            foreach (var difficulty in difficulties)
            {
                if (difficulty.Value.Notes.Count > 0)
                {
                    // If at least one difficulty has at least one note, return the native chart
                    return new(instrument, difficulties, GetAnimationTrack(instrument))
                    {
                        IsConvertedDrumsTrack = _settings.DrumsType == DrumsType.FiveLane
                            ? instrument != Instrument.FiveLaneDrums
                            : instrument == Instrument.FiveLaneDrums,
                    };
                }
            }

            // No native chart. Do we have an Elite Drums chart to fall back on?
            if (TryLoadEliteDrumsDownchart(instrument, createNote, beginnerNoteDelegate, eliteDrumsFallback,
                out InstrumentTrack<DrumNote> downchart))
            {
                return downchart;
            }

            return new(instrument, difficulties, GetAnimationTrack(instrument));
        }

        public IReadOnlyDictionary<Instrument, InstrumentTrack<DrumNote>> LoadEliteDrumsDownchartTracks(
            InstrumentTrack<EliteDrumNote> eliteDrumsTrack)
        {
            var downcharts = new Dictionary<Instrument, InstrumentTrack<DrumNote>>();
            YargLogger.LogInfo($"[ED-log] Core LoadEliteDrumsDownchartTracks requested={(_settings.EliteDrumsDownchartOutputs is null ? "<null>" : string.Join(",", _settings.EliteDrumsDownchartOutputs))} eliteEmpty={eliteDrumsTrack is null || eliteDrumsTrack.IsEmpty}");

            if (_settings.EliteDrumsDownchartOutputs is null)
            {
                return downcharts;
            }

            foreach (var instrument in _settings.EliteDrumsDownchartOutputs)
            {
                // Skip invalid targets before loading: the request collection can
                // originate from serialized data (e.g. replay profiles), so a
                // malformed or non-drum value must never reach the loader's
                // game-mode boundary and throw. This is the same fail-closed
                // target domain EliteDrumsDownchartRules defines.
                if (!EliteDrumsDownchartRules.IsValidTarget(instrument))
                {
                    YargLogger.LogFormatWarning(
                        "Skipping invalid Elite Drums downchart output target: {0}", instrument);
                    continue;
                }

                YargLogger.LogInfo($"[ED-log] Core generating target={instrument} eliteEmpty={eliteDrumsTrack is null || eliteDrumsTrack.IsEmpty}");
                var track = LoadEliteDrumsDownchartTrack(instrument, eliteDrumsTrack);
                YargLogger.LogInfo($"[ED-log] Core generated target={instrument} trackEmpty={track.IsEmpty}");

                // Only expose downcharts that actually contain notes; otherwise callers
                // fall back to the native drums tracks. Log this explicitly because the
                // fallback is otherwise indistinguishable from a native Pro chart.
                if (!track.IsEmpty)
                {
                    downcharts.Add(instrument, track);
                }
                else
                {
                    YargLogger.LogFormatWarning(
                        "Elite Drums downchart target {0} generated an empty track; falling back to the native drums track.",
                        instrument);
                }
            }

            return downcharts;
        }

        public InstrumentTrack<DrumNote> LoadEliteDrumsDownchartTrack(Instrument instrument,
            InstrumentTrack<EliteDrumNote>? eliteDrumsTrack)
        {
            // Fail-closed boundary guard: anything outside the valid downchart
            // target domain (malformed serialized values, non-drum instruments)
            // must not reach ToNativeGameMode(), which throws for such values.
            // Returning an empty track preserves callers' native fallback, since
            // they only expose downcharts that contain notes.
            if (!EliteDrumsDownchartRules.IsValidTarget(instrument))
            {
                YargLogger.LogFormatWarning(
                    "Refusing to build an Elite Drums downchart for invalid target: {0}", instrument);
                return new(instrument);
            }

            CreateNoteDelegate<DrumNote> createNote = instrument.ToNativeGameMode() switch
            {
                GameMode.FourLaneDrums => CreateFourLaneDrumNote,
                GameMode.FiveLaneDrums => CreateFiveLaneDrumNote,
                _ => throw new ArgumentException($"Instrument {instrument} is not a drums instrument!", nameof(instrument))
            };

            CreateNoteDelegate<DrumNote> beginnerNoteDelegate = instrument is Instrument.FourLaneDrums
                ? CreateFourLaneDrumBeginnerNote
                : CreateFiveLaneDrumBeginnerNote;

            _ = TryLoadEliteDrumsDownchart(instrument, createNote, beginnerNoteDelegate, eliteDrumsTrack,
                out InstrumentTrack<DrumNote> track);
            return track;
        }

        private bool TryLoadEliteDrumsDownchart(Instrument instrument, CreateNoteDelegate<DrumNote> createNote,
            CreateNoteDelegate<DrumNote> beginnerNoteDelegate, InstrumentTrack<EliteDrumNote>? eliteDrumsTrack,
            out InstrumentTrack<DrumNote> track)
        {
            track = new(instrument, new Dictionary<Difficulty, InstrumentDifficulty<DrumNote>>(), GetAnimationTrack(instrument));

            if (eliteDrumsTrack is null)
            {
                YargLogger.LogFormatWarning(
                    "Cannot generate Elite Drums downchart target {0}: no Elite Drums track was parsed; falling back to the native drums track.",
                    instrument);
                return false;
            }

            // Generate and cache independently per requested target: phrase validation must
            // use the same final target mapping that downstream note creation uses.
            if (!_downChartsByTarget.TryGetValue(instrument, out var downCharts))
            {
                downCharts = DownchartEliteDrumsTrack(eliteDrumsTrack, instrument);
                if (downCharts is not null) _downChartsByTarget[instrument] = downCharts;
            }

            if (downCharts is null)
            {
                YargLogger.LogFormatWarning(
                    "Cannot generate Elite Drums downchart target {0}: all Elite Drums difficulties converted to zero notes; falling back to the native drums track.",
                    instrument);
                return false;
            }

            // Elite notes are serially converted through the Four Lane/Pro representation,
            // but this mode is local to generated notes and must not alter shared settings.
            var generatedCreateNote = instrument is Instrument.FiveLaneDrums
                ? CreateFiveLaneDrumNoteFromFourLane
                : createNote;
            var generatedBeginnerNote = instrument is Instrument.FiveLaneDrums
                ? CreateFiveLaneDrumBeginnerNoteFromFourLane
                : beginnerNoteDelegate;

            var difficulties = new Dictionary<Difficulty, InstrumentDifficulty<DrumNote>>()
            {
                { Difficulty.Beginner, LoadFromEliteDrumsDownchartDifficulty(instrument, Difficulty.Easy, generatedBeginnerNote, HandleTextEvent) },
                { Difficulty.Easy, LoadFromEliteDrumsDownchartDifficulty(instrument, Difficulty.Easy, generatedCreateNote, HandleTextEvent)},
                { Difficulty.Medium, LoadFromEliteDrumsDownchartDifficulty(instrument, Difficulty.Medium, generatedCreateNote, HandleTextEvent)},
                { Difficulty.Hard, LoadFromEliteDrumsDownchartDifficulty(instrument, Difficulty.Hard, generatedCreateNote, HandleTextEvent)},
                { Difficulty.Expert, LoadFromEliteDrumsDownchartDifficulty(instrument, Difficulty.Expert, generatedCreateNote, HandleTextEvent)},
                { Difficulty.ExpertPlus, LoadFromEliteDrumsDownchartDifficulty(instrument, Difficulty.ExpertPlus, generatedCreateNote, HandleTextEvent)},
            };

            track = new(instrument, difficulties, GetAnimationTrack(instrument));
            return true;
        }

        // "Hand chords" are ineligible for drum trills, but chords consisting of one hand gem and a kick are eligible
        private static bool IsEligibleForDrumTrill(MoonNote moonNote)
        {
            var numberOfHandGems = 0;
            var currentNote = moonNote;

            while (currentNote is not null && currentNote.tick == moonNote.tick)
            {
                if (currentNote.drumPad is not DrumPad.Kick)
                {
                    numberOfHandGems++;
                    if (numberOfHandGems > 1)
                    {
                        return false;
                    }
                }
                currentNote = currentNote.previous;
            }

            currentNote = moonNote.next;

            while (currentNote is not null && currentNote.tick == moonNote.tick)
            {
                if (currentNote.drumPad is not DrumPad.Kick)
                {
                    numberOfHandGems++;
                    if (numberOfHandGems > 1)
                    {
                        return false;
                    }
                }
                currentNote = currentNote.next;
            }

            return true;
        }

        private EliteDrumConversionOrigin? GetConversionOrigin(MoonNote moonNote)
            => _emittedOriginsByTargetAndDifficulty.TryGetValue((_currentInstrument, _currentDifficulty), out var emittedOrigins) &&
                emittedOrigins.TryGetValue(moonNote, out var origin) ? origin : null;

        private DrumNote CreateFourLaneDrumNote(MoonNote moonNote, Dictionary<MoonPhrase.Type, MoonPhrase> currentPhrases, List<DrumNote> notes)
        {
            var pad = GetFourLaneDrumPad(moonNote);
            var noteType = GetDrumNoteType(moonNote);

            var generalFlags = GetGeneralFlags(moonNote, currentPhrases, IsEligibleForDrumTrill);

            var drumFlags = GetDrumNoteFlags(moonNote, currentPhrases);

            double time = _moonSong.TickToTime(moonNote.tick);

            bool isDoubleKick = pad is FourLaneDrumPad.Kick && ((moonNote.flags & Flags.InstrumentPlus) != 0);

            var note = new DrumNote(pad, noteType, drumFlags, generalFlags, time, moonNote.tick, isDoubleKick,
                GetGeneratedDrumStem(moonNote, GetStem(pad)));
            return GetConversionOrigin(moonNote) is { } origin ? note.WithConversionOrigin(origin) : note;
        }

        private DrumNote CreateFiveLaneDrumNote(MoonNote moonNote, Dictionary<MoonPhrase.Type, MoonPhrase> currentPhrases, List<DrumNote> notes)
        {
            return CreateFiveLaneDrumNote(moonNote, currentPhrases, notes, null);
        }

        private DrumNote CreateFiveLaneDrumNoteFromFourLane(MoonNote moonNote, Dictionary<MoonPhrase.Type, MoonPhrase> currentPhrases, List<DrumNote> notes)
        {
            return CreateFiveLaneDrumNote(moonNote, currentPhrases, notes, DrumsType.FourLane);
        }

        private DrumNote CreateFiveLaneDrumNote(MoonNote moonNote, Dictionary<MoonPhrase.Type, MoonPhrase> currentPhrases, List<DrumNote> notes, DrumsType? conversionType)
        {
            var pad = GetFiveLaneDrumPad(moonNote, conversionType);
            var noteType = GetDrumNoteType(moonNote);

            var generalFlags = GetGeneralFlags(moonNote, currentPhrases, IsEligibleForDrumTrill);

            var drumFlags = GetDrumNoteFlags(moonNote, currentPhrases);

            double time = _moonSong.TickToTime(moonNote.tick);

            bool isDoubleKick = pad is FiveLaneDrumPad.Kick && ((moonNote.flags & Flags.InstrumentPlus) != 0);

            var note = new DrumNote(pad, noteType, drumFlags, generalFlags, time, moonNote.tick, isDoubleKick,
                GetGeneratedDrumStem(moonNote, GetStem(pad)));
            return GetConversionOrigin(moonNote) is { } origin ? note.WithConversionOrigin(origin) : note;
        }

        private DrumNote CreateFourLaneDrumBeginnerNote(MoonNote moonNote, Dictionary<MoonPhrase.Type, MoonPhrase> currentPhrases, List<DrumNote> notes)
        {
            const FourLaneDrumPad pad = FourLaneDrumPad.Wildcard;
            const DrumNoteType noteType = DrumNoteType.Neutral;

            var generalFlags = GetGeneralFlags(moonNote, currentPhrases);

            // Beginner is all the same note type, so trills become tremolos
            if ((generalFlags & NoteFlags.Trill) != 0)
            {
                generalFlags &= ~NoteFlags.Trill;
                generalFlags |= NoteFlags.Tremolo;
            }

            var drumFlags = GetDrumNoteFlags(moonNote, currentPhrases);

            double time = _moonSong.TickToTime(moonNote.tick);
            return new DrumNote(pad, noteType, drumFlags, generalFlags, time, moonNote.tick, false, GetStem(pad));
        }

        private DrumNote CreateFiveLaneDrumBeginnerNoteFromFourLane(MoonNote moonNote, Dictionary<MoonPhrase.Type, MoonPhrase> currentPhrases, List<DrumNote> notes)
        {
            return CreateFiveLaneDrumBeginnerNote(moonNote, currentPhrases, notes);
        }

        private DrumNote CreateFiveLaneDrumBeginnerNote(MoonNote moonNote, Dictionary<MoonPhrase.Type, MoonPhrase> currentPhrases, List<DrumNote> notes)
        {
            const FiveLaneDrumPad pad = FiveLaneDrumPad.Wildcard;
            const DrumNoteType noteType = DrumNoteType.Neutral;
            var generalFlags = GetGeneralFlags(moonNote, currentPhrases);

            // Beginner is all the same note type, so trills become tremolos
            if ((generalFlags & NoteFlags.Trill) != 0)
            {
                generalFlags &= ~NoteFlags.Trill;
                generalFlags |= NoteFlags.Tremolo;
            }

            var drumFlags = GetDrumNoteFlags(moonNote, currentPhrases);

            double time = _moonSong.TickToTime(moonNote.tick);
            return new DrumNote(pad, noteType, drumFlags, generalFlags, time, moonNote.tick, false, GetStem(pad));
        }

        private DrumStem GetStem(FourLaneDrumPad pad)
        {
            // In four-lane pro drums, disco flip also flips the audio stem classification.
            var swapRedYellow = IsDiscoStemFlipEnabled();
            return pad switch
            {
                FourLaneDrumPad.Kick         => DrumStem.Kick,
                FourLaneDrumPad.RedDrum      => swapRedYellow ? DrumStem.Else : DrumStem.Snare,
                FourLaneDrumPad.YellowDrum   => swapRedYellow ? DrumStem.Snare : DrumStem.Toms,
                FourLaneDrumPad.YellowCymbal => DrumStem.Else,
                FourLaneDrumPad.BlueDrum     => DrumStem.Toms,
                FourLaneDrumPad.GreenDrum    => DrumStem.Toms,
                _                            => DrumStem.Else,
            };
        }

        private DrumStem GetStem(FiveLaneDrumPad pad)
        {
            return pad switch
            {
                FiveLaneDrumPad.Kick   => DrumStem.Kick,
                FiveLaneDrumPad.Red    => DrumStem.Snare,
                FiveLaneDrumPad.Blue   => DrumStem.Toms,
                FiveLaneDrumPad.Green  => DrumStem.Toms,
                _                      => DrumStem.Else,
            };
        }

        private bool IsDiscoStemFlipEnabled()
        {
            if (_mixSetting == DrumsMixSetting.DiscoNoFlip)
            {
                return true;
            }

            return _currentInstrument == Instrument.FourLaneDrums && _mixSetting == DrumsMixSetting.DiscoFlip;
        }

        private void HandleTextEvent(MoonText text)
        {
            // Ignore on 5-lane or standard Drums
            if (_settings.DrumsType != DrumsType.FourLane && _currentInstrument is Instrument.FourLaneDrums)
                return;

            // Parse out event data
            if (!TextEvents.TryParseDrumsMixEvent(text.text, out var difficulty, out var config, out var setting))
                return;

            // Ignore if event is not for the given difficulty
            var currentDiff = _currentDifficulty;
            if (currentDiff == Difficulty.ExpertPlus)
                currentDiff = Difficulty.Expert;
            if (difficulty != currentDiff)
                return;

            _mixSetting = setting;
        }

        private FourLaneDrumPad GetFourLaneDrumPad(MoonNote moonNote)
        {
            var pad = _settings.DrumsType switch
            {
                DrumsType.FourLane => MoonNoteToFourLane(moonNote),
                DrumsType.FiveLane => GetFourLaneFromFiveLane(moonNote),
                _ => throw new InvalidOperationException($"Unexpected drums type {_settings.DrumsType}! (Drums type should have been calculated by now)")
            };

            return pad;
        }

        private FourLaneDrumPad GetFourLaneFromFiveLane(MoonNote moonNote)
        {
            // Conversion table:
            // | 5-lane | 4-lane Pro    |
            // | :----- | :---------    |
            // | Red    | Red           |
            // | Yellow | Yellow cymbal |
            // | Blue   | Blue tom      |
            // | Orange | Green cymbal  |
            // | Green  | Green tom     |
            // | O + G  | G cym + B tom |

            var fiveLanePad = MoonNoteToFiveLane(moonNote);
            var pad = fiveLanePad switch
            {
                FiveLaneDrumPad.Kick   => FourLaneDrumPad.Kick,
                FiveLaneDrumPad.Red    => FourLaneDrumPad.RedDrum,
                FiveLaneDrumPad.Yellow => FourLaneDrumPad.YellowCymbal,
                FiveLaneDrumPad.Blue   => FourLaneDrumPad.BlueDrum,
                FiveLaneDrumPad.Orange => FourLaneDrumPad.GreenCymbal,
                FiveLaneDrumPad.Green  => FourLaneDrumPad.GreenDrum,
                _ => throw new InvalidOperationException($"Invalid five lane drum pad {fiveLanePad}!")
            };

            // Handle potential overlaps
            if (pad is FourLaneDrumPad.GreenCymbal)
            {
                foreach (var note in moonNote.chord)
                {
                    if (note == moonNote)
                        continue;

                    var otherPad = MoonNoteToFiveLane(note);
                    pad = (pad, otherPad) switch
                    {
                        // (Calculated pad, other note in chord) => corrected pad to prevent same-color overlapping
                        (FourLaneDrumPad.GreenCymbal, FiveLaneDrumPad.Green) => FourLaneDrumPad.BlueCymbal,
                        _ => pad
                    };
                }
            }

            // Down-convert to standard 4-lane
            if (_currentInstrument is Instrument.FourLaneDrums)
            {
                pad = pad switch
                {
                    FourLaneDrumPad.YellowCymbal => FourLaneDrumPad.YellowDrum,
                    FourLaneDrumPad.BlueCymbal   => FourLaneDrumPad.BlueDrum,
                    FourLaneDrumPad.GreenCymbal  => FourLaneDrumPad.GreenDrum,
                    _ => pad
                };
            }

            return pad;
        }

        private FiveLaneDrumPad GetFiveLaneDrumPad(MoonNote moonNote, DrumsType? conversionType = null)
        {
            return (conversionType ?? _settings.DrumsType) switch
            {
                DrumsType.FiveLane => MoonNoteToFiveLane(moonNote),
                DrumsType.FourLane => GetFiveLaneFromFourLane(moonNote, conversionType),
                _ => throw new InvalidOperationException($"Unexpected drums type {_settings.DrumsType}! (Drums type should have been calculated by now)")
            };
        }

        private FiveLaneDrumPad GetFiveLaneFromFourLane(MoonNote moonNote, DrumsType? conversionType = null,
            bool applyDiscoFlip = true)
        {
            // Conversion table:
            // | 4-lane Pro    | 5-lane |
            // | :---------    | :----- |
            // | Red           | Red    |
            // | Yellow cymbal | Yellow |
            // | Yellow tom    | Blue   |
            // | Blue cymbal   | Orange |
            // | Blue tom      | Blue   |
            // | Green cymbal  | Orange |
            // | Green tom     | Green  |
            // | Y tom + B tom | R + B  |
            // | B cym + G cym | Y + O  |

            var fourLanePad = MoonNoteToFourLane(moonNote, conversionType, applyDiscoFlip);
            var pad = fourLanePad switch
            {
                FourLaneDrumPad.Kick         => FiveLaneDrumPad.Kick,
                FourLaneDrumPad.RedDrum      => FiveLaneDrumPad.Red,
                FourLaneDrumPad.YellowCymbal => FiveLaneDrumPad.Yellow,
                FourLaneDrumPad.YellowDrum   => FiveLaneDrumPad.Blue,
                FourLaneDrumPad.BlueCymbal   => FiveLaneDrumPad.Orange,
                FourLaneDrumPad.BlueDrum     => FiveLaneDrumPad.Blue,
                FourLaneDrumPad.GreenCymbal  => FiveLaneDrumPad.Orange,
                FourLaneDrumPad.GreenDrum    => FiveLaneDrumPad.Green,
                _ => throw new InvalidOperationException($"Invalid four lane drum pad {fourLanePad}!")
            };

            // Handle special cases
            if (pad is FiveLaneDrumPad.Blue or FiveLaneDrumPad.Orange)
            {
                foreach (var note in moonNote.chord)
                {
                    if (note == moonNote)
                        continue;

                    var otherPad = MoonNoteToFourLane(note, conversionType, applyDiscoFlip);
                    pad = (pad, otherPad) switch
                    {
                        // (Calculated pad, other note in chord) => corrected pad to prevent same-color overlapping
                        (FiveLaneDrumPad.Blue, FourLaneDrumPad.BlueDrum) => FiveLaneDrumPad.Red,
                        (FiveLaneDrumPad.Orange, FourLaneDrumPad.GreenCymbal) => FiveLaneDrumPad.Yellow,
                        _ => pad
                    };
                }
            }

            return pad;
        }

        private static (MoonNote.DrumPad pad, bool cymbal) ApplyDiscoFlipIdentity(
            MoonNote.DrumPad pad, bool cymbal, bool active)
        {
            if (active && pad == MoonNote.DrumPad.Red)
                return (MoonNote.DrumPad.Yellow, true);
            if (active && pad == MoonNote.DrumPad.Yellow)
                return (MoonNote.DrumPad.Red, false);
            return (pad, cymbal);
        }

        private FourLaneDrumPad MoonNoteToFourLane(MoonNote moonNote, DrumsType? conversionType = null,
            bool applyDiscoFlip = true)
        {
            var pad = moonNote.drumPad switch
            {
                MoonNote.DrumPad.Kick   => FourLaneDrumPad.Kick,
                MoonNote.DrumPad.Red    => FourLaneDrumPad.RedDrum,
                MoonNote.DrumPad.Yellow => FourLaneDrumPad.YellowDrum,
                MoonNote.DrumPad.Blue   => FourLaneDrumPad.BlueDrum,
                MoonNote.DrumPad.Orange => FourLaneDrumPad.GreenDrum,
                MoonNote.DrumPad.Green  => FourLaneDrumPad.GreenDrum,
                _ => throw new ArgumentException($"Invalid Moonscraper drum pad {moonNote.drumPad}!", nameof(moonNote))
            };

            if (conversionType is not null || _currentInstrument is not Instrument.FourLaneDrums)
            {
                var flags = moonNote.flags;

                // Disco flip uses the same transformed identity for Pro and Five Lane.
                if (applyDiscoFlip && _mixSetting == DrumsMixSetting.DiscoFlip)
                {
                    var identity = ApplyDiscoFlipIdentity(moonNote.drumPad,
                        (flags & MoonNote.Flags.ProDrums_Cymbal) != 0, true);
                    pad = identity.pad switch
                    {
                        MoonNote.DrumPad.Red => FourLaneDrumPad.RedDrum,
                        MoonNote.DrumPad.Yellow => FourLaneDrumPad.YellowDrum,
                        _ => pad
                    };
                    if (identity.cymbal) flags |= MoonNote.Flags.ProDrums_Cymbal;
                    else flags &= ~MoonNote.Flags.ProDrums_Cymbal;
                }

                // Cymbal marking
                if ((flags & MoonNote.Flags.ProDrums_Cymbal) != 0)
                {
                    pad = pad switch
                    {
                        FourLaneDrumPad.YellowDrum => FourLaneDrumPad.YellowCymbal,
                        FourLaneDrumPad.BlueDrum   => FourLaneDrumPad.BlueCymbal,
                        FourLaneDrumPad.GreenDrum  => FourLaneDrumPad.GreenCymbal,
                        _ => throw new InvalidOperationException($"Cannot mark pad {pad} as a cymbal!")
                    };
                }
            }

            return pad;
        }

        private FiveLaneDrumPad MoonNoteToFiveLane(MoonNote moonNote)
        {
            var pad = moonNote.drumPad switch
            {
                MoonNote.DrumPad.Kick   => FiveLaneDrumPad.Kick,
                MoonNote.DrumPad.Red    => FiveLaneDrumPad.Red,
                MoonNote.DrumPad.Yellow => FiveLaneDrumPad.Yellow,
                MoonNote.DrumPad.Blue   => FiveLaneDrumPad.Blue,
                MoonNote.DrumPad.Orange => FiveLaneDrumPad.Orange,
                MoonNote.DrumPad.Green  => FiveLaneDrumPad.Green,
                _ => throw new ArgumentException($"Invalid Moonscraper drum pad {moonNote.drumPad}!", nameof(moonNote))
            };

            return pad;
        }

        private DrumNoteType GetDrumNoteType(MoonNote moonNote)
        {
            var noteType = DrumNoteType.Neutral;

            // Accents/ghosts
            if ((moonNote.flags & MoonNote.Flags.ProDrums_Accent) != 0)
                noteType = DrumNoteType.Accent;
            else if ((moonNote.flags & MoonNote.Flags.ProDrums_Ghost) != 0)
                noteType = DrumNoteType.Ghost;

            return noteType;
        }

        private DrumNoteFlags GetDrumNoteFlags(MoonNote moonNote, Dictionary<MoonPhrase.Type, MoonPhrase> currentPhrases)
        {
            var flags = DrumNoteFlags.None;
            if ((moonNote.flags & MoonNote.Flags.EliteDrums_Flam) != 0) flags |= DrumNoteFlags.Flam;
            if ((moonNote.flags & MoonNote.Flags.EliteDrums_FlatFlam) != 0) flags |= DrumNoteFlags.FlatFlam;
            if (moonNote.drumPad == MoonNote.DrumPad.Kick && moonNote.pairedExtraKick is not null &&
                !_loadingAuthoredDrums && _currentDifficulty != Difficulty.ExpertPlus)
                flags &= ~(DrumNoteFlags.Flam | DrumNoteFlags.FlatFlam);
            return flags;
        }

        private InstrumentDifficulty<DrumNote> LoadFromEliteDrumsDownchartDifficulty(Instrument instrument,
            Difficulty difficulty, CreateNoteDelegate<DrumNote> createNote, ProcessTextDelegate? processText = null)
        {
            _currentMode = instrument.ToNativeGameMode();
            _currentInstrument = instrument;
            _currentDifficulty = difficulty;

            _currentMoonMode = YargGameModeToMoonGameMode(_currentMode);
            _currentMoonInstrument = YargInstrumentToMoonInstrument(_currentInstrument);
            _currentMoonDifficulty = YargDifficultyToMoonDifficulty(_currentDifficulty);

            ResetDrumMixState();
            var downchart = _downChartsByTarget[instrument][difficulty];

            void ProcessGeneratedText(MoonText text)
            {
                // Corrected Elite charts are already in their output's visual coordinates.
                // Only Standard 4L uses the Elite disco swap; Pro/Five keep their kit identities.
                if (_correctedDrumStemRouting && instrument != Instrument.FourLaneDrums &&
                    TextEvents.TryParseDrumsMixEvent(text.text, out _, out _, out var setting) &&
                    setting == DrumsMixSetting.DiscoFlip)
                    return;
                processText?.Invoke(text);
            }

            var notes = GetNotes(downchart, difficulty, createNote, ProcessGeneratedText);
            var phrases = GetPhrases(downchart);
            var textEvents = GetTextEvents(downchart);
            var chart = new InstrumentDifficulty<DrumNote>(instrument, difficulty, notes, phrases, textEvents)
            {
                IsEliteDrumDownchart = true
            };
            EliteDrumConversionLedger? ledger = _conversionLedgers.TryGetValue((instrument, difficulty), out var storedLedger)
                ? storedLedger
                : null;
            DrumsFinalPass(chart, ledger?.AuthoredLanePhrases);
            if (difficulty != Difficulty.Beginner && ledger is not null)
            {
                // Stage 2 resolves authored phrase records from the actual final DrumNote
                // children of this target: phrases whose survivors agree on one final
                // output pad publish descriptors carrying that true final identity,
                // while malformed phrases stay explicitly unresolved and unpublished.
                chart.SetEliteDrumAuthoredLanePhraseRecords(
                    EliteDrumVisualDescriptorV1Builder.BuildAuthoredLanePhraseRecords(chart, ledger));
                chart.SetEliteDrumVisualDescriptors(EliteDrumVisualDescriptorV1Builder.Build(chart, ledger));
            }
            return chart;
        }

        private static void DrumsFinalPass(InstrumentDifficulty<DrumNote> chart)
        {
            DrumsFinalPass(chart, null);
        }

        private static void DrumsFinalPass(InstrumentDifficulty<DrumNote> chart,
            IReadOnlyList<EliteDrumAuthoredLanePhrase>? authoredLanePhrases)
        {
            var noteIndex = 0;
            var beginner = chart.Difficulty is Difficulty.Beginner;

            // All we're here to do is assemble lane phrases, so if there aren't any notes or phrases, then we have nothing to do
            if (chart.Phrases.Count == 0 || chart.Notes.Count == 0)
            {
                return;
            }


            for (var phraseIndex = 0; phraseIndex < chart.Phrases.Count; phraseIndex++)
            {
                var phrase = chart.Phrases[phraseIndex];

                if (EliteDrumAuthoredLanePhraseTypes.IsAuthoredHandLane(phrase.Type))
                {
                    ValidateAuthoredEliteHandLane(chart, phrase, phraseIndex, authoredLanePhrases, ref noteIndex);
                    continue;
                }

                if (phrase.Type is not (PhraseType.TremoloLane or PhraseType.TrillLane or PhraseType.KickLane))
                {
                    continue;
                }
                
                var notesInPhrase = GetNotesInLanePhrase(chart.Phrases, phraseIndex, chart.Notes, noteIndex, out noteIndex, true);

                var fourLane = chart.Instrument is Instrument.FourLaneDrums or Instrument.ProDrums;

                List<DrumNote> laneNotes;

                if (beginner)
                {
                    // Everything is a tremolo in Beginner, because it's all wildcards
                    laneNotes = GetDrumTremoloNotes(notesInPhrase, fourLane);
                }
                else
                {
                    switch (phrase.Type)
                    {
                        case PhraseType.TremoloLane:
                            laneNotes = GetDrumTremoloNotes(notesInPhrase, fourLane);
                            break;
                        case PhraseType.TrillLane:
                            laneNotes = GetDrumTrillNotes(notesInPhrase, fourLane);
                            break;
                        case PhraseType.KickLane:
                            laneNotes = GetKickLaneNotes(notesInPhrase, fourLane);
                            break;
                        default:
                            throw new ArgumentOutOfRangeException("Unreachable.");
                    }
                }

                if (laneNotes.Count > 0)
                {
                    if (phrase.Type is PhraseType.KickLane)
                    {
                        laneNotes[0].ActivateFlag(DrumNoteFlags.KickLaneStart);
                        laneNotes[^1].ActivateFlag(DrumNoteFlags.KickLaneEnd);
                    }
                    else
                    {
                        laneNotes[0].ActivateFlag(NoteFlags.LaneStart);
                        laneNotes[^1].ActivateFlag(NoteFlags.LaneEnd);
                    }
                }
            }

            if (chart.Difficulty is Difficulty.Beginner)
            {
                // Convert KickLaneStart and KickLaneEnd to (wildcard) LaneStart and LaneEnd, and remove redundant
                // start/end flags that result from overlapping lanes

                var inRegularLane = false;
                var inKickLane = false;

                foreach (var note in chart.Notes)
                {
                    if (note.IsLaneStart)
                    {
                        inRegularLane = true;
                        if (inKickLane)
                        {
                            note.ClearFlag(NoteFlags.LaneStart);
                        }
                        
                    }
                    if (note.IsKickLaneStart)
                    {
                        inKickLane = true;
                        note.ClearFlag(DrumNoteFlags.KickLaneStart);
                        if (!inRegularLane)
                        {
                            note.ActivateFlag(NoteFlags.LaneStart);
                        }
                    }

                    if (note.IsLaneEnd)
                    {
                        inRegularLane = false;
                        if (inKickLane)
                        {
                            note.ClearFlag(NoteFlags.LaneEnd);
                        }
                    }

                    if (note.IsKickLaneEnd)
                    {
                        inKickLane = false;
                        note.ClearFlag(DrumNoteFlags.KickLaneEnd);
                        if (!inRegularLane)
                        {
                            note.ActivateFlag(NoteFlags.LaneEnd);
                        }
                    }
                }
            }
        }

        // Authored Elite hand-lane phrases are validated by explicit authored phrase
        // membership, never by native pad-reoccurrence inference:
        //   - Survivors are FINAL physical DrumNotes whose conversion origin is an
        //     authored member gem of this exact phrase instance. Flam expansions are
        //     separate physical children and each one counts.
        //   - Fewer than three survivors is malformed: no runtime lane flags are
        //     stamped; the authored provenance is retained for diagnostics only.
        //   - Three or more survivors form one phrase-spanning lane (LaneStart through
        //     LaneEnd, Tremolo members) for one visual/runtime lane.
        // Final pad identity is deliberately not consulted anywhere in this validation.
        private static void ValidateAuthoredEliteHandLane(InstrumentDifficulty<DrumNote> chart, Phrase phrase,
            int phraseIndex, IReadOnlyList<EliteDrumAuthoredLanePhrase>? authoredLanePhrases, ref int noteIndex)
        {
            EliteDrumAuthoredLanePhrase? membership = null;
            if (authoredLanePhrases is not null)
            {
                foreach (var candidate in authoredLanePhrases)
                {
                    if (candidate.LaneType != phrase.Type || candidate.StartTick != phrase.Tick) continue;
                    if (candidate.EndTick == phrase.TickEnd)
                    {
                        // Exact instance match; prefer it over a same-tick partial match.
                        membership = candidate;
                        break;
                    }

                    membership ??= candidate;
                }
            }

            if (membership is null)
            {
                YargLogger.LogWarning(
                    $"Authored Elite hand-lane phrase {phrase.Type} at tick {phrase.Tick} has no authored membership record; no runtime lane is stamped.");
                return;
            }

            var notesInPhrase = GetNotesInLanePhrase(chart.Phrases, phraseIndex, chart.Notes, noteIndex, out noteIndex, true);

            // Match only surviving final physical children of authored member gems.
            // Ordinary same-pad notes without authored membership are never included.
            var matched = new List<DrumNote>();
            foreach (var chord in notesInPhrase)
            {
                foreach (var physical in chord.AllNotes)
                {
                    if (membership.ContainsOrigin(physical.ConversionOrigin))
                    {
                        matched.Add(physical);
                    }
                }
            }

            if (matched.Count < EliteDrumAuthoredLanePhraseTypes.MinimumSurvivingMembers)
            {
                var survivingIds = new List<string>();
                foreach (var physical in matched)
                {
                    if (physical.ConversionOrigin is { } origin) survivingIds.Add(origin.Source.SourceId);
                }

                YargLogger.LogWarning(
                    $"Authored Elite {phrase.Type} phrase at ticks [{membership.StartTick},{membership.EndTick}) kept only {matched.Count} surviving hand gems ({string.Join(",", survivingIds)}); malformed lane is dropped without runtime flags.");
                return;
            }

            foreach (var physical in matched)
            {
                physical.ActivateFlag(NoteFlags.Tremolo);
            }
            matched[0].ActivateFlag(NoteFlags.LaneStart);
            matched[^1].ActivateFlag(NoteFlags.LaneEnd);
        }

        // Takes all notes that are supposedly inside a drum tremolo phrase and validates them.
        // Activates the Tremolo flag for all notes in the phrase that constitute a valid tremolo
        //   -For a well-formed chart, this will be all of them
        //   -If the chart is malformed, the tremolo might terminate earlier than the supposed end of the phrase or be invalidated altogether
        // Returns the list of all marked notes. DrumsFinalPass will assign the LaneStart and LaneEnd flags (shared behavior with trills)
        private static List<DrumNote> GetDrumTremoloNotes(List<DrumNote> notesInPhrase, bool fourLane)
        {
            List<DrumNote> tremoloNotes = new();

            // First we need to know which pad is getting the tremolo. If the tremolo turns out to be invalid, this will be null
            var tremoloPad = GetDrumTremoloPad(notesInPhrase, fourLane);

            if (tremoloPad is not null)
            {
                // If this is a 4L format, we'll need to watch out for a same-color counterpart (tom vs. cymbal) and either prematurely terminate
                // the tremolo or invalidate it altogether
                int? counterpart = fourLane ? (int?) ((FourLaneDrumPad) tremoloPad).OtherPadOfSameColor() : null;

                for (var i = 0; i < notesInPhrase.Count; i++)
                {
                    var note = notesInPhrase[i];

                    foreach (var child in note.AllNotes)
                    {
                        if (counterpart is not null && child.Pad == counterpart)
                        {
                            // Uh-oh, we hit the tremolo pad's same-color counterpart. Terminate early
                            return tremoloNotes;
                        }

                        if (child.Pad == tremoloPad)
                        {
                            child.ActivateFlag(NoteFlags.Tremolo);
                            tremoloNotes.Add(child);
                        }
                    }
                }
            }

            return tremoloNotes;
        }


        // If a tremolo phrase starts on a single non-kick pad (optionally paired with a kick), then it's a tremolo for that pad as long as that pad reoccurs at least once in the phrase.
        // It's okay if other notes of different colors happen later in the phrase, whether they're chorded with the laned pad or not
        // If the other pad of the same color (tom vs. cymbal) occurs, the tremolo is terminated at that point. It's still a valid tremolo up to that point as long as it contains at least 2 valid notes
        // If the starting note never reoccurs for the duration of the tremolo, the tremolo isn't valid
        //
        // If a tremolo phrase starts on a chord (ignoring kicks), it can only be a lane for one pad in the chord
        // Of the pads in the starting chord, the one that gets laned is whichever one reoccurs first
        // If multiple pads from the starting chord reoccur simultaneously, that doesn't count; keep looking for the first unambiguous reoccurence
        // If no starting chord pad ever reoccurs unambiguously in the tremolo, the tremolo isn't valid
        //
        // If a tremolo phrase starts on a lone kick, it isn't valid
        private static int? GetDrumTremoloPad(
            List<DrumNote> notesInPhrase,
            bool fourLane // If this is a 4L format, then we need to run some extra checks regarding same-color counterparts
        )
        {
            var kick = fourLane ? (int) FourLaneDrumPad.Kick : (int) FiveLaneDrumPad.Kick;

            // A tremolo must encompass at least two hits to be valid
            if (notesInPhrase.Count < 2)
            {
                return null;
            }

            // Get a list of pads that this tremolo might be
            List<int> candidatePads = new();
            foreach (var child in notesInPhrase[0].AllNotes)
            {
                if (child.Pad != kick) // Kicks can't form tremolo lanes
                {
                    candidatePads.Add(child.Pad);
                }
            }

            // If there is only one candidate pad, then all we need to do is verify these two things:
            //   -The pad reoccurs at least once in the phrase
            //   -If the pad has a same-color counterpart, that counterpart does not occur earlier than the first reocurrence of the candidate pad
            if (candidatePads.Count == 1)
            {
                var otherPadOfSameColor = fourLane ? ((FourLaneDrumPad) candidatePads[0]).OtherPadOfSameColor() : null;

                // Check all subsequent notes for a reoccurence of the candidate pad
                for (var i = 1; i < notesInPhrase.Count; i++)
                {
                    foreach (var child in notesInPhrase[i].AllNotes)
                    {
                        if (otherPadOfSameColor is not null && (int)otherPadOfSameColor == child.Pad)
                        {
                            // The other pad of the same color reoccurred before the candidate did, so this is not a valid tremolo
                            return null;
                        }

                        if (candidatePads[0] == child.Pad)
                        {
                            // The pad reoccurred, so this is a valid tremolo of that pad
                            return candidatePads[0];
                        }
                    }
                }

                return null; // The pad never reoccurred, so this is not a valid tremolo
            }

            // If there are multiple candidate pads, then we want to give the tremolo to the first one of them to reoccur
            // If a pad's same-pad-of-other-color happens before this is determined, that pad is out of the running
            else if (candidatePads.Count > 1)
            {
                // Check all subsequent notes for a reoccurence of exactly one candidate pad
                for (var i = 1; i < notesInPhrase.Count; i++)
                {
                    List<int> repeatedCandidatePads = new();
                    foreach (var child in notesInPhrase[i].AllNotes)
                    {
                        if (candidatePads.Contains(child.Pad))
                        {
                            repeatedCandidatePads.Add(child.Pad);
                        }
                        else if (fourLane)
                        {
                            var otherPadOfSameColor = ((FourLaneDrumPad) child.Pad).OtherPadOfSameColor();
                            if (otherPadOfSameColor is not null)
                            {
                                // Remove same-color counterparts from the running
                                // For example, if Ycym is one of our candidates, but we just found a Ytom, then we know that Ycym isn't
                                // going to be the lane
                                candidatePads.Remove((int)otherPadOfSameColor);
                            }
                        }
                    }

                    if (repeatedCandidatePads.Count == 1)
                    {
                        // A candidate pad has reoccurred without any other candidate pads on the same tick; that's the tremolo
                        return repeatedCandidatePads[0];
                    }
                }

                return null; // No single candidate pad ever reoccurred, so this is not a valid tremolo
            }

            return null; // There were no candidate pads, presumably because this tremolo started on a lone kick. Not a valid tremolo
        }


        // A drum trill must alternate strictly between two single pads of different colors, ignoring kicks. See the comment on GetDrumTrillPads
        // for more information on what constitutes a valid trill.
        //
        // Assuming a trill is valid, then it lasts until the end of the phrase marker, until a non-trill pad (besides kicks) occurs, or
        // until the trill repeats the same pad twice instead of strictly alternating, whichever comes first.
        //
        // Drum trills do not support "gravity blast"-style unlaned notes (besides kicks) in the way that drum tremolos do. Any unlaned non-kick note
        // terminates the trill immediately, regardless of whether it's chorded with a lane note.
        private static List<DrumNote> GetDrumTrillNotes(List<DrumNote> notesInPhrase, bool fourLane)
        {
            var kick = fourLane ? (int) FourLaneDrumPad.Kick : (int) FiveLaneDrumPad.Kick;

            List<DrumNote> trillNotes = new();
            var trillPads = GetDrumTrillPads(notesInPhrase, fourLane);

            if (trillPads is not null)
            {
                var trillPad1 = trillPads.Value.pad1;
                var trillPad2 = trillPads.Value.pad2;

                foreach (var note in notesInPhrase)
                {
                    foreach (var child in note.AllNotes)
                    {
                        if (child.Pad == kick)
                        {
                            // Ignore kicks
                            continue;
                        }

                        if (child.Pad != trillPad1 && child.Pad != trillPad2)
                        {
                            // This is not a valid part of the trill, so we're terminating early
                            return trillNotes;
                        }

                        if (trillNotes.Count > 0 && child.Pad == trillNotes[^1].Pad)
                        {
                            // Repeating the same trill note twice is invalid, so we're terminating early
                            return trillNotes;
                        }
                    }

                    // We didn't terminate early, so this hit is part of the trill. We're going to add it to the trill notes,
                    // although there could still be a kick here, so we need to iterate again (over a maximum of 2 notes) to
                    // avoid flagging it if so
                    foreach (var child in note.AllNotes)
                    {
                        if (child.Pad != kick)
                        {
                            child.ActivateFlag(NoteFlags.Trill);
                            trillNotes.Add(child);
                            break;
                        }
                    }
                }
            }

            return trillNotes;
        }


        // A drum trill phrase is defined by exactly two alternating pads. Those pads must be different colors (e.g. no Gtom+Gcym trills)
        //
        // The first hit of the trill phrase must be a single pad (optionally paired with a kick, but it cannot be a lone kick)
        //
        // The second non-kick hit of the trill phrase must be a different single pad of a different color (it can be paired with
        // a kick, and there can also be kicks between the first and second trill notes)
        //
        // The third non-kick hit of the trill must be the same single pad as the first (again, optionally paired with a kick, and
        // there can be interposed kicks as well)
        //
        // If all of those conditions are not met, then this trill is valid for those pads. Otherwise, the trill is not valid.
        private static (int pad1, int pad2)? GetDrumTrillPads(List<DrumNote> notesInPhrase, bool fourLane)
        {
            var kick = fourLane ? (int) FourLaneDrumPad.Kick : (int) FiveLaneDrumPad.Kick;

            // A tremolo must encompass at least three hits to be legitimate
            if (notesInPhrase.Count < 3)
            {
                return null;
            }

            int? pad1 = null;

            // The first note of the phrase must have exactly one non-kick gem (optionally paired with a kick)
            foreach (var child in notesInPhrase[0].AllNotes)
            {
                if (child.Pad == kick)
                {
                    continue;
                }

                if (pad1 is not null)
                {
                    // We already found a non-kick pad, so this is a hand chord; not a valid trill
                    return null;
                }

                pad1 = child.Pad;
            }

            if (pad1 is null)
            {
                // We didn't find a valid first pad (presumably because the phrase started on a lone kick), so this is not a valid trill
                return null;
            }

            // So far so good; time to find the second pad
            int? pad2 = null;

            var noteRef = notesInPhrase[1]; // It's probably here, but this might be a lone kick, in which case we need to keep going forward

            // Iterate until we find something other than a lone kick
            while (noteRef is not null && pad2 is null)
            {
                if (noteRef.NextNote is null)
                {
                    // We still need a third note for the trill to be legitimate, so if there's no next note, we're already done
                    return null;
                }

                if (!noteRef.IsChord && noteRef.Pad == kick)
                {
                    // If this is a lone kick, move on
                    noteRef = noteRef.NextNote;
                    continue;
                }

                // We found our first hit that isn't a lone kick; this is where we're going to need to find our second trill pad
                // If it's not here, this isn't a valid trill
                foreach (var child in noteRef.AllNotes)
                {
                    if (child.Pad == kick)
                    {
                        continue;
                    }

                    if (pad2 is not null)
                    {
                        // We already found a non-kick pad, so this is a hand chord; not a valid trill
                        return null;
                    }

                    if (child.Pad == pad1)
                    {
                        // The phrase starts with two of the same pad in a row; not a valid trill
                        return null;
                    }

                    if (fourLane && child.Pad == (int?) ((FourLaneDrumPad) pad1).OtherPadOfSameColor())
                    {
                        // The phrase starts with a tom and cymbal of the same color back-to-back (in either order); not a valid trill
                        return null;
                    }

                    pad2 = child.Pad;
                }
            }

            if (pad2 is null)
            {
                // We didn't find a valid second pad (presumably because the phrasae was nothing but kicks after the first hit), so this is not a valid trill
                return null;
            }

            // We have two valid trill notes. We just need to make sure that the next non-lone-kick hit matches the first, and we have our pads
            for (var i = 2; i < notesInPhrase.Count; i++)
            {
                noteRef = notesInPhrase[i];

                if (!noteRef.IsChord && noteRef.Pad == kick)
                {
                    // This is a lone kick; move on
                    continue;
                }

                // We found our first hit that isn't a lone kick; this is where we're going to need to find our second trill pad
                foreach (var child in noteRef.AllNotes)
                {
                    if (child.Pad == kick)
                    {
                        continue;
                    }

                    if (child.Pad != pad1)
                    {
                        // We found a non-kick pad that doesn't match pad1; not a valid trill
                        return null;
                    }
                }

                // If we made it here, we know we have a valid third hit
                //   -If there were a non-kick pad that didn't match pad1, we would have returned null in the previous if statement
                //   -If there were only a kick pad, we would have continued the while loop in the first if statement
                //   -Thus, the only possibilities are a lone pad that matches pad1, or that plus a kick
                return (pad1.Value, pad2.Value);
            }

            // If we're here, we never found a valid third hit (presumably because the phrase was nothing but kicks after the second
            // pad); // not a valid trill
            return null;
        }

        // Isolates all of the kicks inside a kick lane phrase
        //
        // If there are more than 1, activates the KickLane flag on each of them and returns the list of kicks. DrumsFinalPass will
        // assign the KickLaneStart and KickLaneEnd flags
        //
        // If there are 0 or 1, activates nothing and returns an empty list (not a valid kick lane)
        private static List<DrumNote> GetKickLaneNotes(List<DrumNote> notesInPhrase, bool fourLane)
        {
            List<DrumNote> kickLaneNotes = new();

            var kickPad = fourLane ? (int) FourLaneDrumPad.Kick : (int) FiveLaneDrumPad.Kick;

            for (var i = 0; i < notesInPhrase.Count; i++)
            {
                var note = notesInPhrase[i];

                foreach (var child in note.AllNotes)
                {
                    if (child.Pad == kickPad)
                    {
                        kickLaneNotes.Add(child);
                    }
                }
            }

            // If more than one kick is in the lane, then this is a valid kick lane. Mark the notes and return them
            if (kickLaneNotes.Count > 1)
            {
                foreach (var kickLaneNote in kickLaneNotes)
                {
                    kickLaneNote.ActivateFlag(DrumNoteFlags.KickLane);
                }
                return kickLaneNotes;
            }

            // If this contains 0-1 kick(s), then this is not a valid kick lane. Activate nothing and just return an empty list
            return new();
        }
    }
}