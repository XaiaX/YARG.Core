using System.IO.Compression;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using YARG.Core.Song;
using YARG.Core.Song.Cache;
using YARG.Core.Song.Supplements;

namespace YARG.Core.UnitTests.Scanning;

[NonParallelizable]
public sealed class FolderEliteTests
{
    private const string TIMING = "f5e0da8d7a9a79e7141b9e674d0d70eefd2f5416fda74ef18c8665bfc3812a54";
    private const string UPDATED = "f33668d28b3475dfc906f202174fe7cdd46657b2bedca122418d0ce7dcc9991b";
    private const string DRUMS = "c767a67ca301f42aefa43a80ac1a80d212f8deac142d4a82b2c550804252a844";
    private string _root = null!;
    private string Folder => Path.Combine(_root, "folder");
    private string Midi => Path.Combine(Folder, "notes.mid");
    private string Package => Path.Combine(_root, "elite.yargup");

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "yarg-folder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "song.ini"), "[song]\nname = Local\nsong_length = 5000\n");
        File.WriteAllBytes(Path.Combine(Folder, "song.opus"), Array.Empty<byte>());
        Write(Midi, Track("PART DRUMS", 60, 72, 84, 96));
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, true);

    private static TrackChunk Track(string name, params int[] notes)
    {
        var track = new TrackChunk(new SequenceTrackNameEvent(name));
        foreach (int note in notes)
        {
            track.Events.Add(new NoteOnEvent((SevenBitNumber)note, (SevenBitNumber)100) { DeltaTime = 1 });
            track.Events.Add(new NoteOffEvent((SevenBitNumber)note, (SevenBitNumber)0) { DeltaTime = 120 });
        }
        return track;
    }

    private static void Write(string path, params TrackChunk[] tracks)
    {
        var file = new MidiFile(new TrackChunk()) { TimeDivision = new TicksPerQuarterNoteTimeDivision(480) };
        foreach (var track in tracks) file.Chunks.Add(track);
        using var output = File.Create(path);
        file.Write(output);
    }

    private void Pack(int second = 0, string timing = TIMING, string drums = DRUMS, string? variant = null, string metadata = "", JArray? alternates = null)
    {
        string dta = Path.Combine(_root, "upgrades.dta");
        File.WriteAllText(dta, $"(first (name \"Remote\") {metadata})" + (second == 0 ? "" : "\n(second (name \"Other\"))"));
        Write(Path.Combine(_root, "first_plus.mid"), Track("PART ELITE_DRUMS", 75), Track("PART GUITAR", 96));
        if (second != 0) Write(Path.Combine(_root, "second_plus.mid"), Track("PART ELITE_DRUMS", second), Track("PART GUITAR", 96));
        File.Delete(Package);
        SupplementPackageBuilder.Pack(dta, SupplementSourceKind.Upgrades, Package);
        using var archive = ZipFile.Open(Package, ZipArchiveMode.Update);
        var old = archive.GetEntry("manifest.json")!;
        JObject manifest;
        using (var reader = new StreamReader(old.Open())) manifest = JObject.Parse(reader.ReadToEnd());
        foreach (var asset in manifest["Assets"]!)
            asset["EliteDrumMatchV1"] = new JObject { ["Timing"] = timing, ["Drums"] = variant == null ? new JArray(drums) : new JArray(drums, variant) };
        if (alternates != null)
            manifest["Assets"]![0]!["EliteDrumMatchV1"]!["Alternates"] = alternates;
        old.Delete();
        using var writer = new StreamWriter(archive.CreateEntry("manifest.json").Open());
        writer.Write(manifest.ToString());
    }

    private SongEntry Scan(SongScanScope scope = SongScanScope.All, bool quick = false, bool enabled = true)
    {
        using var result = CacheHandler.RunScan(scope,
            new SongSourceConfiguration(new[] { Folder }, null, enabled ? Package : null), quick,
            Path.Combine(_root, "cache"), Path.Combine(_root, "bad"), false);
        Assert.That(result.Status, Is.EqualTo(SongScanStatus.Success), result.Message);
        return result.Cache!.Entries.Values.SelectMany(x => x).Single();
    }

    [TestCase("", 5, "Package")]
    [TestCase("diff_elite_drums = -1", 5, "Package")]
    [TestCase("diff_elite_drums = 0", 0, "Package")]
    [TestCase("charter_elite_drums = Local", 5, "Local")]
    public void EliteMetadataFollowsPackageAndPreservesLocalOverrides(string local, int tier, string author)
    {
        File.AppendAllText(Path.Combine(Folder, "song.ini"), $"diff_drums = 1\ndiff_drums_real = 2\n{local}\n");
        int fallback = tier == 0 ? 0 : 2;
        Assert.That(Scan(enabled: false)[Instrument.EliteDrums].Intensity, Is.EqualTo(fallback));
        Pack(metadata: "(rank (elite_drums 360) (drum 448)) (elite_drums_author \"Package\")");
        var matched = Scan(SongScanScope.Upgrades);
        Assert.That(matched[Instrument.EliteDrums].Intensity, Is.EqualTo(tier));
        Assert.That(matched.CharterEliteDrums, Is.EqualTo(author));
        Assert.That(matched[Instrument.FourLaneDrums].Intensity, Is.EqualTo(1));
        Assert.That(matched[Instrument.ProDrums].Intensity, Is.EqualTo(2));
        Assert.That(Scan(quick: true).CharterEliteDrums, Is.EqualTo(author));
        Pack(metadata: "(rank (elite_drums 448)) (elite_drums_author \"Changed\")");
        var revised = Scan(SongScanScope.Upgrades);
        Assert.That(revised.Hash, Is.EqualTo(matched.Hash));
        Assert.That(revised[Instrument.EliteDrums].Intensity, Is.EqualTo(tier == 0 ? 0 : 6));
        Assert.That(revised.CharterEliteDrums, Is.EqualTo(author == "Local" ? author : "Changed"));
        var removed = Scan(SongScanScope.Upgrades, enabled: false);
        Assert.That(removed[Instrument.EliteDrums].Intensity, Is.EqualTo(fallback));
        Assert.That(removed.CharterEliteDrums, Is.EqualTo(author == "Local" ? author : ""));
    }

    [Test]
    public void BothBaseAndUpdatedDrumsMatchWithOriginalTiming()
    {
        Pack(variant: UPDATED);
        var original = Scan();
        Assert.That(original.DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.Expert));
        Write(Midi, Track("PART DRUMS", 60, 72, 84, 97));
        File.SetLastWriteTimeUtc(Midi, DateTime.UtcNow.AddMinutes(1));
        var updated = Scan();
        Assert.That(updated.DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.Expert));
        Assert.That(updated.Hash, Is.Not.EqualTo(original.Hash));
        Pack(timing: new string('c', 64), drums: UPDATED);
        Assert.That(Scan().DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.None));
    }

    [Test]
    public void CachedFolderCanGainAndLoseOnlyEliteWithoutReopeningItsMidi()
    {
        var original = Scan(enabled: false);
        Pack();
        SongEntry matched;
        using (File.Open(Midi, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            matched = Scan(SongScanScope.Upgrades);
            Assert.That(matched.DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.Expert));
            Assert.That(matched.Hash, Is.Not.EqualTo(original.Hash));
            Assert.That(Scan(SongScanScope.Songs).Hash, Is.EqualTo(matched.Hash));
            Assert.That(Scan(SongScanScope.Updates).Hash, Is.EqualTo(matched.Hash));
        }
        var quick = Scan(quick: true);
        Assert.That(quick.Name.ToString(), Is.EqualTo("Local"));
        Assert.That(quick.Hash, Is.EqualTo(matched.Hash));
        Assert.That(quick[Instrument.FiveFretGuitar].IsActive(), Is.False);
        var chart = quick.LoadChart()!;
        Assert.That(chart.EliteDrums.GetDifficulty(Difficulty.Expert).Notes, Has.Count.EqualTo(1));
        Assert.That(chart.FiveFretGuitar.IsEmpty, Is.True);
        var cleared = Scan(SongScanScope.Upgrades, enabled: false);
        Assert.That(cleared.Hash, Is.EqualTo(original.Hash));
        Assert.That(cleared.DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.None));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AlternateTimingOnlyAcceptsItsOwnDrumChartsUnlessKeyed(bool keyed)
    {
        if (keyed) File.AppendAllText(Path.Combine(Folder, "song.ini"), "song_update_key = first\n");
        var alternates = new JArray(new JObject { ["Timing"] = TIMING, ["Drums"] = new JArray(UPDATED) });
        Pack(timing: new string('b', 64), alternates: alternates);
        Assert.That(Scan().DrumSourcePresence.Elite != DifficultyMask.None, Is.EqualTo(keyed));
        Write(Midi, Track("PART DRUMS", 60, 72, 84, 97));
        File.SetLastWriteTimeUtc(Midi, DateTime.UtcNow.AddMinutes(1));
        Assert.That(Scan().DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.Expert));
        Assert.That(Scan(quick: true).LoadChart()!.EliteDrums.GetDifficulty(Difficulty.Expert).Notes, Has.Count.EqualTo(1));
    }

    [TestCase(75, true)]
    [TestCase(76, false)]
    public void AutomaticMatchRequiresOneDistinctPayload(int pitch, bool expected)
    {
        Pack(pitch);
        Assert.That(Scan().DrumSourcePresence.Elite != DifficultyMask.None, Is.EqualTo(expected));
    }

    [TestCase("first", true)]
    [TestCase("missing", false)]
    public void ExplicitKeyOverridesAutomaticChoiceButRequiresTiming(string key, bool expected)
    {
        File.AppendAllText(Path.Combine(Folder, "song.ini"), $"song_update_key = {key}\n");
        Pack(76, drums: new string('a', 64));
        Assert.That(Scan().DrumSourcePresence.Elite != DifficultyMask.None, Is.EqualTo(expected));
        Pack(timing: new string('b', 64));
        Assert.That(Scan().DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.None));
        Pack();
        Assert.That(Scan().DrumSourcePresence.Elite != DifficultyMask.None, Is.EqualTo(expected));
    }

    [Test]
    public void NativeEliteWinsAndKickOrLowerTierChangesPreventAutomaticMatch()
    {
        Pack();
        Write(Midi, Track("PART DRUMS", 60, 72, 84, 96), Track("PART ELITE_DRUMS", 51));
        Assert.That(Scan().DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.Hard));
        Write(Midi, Track("PART DRUMS", 61, 72, 84, 96));
        File.SetLastWriteTimeUtc(Midi, DateTime.UtcNow.AddMinutes(1));
        Assert.That(Scan().DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.None));
        Write(Midi, Track("PART DRUMS", 60, 72, 84, 96, 95));
        File.SetLastWriteTimeUtc(Midi, DateTime.UtcNow.AddMinutes(2));
        Assert.That(Scan().DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.None));
    }

    [TestCase(500000, true)]
    [TestCase(510000, false)]
    public void TimingAndSimultaneousHitsMatchTheAuditedEncoding(int tempo, bool expected)
    {
        var drums = new TrackChunk(new SequenceTrackNameEvent("PART DRUMS"));
        foreach (int note in new[] { 97, 95, 96 })
            drums.Events.Add(new NoteOnEvent((SevenBitNumber)note, (SevenBitNumber)38) { DeltaTime = note == 97 ? 1 : 0 });
        foreach (int note in new[] { 97, 95, 96 })
            drums.Events.Add(new NoteOffEvent((SevenBitNumber)note, (SevenBitNumber)0) { DeltaTime = 10 });
        var sync = new TrackChunk(new SetTempoEvent(tempo), new TimeSignatureEvent(4, 4));
        var file = new MidiFile(sync, drums) { TimeDivision = new TicksPerQuarterNoteTimeDivision(480) };
        using (var output = File.Create(Midi)) file.Write(output);
        Pack(timing: "e79451ef84666db2daf4cbf21fc24937c6876258e091f71063100b7277aaec5e",
            drums: "5ae62f798d9eaac2b1736f3151a4ef7b4028ab2fe07e6f4fd7bdd805b004a589");
        Assert.That(Scan().DrumSourcePresence.Elite != DifficultyMask.None, Is.EqualTo(expected));
    }

    [Test]
    public void RemovingIndexRestoresOriginalChartEvenWithExplicitKey()
    {
        File.AppendAllText(Path.Combine(Folder, "song.ini"), "song_update_key = first\n");
        var original = Scan(enabled: false);
        Pack();
        Assert.That(Scan().DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.Expert));
        File.Delete(Package);
        SupplementPackageBuilder.Pack(Path.Combine(_root, "upgrades.dta"), SupplementSourceKind.Upgrades, Package);
        Assert.That(Scan(SongScanScope.Upgrades).Hash, Is.EqualTo(original.Hash));
        Assert.That(Scan(quick: true).DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.None));
    }

    [Test]
    public void StaleUpgradeCannotPlayUnderOldHash()
    {
        Pack();
        var entry = Scan();
        Pack(76);
        Assert.That(entry.LoadChart(), Is.Null);
        Assert.That(Scan(SongScanScope.Upgrades).DrumSourcePresence.Elite, Is.EqualTo(DifficultyMask.None));
    }
}
