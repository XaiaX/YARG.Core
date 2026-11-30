using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Drums.Engines;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.UnitTests.Replays;
using static YARG.Core.Chart.EliteDrumNote;

namespace YARG.Core.UnitTests.Engine;

public sealed class ElitePedalControlledHiHatTests
{
    private const EliteDrumsAction Hat = EliteDrumsAction.EliteHiHat;
    private const EliteDrumsAction PedalState = EliteDrumsAction.EliteHiHatPedalState;

    private static EliteDrumsEngine Create(EliteDrumNote[] notes, bool closure = false, bool lenient = false)
    {
        for (int i = 0; i < notes.Length; i++)
        {
            notes[i].PreviousNote = i > 0 ? notes[i - 1] : null;
            notes[i].NextNote = i + 1 < notes.Length ? notes[i + 1] : null;
        }
        var sync = new SyncTrack(480);
        sync.Tempos.Add(new TempoChange(120, 0, 0));
        var window = new HitWindowSettings(.2, .2, 1, false, 0, 1, 1, .1, .1);
        float[] thresholds = { 1, 2, 3, 4, 5, 6 };
        var parameters = new DrumsEngineParameters(window, 4, thresholds, thresholds,
            DrumsEngineParameters.DrumMode.Elite, false, true, hiHatClosureSuppression: closure,
            eliteHiHatSustains: 1, lenientHiHatArticulation: lenient);
        return new EliteDrumsEngine(new(Instrument.EliteDrums, Difficulty.Expert, notes.ToList(), new(), new()),
            sync, parameters, false, true);
    }

    private static void Queue(EliteDrumsEngine engine, GameInput input) => engine.QueueInput(ref input);
    private static GameInput Strike(double time, float velocity = .8f) => GameInput.Create(time, Hat, velocity);
    private static GameInput State(double time, bool closed) => GameInput.Create(time, PedalState, closed);

    [TestCase(false, EliteDrumsHatState.Open)]
    [TestCase(true, EliteDrumsHatState.Closed)]
    public void GenericStrikeUsesHeldPedalState(bool held, EliteDrumsHatState expected)
    {
        var note = EliteHiHatSustainTests.Note(1, state: expected);
        var engine = Create(new[] { note });
        if (held) Queue(engine, State(.8, true));
        Queue(engine, Strike(1));
        engine.Update(1);
        Assert.That(note.WasHit, Is.True);
        Assert.That(engine.EngineStats.TotalScore, Is.EqualTo(50));
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ReleaseBeforeStrikeUsesOpenEvenWhenAllInputsArriveInOneFrame(bool splitFrames)
    {
        var notes = new[] { EliteHiHatSustainTests.Note(1, state: EliteDrumsHatState.Closed),
            EliteHiHatSustainTests.Note(2, state: EliteDrumsHatState.Open) };
        var engine = Create(notes);
        foreach (var input in new[] { State(.8, true), Strike(1), State(1.8, false), Strike(2) })
        {
            Queue(engine, input);
            if (splitFrames) engine.Update(input.Time);
        }
        engine.Update(2);
        Assert.That(notes.All(note => note.WasHit), Is.True);
        Assert.That(engine.EngineStats.NotesHit, Is.EqualTo(2));
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [TestCase(false, EliteDrumsHatState.Open)]
    [TestCase(true, EliteDrumsHatState.Closed)]
    public void SameTimestampStateAndStrikeRespectInputOrder(bool pedalFirst, EliteDrumsHatState expected)
    {
        var note = EliteHiHatSustainTests.Note(1, state: expected);
        var engine = Create(new[] { note });
        Queue(engine, pedalFirst ? State(1, true) : Strike(1));
        Queue(engine, pedalFirst ? Strike(1) : State(1, true));
        engine.Update(1);
        Assert.That(note.WasHit, Is.True);
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PedalStateNeverScoresWildcardOrPedalNotes(bool closure)
    {
        foreach (var pad in new[] { EliteDrumPad.Wildcard, EliteDrumPad.HatPedal })
        {
            var note = EliteHiHatSustainTests.Note(1, pad: pad);
            var engine = Create(new[] { note }, closure);
            int feedback = 0;
            engine.OnPadHit += (_, _, _, _, _, _) => feedback++;
            Queue(engine, State(1, true));
            Queue(engine, State(1.01, false));
            engine.Update(1.1);
            Assert.That(note.WasHit, Is.False, pad.ToString());
            Assert.That(engine.EngineStats.NotesHit, Is.Zero);
            Assert.That(engine.EngineStats.Overhits, Is.Zero);
            Assert.That(feedback, Is.Zero);
        }
    }

    [TestCase(EliteDrumsAction.EliteOpenHiHat, EliteDrumsHatState.Open)]
    [TestCase(EliteDrumsAction.EliteClosedHiHat, EliteDrumsHatState.Closed)]
    [TestCase(EliteDrumsAction.EliteSizzleHiHat, EliteDrumsHatState.Open)]
    public void ExplicitArticulationIgnoresPedalState(EliteDrumsAction action, EliteDrumsHatState expected)
    {
        var note = EliteHiHatSustainTests.Note(1, state: expected);
        var engine = Create(new[] { note });
        Queue(engine, State(.8, expected != EliteDrumsHatState.Closed));
        Queue(engine, GameInput.Create(1, action, .8f));
        engine.Update(1);
        Assert.That(note.WasHit, Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ResetStartsWithOpenPedal(bool keepCurrentButtons)
    {
        var note = EliteHiHatSustainTests.Note(1);
        var engine = Create(new[] { note });
        Queue(engine, State(.5, true));
        engine.Update(.5);
        engine.Reset(keepCurrentButtons);
        Queue(engine, Strike(1));
        engine.Update(1);
        Assert.That(note.WasHit, Is.True);
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [Test]
    public void GenericHatPreservesVelocityAndOpensSustain()
    {
        var note = EliteHiHatSustainTests.Note(1, 1920);
        var engine = Create(new[] { note });
        var feedback = new List<(EliteDrumsAction Action, float Velocity)>();
        engine.OnPadHit += (action, hit, _, _, _, velocity) => { if (hit) feedback.Add((action, velocity)); };
        Queue(engine, Strike(1, .37f));
        engine.Update(1);
        Assert.That(feedback, Is.EqualTo(new[] { (EliteDrumsAction.EliteOpenHiHat, .37f) }));
        Assert.That(engine.ActiveHiHatSustain, Is.Not.Null);
        Queue(engine, State(1.1, true));
        engine.Update(1.1);
        Assert.That(engine.EngineStats.Overhits, Is.Zero, "State is independent of scored pedal strikes.");
    }

    [Test]
    public void WrongPedalStateUsesExistingLenientArticulationCredit()
    {
        var note = EliteHiHatSustainTests.Note(1, state: EliteDrumsHatState.Closed);
        var engine = Create(new[] { note }, lenient: true);
        Queue(engine, Strike(1));
        engine.Update(1);
        Assert.That(note.WasHit, Is.True);
        Assert.That(engine.EngineStats.TotalScore, Is.EqualTo(12));
        Assert.That(engine.EngineStats.MisarticulatedHiHats, Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ExplicitStompPairsWithGenericClosedHatInEitherOrder(bool pedalFirst)
    {
        var note = EliteHiHatSustainTests.Note(1, state: EliteDrumsHatState.Closed);
        var engine = Create(new[] { note }, closure: true);
        int pairs = 0;
        engine.OnHiHatClosurePair += _ => pairs++;
        Queue(engine, State(.8, true));
        var stomp = GameInput.Create(pedalFirst ? 1 : 1.01, EliteDrumsAction.EliteStomp, true);
        Queue(engine, pedalFirst ? stomp : Strike(1));
        Queue(engine, pedalFirst ? Strike(1.01) : stomp);
        engine.Update(1.1);
        Assert.That(note.WasHit, Is.True);
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
        Assert.That(pairs, Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ClosureLookaheadUsesStateAtFutureHatInsteadOfCurrentState(bool futureClosed)
    {
        var note = EliteHiHatSustainTests.Note(1.02, state: futureClosed ? EliteDrumsHatState.Closed : EliteDrumsHatState.Open);
        var engine = Create(new[] { note }, closure: true);
        int pairs = 0;
        engine.OnHiHatClosurePair += _ => pairs++;
        Queue(engine, State(.8, !futureClosed));
        Queue(engine, GameInput.Create(1, EliteDrumsAction.EliteStomp, true));
        Queue(engine, State(1.01, futureClosed));
        Queue(engine, Strike(1.02));
        engine.Update(1.1);
        Assert.That(note.WasHit, Is.True);
        Assert.That(pairs, Is.EqualTo(futureClosed ? 1 : 0));
    }

    [Test]
    public void ReplayRoundTripRetainsStateEdgesAndReconstructsArticulation()
    {
        var chart = NativeEliteReplayFixture.Chart();
        var notes = new[] { EliteHiHatSustainTests.Note(1, state: EliteDrumsHatState.Closed),
            EliteHiHatSustainTests.Note(2) };
        var source = new InstrumentDifficulty<EliteDrumNote>(Instrument.EliteDrums, Difficulty.Expert,
            notes.ToList(), new(), new());
        chart.EliteDrums.AddDifficulty(Difficulty.Expert, source);
        var parameters = NativeEliteReplayFixture.Parameters();
        var engine = new EliteDrumsEngine(source.Clone(), chart.SyncTrack, parameters, false, true);
        var inputs = new[] { State(.8, true), Strike(1), State(1.8, false), Strike(2) };
        var live = NativeEliteReplayFixture.PlayLive(engine, inputs);
        Assert.That(live.NotesHit, Is.EqualTo(2));
        var data = NativeEliteReplayFixture.RoundTrip(NativeEliteReplayFixture.Data(
            NativeEliteReplayFixture.Profile(Instrument.EliteDrums), parameters, live, inputs));
        Assert.That(data.Frames[0].Inputs.Select(input => (input.Action, input.Integer)),
            Is.EqualTo(inputs.Select(input => (input.Action, input.Integer))));
        NativeEliteReplayFixture.AssertLiveMatchesReplay(live, NativeEliteReplayFixture.Analyze(chart, data));
    }
}
