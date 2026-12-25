// pattern: Imperative Shell
using NUnit.Framework;
using System;
using System.IO;
using Newtonsoft.Json;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Core.IO;

namespace YARG.Core.UnitTests.Game;

[TestFixture]
public sealed class YargProfileSerializationTests
{
    [TestCase("{}")]
    [TestCase("{\"StarPowerActivationType\":0}")]
    [TestCase("{\"StarPowerActivationType\":1}")]
    [TestCase("{\"StarPowerActivationType\":255}")]
    public void MissingOrUnsupportedActivationUsesRightmostNote(string json)
    {
        var profile = JsonConvert.DeserializeObject<YargProfile>(json)!;
        Assert.That(profile.StarPowerActivationType, Is.EqualTo(StarPowerActivationType.RightmostNote));
    }

    [TestCase(StarPowerActivationType.Freestyle, StarPowerActivationType.RightmostNote)]
    [TestCase(StarPowerActivationType.RightmostLane, StarPowerActivationType.RightmostNote)]
    [TestCase((StarPowerActivationType) 255, StarPowerActivationType.RightmostNote)]
    [TestCase(StarPowerActivationType.RightmostNote, StarPowerActivationType.RightmostNote)]
    [TestCase(StarPowerActivationType.AllNotes, StarPowerActivationType.AllNotes)]
    public void ReplayAndProfileUseSupportedActivation(StarPowerActivationType stored, StarPowerActivationType expected)
    {
        var bytes = BuildVersion10Stream("Drums", Instrument.ProDrums, 0, stored);
        using var buffer = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(buffer.Span);
        var stream = new FixedArrayStream(buffer);
        var profile = new YargProfile(ref stream);
        Assert.That(profile.StarPowerActivationType, Is.EqualTo(expected));
        var restored = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        Assert.That(restored.StarPowerActivationType, Is.EqualTo(expected));
    }

    // Round-trip a current-version profile through binary serialization.
    [Test]
    public void CurrentVersionProfile_RoundTrip_PreservesAllFields()
    {
        var original = CreateTestProfile(instrument: Instrument.PartyVocals);
        original.CurrentDifficulty = Difficulty.Expert;
        original.NoteSpeed = 8.5f;
        original.LeftyFlip = true;
        original.RangeEnabled = false;
        original.UseVolumeCymbals = false;

        byte[] bytes;
        using (var ms = new MemoryStream())
        using (var writer = new BinaryWriter(ms))
        {
            original.Serialize(writer);
            bytes = ms.ToArray();
        }

        var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(fixedArray.Span);
        var stream = new FixedArrayStream(fixedArray);
        var deserialized = new YargProfile(ref stream);

        Assert.Multiple(() =>
        {
            Assert.That(deserialized.CurrentInstrument, Is.EqualTo(Instrument.PartyVocals));
            Assert.That(deserialized.IsFreeVocals, Is.True);
            Assert.That(deserialized.CurrentDifficulty, Is.EqualTo(Difficulty.Expert));
            Assert.That(deserialized.NoteSpeed, Is.EqualTo(8.5f));
            Assert.That(deserialized.LeftyFlip, Is.True);
            Assert.That(deserialized.RangeEnabled, Is.False);
            Assert.That(deserialized.UseVolumeCymbals, Is.True, "The local cymbal model choice is absent from replay data.");
            Assert.That(deserialized.Name, Is.EqualTo("TestProfile"));
            Assert.That(deserialized.Version, Is.EqualTo(20));
        });
    }

    [TestCase(EliteFlatFlamStyle.Classic)]
    [TestCase(EliteFlatFlamStyle.CenterBandWide)]
    [TestCase(EliteFlatFlamStyle.CenterBandRegular)]
    public void FlatFlamStylePersistsPerProfile(EliteFlatFlamStyle style)
    {
        var profile = new YargProfile { FlatFlamStyle = style };
        var restored = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        Assert.That(restored.FlatFlamStyle, Is.EqualTo(style));
    }

    [TestCase("{}")]
    [TestCase("{\"FlatFlamStyle\":99}")]
    public void MissingOrUnknownFlatFlamStyleUsesClassic(string json)
    {
        Assert.That(JsonConvert.DeserializeObject<YargProfile>(json)!.FlatFlamStyle, Is.EqualTo(EliteFlatFlamStyle.Classic));
    }

    [TestCase(32)]
    [TestCase(16)]
    [TestCase(8)]
    [TestCase(4)]
    [TestCase(2)]
    public void HiHatWaveSpacingPersistsPerProfile(int subdivision)
    {
        Assert.That(JsonConvert.DeserializeObject<YargProfile>("{}")!.HiHatWaveSubdivision, Is.EqualTo(16));
        var profile = new YargProfile { HiHatWaveSubdivision = subdivision };
        var restored = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        Assert.That(restored.HiHatWaveSubdivision, Is.EqualTo(subdivision));
    }

    [Test]
    public void ConnectedOpenHatsDefaultOnForExistingProfilesAndRememberOptOut()
    {
        Assert.That(JsonConvert.DeserializeObject<YargProfile>("{}")!.ConnectSequentialOpenHats, Is.True);
        var profile = new YargProfile { ConnectSequentialOpenHats = false };
        Assert.That(JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!.ConnectSequentialOpenHats, Is.False);
    }

    [Test]
    public void VolumeCymbalsDefaultOnAndPreserveEachProfilesSavedChoice()
    {
        var existing = JsonConvert.DeserializeObject<YargProfile>("{}")!;
        var experimental = new YargProfile();
        Assert.That(experimental.UseVolumeCymbals, Is.True);
        Assert.That(existing.UseVolumeCymbals, Is.True);
        Assert.That(existing.OpenHatGlow, Is.EqualTo(DrumOpenHatGlow.PulsingShadow));
        Assert.That(existing.OpenHatPulseCadence, Is.EqualTo(DrumOpenHatPulseCadence.Auto));
        experimental.OpenHatPulseCadence = DrumOpenHatPulseCadence.Eighth;
        experimental.OpenHatGlow = DrumOpenHatGlow.CircularSweep;
        var restored = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(experimental))!;
        Assert.That(restored.OpenHatPulseCadence, Is.EqualTo(DrumOpenHatPulseCadence.Eighth));
        Assert.That(restored.OpenHatGlow, Is.EqualTo(DrumOpenHatGlow.CircularSweep));
        Assert.That(JsonConvert.DeserializeObject<YargProfile>("{\"OpenHatGlow\":0}")!.OpenHatGlow,
            Is.EqualTo(DrumOpenHatGlow.Static));
        Assert.That(JsonConvert.DeserializeObject<YargProfile>("{\"OpenHatGlow\":99}")!.OpenHatGlow,
            Is.EqualTo(DrumOpenHatGlow.PulsingShadow));
        existing.UseVolumeCymbals = false;
        var originalModels = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(existing))!;
        Assert.That(originalModels.UseVolumeCymbals, Is.False);
        Assert.That(restored.UseVolumeCymbals, Is.True);
    }

    [TestCase(0f, 0f)]
    [TestCase(1.25f, 1.25f)]
    [TestCase(0.5f, 1f)]
    [TestCase(9f, 3f)]
    [TestCase(float.NaN, 0f)]
    public void ActivityFretWidthLimitRoundTrips(float requested, float expected)
    {
        var profile = JsonConvert.DeserializeObject<YargProfile>("{}")!;
        Assert.That(profile.MaxDynamicFretScale, Is.Zero);
        profile.MaxDynamicFretScale = requested;
        var saved = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        Assert.That(saved.MaxDynamicFretScale, Is.EqualTo(expected));
    }

    [TestCase(0.05f, 0.05f)]
    [TestCase(0.17f, 0.17f)]
    [TestCase(0f, 0.05f)]
    [TestCase(2f, 0.25f)]
    [TestCase(float.NaN, 0.25f)]
    public void InactiveFretWeightRoundTrips(float requested, float expected)
    {
        var profile = JsonConvert.DeserializeObject<YargProfile>("{}")!;
        Assert.That(profile.InactiveFretWeight, Is.EqualTo(.25f));
        profile.InactiveFretWeight = requested;
        var saved = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        Assert.That(saved.InactiveFretWeight, Is.EqualTo(expected));
    }

    [TestCase(EliteFretGradient.Interlocking)]
    [TestCase(EliteFretGradient.Vertical)]
    [TestCase(EliteFretGradient.Diagonal)]
    public void AutomaticFretGradientRoundTrips(EliteFretGradient mode)
    {
        var profile = JsonConvert.DeserializeObject<YargProfile>("{\"AutomaticFretColors\":true}")!;
        Assert.That(profile.FretGradient, Is.EqualTo(EliteFretGradient.Interlocking));
        profile.FretGradient = mode;
        var saved = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        Assert.That(saved.AutomaticFretColors, Is.True);
        Assert.That(saved.FretGradient, Is.EqualTo(mode));
    }

    [TestCase(false, EliteMarkerFrequency.DuringExpansion)]
    [TestCase(true, EliteMarkerFrequency.Always)]
    public void EliteMarkerFrequencyMigratesWithoutChangingOtherInstruments(bool legacy, EliteMarkerFrequency expected)
    {
        var profile = JsonConvert.DeserializeObject<YargProfile>(legacy
            ? "{\"AlwaysShowFretDots\":true}" : "{\"AlwaysShowFretDots\":false}")!;
        Assert.That(profile.MarkerFrequency, Is.EqualTo(expected));
        profile.MarkerFrequency = EliteMarkerFrequency.Never;
        profile.EliteRows = EliteRowArrangement.ThinBands;
        profile.MoveThinBands = true;
        var saved = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        Assert.That(saved.MarkerFrequency, Is.EqualTo(EliteMarkerFrequency.Never));
        Assert.That(saved.AlwaysShowFretDots, Is.EqualTo(legacy));
        Assert.That(saved.EliteRows, Is.EqualTo(EliteRowArrangement.ThinBands));
        Assert.That(saved.MoveThinBands, Is.True);
    }

    [Test]
    public void TriangleRowsPreserveIndependentWidthAndMotionSettings()
    {
        var profile = new YargProfile { EliteRows = EliteRowArrangement.Triangles, ReduceTriangleGems = true };
        var saved = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        Assert.That(saved.EliteRows, Is.EqualTo(EliteRowArrangement.Triangles));
        Assert.That(saved.ReduceTriangleGems, Is.True);
        Assert.That(saved.MoveThinBands, Is.False);
    }

    [TestCase("1")]
    [TestCase("\"Staggered\"")]
    public void RetiredStaggeredRowsLoadAndSaveAsSplitBands(string value)
    {
        var profile = JsonConvert.DeserializeObject<YargProfile>("{\"EliteRows\":" + value + "}")!;
        Assert.That(profile.EliteRows, Is.EqualTo(EliteRowArrangement.ThinBands));
        Assert.That(JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!.EliteRows,
            Is.EqualTo(EliteRowArrangement.ThinBands));
    }

    [Test]
    public void DotSettingsSurviveTheInitialProfileSaveBeforeGlobalSettingsLoad()
    {
        YargProfile Reload(YargProfile profile) =>
            JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        var older = Reload(JsonConvert.DeserializeObject<YargProfile>("{}")!);
        Assert.That(older.AlwaysShowFretDots, Is.Null);
        Assert.That(older.FretDotSubdivision, Is.Null);
        Assert.That(older.DynamicFretWidths, Is.True);
        Assert.That(older.FretActivityMode, Is.EqualTo(EliteFretActivityMode.Off));
        Assert.That(older.FretDotSizePercent, Is.EqualTo(100));

        var saved = Reload(new YargProfile
        {
            DynamicFretWidths = false, AlwaysShowFretDots = true, ColoredFretDots = true,
            MarkExpandingFrets = false, FretDotSubdivision = 16, FretDotSizePercent = 150
        });
        Assert.That(saved.DynamicFretWidths, Is.False);
        Assert.That(saved.AlwaysShowFretDots, Is.True);
        Assert.That(saved.ColoredFretDots, Is.True);
        Assert.That(saved.MarkExpandingFrets, Is.False);
        Assert.That(saved.FretDotSubdivision, Is.EqualTo(16));
        Assert.That(saved.FretDotSizePercent, Is.EqualTo(150));
    }

    [TestCase("{\"MarkCollisionFrets\":true}", true, false)]
    [TestCase("{\"MarkCollisionFrets\":false}", false, true)]
    [TestCase("{\"MarkCollisionFrets\":true,\"DynamicMarkerSize\":true}", true, true)]
    [TestCase("{\"MarkExpandingFrets\":false,\"DynamicMarkerSize\":false,\"MarkCollisionFrets\":true}", false, false)]
    [TestCase("{\"ColoredHeldFretDots\":true}", true, false)]
    public void MarkerPlacementAndSizingMigrateIndependently(string json, bool centers, bool dynamicSize)
    {
        var saved = Newtonsoft.Json.Linq.JObject.FromObject(JsonConvert.DeserializeObject<YargProfile>(json)!);
        Assert.That((bool?)saved["MarkExpandingFrets"], Is.EqualTo(centers));
        Assert.That((bool?)saved["DynamicMarkerSize"], Is.EqualTo(dynamicSize));
        Assert.That(saved.ContainsKey("MarkCollisionFrets"), Is.False);
    }

    [Test]
    public void RelativeSmallDotSizeMigratesToAnIndependentAbsoluteSize()
    {
        var profile = JsonConvert.DeserializeObject<YargProfile>(
            "{\"FretDotStartPercentOfFull\":50,\"FretDotSizePercent\":150}")!;
        Assert.That(profile.SmallFretDotPercent, Is.EqualTo(75f));
        profile.FretDotSizePercent = 200;
        profile.DynamicMarkerSize = true;
        var saved = JsonConvert.SerializeObject(profile);
        Assert.That(saved, Does.Not.Contain("FretDotStartPercentOfFull"));
        var restored = JsonConvert.DeserializeObject<YargProfile>(saved)!;
        Assert.That(restored.SmallFretDotPercent, Is.EqualTo(75f));
        Assert.That(restored.DynamicMarkerSize, Is.True);
    }

    [TestCase("{}", 0)]
    [TestCase("{\"ExpandFretsForRapidAlternation\":false}", 0)]
    [TestCase("{\"ExpandFretsForRapidAlternation\":true}", 2)]
    [TestCase("{\"ExpandFretsForRapidAlternation\":true,\"RapidAlternationThreshold\":4}", 4)]
    [TestCase("{\"RapidAlternationThreshold\":0,\"ExpandFretsForRapidAlternation\":true}", 0)]
    [TestCase("{\"RapidAlternationThreshold\":99}", 0)]
    public void RapidAlternationThresholdMigratesSavedChoices(string json, int expected)
    {
        var saved = Newtonsoft.Json.Linq.JObject.FromObject(JsonConvert.DeserializeObject<YargProfile>(json)!);
        Assert.That((int?)saved["RapidAlternationThreshold"], Is.EqualTo(expected));
        Assert.That(saved.ContainsKey("ExpandFretsForRapidAlternation"), Is.False);
    }

    [TestCase("{}", 0)]
    [TestCase("{\"EighthNoteOpenHatPulse\":false}", 1)]
    [TestCase("{\"EighthNoteOpenHatPulse\":true}", 2)]
    [TestCase("{\"EighthNoteOpenHatPulse\":true,\"OpenHatPulseCadence\":0}", 0)]
    [TestCase("{\"OpenHatPulseCadence\":0,\"EighthNoteOpenHatPulse\":true}", 0)]
    [TestCase("{\"OpenHatPulseCadence\":99}", 0)]
    public void OpenHatCadenceMigratesSavedChoices(string json, int expected)
    {
        var saved = Newtonsoft.Json.Linq.JObject.FromObject(JsonConvert.DeserializeObject<YargProfile>(json)!);
        Assert.That((int?)saved["OpenHatPulseCadence"], Is.EqualTo(expected));
        Assert.That(saved.ContainsKey("EighthNoteOpenHatPulse"), Is.False);
    }

    [TestCase(2, "WholeSurface")]
    [TestCase(4, "StaticShadow")]
    [TestCase(5, "PulsingShadow")]
    public void ShadowGlowModesSurviveProfileReload(int value, string name)
    {
        var profile = JsonConvert.DeserializeObject<YargProfile>($"{{\"OpenHatGlow\":{value}}}")!;
        Assert.That(profile.OpenHatGlow.ToString(), Is.EqualTo(name));
        var restored = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        Assert.That(restored.OpenHatGlow, Is.EqualTo(profile.OpenHatGlow));
    }

    [Test]
    public void MidiModifierInitializationRoundTrip()
    {
        var profile = JsonConvert.DeserializeObject<YargProfile>("{\"GameMode\":7,\"CurrentInstrument\":23}");
        Assert.That(profile.IsModifierActive(Modifier.EnableEliteUpconversion), Is.True);
        Assert.That(profile.IsModifierActive(Modifier.Enable2xKicks), Is.False);
        Assert.That(profile.IsModifierActive(Modifier.PreferEliteDowncharts), Is.False);
        profile.RemoveModifiers(Modifier.EnableEliteUpconversion);
        profile.AddSingleModifier(Modifier.Enable2xKicks);
        var restored = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile));
        restored.InitializeLiveMidiDrumModifiers();
        Assert.That(restored.IsModifierActive(Modifier.EnableEliteUpconversion), Is.False);
        Assert.That(restored.IsModifierActive(Modifier.Enable2xKicks), Is.True);
        var allowed = GameMode.EliteDrums.PossibleModifiers(Instrument.FiveLaneDrums);
        Assert.That(allowed.possible & Modifier.Enable2xKicks, Is.EqualTo(Modifier.Enable2xKicks));
    }

    [Test]
    public void ReplayProfileSnapshotDoesNotAliasLiveValues()
    {
        var original = CreateTestProfile(instrument: Instrument.EliteDrums);
        var snapshot = original.CreateReplaySnapshot();
        original.Name = "changed";
        Assert.That(snapshot.Name, Is.EqualTo("TestProfile"));
        Assert.That(snapshot.FourLaneDrumsHighwayOrdering, Is.Not.SameAs(original.FourLaneDrumsHighwayOrdering));
        Assert.That(snapshot.ProDrumsHighwayOrdering, Is.Not.SameAs(original.ProDrumsHighwayOrdering));
        Assert.That(snapshot.FiveLaneDrumsHighwayOrdering, Is.Not.SameAs(original.FiveLaneDrumsHighwayOrdering));
    }

    [Test]
    public void ResolvedProfileMultiFrameBoundariesAndFutureVersionRejection()
    {
        var original = CreateTestProfile(instrument: Instrument.EliteDrums);
        original.GameMode = GameMode.EliteDrums;
        original.CurrentDifficulty = Difficulty.Hard;
        original.ReplayDrumPlayback = new ResolvedDrumPlayback(Instrument.EliteDrums,
            DrumSourceFormat.FourLane, Difficulty.Hard, Difficulty.Hard,
            DrumExtraKickPolicy.Remove, false, DrumScoreCategory.FourLaneDerivedElite);
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        original.Serialize(writer);
        long boundary = ms.Position;
        original.Serialize(writer);
        writer.Write(0x12345678);
        using var array = FixedArray<byte>.Alloc((int) ms.Length);
        ms.ToArray().CopyTo(array.Span);
        var stream = new FixedArrayStream(array);
        var first = new YargProfile(ref stream);
        var second = new YargProfile(ref stream);
        Assert.That(stream.Read<int>(Endianness.Little), Is.EqualTo(0x12345678));
        Assert.That(first.ReplayDrumPlayback.SourceFormat, Is.EqualTo(DrumSourceFormat.FourLane));
        Assert.That(first.ReplayDrumPlayback, Is.Not.SameAs(second.ReplayDrumPlayback));
        Assert.That(first.ReplayDrumPlayback, Is.Not.SameAs(original.ReplayDrumPlayback));
        Assert.That(ms.Length, Is.EqualTo(boundary * 2 + 4));
        Assert.That(JsonConvert.SerializeObject(original), Does.Not.Contain("ReplayDrumPlayback"));

        using var future = FixedArray<byte>.Alloc(4);
        BitConverter.GetBytes(21).CopyTo(future.Span);
        var futureStream = new FixedArrayStream(future);
        Assert.Throws<InvalidDataException>(() => new YargProfile(ref futureStream));
    }

    // v10 profiles (unified upstream layout) deserialize cleanly;
    // IsFreeVocals depends only on CurrentInstrument.
    [Test]
    public void DeserializeVersion10_ReadsCleanly()
    {
        byte[] bytes = BuildVersion10Stream(
            name: "V10Profile",
            instrument: Instrument.Vocals,
            harmonyIndex: 0);

        var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(fixedArray.Span);
        var stream = new FixedArrayStream(fixedArray);
        var profile = new YargProfile(ref stream);

        Assert.Multiple(() =>
        {
            Assert.That(profile.CurrentInstrument, Is.EqualTo(Instrument.Vocals));
            Assert.That(profile.Name, Is.EqualTo("V10Profile"));
            // IsFreeVocals depends only on CurrentInstrument now
            Assert.That(profile.IsFreeVocals, Is.False);
        });
    }

    [Test]
    public void DeserializeVersion10_PartyVocals_IsFreeVocals()
    {
        byte[] bytes = BuildVersion10Stream(
            name: "V10PartyVocals",
            instrument: Instrument.PartyVocals,
            harmonyIndex: 1);

        var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(fixedArray.Span);
        var stream = new FixedArrayStream(fixedArray);
        var profile = new YargProfile(ref stream);

        Assert.Multiple(() =>
        {
            Assert.That(profile.IsFreeVocals, Is.True);
            Assert.That(profile.HarmonyIndex, Is.EqualTo((byte)1));
        });
    }

    // v8 profiles (no _freeHarmony byte) deserialize cleanly.
    [Test]
    public void DeserializeVersion8_NoFreeHarmonyByte()
    {
        byte[] bytes = BuildVersion8Stream(
            name: "V8Profile",
            instrument: Instrument.Vocals,
            harmonyIndex: 0);

        var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(fixedArray.Span);
        var stream = new FixedArrayStream(fixedArray);
        var profile = new YargProfile(ref stream);

        Assert.Multiple(() =>
        {
            Assert.That(profile.CurrentInstrument, Is.EqualTo(Instrument.Vocals));
            Assert.That(profile.Name, Is.EqualTo("V8Profile"));
            Assert.That(profile.IsFreeVocals, Is.False);
        });
    }

    [Test]
    public void DeserializeVersion8_WithHarmonyIndex_PreservesIndex()
    {
        byte[] bytes = BuildVersion8Stream(
            name: "V8Harmony",
            instrument: Instrument.Harmony,
            harmonyIndex: 2);

        var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(fixedArray.Span);
        var stream = new FixedArrayStream(fixedArray);
        var profile = new YargProfile(ref stream);

        Assert.That(profile.HarmonyIndex, Is.EqualTo((byte)2));
    }

    [Test]
    public void IsFreeVocals_OnlyTrueForPartyVocalsInstrument()
    {
        var partyVocals = new YargProfile { CurrentInstrument = Instrument.PartyVocals };
        Assert.That(partyVocals.IsFreeVocals, Is.True);

        var soloVocals = new YargProfile { CurrentInstrument = Instrument.Vocals };
        Assert.That(soloVocals.IsFreeVocals, Is.False);

        var harmony = new YargProfile { CurrentInstrument = Instrument.Harmony };
        Assert.That(harmony.IsFreeVocals, Is.False);

        var guitar = new YargProfile { CurrentInstrument = Instrument.FiveFretGuitar };
        Assert.That(guitar.IsFreeVocals, Is.False);
    }

    // ----------------------------------------------------------------
    // Helpers
    // ----------------------------------------------------------------

    private static YargProfile CreateTestProfile(Instrument instrument)
    {
        return new YargProfile
        {
            Name = "TestProfile",
            CurrentInstrument = instrument,
            CurrentDifficulty = Difficulty.Expert,
        };
    }

    private static byte[] BuildVersion10Stream(string name, Instrument instrument, byte harmonyIndex,
        StarPowerActivationType activation = StarPowerActivationType.RightmostNote)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        // Version
        writer.Write(10);

        // Name
        writer.Write(name);

        // EnginePreset, ThemePreset, ColorProfile, CameraPreset, HighwayPreset
        writer.Write(Guid.Empty);
        writer.Write(Guid.Empty);
        writer.Write(Guid.Empty);
        writer.Write(Guid.Empty);
        writer.Write(Guid.Empty);

        // CurrentInstrument, CurrentDifficulty, CurrentModifiers, _harmonyIndex
        writer.Write((byte)instrument);
        writer.Write((byte)Difficulty.Expert);
        writer.Write((ulong)Modifier.None);
        writer.Write(harmonyIndex);

        // NoteSpeed, HighwayLength, LeftyFlip
        writer.Write(6.0f);
        writer.Write(1.0f);
        writer.Write(false);

        // RangeEnabled
        writer.Write(true);

        // UseCymbalModels + 3 superseded bytes
        writer.Write(true);
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((byte)0);

        // StarPowerActivationType, GameMode, OpenLaneDisplayType
        writer.Write((byte) activation);
        writer.Write((byte)instrument.ToNativeGameMode());
        writer.Write((byte)OpenLaneDisplayType.Never);

        // Highway orderings
        var fourLane = new DrumsHighwayItem[] {
            DrumsHighwayItem.Red, DrumsHighwayItem.Yellow,
            DrumsHighwayItem.Blue, DrumsHighwayItem.Green
        };
        writer.Write((byte)fourLane.Length);
        foreach (var item in fourLane) writer.Write((byte)item);

        writer.Write((byte)fourLane.Length);
        foreach (var item in fourLane) writer.Write((byte)item);

        var fiveLane = new DrumsHighwayItem[] {
            DrumsHighwayItem.Red, DrumsHighwayItem.Yellow,
            DrumsHighwayItem.Blue, DrumsHighwayItem.Orange,
            DrumsHighwayItem.Green
        };
        writer.Write((byte)fiveLane.Length);
        foreach (var item in fiveLane) writer.Write((byte)item);

        // RockMeterPreset (v9+, unified layout)
        writer.Write(Guid.Empty);

        return ms.ToArray();
    }

    /// <summary>
    /// Builds a byte array that mimics a v8 profile serialization.
    /// v8 format does NOT include _freeHarmony.
    /// </summary>
    private static byte[] BuildVersion8Stream(string name, Instrument instrument, byte harmonyIndex)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        // Version
        writer.Write(8);

        // Name
        writer.Write(name);

        // EnginePreset, ThemePreset, ColorProfile, CameraPreset, HighwayPreset
        writer.Write(Guid.Empty);
        writer.Write(Guid.Empty);
        writer.Write(Guid.Empty);
        writer.Write(Guid.Empty);
        writer.Write(Guid.Empty);

        // CurrentInstrument, CurrentDifficulty, CurrentModifiers, _harmonyIndex
        writer.Write((byte)instrument);
        writer.Write((byte)Difficulty.Expert);
        writer.Write((ulong)Modifier.None);
        writer.Write(harmonyIndex);

        // NoteSpeed, HighwayLength, LeftyFlip
        writer.Write(6.0f);
        writer.Write(1.0f);
        writer.Write(false);

        // RangeEnabled
        writer.Write(true);

        // UseCymbalModels + 3 superseded bytes
        writer.Write(true);
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((byte)0);

        // StarPowerActivationType, GameMode, OpenLaneDisplayType
        writer.Write((byte)StarPowerActivationType.RightmostNote);
        writer.Write((byte)GameMode.FiveFretGuitar);
        writer.Write((byte)OpenLaneDisplayType.Never);

        // Highway orderings
        var fourLane = new DrumsHighwayItem[] {
            DrumsHighwayItem.Red, DrumsHighwayItem.Yellow,
            DrumsHighwayItem.Blue, DrumsHighwayItem.Green
        };
        writer.Write((byte)fourLane.Length);
        foreach (var item in fourLane) writer.Write((byte)item);

        writer.Write((byte)fourLane.Length);
        foreach (var item in fourLane) writer.Write((byte)item);

        var fiveLane = new DrumsHighwayItem[] {
            DrumsHighwayItem.Red, DrumsHighwayItem.Yellow,
            DrumsHighwayItem.Blue, DrumsHighwayItem.Orange,
            DrumsHighwayItem.Green
        };
        writer.Write((byte)fiveLane.Length);
        foreach (var item in fiveLane) writer.Write((byte)item);

        return ms.ToArray();
    }

    // Round-trip PartyVocalsChartPreference through binary serialization
    [Test]
    public void PartyVocalsChartPreference_Solo_RoundTrip()
    {
        var original = CreateTestProfile(instrument: Instrument.PartyVocals);
        original.PartyVocalsChartPreference = PartyVocalsChartPreference.Solo;

        byte[] bytes;
        using (var ms = new MemoryStream())
        using (var writer = new BinaryWriter(ms))
        {
            original.Serialize(writer);
            bytes = ms.ToArray();
        }

        var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(fixedArray.Span);
        var stream = new FixedArrayStream(fixedArray);
        var deserialized = new YargProfile(ref stream);

        Assert.That(deserialized.PartyVocalsChartPreference, Is.EqualTo(PartyVocalsChartPreference.Solo));
    }

    [Test]
    public void PartyVocalsChartPreference_Harmony_RoundTrip()
    {
        var original = CreateTestProfile(instrument: Instrument.PartyVocals);
        original.PartyVocalsChartPreference = PartyVocalsChartPreference.Harmony;

        byte[] bytes;
        using (var ms = new MemoryStream())
        using (var writer = new BinaryWriter(ms))
        {
            original.Serialize(writer);
            bytes = ms.ToArray();
        }

        var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(fixedArray.Span);
        var stream = new FixedArrayStream(fixedArray);
        var deserialized = new YargProfile(ref stream);

        Assert.That(deserialized.PartyVocalsChartPreference, Is.EqualTo(PartyVocalsChartPreference.Harmony));
    }

    // Backward compatibility: pre-v12 profiles should default to Harmony
    [Test]
    public void DeserializeVersion10_DefaultsPartyVocalsChartPreferenceToHarmony()
    {
        byte[] bytes = BuildVersion10Stream(
            name: "V10Profile",
            instrument: Instrument.PartyVocals,
            harmonyIndex: 0);

        var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(fixedArray.Span);
        var stream = new FixedArrayStream(fixedArray);
        var profile = new YargProfile(ref stream);

        Assert.That(profile.PartyVocalsChartPreference, Is.EqualTo(PartyVocalsChartPreference.Harmony));
    }

    // JSON persistence test
    [Test]
    public void PartyVocalsChartPreference_JsonPersistence()
    {
        var original = CreateTestProfile(instrument: Instrument.PartyVocals);
        original.PartyVocalsChartPreference = PartyVocalsChartPreference.Solo;

        string json = JsonConvert.SerializeObject(original);

        var deserialized = JsonConvert.DeserializeObject<YargProfile>(json);

        Assert.That(deserialized.PartyVocalsChartPreference, Is.EqualTo(PartyVocalsChartPreference.Solo));
    }

    // The "Elite (To …)" downchart selection must never reach the JSON profile — it is
    // transient session state, not a saved preference.
    [Test]
    public void EliteDrumsDownchartTarget_IsNotJsonSerialized()
    {
        var original = CreateTestProfile(instrument: Instrument.ProDrums);
        original.EliteDrumsDownchartTarget = Instrument.ProDrums;

        string json = JsonConvert.SerializeObject(original);
        Assert.That(json, Does.Not.Contain("EliteDrumsDownchartTarget"));
        Assert.That(json, Does.Not.Contain("UseEliteDrumsDownchart"));

        var jsonDeserialized = JsonConvert.DeserializeObject<YargProfile>(json);
        Assert.That(jsonDeserialized.EliteDrumsDownchartTarget, Is.Null);
    }

    // Unlike JSON, the replay-only binary form DOES capture the target: it decides which
    // drums track the run was played on, so a replay must reproduce it deterministically.
    [Test]
    public void EliteDrumsDownchartTarget_RoundTripsThroughReplayBinarySerialization()
    {
        foreach (var target in new[] { Instrument.FourLaneDrums, Instrument.ProDrums, Instrument.FiveLaneDrums })
        {
            var original = CreateTestProfile(instrument: target);
            original.EliteDrumsDownchartTarget = target;

            byte[] bytes;
            using (var ms = new MemoryStream())
            using (var writer = new BinaryWriter(ms))
            {
                original.Serialize(writer);
                bytes = ms.ToArray();
            }

            var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
            bytes.CopyTo(fixedArray.Span);
            var stream = new FixedArrayStream(fixedArray);
            var deserialized = new YargProfile(ref stream);

            Assert.That(deserialized.EliteDrumsDownchartTarget, Is.EqualTo(target),
                $"Target {target} should survive the replay binary round-trip");
            // CurrentInstrument rides along with the target, so replay-side highway and
            // engine selection keep agreeing with the recorded run.
            Assert.That(deserialized.CurrentInstrument, Is.EqualTo(target));
        }
    }

    // A target byte outside the valid domain (only 4-lane/Pro/5-lane — a malformed or
    // stale serialized value) must be rejected as genuinely invalid rather than
    // trusted: it can never name a downchart output the loader could build.
    [Test]
    public void EliteDrumsDownchartTarget_MalformedByte_RoundTripsAsNull()
    {
        var original = CreateTestProfile(instrument: Instrument.ProDrums);
        original.EliteDrumsDownchartTarget = (Instrument) 99;

        byte[] bytes;
        using (var ms = new MemoryStream())
        using (var writer = new BinaryWriter(ms))
        {
            original.Serialize(writer);
            bytes = ms.ToArray();
        }

        var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(fixedArray.Span);
        var stream = new FixedArrayStream(fixedArray);
        var deserialized = new YargProfile(ref stream);

        Assert.That(deserialized.EliteDrumsDownchartTarget, Is.Null,
            "A target outside the valid domain is genuinely invalid and must read as null");
    }

    // A profile with no target must round-trip as "no target" — most replays have one.
    [Test]
    public void EliteDrumsDownchartTarget_Absent_RoundTripsAsNull()
    {
        var original = CreateTestProfile(instrument: Instrument.ProDrums);
        Assert.That(original.EliteDrumsDownchartTarget, Is.Null);

        byte[] bytes;
        using (var ms = new MemoryStream())
        using (var writer = new BinaryWriter(ms))
        {
            original.Serialize(writer);
            bytes = ms.ToArray();
        }

        var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(fixedArray.Span);
        var stream = new FixedArrayStream(fixedArray);
        var deserialized = new YargProfile(ref stream);

        Assert.That(deserialized.EliteDrumsDownchartTarget, Is.Null);
    }

    // Old replays (profile version 12 and earlier) predate the explicit-target options
    // entirely; they must keep reading as "no target" so they load their native track.
    [Test]
    public void DeserializeVersion12_DefaultsEliteDrumsDownchartTargetToNull()
    {
        byte[] bytes = BuildVersion12Stream(name: "V12Profile", instrument: Instrument.ProDrums);

        var fixedArray = FixedArray<byte>.Alloc(bytes.Length);
        bytes.CopyTo(fixedArray.Span);
        var stream = new FixedArrayStream(fixedArray);
        var profile = new YargProfile(ref stream);

        Assert.Multiple(() =>
        {
            Assert.That(profile.Name, Is.EqualTo("V12Profile"));
            Assert.That(profile.CurrentInstrument, Is.EqualTo(Instrument.ProDrums));
            Assert.That(profile.EliteDrumsDownchartTarget, Is.Null);
            // Versions 9-13 predate selectable layouts: they read as Compact.
            Assert.That(profile.EliteDrumsLayout, Is.EqualTo(EliteDrumsLayoutPreset.CompactId));
            Assert.That(profile.ReplayEliteDrumsLayout, Is.Null);
        });
    }

    // Default value test
    [Test]
    public void NewProfile_HasDefaultPartyVocalsChartPreference()
    {
        var profile = new YargProfile();

        Assert.That(profile.PartyVocalsChartPreference, Is.EqualTo(PartyVocalsChartPreference.Harmony));
    }

    /// <summary>
    /// Builds a byte array that mimics a v12 profile serialization (the format written by
    /// replays recorded before the explicit "Elite (To …)" downchart targets existed).
    /// Identical to v13 minus the trailing downchart-target block.
    /// </summary>
    private static byte[] BuildVersion12Stream(string name, Instrument instrument)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write(12);
        writer.Write(name);

        // EnginePreset, ThemePreset, ColorProfile, CameraPreset, HighwayPreset
        for (int i = 0; i < 5; i++)
        {
            writer.Write(Guid.Empty);
        }

        // CurrentInstrument, CurrentDifficulty, CurrentModifiers, _harmonyIndex
        writer.Write((byte) instrument);
        writer.Write((byte) Difficulty.Expert);
        writer.Write((ulong) Modifier.None);
        writer.Write((byte) 0);

        // NoteSpeed, HighwayLength, LeftyFlip, RangeEnabled
        writer.Write(6.0f);
        writer.Write(1.0f);
        writer.Write(false);
        writer.Write(true);

        // UseCymbalModels + 3 superseded bytes
        writer.Write(true);
        writer.Write((byte) 0);
        writer.Write((byte) 0);
        writer.Write((byte) 0);

        // StarPowerActivationType, GameMode, OpenLaneDisplayType
        writer.Write((byte) StarPowerActivationType.RightmostNote);
        writer.Write((byte) GameMode.EliteDrums);
        writer.Write((byte) OpenLaneDisplayType.Never);

        // Highway orderings
        var fourLane = new DrumsHighwayItem[] {
            DrumsHighwayItem.Red, DrumsHighwayItem.Yellow,
            DrumsHighwayItem.Blue, DrumsHighwayItem.Green
        };
        writer.Write((byte) fourLane.Length);
        foreach (var item in fourLane) writer.Write((byte) item);

        writer.Write((byte) fourLane.Length);
        foreach (var item in fourLane) writer.Write((byte) item);

        var fiveLane = new DrumsHighwayItem[] {
            DrumsHighwayItem.Red, DrumsHighwayItem.Yellow,
            DrumsHighwayItem.Blue, DrumsHighwayItem.Orange,
            DrumsHighwayItem.Green
        };
        writer.Write((byte) fiveLane.Length);
        foreach (var item in fiveLane) writer.Write((byte) item);

        // RockMeterPreset (v9+, unified layout). No chart preference or
        // downchart target: those are v14+ fields.
        writer.Write(Guid.Empty);

        return ms.ToArray();
    }
}
