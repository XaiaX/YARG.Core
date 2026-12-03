using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MoonscraperChartEditor.Song;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Drums.Engines;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.IO;
using YARG.Core.Parsing;
using YARG.Core.Replays;

namespace YARG.Core.UnitTests.Replays;

public sealed class DrumStemRoutingReplayTests
{
    private static DrumsEngineParameters Parameters(bool corrected = true,
        Instrument output = Instrument.ProDrums, byte articulations = DrumsEngineParameters.CURRENT_CLASSIC_ARTICULATIONS) => new(
        new HitWindowSettings(.1, .1, 1, false, 0, 1, 1, .15, .25), 4,
        NativeEliteReplayFixture.Thresholds, NativeEliteReplayFixture.Thresholds,
        output == Instrument.FiveLaneDrums ? DrumsEngineParameters.DrumMode.FiveLane :
            output == Instrument.FourLaneDrums ? DrumsEngineParameters.DrumMode.NonProFourLane :
            DrumsEngineParameters.DrumMode.ProFourLane,
        false, true, classicArticulationRuleset: articulations, stompSatisfiesSplash: true,
        correctedDrumStemRouting: corrected);

    private static byte[] Serialize(DrumsEngineParameters parameters)
    {
        using var memory = new MemoryStream();
        using (var writer = new BinaryWriter(memory, System.Text.Encoding.UTF8, true))
            parameters.Serialize(writer);
        return memory.ToArray();
    }

    [Test]
    public void Version31ParametersResavedInCurrentContainerRetainHistoricalRouting()
    {
        var currentBytes = Serialize(Parameters());
        // Version 32 appends one independent routing-policy byte to the v31 payload.
        var version31Bytes = ReplayIO.REPLAY_VERSIONS.CURRENT >= 32 ? currentBytes[..^1] : currentBytes;
        using var buffer = FixedArray<byte>.Alloc(version31Bytes.Length);
        version31Bytes.CopyTo(buffer.Span);
        var stream = new FixedArrayStream(buffer);
        var historical = new DrumsEngineParameters(ref stream, 31);

        var rewritten = Serialize(historical);

        Assert.Multiple(() =>
        {
            Assert.That(historical.CorrectedDrumStemRouting, Is.False);
            Assert.That(rewritten, Has.Length.EqualTo(version31Bytes.Length + 1));
            Assert.That(rewritten[^1], Is.Zero, "Saving an old replay again must retain historical routing.");
            Assert.That(rewritten[..^1], Is.EqualTo(version31Bytes));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CurrentParametersRoundTripIndependentRoutingAndPedalPolicies(bool corrected)
    {
        var bytes = Serialize(Parameters(corrected));
        using var buffer = FixedArray<byte>.Alloc(bytes.Length + 1);
        bytes.CopyTo(buffer.Span);
        buffer.Span[^1] = 0x5a;
        var stream = new FixedArrayStream(buffer);

        var loaded = new DrumsEngineParameters(ref stream, ReplayIO.REPLAY_VERSIONS.CURRENT);

        Assert.Multiple(() =>
        {
            Assert.That(loaded.CorrectedDrumStemRouting, Is.EqualTo(corrected));
            Assert.That(loaded.StompSatisfiesSplash, Is.True);
            Assert.That(stream.ReadByte(), Is.EqualTo(0x5a));
        });
    }

    [Test]
    public void Version31ParametersLeaveFollowingFrameDataUntouched()
    {
        var legacyBytes = Serialize(Parameters())[..^1];
        using var buffer = FixedArray<byte>.Alloc(legacyBytes.Length + 1);
        legacyBytes.CopyTo(buffer.Span);
        buffer.Span[^1] = 0x5a;
        var stream = new FixedArrayStream(buffer);

        var loaded = new DrumsEngineParameters(ref stream, 31);

        Assert.Multiple(() =>
        {
            Assert.That(loaded.CorrectedDrumStemRouting, Is.False);
            Assert.That(loaded.StompSatisfiesSplash, Is.True);
            Assert.That(stream.ReadByte(), Is.EqualTo(0x5a));
        });
    }

    private static (SongChart Chart, InstrumentTrack<DrumNote> Generated) DiscoChart(Instrument output)
    {
        var song = new MoonSong(480);
        foreach (var tier in new[] { MoonSong.Difficulty.Easy, MoonSong.Difficulty.Expert })
        {
            var raw = song.GetChart(MoonSong.MoonInstrument.EliteDrums, tier);
            raw.Add(new MoonPhrase(960, 1440, MoonPhrase.Type.EliteDrums_DiscoFlip));
            raw.Add(new MoonNote(960, (int)MoonNote.EliteDrumPad.Snare));
            raw.Add(new MoonNote(1920, (int)MoonNote.EliteDrumPad.HiHat));
            raw.Add(new MoonNote(2880, (int)MoonNote.EliteDrumPad.Snare));
        }
        var settings = ParseSettings.Default;
        settings.DrumsType = DrumsType.FourLane;
        var loader = new MoonSongLoader(song, settings);
        var elite = loader.LoadEliteDrumsTrack(Instrument.EliteDrums);
        var chart = new SongChart(480)
        {
            SyncTrack = loader.LoadSyncTrack(),
            AuthoredDrumSources = loader.LoadAuthoredDrumSources(),
            EliteDrums = elite,
        };
        var generated = loader.LoadEliteDrumsDownchartTrack(output, elite);
        chart.EliteDrumsDowncharts = new Dictionary<Instrument, InstrumentTrack<DrumNote>> { [output] = generated };
        return (chart, generated);
    }

    private static ResolvedDrumPlayback State(Instrument output) => new(output, DrumSourceFormat.Elite,
        Difficulty.Expert, Difficulty.Expert, DrumExtraKickPolicy.Include, false,
        ResolvedDrumPlayback.CategoryFor(output, DrumSourceFormat.Elite));

    private static int[] ExpectedPads(Instrument output, bool corrected) => (output, corrected) switch
    {
        (Instrument.FourLaneDrums, false) => new[] { (int)FourLaneDrumPad.RedDrum, (int)FourLaneDrumPad.YellowDrum, (int)FourLaneDrumPad.RedDrum },
        (Instrument.FourLaneDrums, true) => new[] { (int)FourLaneDrumPad.YellowDrum, (int)FourLaneDrumPad.RedDrum, (int)FourLaneDrumPad.RedDrum },
        (Instrument.ProDrums, false) => new[] { (int)FourLaneDrumPad.YellowCymbal, (int)FourLaneDrumPad.RedDrum, (int)FourLaneDrumPad.RedDrum },
        (Instrument.ProDrums, true) => new[] { (int)FourLaneDrumPad.RedDrum, (int)FourLaneDrumPad.YellowCymbal, (int)FourLaneDrumPad.RedDrum },
        (Instrument.FiveLaneDrums, false) => new[] { (int)FiveLaneDrumPad.Yellow, (int)FiveLaneDrumPad.Red, (int)FiveLaneDrumPad.Red },
        (Instrument.FiveLaneDrums, true) => new[] { (int)FiveLaneDrumPad.Red, (int)FiveLaneDrumPad.Yellow, (int)FiveLaneDrumPad.Red },
        _ => throw new ArgumentOutOfRangeException(nameof(output)),
    };

    [Test]
    public void ResolvedGeneratedDiscoUsesRecordedPolicyIndependentlyOfArticulations(
        [Values(Instrument.FourLaneDrums, Instrument.ProDrums, Instrument.FiveLaneDrums)] Instrument output,
        [Values(0, 1, 2)] int articulations,
        [Values(false, true)] bool corrected)
    {
        var (chart, _) = DiscoChart(output);

        var notes = DrumPlaybackPreparer.PrepareForScore(chart, State(output),
            classicArticulationRuleset: (byte)articulations, correctedDrumStemRouting: corrected).Classic!;

        Assert.That(notes.Notes.Select(n => n.Pad), Is.EqualTo(ExpectedPads(output, corrected)));
    }

    [Test]
    public void UnresolvedGeneratedDiscoRebuildsHistoricalGeometryForEveryArticulationTier(
        [Values(Instrument.FourLaneDrums, Instrument.ProDrums, Instrument.FiveLaneDrums)] Instrument output,
        [Values(0, 1, 2)] int articulations,
        [Values(Difficulty.Beginner, Difficulty.Expert, Difficulty.ExpertPlus)] Difficulty tier)
    {
        var (chart, generated) = DiscoChart(output);
        var selected = generated.GetDifficulty(tier);

        var notes = DrumPlaybackPreparer.PrepareClassicRuleset(chart, selected, (byte)articulations,
            correctedDrumStemRouting: false);

        Assert.Multiple(() =>
        {
            Assert.That(notes.Difficulty, Is.EqualTo(selected.Difficulty));
            Assert.That(notes.Notes.Select(n => n.Pad), Is.EqualTo(tier == Difficulty.Beginner
                ? new[] { (int)FourLaneDrumPad.Wildcard, (int)FourLaneDrumPad.Wildcard, (int)FourLaneDrumPad.Wildcard }
                : ExpectedPads(output, false)));
            Assert.That(selected.Notes.Select(n => n.Pad), Is.EqualTo(tier == Difficulty.Beginner
                ? new[] { (int)FourLaneDrumPad.Wildcard, (int)FourLaneDrumPad.Wildcard, (int)FourLaneDrumPad.Wildcard }
                : ExpectedPads(output, true)), "Reconstructing a replay must leave the shared chart unchanged.");
        });
    }

    [Test]
    public void RecordedDiscoInputsKeepTheirGeometryAcrossReplayAnalysis(
        [Values(Instrument.FourLaneDrums, Instrument.ProDrums, Instrument.FiveLaneDrums)] Instrument output,
        [Values(false, true)] bool resolved,
        [Values(false, true)] bool corrected)
    {
        var (chart, _) = DiscoChart(output);
        var state = State(output);
        var profile = NativeEliteReplayFixture.Profile(output);
        if (!resolved) profile.EliteDrumsDownchartTarget = output;
        var parameters = Parameters(corrected, output);
        var notes = DrumPlaybackPreparer.Prepare(chart, state, correctedDrumStemRouting: corrected).Classic!;
        notes.SetDrumActivationFlags(profile.StarPowerActivationType);
        var action = (output, corrected) switch
        {
            (Instrument.FourLaneDrums, false) or (Instrument.ProDrums, true) => EliteDrumsAction.FourLaneRedDrum,
            (Instrument.FourLaneDrums, true) => EliteDrumsAction.FourLaneYellowDrum,
            (Instrument.ProDrums, false) => EliteDrumsAction.FourLaneYellowCymbal,
            (Instrument.FiveLaneDrums, false) => EliteDrumsAction.FiveLaneYellowCymbal,
            _ => EliteDrumsAction.FiveLaneRedDrum,
        };
        var inputs = new[] { GameInput.Create(1, action, .8f) };
        var engine = new YargDrumsEngine(notes, chart.SyncTrack, parameters, false, true);
        engine.Update(-2);
        foreach (var recorded in inputs)
        {
            var input = recorded;
            engine.QueueInput(ref input);
            engine.Update(input.Time + .02);
        }
        engine.Update(3.5);
        var live = new DrumsStats(engine.EngineStats);
        var frame = resolved ? new ReplayFrame(profile, parameters, live, inputs, state)
            : new ReplayFrame(profile, parameters, live, inputs);
        var data = new ReplayData(new Dictionary<Guid, ColorProfile>(), new Dictionary<Guid, CameraPreset>(),
            new Dictionary<Guid, RockMeterPreset>(), true, new[] { frame }, Array.Empty<double>());
        var replay = NativeEliteReplayFixture.RoundTrip(data);

        Assert.That(live.NotesHit, Is.EqualTo(1));
        Assert.That(((DrumsEngineParameters)replay.Frames[0].EngineParameters).CorrectedDrumStemRouting,
            Is.EqualTo(corrected));
        NativeEliteReplayFixture.AssertLiveMatchesReplay(live, NativeEliteReplayFixture.Analyze(chart, replay));
    }
}