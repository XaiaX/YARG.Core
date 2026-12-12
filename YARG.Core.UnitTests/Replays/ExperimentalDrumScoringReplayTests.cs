using System.IO;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Drums.Engines;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.IO;
using YARG.Core.Replays;
using static YARG.Core.Chart.EliteDrumNote;

namespace YARG.Core.UnitTests.Replays;

public sealed class ExperimentalDrumScoringReplayTests
{
    private static DrumsEngineParameters Parameters() =>
        EnginePreset.Default.Drums.Create(NativeEliteReplayFixture.Thresholds, NativeEliteReplayFixture.Thresholds,
            DrumsEngineParameters.DrumMode.Elite, lenientHiHatArticulation: true, alternateGhostScoring: true);

    private static EliteDrumNote Note(EliteDrumPad pad, double time, DrumNoteType type,
        EliteDrumsHatState hat = EliteDrumsHatState.Indifferent) =>
        new(pad, type, hat, EliteDrumsHatPedalType.Stomp, false, DrumNoteFlags.None, NoteFlags.None,
            EliteDrumsChannelFlag.None, time, (uint)(time * 960), false);

    [Test]
    public void ReplayUsesRecordedPartialArticulationAndGhostMissRules()
    {
        var chart = NativeEliteReplayFixture.Chart();
        var track = new InstrumentDifficulty<EliteDrumNote>(Instrument.EliteDrums, Difficulty.Expert, new()
        {
            Note(EliteDrumPad.Snare, .5, DrumNoteType.Neutral),
            Note(EliteDrumPad.HiHat, 1, DrumNoteType.Neutral, EliteDrumsHatState.Closed),
            Note(EliteDrumPad.Snare, 1.5, DrumNoteType.Ghost),
            Note(EliteDrumPad.Ride, 2, DrumNoteType.Neutral)
        }, new(), new());
        chart.EliteDrums.AddDifficulty(Difficulty.Expert, track);
        var parameters = Parameters();
        var engine = new EliteDrumsEngine(track.Clone(), chart.SyncTrack, parameters, false, true);
        var inputs = new[]
        {
            GameInput.Create(.5, EliteDrumsAction.EliteSnare, .8f),
            GameInput.Create(1, EliteDrumsAction.EliteOpenHiHat, .8f),
            GameInput.Create(2, EliteDrumsAction.EliteRide, .8f)
        };
        var live = NativeEliteReplayFixture.PlayLive(engine, inputs);
        var replay = NativeEliteReplayFixture.RoundTrip(NativeEliteReplayFixture.Data(
            NativeEliteReplayFixture.Profile(Instrument.EliteDrums), parameters, live, inputs));
        var restored = (DrumsEngineParameters) replay.Frames[0].EngineParameters;
        Assert.That(restored.LaneRules, Is.EqualTo(DrumsEngineParameters.NativeLaneRules.ProtectPlayableInterval));
        Assert.That(restored.LenientHiHatArticulation, Is.True);
        Assert.That(restored.AlternateGhostScoring, Is.True);
        Assert.That(live.MisarticulatedHiHats, Is.EqualTo(1));
        Assert.That(live.Combo, Is.EqualTo(2));
        Assert.That(live.NotesMissed, Is.EqualTo(1));
        Assert.That(live.IsFullCombo, Is.False);

        var result = NativeEliteReplayFixture.Analyze(chart, replay);
        NativeEliteReplayFixture.AssertLiveMatchesReplay(live, result);
        Assert.That(((DrumsStats) result.OriginalStats).MisarticulatedHiHats, Is.EqualTo(1));
        Assert.That(((DrumsStats) result.ResultStats).MisarticulatedHiHats, Is.EqualTo(1));
    }

    [TestCase(26)]
    [TestCase(27)]
    [TestCase(28)]
    [TestCase(29)]
    [TestCase(30)]
    [TestCase(31)]
    [TestCase(32)]
    [TestCase(33)]
    public void DrumStatsKeepPayloadBoundariesAcrossReplayVersions(int version)
    {
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory);
        Parameters().Serialize(writer);
        if (version < ReplayIO.HAT_CLATTER_MIN) memory.Position -= 2;
        if (version < ReplayIO.CORRECTED_DRUM_STEM_ROUTING_MIN) memory.Position -= sizeof(bool);
        if (version < 31) memory.Position -= sizeof(bool);
        if (version == 29)
        {
            memory.Position--;
            writer.Write(true);
        }
        if (version < 29) memory.Position -= sizeof(bool);
        if (version < 27) memory.Position -= 2 * sizeof(bool);
        new DrumsStats
        {
            MisarticulatedHiHats = 3, HiHatSustainBreaks = 1,
            FlamsHit = 4, TotalFlams = 5, FlatFlamOverhitsForgiven = 1, TotalFlatFlams = 2,
        }.Serialize(writer);
        int trailingFields = version == 26 ? 5 : version == 27 ? 4 : 0;
        memory.SetLength(memory.Length - trailingFields * sizeof(int));
        memory.Position = memory.Length;
        writer.Write(0x12345678);
        using var bytes = FixedArray<byte>.Alloc((int)memory.Length);
        memory.ToArray().CopyTo(bytes.Span);
        var stream = new FixedArrayStream(bytes);
        var restored = new DrumsEngineParameters(ref stream, version);
        var stats = new DrumsStats(ref stream, version);
        var expectedRules = version switch
        {
            29 => DrumsEngineParameters.NativeLaneRules.AllowLateEntry,
            >= 30 => DrumsEngineParameters.NativeLaneRules.ProtectPlayableInterval,
            _ => DrumsEngineParameters.NativeLaneRules.RequireOpener
        };
        Assert.That(restored.LaneRules, Is.EqualTo(expectedRules));
        Assert.That(restored.StompSatisfiesSplash, Is.EqualTo(version >= 31));
        Assert.That(restored.CorrectedDrumStemRouting, Is.EqualTo(version >= ReplayIO.CORRECTED_DRUM_STEM_ROUTING_MIN));
        Assert.That(restored.LenientHiHatArticulation, Is.EqualTo(version >= 27));
        Assert.That(restored.AlternateGhostScoring, Is.EqualTo(version >= 27));
        Assert.That(stats.MisarticulatedHiHats, Is.EqualTo(version >= 27 ? 3 : 0));
        Assert.That(stats.HiHatSustainBreaks, Is.EqualTo(1));
        Assert.That(stats.FlamsHit, Is.EqualTo(version >= 28 ? 4 : 0));
        Assert.That(stats.TotalFlams, Is.EqualTo(version >= 28 ? 5 : 0));
        Assert.That(stats.FlatFlamOverhitsForgiven, Is.EqualTo(version >= 28 ? 1 : 0));
        Assert.That(stats.TotalFlatFlams, Is.EqualTo(version >= 28 ? 2 : 0));
        Assert.That(stream.Read<int>(Endianness.Little), Is.EqualTo(0x12345678));
    }
}
