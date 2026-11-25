using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using YARG.Core.Chart;
using static YARG.Core.Chart.EliteDrumNote;

namespace YARG.Core.UnitTests.Chart;

public sealed class OpenHatPulsePlanTests
{
    private const uint PPQ = 480;
    private const DrumOpenHatPulseCadence AUTO = DrumOpenHatPulseCadence.Auto;

    private static EliteDrumNote Note(uint tick, SyncTrack sync, EliteDrumPad pad = EliteDrumPad.HiHat,
        EliteDrumsHatState state = EliteDrumsHatState.Open) =>
        new(pad, DrumNoteType.Neutral, state, EliteDrumsHatPedalType.Stomp, false,
            DrumNoteFlags.None, NoteFlags.None, EliteDrumsChannelFlag.None, sync.TickToTime(tick), tick, false);

    private static SyncTrack Tempos(params (uint Beat, double Bpm)[] changes)
    {
        var sync = new SyncTrack(PPQ);
        foreach (var (beat, bpm) in changes)
        {
            uint tick = beat * PPQ;
            sync.Tempos.Add(new TempoChange(bpm, sync.TickToTime(tick), tick));
        }
        return sync;
    }

    [TestCase(42, 4f)]
    [TestCase(85, 2f)]
    [TestCase(126, 1f)]
    [TestCase(191, 1f)]
    [TestCase(300, 0.5f)]
    [TestCase(610, 0.25f)]
    public void AutoSelectsABeatDivisionFromTheOpenHatTempo(double bpm, float rate)
    {
        var sync = Tempos((0, bpm));
        var plan = OpenHatPulsePlan.FromChart(new[] { Note(PPQ, sync) }, sync);
        Assert.That(plan.PulsesPerQuarter(AUTO, PPQ), Is.EqualTo(rate));
        Assert.That(plan.PulsesPerQuarter(DrumOpenHatPulseCadence.Quarter, PPQ), Is.EqualTo(1));
        Assert.That(plan.PulsesPerQuarter(DrumOpenHatPulseCadence.Eighth, PPQ), Is.EqualTo(2));
    }

    [Test]
    public void OnlyOpenHatOnsetsVoteIncludingChordChildren()
    {
        var sync = Tempos((0, 180), (80, 85));
        var notes = new List<EliteDrumNote>();
        for (uint i = 0; i < 80; i++)
        {
            var chord = Note(i * PPQ, sync, EliteDrumPad.Kick);
            chord.AddChildNote(Note(i * PPQ, sync, state: i % 2 == 0 ? EliteDrumsHatState.Closed : EliteDrumsHatState.Indifferent));
            notes.Add(chord);
        }
        Assert.That(OpenHatPulsePlan.FromChart(notes, sync).PulsesPerQuarter(AUTO, 0), Is.EqualTo(1));
        var last = Note(80 * PPQ, sync, EliteDrumPad.Snare);
        last.AddChildNote(Note(last.Tick, sync));
        notes.Add(last);
        var plan = OpenHatPulsePlan.FromChart(notes, sync);
        Assert.That(plan.PulsesPerQuarter(AUTO, last.Tick), Is.EqualTo(2));
    }

    [Test]
    public void SmallSustainedDriftsAcrossACutoffKeepOneCadence()
    {
        var sync = Tempos((0, 121), (40, 119), (80, 121));
        var notes = Enumerable.Range(0, 121).Select(i => Note((uint)i * PPQ, sync)).ToList();
        var plan = OpenHatPulsePlan.FromChart(notes, sync);
        Assert.That(notes.Select(n => plan.PulsesPerQuarter(AUTO, n.Tick)).Distinct(), Is.EqualTo(new[] { 2f }));
    }

    [Test]
    public void SustainedOpenHatPassagesSwitchOnABeatAndShortExcursionsStayStable()
    {
        var sync = Tempos((0, 85), (50, 190), (100, 85), (160, 190));
        var notes = Enumerable.Range(0, 165).Select(i => Note((uint)i * PPQ + PPQ / 2, sync)).ToList();
        var plan = OpenHatPulsePlan.FromChart(notes, sync);
        Assert.That(plan.PulsesPerQuarter(AUTO, 51 * PPQ - 1), Is.EqualTo(2));
        Assert.That(plan.PulsesPerQuarter(AUTO, 51 * PPQ), Is.EqualTo(1));
        Assert.That(plan.PulsesPerQuarter(AUTO, 101 * PPQ), Is.EqualTo(2));
        Assert.That(plan.PulsesPerQuarter(AUTO, notes.Last().Tick), Is.EqualTo(2));
        Assert.That(plan.PulsesPerQuarter(AUTO, 80 * PPQ), Is.EqualTo(1), "Seeking back must recover the same cadence.");
    }
}
