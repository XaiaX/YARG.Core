using System.IO;
using System.Linq;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Drums.Engines;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.IO;
using YARG.Core.Replays;
using YARG.Core.UnitTests.Replays;
using static YARG.Core.Chart.EliteDrumNote;

namespace YARG.Core.UnitTests.Engine;

public sealed class EliteHiHatPedalHitTests
{
    private const EliteDrumsAction PedalHit = EliteDrumsAction.EliteHiHatPedalHit;

    private static DrumsEngineParameters Parameters(bool closure = false, bool historical = false,
        byte sustainRules = 2)
    {
        var window = new HitWindowSettings(.2, .2, 1, false, 0, 1, 1, .1, .1);
        float[] thresholds = { 1, 2, 3, 4, 5, 6 };
        var parameters = new DrumsEngineParameters(window, 4, thresholds, thresholds,
            DrumsEngineParameters.DrumMode.Elite, false, true, hiHatClosureSuppression: closure,
            eliteHiHatSustains: sustainRules);
        return historical ? Read(parameters, 30) : parameters;
    }

    private static DrumsEngineParameters Read(DrumsEngineParameters parameters, int version)
    {
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory);
        parameters.Serialize(writer);
        if (version < ReplayIO.HAT_CLATTER_MIN) memory.SetLength(memory.Length - 2);
        if (version < ReplayIO.CORRECTED_DRUM_STEM_ROUTING_MIN) memory.SetLength(memory.Length - 1);
        if (version < 31 && ReplayIO.REPLAY_VERSIONS.CURRENT >= 31) memory.SetLength(memory.Length - 1);
        using var bytes = FixedArray<byte>.Alloc((int)memory.Length);
        memory.ToArray().CopyTo(bytes.Span);
        var stream = new FixedArrayStream(bytes);
        return new DrumsEngineParameters(ref stream, version);
    }

    private static EliteDrumNote Note(EliteDrumsHatPedalType pedal, double time = 1) =>
        EliteHiHatSustainTests.Note(time, pad: EliteDrumPad.HatPedal, pedal: pedal);

    private static EliteDrumsEngine Create(EliteDrumNote[] targets, DrumsEngineParameters parameters)
    {
        var notes = new[] { EliteHiHatSustainTests.Note(.5, pad: EliteDrumPad.Snare) }
            .Concat(targets).Append(EliteHiHatSustainTests.Note(3, pad: EliteDrumPad.Ride)).ToList();
        for (int i = 0; i < notes.Count; i++)
        {
            notes[i].PreviousNote = i > 0 ? notes[i - 1] : null;
            notes[i].NextNote = i + 1 < notes.Count ? notes[i + 1] : null;
        }
        var sync = new SyncTrack(480);
        sync.Tempos.Add(new TempoChange(120, 0, 0));
        var engine = new EliteDrumsEngine(new(Instrument.EliteDrums, Difficulty.Expert, notes, new(), new()),
            sync, parameters, false, true);
        Queue(engine, GameInput.Create(.5, EliteDrumsAction.EliteSnare, .8f));
        engine.Update(.6);
        return engine;
    }

    private static void Queue(EliteDrumsEngine engine, GameInput input) => engine.QueueInput(ref input);

    [TestCase(EliteDrumsHatPedalType.Stomp, false)]
    [TestCase(EliteDrumsHatPedalType.Splash, false)]
    [TestCase(EliteDrumsHatPedalType.Stomp, true)]
    [TestCase(EliteDrumsHatPedalType.Splash, true)]
    public void GenuinePedalClosureHitsEitherPedalGemOnce(EliteDrumsHatPedalType pedal, bool closure)
    {
        var note = Note(pedal);
        var engine = Create(new[] { note }, Parameters(closure));
        Queue(engine, GameInput.Create(.8, EliteDrumsAction.EliteHiHatPedalState, true));
        Queue(engine, GameInput.Create(1, PedalHit, true));
        Queue(engine, GameInput.Create(1.02, EliteDrumsAction.EliteHiHatPedalState, true));
        Queue(engine, GameInput.Create(1.03, EliteDrumsAction.EliteHiHatPedalState, false));
        engine.Update(1.1);
        Assert.That(note.WasHit, Is.True);
        Assert.That(engine.EngineStats.NotesHit, Is.EqualTo(2));
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [Test]
    public void GenuineClosureAlsoSetsStateForFollowingGenericHat()
    {
        var pedal = Note(EliteDrumsHatPedalType.Stomp);
        var hat = EliteHiHatSustainTests.Note(1.1, state: EliteDrumsHatState.Closed);
        var engine = Create(new[] { pedal, hat }, Parameters());
        Queue(engine, GameInput.Create(1, PedalHit, true));
        Queue(engine, GameInput.Create(1.1, EliteDrumsAction.EliteHiHat, .3f));
        engine.Update(1.1);
        Assert.That(pedal.WasHit && hat.WasHit, Is.True);
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [Test]
    public void PedalReleaseNeverHitsAGem()
    {
        var pedal = Note(EliteDrumsHatPedalType.Splash);
        var engine = Create(new[] { pedal }, Parameters());
        Queue(engine, GameInput.Create(1, PedalHit, false));
        Queue(engine, GameInput.Create(1.01, EliteDrumsAction.EliteHiHatPedalState, false));
        engine.Update(1.1);
        Assert.That(pedal.WasHit, Is.False);
        Assert.That(engine.EngineStats.NotesHit, Is.EqualTo(1));
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [TestCase(.8f)]
    [TestCase(1f)]
    [TestCase(float.NaN)]
    public void PedalHitRequiresABooleanPress(float malformed)
    {
        var pedal = Note(EliteDrumsHatPedalType.Stomp);
        var engine = Create(new[] { pedal }, Parameters());
        Queue(engine, GameInput.Create(1, PedalHit, malformed));
        engine.Update(1.1);
        Assert.That(pedal.WasHit, Is.False);
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [Test]
    public void ButtonPedalHitHasUnitVelocityAndCanonicalStompFeedback()
    {
        var engine = Create(new[] { Note(EliteDrumsHatPedalType.Splash) }, Parameters());
        EliteDrumsAction? feedbackAction = null;
        float feedbackVelocity = 0;
        engine.OnPadHit += (action, hit, _, _, _, velocity) =>
        {
            if (!hit) return;
            feedbackAction = action;
            feedbackVelocity = velocity;
        };
        Queue(engine, GameInput.Create(1, PedalHit, true));
        engine.Update(1.1);
        Assert.That(feedbackAction, Is.EqualTo(EliteDrumsAction.EliteStomp));
        Assert.That(feedbackVelocity, Is.EqualTo(1f));
    }

    [Test]
    public void RealClosureOpensAuthoredPedalCadenceButStateSnapshotsDoNot()
    {
        foreach (bool realClosure in new[] { false, true })
        {
            var first = Note(EliteDrumsHatPedalType.Splash);
            var next = Note(EliteDrumsHatPedalType.Splash, 1.04);
            first.NextNote = next;
            next.PreviousNote = first;
            var chart = new InstrumentDifficulty<EliteDrumNote>(Instrument.EliteDrums, Difficulty.Expert,
                new() { first, next }, new(), new());
            chart.SetEliteDrumNativeAuthoredLaneRecords(new[] { new EliteDrumNativeAuthoredLaneRecord(0,
                PhraseType.EliteDrums_HatPedalLane, 960, 2000,
                new[] { first.SourceDefinition!, next.SourceDefinition! }) });
            var sync = new SyncTrack(480);
            sync.Tempos.Add(new TempoChange(120, 0, 0));
            var engine = new EliteDrumsEngine(chart, sync, Parameters(), false, true);
            Queue(engine, GameInput.Create(1, realClosure ? PedalHit : EliteDrumsAction.EliteHiHatPedalState, true));
            engine.Update(2);
            Assert.That(first.WasHit && next.WasHit, Is.EqualTo(realClosure));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ExplicitStompSatisfiesSplashOnlyUnderTheNewFrozenRule(bool historical)
    {
        var pedal = Note(EliteDrumsHatPedalType.Splash);
        var engine = Create(new[] { pedal }, Parameters(historical: historical));
        Queue(engine, GameInput.Create(1, EliteDrumsAction.EliteStomp, true));
        engine.Update(1.1);
        Assert.That(pedal.WasHit, Is.EqualTo(!historical));
        Assert.That(engine.EngineStats.Overhits, Is.Zero, "Unmatched pedal motion remains free.");
    }

    [Test]
    public void DedicatedSplashRemainsSplashOnly()
    {
        var pedal = Note(EliteDrumsHatPedalType.Stomp);
        var engine = Create(new[] { pedal }, Parameters());
        Queue(engine, GameInput.Create(1, EliteDrumsAction.EliteSplash, true));
        engine.Update(1.1);
        Assert.That(pedal.WasHit, Is.False);
        Assert.That(engine.EngineStats.Overhits, Is.Zero, "Unmatched pedal motion remains free.");
    }

    [TestCase(EliteDrumsHatPedalType.Stomp, false)]
    [TestCase(EliteDrumsHatPedalType.Splash, false)]
    [TestCase(EliteDrumsHatPedalType.Stomp, true)]
    [TestCase(EliteDrumsHatPedalType.Splash, true)]
    public void LegacyCcClosureCanScoreWithForgivenessDisabledUnderNewRule(EliteDrumsHatPedalType target, bool historical)
    {
        var pedal = Note(target);
        var engine = Create(new[] { pedal }, Parameters(historical: historical));
        Queue(engine, GameInput.Create(1, EliteDrumsAction.EliteHiHatPosition, true));
        engine.Update(1.1);
        Assert.That(pedal.WasHit, Is.EqualTo(!historical));
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [Test]
    public void OneClosureDoesNotHitTwoSimultaneousPedalGems()
    {
        var stomp = Note(EliteDrumsHatPedalType.Stomp);
        var splash = Note(EliteDrumsHatPedalType.Splash);
        stomp.AddChildNote(splash);
        var engine = Create(new[] { stomp }, Parameters());
        Queue(engine, GameInput.Create(1, PedalHit, true));
        engine.Update(1.1);
        Assert.That(stomp.WasHit, Is.True);
        Assert.That(splash.WasHit, Is.False);
        Assert.That(engine.EngineStats.NotesHit, Is.EqualTo(2));
    }

    [TestCase(EliteDrumsHatPedalType.Stomp, false)]
    [TestCase(EliteDrumsHatPedalType.Splash, false)]
    [TestCase(EliteDrumsHatPedalType.Stomp, true)]
    [TestCase(EliteDrumsHatPedalType.Splash, true)]
    public void ClosureForgivenessScoresPedalAndHatChordInEitherInputOrder(EliteDrumsHatPedalType type, bool pedalFirst)
    {
        var hat = EliteHiHatSustainTests.Note(1, state: EliteDrumsHatState.Closed);
        var pedal = Note(type);
        hat.AddChildNote(pedal);
        var engine = Create(new[] { hat }, Parameters(closure: true));
        Queue(engine, GameInput.Create(.8, EliteDrumsAction.EliteHiHatPedalState, true));
        var pedalInput = GameInput.Create(pedalFirst ? 1 : 1.01, PedalHit, true);
        var hatInput = GameInput.Create(pedalFirst ? 1.01 : 1, EliteDrumsAction.EliteHiHat, .8f);
        Queue(engine, pedalFirst ? pedalInput : hatInput);
        Queue(engine, pedalFirst ? hatInput : pedalInput);
        engine.Update(1.1);
        Assert.That(hat.WasHit && pedal.WasHit, Is.True);
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [TestCase("NCP")]
    [TestCase("NPC")]
    [TestCase("CNP")]
    [TestCase("CPN")]
    [TestCase("PNC")]
    [TestCase("PCN")]
    public void ClosureForgivenessDeduplicatesAllThreePedalSources(string order)
    {
        foreach (var type in new[] { EliteDrumsHatPedalType.Stomp, EliteDrumsHatPedalType.Splash })
        {
            var pedal = Note(type);
            var engine = Create(new[] { pedal }, Parameters(closure: true));
            for (int i = 0; i < order.Length; i++)
            {
                var action = order[i] switch
                {
                    'N' => EliteDrumsAction.EliteStomp,
                    'C' => EliteDrumsAction.EliteHiHatPosition,
                    _ => PedalHit
                };
                Queue(engine, GameInput.Create(1 + i * .008, action, true));
            }
            engine.Update(1.1);
            Assert.That(pedal.WasHit, Is.True, type.ToString());
            Assert.That(engine.EngineStats.NotesHit, Is.EqualTo(2));
            Assert.That(engine.EngineStats.Overhits, Is.Zero, type.ToString());
        }
    }

    [Test]
    public void NewPedalHitTerminatesAnOpenHatSustainLikeAStomp()
    {
        var hat = EliteHiHatSustainTests.Note(1, 1920);
        var engine = Create(new[] { hat }, Parameters());
        Queue(engine, GameInput.Create(1, EliteDrumsAction.EliteOpenHiHat, .8f));
        engine.Update(1);
        Assert.That(engine.ActiveHiHatSustain, Is.Not.Null);
        Queue(engine, GameInput.Create(2, PedalHit, true));
        engine.Update(2);
        Assert.That(engine.ActiveHiHatSustain, Is.Null);
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [Test]
    public void DuplicatePedalHitStillClosesStateForTheFollowingHat()
    {
        var pedal = Note(EliteDrumsHatPedalType.Stomp);
        var hat = EliteHiHatSustainTests.Note(1.02, state: EliteDrumsHatState.Closed);
        var engine = Create(new[] { pedal, hat }, Parameters(closure: true));
        Queue(engine, GameInput.Create(1, EliteDrumsAction.EliteStomp, true));
        Queue(engine, GameInput.Create(1.01, PedalHit, true));
        Queue(engine, GameInput.Create(1.02, EliteDrumsAction.EliteHiHat, .8f));
        engine.Update(1.1);
        Assert.That(pedal.WasHit && hat.WasHit, Is.True);
        Assert.That(engine.EngineStats.Overhits, Is.Zero);
    }

    [TestCase(EliteDrumsAction.EliteHiHat, EliteDrumsColorRole.HatIndifferent)]
    [TestCase(EliteDrumsAction.EliteHiHatPedalHit, EliteDrumsColorRole.Stomp)]
    public void NewStrikeActionsHaveInputFeedbackColorRoles(EliteDrumsAction action, EliteDrumsColorRole expected)
    {
        Assert.That(EliteDrumsColorRoles.GetInputRole(action), Is.EqualTo(expected));
    }

    [TestCase(false, EliteDrumsAction.EliteStomp)]
    [TestCase(false, EliteDrumsAction.EliteHiHatPedalHit)]
    [TestCase(true, EliteDrumsAction.EliteStomp)]
    public void FrozenPedalRuleSurvivesReplayRoundTripAndAnalysis(bool historical, EliteDrumsAction inputAction)
    {
        var chart = NativeEliteReplayFixture.Chart();
        var track = new InstrumentDifficulty<EliteDrumNote>(Instrument.EliteDrums, Difficulty.Expert,
            new() { Note(EliteDrumsHatPedalType.Splash) }, new(), new());
        chart.EliteDrums.AddDifficulty(Difficulty.Expert, track);
        var parameters = Parameters(historical: historical);
        var engine = new EliteDrumsEngine(track.Clone(), chart.SyncTrack, parameters, false, true);
        var inputs = new[] { GameInput.Create(1, inputAction, true) };
        var live = NativeEliteReplayFixture.PlayLive(engine, inputs);
        Assert.That(live.NotesHit, Is.EqualTo(historical ? 0 : 1));
        var data = NativeEliteReplayFixture.RoundTrip(NativeEliteReplayFixture.Data(
            NativeEliteReplayFixture.Profile(Instrument.EliteDrums), parameters, live, inputs));
        var restored = (DrumsEngineParameters)data.Frames[0].EngineParameters;
        Assert.That(data.Frames[0].Inputs[0].Action, Is.EqualTo(inputs[0].Action));
        Assert.That(data.Frames[0].Inputs[0].Integer, Is.EqualTo(inputs[0].Integer));
        Assert.That(restored.StompSatisfiesSplash, Is.EqualTo(!historical));
        NativeEliteReplayFixture.AssertLiveMatchesReplay(live, NativeEliteReplayFixture.Analyze(chart, data));
    }

    [TestCase(30)]
    [TestCase(31)]
    [TestCase(32)]
    [TestCase(33)]
    public void PedalRuleParameterDoesNotConsumeFollowingPayload(int version)
    {
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory);
        Parameters().Serialize(writer);
        if (version < ReplayIO.HAT_CLATTER_MIN) memory.SetLength(memory.Length - 2);
        if (version < ReplayIO.CORRECTED_DRUM_STEM_ROUTING_MIN) memory.SetLength(memory.Length - sizeof(bool));
        if (version < 31 && ReplayIO.REPLAY_VERSIONS.CURRENT >= 31) memory.SetLength(memory.Length - 1);
        memory.Position = memory.Length;
        writer.Write(0x12345678);
        using var bytes = FixedArray<byte>.Alloc((int)memory.Length);
        memory.ToArray().CopyTo(bytes.Span);
        var stream = new FixedArrayStream(bytes);
        var restored = new DrumsEngineParameters(ref stream, version);
        Assert.That(restored.StompSatisfiesSplash, Is.EqualTo(version >= 31));
        Assert.That(restored.CorrectedDrumStemRouting, Is.EqualTo(version >= ReplayIO.CORRECTED_DRUM_STEM_ROUTING_MIN));
        Assert.That(stream.Read<int>(Endianness.Little), Is.EqualTo(0x12345678));
    }
}
