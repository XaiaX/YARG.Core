using System.Globalization;
using Melanchall.DryWetMidi.Core;
using Microsoft.VisualBasic.FileIO;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Drums.Engines;
using YARG.Core.Game;
using YARG.Core.Input;
using static YARG.Core.Chart.EliteDrumNote;

namespace YARG.Core.UnitTests.Integration;

public sealed class TriggerIoPedalReplayTests
{
    private readonly record struct Message(double Time, int Kind, int Number, int Value);
    private static readonly Dictionary<int, EliteDrumsAction> Kit = new()
    {
        [35] = EliteDrumsAction.Kick, [38] = EliteDrumsAction.EliteSnare,
        [42] = EliteDrumsAction.EliteClosedHiHat, [46] = EliteDrumsAction.EliteOpenHiHat,
        [48] = EliteDrumsAction.EliteTom1, [47] = EliteDrumsAction.EliteTom2,
        [41] = EliteDrumsAction.EliteTom3, [50] = EliteDrumsAction.EliteLeftCrash,
        [51] = EliteDrumsAction.EliteRide, [49] = EliteDrumsAction.EliteRightCrash
    };

    private static List<Message> ReadCapture(string path)
    {
        using var csv = new TextFieldParser(path);
        csv.SetDelimiters(",");
        var columns = csv.ReadFields()!;
        int Column(string name) => Array.IndexOf(columns, name);
        var result = new List<Message>();
        double time = 0;
        int sessions = 0;
        while (!csv.EndOfData)
        {
            var row = csv.ReadFields()!;
            if (row[Column("record_type")] == "SESSION_START") sessions++;
            if (row[Column("record_type")] != "EVENT") continue;
            Assert.That(row[Column("port")], Is.EqualTo("TriggerIO 0"));
            time += double.Parse(row[Column("rtmidi_timestamp_delta_seconds")], CultureInfo.InvariantCulture);
            int Hex(string name) => Convert.ToInt32(row[Column(name)], 16);
            if ((Hex("status") & 15) == 9)
                result.Add(new(time, Hex("status") >> 4, Hex("data1"), Hex("data2")));
        }
        Assert.That(sessions, Is.EqualTo(1));
        return result;
    }

    [Test]
    public void ReplayIWannaBeYourMan()
    {
        var midi = Environment.GetEnvironmentVariable("YARG_TRIGGER_IO_CHART");
        var csv = Environment.GetEnvironmentVariable("YARG_TRIGGER_IO_CAPTURE");
        if (string.IsNullOrEmpty(midi) || string.IsNullOrEmpty(csv)) Assert.Ignore("Supply the Endeverafter Elite chart and Trigger IO raw-midi.csv.");
        var messages = ReadCapture(csv!);
        var settings = ParseSettings.Default_Midi;
        settings.DrumsType = DrumsType.FourLane; // The standalone upgrade omits the classic drum track.
        var chart = SongChart.FromMidi(settings, MidiFile.Read(midi!));
        var resolved = DrumOutputResolver.Resolve(chart.AuthoredDrumSources.Tiers.Values.Select(t => t.Facts).ToArray(),
            Instrument.EliteDrums, Difficulty.Expert, false, true, false)!;
        var track = DrumPlaybackPreparer.Prepare(chart, resolved).Elite!;
        var notes = track.Notes.SelectMany(n => n.ChildNotes.Prepend(n)).Where(n => !n.IsInvisibleTerminator).ToArray();
        double[] Times(EliteDrumPad pad) => notes.Where(n => n.Pad == (int)pad).Select(n => n.Time).ToArray();
        var snares = Times(EliteDrumPad.Snare);
        var sticks = messages.Where(m => m.Kind == 9 && m.Number == 38 && m.Value > 0).ToArray();
        // The CSV has no song clock. Estimate one constant offset from the independent snare lane.
        double seed = snares[0] - sticks[0].Time;
        var offsets = sticks.Select(m => snares.MinBy(t => Math.Abs(t - (m.Time + seed))) - m.Time).Order().ToArray();
        double offset = offsets[offsets.Length / 2];
        var pedals = Times(EliteDrumPad.HatPedal);
        var hats = Times(EliteDrumPad.HiHat);
        var feet = messages.Where(m => m.Kind == 9 && m.Number == 44 && m.Value > 0).ToArray();
        Assert.That(feet.Length, Is.EqualTo(38));
        Assert.That(pedals.Length, Is.EqualTo(38));
        var errors = feet.Zip(pedals, (m, t) => Math.Abs(m.Time + offset - t)).Order().ToArray();
        TestContext.Progress.WriteLine($"Clock offset {offset:F4}s; pedal timing errors median {errors[19]:F4}s, max {errors[^1]:F4}s");

        var controls = new Dictionary<string, (int Pedals, int Hats, int Overhits)>();
        foreach (var mode in new[] { "cc", "cc-forgiveness", "44-forgiveness", "44-live", "cc-live", "both-live" })
        {
            var copy = track.Clone();
            var parameters = EnginePreset.Default.Drums.Create([1,2,3,4,5,6], [1,2,3,4,5,6],
                DrumsEngineParameters.DrumMode.ProFourLane, hiHatClosureSuppression: mode != "cc",
                clatterEarlyMs: mode.EndsWith("-live") ? (byte)50 : (byte)0,
                clatterLateMs: mode.EndsWith("-live") ? (byte)15 : (byte)0);
            var engine = new EliteDrumsEngine(copy, chart.SyncTrack, parameters, false, true);
            engine.Update(Math.Min(-1, messages[0].Time + offset - 1));
            bool closed = false;
            foreach (var m in messages)
            {
                double t = m.Time + offset;
                GameInput? input = null;
                if (!mode.StartsWith("44") && m.Kind == 11 && m.Number == 4)
                {
                    bool next = m.Value / 127f >= .01f;
                    if (next != closed) input = GameInput.Create(t, EliteDrumsAction.EliteHiHatPosition, next);
                    closed = next;
                }
                if (m.Kind == 9 && m.Value > 0)
                {
                    if (m.Number == 44 && !mode.StartsWith("cc"))
                        input = GameInput.Create(t, EliteDrumsAction.EliteStomp, true);
                    else if (Kit.TryGetValue(m.Number, out var action))
                        input = GameInput.Create(t, action, m.Value / 127f);
                }
                if (input is { } value) engine.QueueInput(ref value);
                engine.Update(t);
            }
            engine.Update(Math.Max(messages[^1].Time + offset, notes[^1].Time) + 2);
            var played = copy.Notes.SelectMany(n => n.ChildNotes.Prepend(n)).Where(n => !n.IsInvisibleTerminator).ToArray();
            int hit(EliteDrumPad pad) => played.Count(n => n.Pad == (int)pad && n.WasHit);
            int over(EliteDrumsAction action) => engine.EngineStats.OverhitsByAction.GetValueOrDefault((int)action);
            TestContext.Progress.WriteLine($"{mode}: pedal {hit(EliteDrumPad.HatPedal)}/{pedals.Length}, hand hats {hit(EliteDrumPad.HiHat)}/{hats.Length}, " +
                $"open/closed/pedal overhits {over(EliteDrumsAction.EliteOpenHiHat)}/{over(EliteDrumsAction.EliteClosedHiHat)}/{over(EliteDrumsAction.EliteStomp)}, " +
                $"total hits {engine.EngineStats.NotesHit}, overhits {engine.EngineStats.Overhits}");
            if (mode.EndsWith("-forgiveness"))
                controls[mode.Split('-')[0]] = (hit(EliteDrumPad.HatPedal), hit(EliteDrumPad.HiHat), engine.EngineStats.Overhits);
            if (mode.EndsWith("-live"))
            {
                var baseline = controls[mode.StartsWith("44") ? "44" : "cc"];
                Assert.That(hit(EliteDrumPad.HatPedal), Is.EqualTo(baseline.Pedals));
                Assert.That(hit(EliteDrumPad.HiHat), Is.EqualTo(baseline.Hats));
                Assert.That(engine.EngineStats.Overhits, Is.LessThan(baseline.Overhits));
            }
        }
    }
}
