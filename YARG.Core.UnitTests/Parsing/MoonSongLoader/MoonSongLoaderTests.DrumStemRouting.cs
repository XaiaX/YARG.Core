using System;
using System.Linq;
using MoonscraperChartEditor.Song;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Parsing;
using static MoonscraperChartEditor.Song.MoonNote;
using ElitePad = YARG.Core.Chart.EliteDrumNote.EliteDrumPad;

namespace YARG.Core.UnitTests.Parsing
{
    public class MoonSongLoaderTests_DrumStemRouting
    {
        [TestCase("snare_stem 1", EliteDrumsSnareStemSetting.Yellow, Difficulty.Expert)]
        [TestCase("snare_stem 0 0", EliteDrumsSnareStemSetting.Red, Difficulty.Easy)]
        [TestCase("snare_stem 2 1", EliteDrumsSnareStemSetting.Blue, Difficulty.Medium)]
        [TestCase("snare_stem 3 2", EliteDrumsSnareStemSetting.Green, Difficulty.Hard)]
        [TestCase("snare_stem 1 3", EliteDrumsSnareStemSetting.Yellow, Difficulty.Expert)]
        public void SnareStemEventParsesOptionalDifficulty(string text,
            EliteDrumsSnareStemSetting setting, Difficulty difficulty)
        {
            Assert.That(TextEvents.TryParseEliteDrumsSnareStemEvent(text, out var actual, out var tier), Is.True);
            Assert.That(actual, Is.EqualTo(setting));
            Assert.That(tier, Is.EqualTo(difficulty));
        }

        [TestCase("snare_stem")]
        [TestCase("snare_stem 4")]
        [TestCase("snare_stem 1 4")]
        [TestCase("snare_stem 1 x")]
        [TestCase("snare_stem 10")]
        [TestCase("snare_stem 1 30")]
        [TestCase("snare_stem 1 3 extra")]
        public void SnareStemEventRejectsMalformedArguments(string text)
        {
            Assert.That(TextEvents.TryParseEliteDrumsSnareStemEvent(text, out _, out _), Is.False);
        }

        [TestCase(Instrument.ProDrums)]
        [TestCase(Instrument.FourLaneDrums)]
        [TestCase(Instrument.FiveLaneDrums)]
        public void ForcedSnareAssignmentPersistsUntilUnforcedSnare(Instrument target)
        {
            var song = new MoonSong(192);
            var chart = Elite(song);
            chart.Add(Note(0, ElitePad.Snare, Flags.EliteDrums_ChannelFlagYellow));
            chart.Add(Note(192, ElitePad.Tom1));
            chart.Add(Note(384, ElitePad.Tom1, Flags.EliteDrums_ChannelFlagRed));
            chart.Add(Note(576, ElitePad.Snare));
            chart.Add(Note(768, ElitePad.Tom1));
            var output = Load(song, target);
            Assert.That(output.Notes.Select(n => n.Stem), Is.EqualTo(new[]
            {
                DrumStem.Snare, DrumStem.Snare, DrumStem.Toms, DrumStem.Snare, DrumStem.Toms
            }));
        }

        [TestCase(Instrument.ProDrums)]
        [TestCase(Instrument.FourLaneDrums)]
        [TestCase(Instrument.FiveLaneDrums)]
        public void ExplicitSnareEventsMoveAssignmentBeforeTheNextSnare(Instrument target)
        {
            var song = new MoonSong(192);
            var chart = Elite(song);
            chart.Add(new MoonText("snare_stem 1", 0));
            chart.Add(new MoonText("snare_stem 0", 768));
            chart.Add(Note(0, ElitePad.Tom1, Flags.EliteDrums_ChannelFlagRed));
            chart.Add(Note(192, ElitePad.Snare, Flags.EliteDrums_ChannelFlagYellow));
            chart.Add(Note(384, ElitePad.Tom1, Flags.EliteDrums_ChannelFlagRed));
            chart.Add(Note(576, ElitePad.Tom1));
            chart.Add(Note(768, ElitePad.Tom1));
            var output = Load(song, target);
            Assert.That(output.Notes.Select(n => n.Stem), Is.EqualTo(new[]
            {
                DrumStem.Toms, DrumStem.Snare, DrumStem.Toms, DrumStem.Snare, DrumStem.Toms
            }));
            Assert.That(output.TextEvents.Where(e => e.Text.StartsWith("snare_stem")).Select(e => e.Tick),
                Is.EqualTo(new uint[] { 0, 768 }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SameTickSnareChannelFlagOverridesTextEvent(bool addTextLast)
        {
            var song = new MoonSong(192);
            var chart = Elite(song);
            if (!addTextLast) chart.Add(new MoonText("snare_stem 1", 0));
            chart.Add(Note(0, ElitePad.Snare, Flags.EliteDrums_ChannelFlagGreen));
            chart.Add(Note(192, ElitePad.Tom3));
            chart.Add(Note(384, ElitePad.Tom1));
            if (addTextLast) chart.Add(new MoonText("snare_stem 1", 0));
            var output = Load(song, Instrument.ProDrums);
            Assert.That(output.Notes.Select(n => n.Stem), Is.EqualTo(new[]
            {
                DrumStem.Snare, DrumStem.Snare, DrumStem.Toms
            }));
        }

        [Test]
        public void UnforcedSnareOverridesSameTickTextEvent()
        {
            var song = new MoonSong(192);
            var chart = Elite(song);
            chart.Add(new MoonText("snare_stem 1", 0));
            chart.Add(Note(0, ElitePad.Snare));
            chart.Add(Note(192, ElitePad.Tom1));
            Assert.That(Load(song, Instrument.ProDrums).Notes.Select(n => n.Stem),
                Is.EqualTo(new[] { DrumStem.Snare, DrumStem.Toms }));
        }

        [TestCase(Difficulty.Hard, "snare_stem 1", DrumStem.Snare)]
        [TestCase(Difficulty.Hard, "snare_stem 1 2", DrumStem.Toms)]
        [TestCase(Difficulty.ExpertPlus, "snare_stem 1", DrumStem.Toms)]
        public void SnareEventsAreScopedToTheirDifficulty(Difficulty tier, string text, DrumStem expected)
        {
            var song = new MoonSong(192);
            var chart = Elite(song, tier == Difficulty.Hard ? MoonSong.Difficulty.Hard : MoonSong.Difficulty.Expert);
            chart.Add(new MoonText(text, 0));
            chart.Add(Note(0, ElitePad.Tom1, Flags.EliteDrums_ChannelFlagRed));
            Assert.That(Load(song, Instrument.ProDrums, tier).Notes[0].Stem, Is.EqualTo(expected));
        }

        [Test]
        public void SnareStemFollowsSurvivingCollisionDestination()
        {
            var song = new MoonSong(192);
            var chart = Elite(song);
            chart.Add(Note(0, ElitePad.Snare, Flags.EliteDrums_ChannelFlagYellow));
            chart.Add(Note(0, ElitePad.HiHat));
            var notes = Load(song, Instrument.ProDrums).Notes.SelectMany(n => n.ChildNotes.Prepend(n)).ToArray();
            Assert.That(notes.Single(n => n.ConversionOrigin!.Source.Pad == (int)ElitePad.Snare).Stem,
                Is.EqualTo(DrumStem.Snare));
            Assert.That(notes.Single(n => n.ConversionOrigin!.Source.Pad == (int)ElitePad.HiHat).Stem,
                Is.EqualTo(DrumStem.Else));
        }

        [TestCase(Instrument.ProDrums)]
        [TestCase(Instrument.FourLaneDrums)]
        [TestCase(Instrument.FiveLaneDrums)]
        public void ProductionClassicPreparationPreservesResolvedNoFlipStems(Instrument target)
        {
            var song = new MoonSong(192);
            var moon = song.GetChart(MoonSong.MoonInstrument.Drums, MoonSong.Difficulty.Expert);
            moon.Add(new MoonText("mix 3 drums0dnoflip", 0));
            moon.Add(new MoonNote(0, (int)DrumPad.Red));
            moon.Add(new MoonNote(192, (int)DrumPad.Yellow));
            var settings = ParseSettings.Default;
            settings.DrumsType = DrumsType.FourLane;
            var loader = new MoonSongLoader(song, settings);
            var chart = new SongChart(192)
            {
                AuthoredDrumSources = loader.LoadAuthoredDrumSources(),
                SyncTrack = loader.LoadSyncTrack()
            };
            var playback = new ResolvedDrumPlayback(target, DrumSourceFormat.FourLane, Difficulty.Expert,
                Difficulty.Expert, DrumExtraKickPolicy.Include, true,
                ResolvedDrumPlayback.CategoryFor(target, DrumSourceFormat.FourLane));
            var prepared = DrumPlaybackPreparer.Prepare(chart, playback).Classic!;
            Assert.That(prepared.Notes.Select(n => n.Stem), Is.EqualTo(new[] { DrumStem.Else, DrumStem.Snare }));
        }

        [Test]
        public void DiscoFlipShuntsThePreexistingBlueTomAfterInitialCollisionResolution()
        {
            var song = new MoonSong(192);
            var chart = Elite(song);
            chart.Add(new MoonPhrase(0, 192, MoonPhrase.Type.EliteDrums_DiscoFlip));
            chart.Add(Note(0, ElitePad.Tom3, Flags.EliteDrums_ChannelFlagYellow));
            chart.Add(Note(0, ElitePad.Tom1, Flags.EliteDrums_ChannelFlagBlue));
            var notes = Load(song, Instrument.FourLaneDrums).Notes.SelectMany(n => n.ChildNotes.Prepend(n)).ToArray();
            Assert.That(notes.Single(n => n.ConversionOrigin!.Source.Pad == (int)ElitePad.Tom3).Pad,
                Is.EqualTo((int)FourLaneDrumPad.BlueDrum));
            Assert.That(notes.Single(n => n.ConversionOrigin!.Source.Pad == (int)ElitePad.Tom1).Pad,
                Is.EqualTo((int)FourLaneDrumPad.GreenDrum));
        }

        [TestCase("snare_stem 0", ElitePad.HiHat, DrumStem.Snare)]
        [TestCase("snare_stem 1", ElitePad.Tom1, DrumStem.Toms)]
        [TestCase("snare_stem 2", ElitePad.Tom1, DrumStem.Snare)]
        public void ExplicitSnareDestinationIsAnAbsoluteOutputColumnDuringDisco(
            string text, ElitePad pad, DrumStem expected)
        {
            var song = new MoonSong(192);
            var chart = Elite(song);
            chart.Add(new MoonPhrase(0, 384, MoonPhrase.Type.EliteDrums_DiscoFlip));
            chart.Add(new MoonText(text, 0));
            chart.Add(Note(192, pad));
            Assert.That(Load(song, Instrument.FourLaneDrums).Notes[0].Stem, Is.EqualTo(expected));
        }

        [Test]
        public void ProductionClassicToElitePreparationKeepsResolvedAudioRolesThroughCloning()
        {
            var song = new MoonSong(192);
            var moon = song.GetChart(MoonSong.MoonInstrument.Drums, MoonSong.Difficulty.Expert);
            moon.Add(new MoonText("mix 3 drums0dnoflip", 0));
            moon.Add(new MoonNote(0, (int)DrumPad.Red));
            moon.Add(new MoonNote(192, (int)DrumPad.Yellow));
            var settings = ParseSettings.Default;
            settings.DrumsType = DrumsType.FourLane;
            var loader = new MoonSongLoader(song, settings);
            var chart = new SongChart(192)
            {
                AuthoredDrumSources = loader.LoadAuthoredDrumSources(),
                SyncTrack = loader.LoadSyncTrack()
            };
            var playback = new ResolvedDrumPlayback(Instrument.EliteDrums, DrumSourceFormat.FourLane,
                Difficulty.Expert, Difficulty.Expert, DrumExtraKickPolicy.Include, true,
                ResolvedDrumPlayback.CategoryFor(Instrument.EliteDrums, DrumSourceFormat.FourLane));
            var prepared = DrumPlaybackPreparer.Prepare(chart, playback).Elite!.Clone();
            Assert.That(prepared.Notes.Select(n => n.Stem),
                Is.EqualTo(new[] { DrumStem.Else, DrumStem.Snare }));
        }

        [Test]
        public void FiveLaneSnareAssignmentUsesOneFinalColumn()
        {
            var song = new MoonSong(192);
            var chart = Elite(song);
            chart.Add(Note(0, ElitePad.Snare, Flags.EliteDrums_ChannelFlagYellow));
            chart.Add(Note(192, ElitePad.HiHat));
            chart.Add(Note(384, ElitePad.Tom1));
            var output = Load(song, Instrument.FiveLaneDrums);
            Assert.That(output.Notes.Select(n => n.Pad), Is.EqualTo(new[] {
                (int)FiveLaneDrumPad.Blue, (int)FiveLaneDrumPad.Yellow, (int)FiveLaneDrumPad.Blue }));
            Assert.That(output.Notes.Select(n => n.Stem),
                Is.EqualTo(new[] { DrumStem.Snare, DrumStem.Else, DrumStem.Snare }));
        }

        [TestCase("snare_stem 1", ElitePad.HiHat, FiveLaneDrumPad.Yellow, DrumStem.Snare)]
        [TestCase("snare_stem 1", ElitePad.Tom1, FiveLaneDrumPad.Blue, DrumStem.Toms)]
        [TestCase("snare_stem 2", ElitePad.Tom1, FiveLaneDrumPad.Blue, DrumStem.Snare)]
        [TestCase("snare_stem 3", ElitePad.RightCrash, FiveLaneDrumPad.Orange, DrumStem.Else)]
        public void FiveLaneSnareStemTextUsesFinalOutputColumn(string text, ElitePad pad,
            FiveLaneDrumPad expectedPad, DrumStem expectedStem)
        {
            var song = new MoonSong(192);
            var chart = Elite(song);
            chart.Add(new MoonText(text, 0));
            chart.Add(Note(192, pad));
            var output = Load(song, Instrument.FiveLaneDrums);
            Assert.That(output.Notes[0].Pad, Is.EqualTo((int)expectedPad));
            Assert.That(output.Notes[0].Stem, Is.EqualTo(expectedStem));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FiveLaneSnareAssignmentFollowsFinalChordShunt(bool conflictingText)
        {
            var song = new MoonSong(192);
            var chart = Elite(song);
            if (conflictingText) chart.Add(new MoonText("snare_stem 2", 0));
            chart.Add(Note(0, ElitePad.Snare, Flags.EliteDrums_ChannelFlagYellow));
            chart.Add(Note(0, ElitePad.Tom2));
            chart.Add(Note(192, ElitePad.Tom1));
            chart.Add(Note(384, ElitePad.Tom1, Flags.EliteDrums_ChannelFlagRed));
            var output = Load(song, Instrument.FiveLaneDrums);
            var chord = output.Notes[0].ChildNotes.Prepend(output.Notes[0]).OrderBy(n => n.Pad).ToArray();
            Assert.That(chord.Select(n => n.Pad),
                Is.EqualTo(new[] { (int)FiveLaneDrumPad.Red, (int)FiveLaneDrumPad.Blue }));
            Assert.That(chord.Select(n => n.Stem), Is.EqualTo(new[] { DrumStem.Snare, DrumStem.Toms }));
            Assert.That(output.Notes.Skip(1).Select(n => n.Stem),
                Is.EqualTo(new[] { DrumStem.Toms, DrumStem.Snare }));
        }

        private static MoonChart Elite(MoonSong song, MoonSong.Difficulty tier = MoonSong.Difficulty.Expert) =>
            song.GetChart(MoonSong.MoonInstrument.EliteDrums, tier);

        private static MoonNote Note(uint tick, ElitePad pad, Flags flags = Flags.None) => new(tick, (int)pad, 0, flags);

        private static InstrumentDifficulty<DrumNote> Load(MoonSong song, Instrument target,
            Difficulty difficulty = Difficulty.Expert)
        {
            var settings = ParseSettings.Default;
            settings.DrumsType = DrumsType.FourLane;
            settings.EliteDrumsDownchartOutputs = new[] { target };
            var loader = new MoonSongLoader(song, settings);
            var elite = loader.LoadEliteDrumsTrack(Instrument.EliteDrums);
            return loader.LoadEliteDrumsDownchartTracks(elite)[target].GetDifficulty(difficulty);
        }
    }
}