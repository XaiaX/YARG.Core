using System.Reflection;
using System.Text;
using NUnit.Framework;
using YARG.Core.Audio;
using YARG.Core.Song;

namespace YARG.Core.UnitTests.Audio;

[NonParallelizable]
public class DrumFilePrecedenceTests
{
    private const byte COMBINED_DRUMS = 10;
    private const byte NUMBERED_DRUMS = 20;
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "yarg-drum-audio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        GlobalAudioHandler.Close();
        RecordingAudioManager.RejectedPayload = null;
        GlobalAudioHandler.Initialize<RecordingAudioManager>();
    }

    [TearDown]
    public void TearDown()
    {
        GlobalAudioHandler.Close();
        Directory.Delete(_directory, true);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CombinedDrumsWithoutNumberedFilesStillLoad(bool packed)
    {
        var entry = CreateEntry(packed, ("drums.ogg", COMBINED_DRUMS));

        using var mixer = entry.LoadAudio(1, 1, false);

        Assert.That(mixer, Is.Not.Null);
        Assert.That(RecordingAudioManager.LastMixer.Accepted, Is.EqualTo(new[] { (SongStem.Drums1, COMBINED_DRUMS) }));
    }

    [TestCase(false, "drums_1.ogg", SongStem.Drums1)]
    [TestCase(true, "drums_1.ogg", SongStem.Drums1)]
    [TestCase(false, "drums_2.ogg", SongStem.Drums2)]
    [TestCase(true, "drums_2.ogg", SongStem.Drums2)]
    [TestCase(false, "DRUMS_4.WAV", SongStem.Drums4)]
    [TestCase(true, "DRUMS_4.WAV", SongStem.Drums4)]
    public void AnySupportedNumberedDrumFileSuppressesCombinedDrums(bool packed, string filename, SongStem stem)
    {
        var entry = CreateEntry(packed, ("drums.ogg", COMBINED_DRUMS), (filename, NUMBERED_DRUMS));

        using var mixer = entry.LoadAudio(1, 1, false);

        Assert.That(mixer, Is.Not.Null);
        Assert.That(RecordingAudioManager.LastMixer.Accepted, Is.EqualTo(new[] { (stem, NUMBERED_DRUMS) }));
        Assert.That(RecordingAudioManager.LastMixer.AttemptedPayloads, Does.Not.Contain(COMBINED_DRUMS));
    }

    [TestCase(false, "drums_2.flac")]
    [TestCase(true, "drums_2.flac")]
    [TestCase(false, "drums_5.ogg")]
    [TestCase(true, "drums_5.ogg")]
    public void UnsupportedNumberedFileDoesNotSuppressCombinedDrums(bool packed, string filename)
    {
        var entry = CreateEntry(packed, ("drums.ogg", COMBINED_DRUMS), (filename, NUMBERED_DRUMS));

        using var mixer = entry.LoadAudio(1, 1, false);

        Assert.That(mixer, Is.Not.Null);
        Assert.That(RecordingAudioManager.LastMixer.Accepted, Is.EqualTo(new[] { (SongStem.Drums1, COMBINED_DRUMS) }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void IgnoringNumberedStemDoesNotRevealCombinedDrums(bool packed)
    {
        var entry = CreateEntry(packed, ("song.ogg", (byte) 1), ("drums.ogg", COMBINED_DRUMS), ("drums_2.ogg", NUMBERED_DRUMS));

        using var mixer = entry.LoadAudio(1, 1, false, SongStem.Drums2);

        Assert.That(mixer, Is.Not.Null);
        Assert.That(RecordingAudioManager.LastMixer.Accepted, Is.EqualTo(new[] { (SongStem.Song, (byte) 1) }));
        Assert.That(RecordingAudioManager.LastMixer.AttemptedPayloads, Does.Not.Contain(COMBINED_DRUMS));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RejectedNumberedAudioDoesNotFallBackToCombinedDrums(bool packed)
    {
        var entry = CreateEntry(packed, ("song.ogg", (byte) 1), ("drums.ogg", COMBINED_DRUMS), ("drums_2.ogg", NUMBERED_DRUMS));
        RecordingAudioManager.RejectedPayload = NUMBERED_DRUMS;

        using var mixer = entry.LoadAudio(1, 1, false);

        Assert.That(mixer, Is.Not.Null);
        Assert.That(RecordingAudioManager.LastMixer.Accepted, Is.EqualTo(new[] { (SongStem.Song, (byte) 1) }));
        Assert.That(RecordingAudioManager.LastMixer.AttemptedPayloads, Does.Contain(NUMBERED_DRUMS));
        Assert.That(RecordingAudioManager.LastMixer.AttemptedPayloads, Does.Not.Contain(COMBINED_DRUMS));
    }

    private SongEntry CreateEntry(bool packed, params (string Name, byte Payload)[] files)
    {
        string location = _directory;
        Type entryType = typeof(UnpackedIniEntry);
        object?[] arguments = { location, DateTime.UnixEpoch, null, ChartFormat.Chart };
        if (packed)
        {
            location = Path.Combine(_directory, "fixture.sng");
            WriteSng(location, files);
            entryType = typeof(SngEntry);
            arguments = new object?[] { (uint) 1, location, DateTime.UnixEpoch, ChartFormat.Chart };
        }
        else
        {
            foreach (var file in files)
                File.WriteAllBytes(Path.Combine(location, file.Name), new[] { file.Payload });
        }

        // Audio loading is independent of chart scanning; construct only the entry under test.
        return (SongEntry) entryType.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single().Invoke(arguments);
    }

    private static void WriteSng(string path, (string Name, byte Payload)[] files)
    {
        using var output = new BinaryWriter(File.Create(path));
        output.Write(Encoding.ASCII.GetBytes("SNGPKG"));
        output.Write((uint) 1);
        output.Write(new byte[16]);
        output.Write((long) 8);
        output.Write((ulong) 0);
        long listingLength = 8 + files.Sum(file => 1 + Encoding.UTF8.GetByteCount(file.Name) + 16);
        long position = output.BaseStream.Position + 8 + listingLength;
        output.Write(listingLength);
        output.Write((ulong) files.Length);
        foreach (var file in files)
        {
            var name = Encoding.UTF8.GetBytes(file.Name);
            output.Write((byte) name.Length);
            output.Write(name);
            output.Write((long) 1);
            output.Write(position++);
        }
        foreach (var file in files)
            output.Write(file.Payload);
    }

    private sealed class RecordingAudioManager : AudioManager
    {
        public RecordingAudioManager() { }
        public static byte? RejectedPayload;
        public static RecordingMixer LastMixer = null!;
        protected internal override ReadOnlySpan<string> SupportedFormats => [];
        protected internal override StemMixer CreateMixer(string name, float speed, double volume, bool clampStemVolume, bool normalize) =>
            LastMixer = new RecordingMixer(this);
        protected internal override List<InputDeviceInfo> GetAllInputDevices() => [];
        protected internal override MicDevice? CreateInputDevice(InputDeviceInfo device) => null;
        protected internal override OutputChannel? CreateOutputChannel(int channelId) => null;
        protected internal override List<(int id, string name)> GetAllOutputDevices() => [];
        protected internal override int GetOutputChannelCount() => 0;
        protected internal override bool SetOutputDevice(string name) => false;
        protected internal override void SetMasterVolume(double volume) { }
        public override void LoadVenueSample(string name, byte[] sampleData, OutputChannel? outputChannel = null) { }
        public override void ClearVenueSamples() { }
        protected internal override void PlayMetronomeSoundEffectToChannel(MetronomeSample sample, MetronomePitch pitch, int channelId) { }
        protected override void SetBufferLength_Internal(int length) { }
    }

    private sealed class RecordingMixer(AudioManager manager) : StemMixer("file-precedence", manager, false)
    {
        public readonly List<(SongStem Stem, byte Payload)> Accepted = new();
        public readonly List<byte> AttemptedPayloads = new();
        private readonly List<Stream> _streams = new();
        public override event Action SongEnd { add => _songEnd += value; remove => _songEnd -= value; }
        public override OneShotChannel CreateOneShotChannel(int sampleStream, IReadOnlyList<double> scheduledPlays,
            double outputLeadTime = 0, OutputChannel? outputChannel = null) => throw new NotSupportedException();
        public override ToneChannel? CreateToneChannel(double volume, double fadeDuration) => null;
        protected override bool AddChannels_Internal(Stream stream, params StemInfo[] stemInfos)
        {
            var payload = (byte) stream.ReadByte();
            AttemptedPayloads.Add(payload);
            if (payload == RecordingAudioManager.RejectedPayload) return false;
            foreach (var info in stemInfos)
            {
                Accepted.Add((info.Stem, payload));
                _channels.Add(new RecordingStemChannel(_manager, info.Stem));
            }
            _streams.Add(stream);
            return true;
        }
        protected override void DisposeManagedResources()
        {
            foreach (var stream in _streams) stream.Dispose();
            foreach (var channel in _channels) channel.Dispose();
        }
        protected override int Play_Internal() => 0;
        protected override void FadeIn_Internal(double maxVolume, double duration) { }
        protected override void FadeOut_Internal(double duration) { }
        protected override int Pause_Internal() => 0;
        protected override double GetPosition_Internal() => 0;
        protected override double GetVolume_Internal() => 1;
        protected override void SetPosition_Internal(double position) { }
        protected override void SetVolume_Internal(double volume) { }
        protected override int GetSampleData_Internal(float[] buffer) => 0;
        protected override int GetFFTData_Internal(float[] buffer, int fftSize, bool complex) => 0;
        protected override int GetLevel_Internal(float[] level) => 0;
        protected override void SetPlaybackSpeed_Internal(float songSpeed, float syncAdjustment, bool shiftPitch) { }
        protected override bool RemoveChannel_Internal(SongStem stemToRemove) => false;
        protected override void SetBufferLength_Internal(int length) { }
        protected override void SetOutputChannel_Internal(OutputChannel? channel) { }
        protected override void SetOutputDevice_Internal(OutputDevice device) { }
    }

    private sealed class RecordingStemChannel(AudioManager manager, SongStem stem) : StemChannel(manager, stem, false)
    {
        protected override void SetWhammyPitch_Internal(float percent) { }
        protected override float GetWhammyPitch_Internal() => 0;
        protected override void SetPosition_Internal(double position) { }
        protected override void SetVolume_Internal(double newVolume) { }
        protected override void SetReverb_Internal(bool reverb) { }
    }
}