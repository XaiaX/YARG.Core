using System;
using System.Collections.Generic;
using System.IO;
using YARG.Core.Song.Cache;
using YARG.Core.Song.Supplements;
using MoonscraperChartEditor.Song.IO;
using Melanchall.DryWetMidi.Core;
using System.Text;
using YARG.Core.IO;
using YARG.Core.IO.Ini;
using YARG.Core.Audio;
using YARG.Core.Venue;
using System.Linq;
using YARG.Core.Logging;
using YARG.Core.Extensions;

namespace YARG.Core.Song
{
    internal sealed class UnpackedIniEntry : IniSubEntry
    {
        private readonly DateTime? _iniLastWrite;

        private FolderDrumFingerprint? _fingerprint;
        private bool _fingerprinted;
        private HashWrapper _baseHash;
        private sbyte _baseEliteTier;
        private string _baseEliteCharter = "";
        private bool _needsEliteMetadata;
        private string _upgradePath = "";
        private string _manifest = "";
        internal string EliteNode { get; private set; } = "";
        internal bool NeedsFingerprint => _needsEliteMetadata || !_fingerprinted && _chartFormat is ChartFormat.Mid or ChartFormat.Midi &&
            _parts.NativeEliteDrums == DifficultyMask.None &&
            (_parts.NativeFourLaneDrums != DifficultyMask.None || _parts.NativeFiveLaneDrums != DifficultyMask.None);
        internal bool HasFingerprint => _fingerprint != null;

        public override EntryType SubType => EntryType.Ini;

        internal override void Serialize(MemoryStream stream, CacheWriteIndices node)
        {
            stream.WriteByte((byte) _chartFormat);
            stream.Write(_chartLastWrite.ToBinary(), Endianness.Little);
            stream.Write(_iniLastWrite.HasValue);
            if (_iniLastWrite.HasValue)
            {
                stream.Write(_iniLastWrite.Value.ToBinary(), Endianness.Little);
            }
            base.Serialize(stream, node);
            if (!_fingerprinted) return;
            stream.WriteByte(FolderDrumFingerprint.VERSION);
            stream.Write(_fingerprint != null);
            if (_fingerprint == null) return;
            stream.Write(_fingerprint.Key);
            stream.Write(_fingerprint.Timing);
            stream.Write(_fingerprint.Drums);
            stream.Write(_fingerprint.Resolution, Endianness.Little);
            stream.Write(EliteNode);
            if (EliteNode.Length != 0)
            {
                _baseHash.Serialize(stream);
                stream.Write(_upgradePath);
                stream.Write(_manifest);
            }
            if (_needsEliteMetadata) return;
            stream.Write(HasEliteTierOverride);
            if (EliteNode.Length == 0) return;
            stream.WriteByte(unchecked((byte)_baseEliteTier));
            stream.Write(_baseEliteCharter);
        }

        public override StemMixer? LoadAudio(float speed, double volume, bool enableCensoring, params SongStem[] ignoreStems)
        {
            bool clampStemVolume = GlobalAudioHandler.CLAMPED_AUDIO_SOURCES.Contains(_metadata.Source.ToLowerInvariant());
            var mixer = GlobalAudioHandler.CreateMixer(ToString(), speed, volume, clampStemVolume: clampStemVolume,
                normalize: true);
            if (mixer == null)
            {
                YargLogger.LogError("Failed to create mixer!");
                return null;
            }
            var addedCleanStems = new HashSet<SongStem>();
            var subFiles = GetSubFiles();
            bool hasNumberedDrums = IniAudio.HasNumberedDrums(subFiles.Keys);
            if (enableCensoring)
            {
                foreach (var stem in IniAudio.SupportedCleanStems)
                {
                    var stemEnum = AudioHelpers.SupportedStems[stem];

                    if (ignoreStems.Contains(stemEnum))
                    {
                        continue;
                    }

                    if (TryLoadStem(stem, stemEnum, subFiles, mixer))
                    {
                        addedCleanStems.Add(stemEnum);
                    }
                }
            }

            foreach (var stem in IniAudio.SupportedStems)
            {
                var stemEnum = AudioHelpers.SupportedStems[stem];

                if (ignoreStems.Contains(stemEnum) || addedCleanStems.Contains(stemEnum) ||
                    stem == "drums" && hasNumberedDrums)
                {
                    continue;
                }
                TryLoadStem(stem, stemEnum, subFiles, mixer);
            }

            if (!enableCensoring)
            {
                foreach (var stem in IniAudio.SupportedExplicitStems)
                {
                    var stemEnum = AudioHelpers.SupportedStems[stem];

                    if (ignoreStems.Contains(stemEnum))
                    {
                        continue;
                    }
                    TryLoadStem(stem, stemEnum, subFiles, mixer);
                }
            }

            if (mixer.Channels.Count == 0)
            {
                YargLogger.LogError("Failed to add any stems!");
                mixer.Dispose();
                return null;
            }

            if (GlobalAudioHandler.LogMixerStatus)
            {
                YargLogger.LogFormatInfo("Loaded {0} stems", mixer.Channels.Count);
            }
            return mixer;
        }

        private static bool TryLoadStem(string stem, SongStem stemEnum, Dictionary<string, string> fileDictionary, StemMixer mixer)
        {
            foreach (var format in IniAudio.SupportedFormats)
            {
                var stemName = stem + format;
                if (fileDictionary.TryGetValue(stemName, out var file))
                {
                    var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
                    if (mixer.AddChannel(stream, stemEnum))
                    {
                        // No duplicates
                        return true;
                    }
                    stream.Dispose();
                    YargLogger.LogFormatError("Failed to load stem file {0}", file);
                }
            }

            return false;
        }

        public override StemMixer? LoadPreviewAudio(float speed, bool enableCensoring)
        {
            foreach (var filename in enableCensoring ? CLEAN_PREVIEW_FILES : PREVIEW_FILES)
            {
                var audioFile = Path.Combine(_location, filename);
                if (File.Exists(audioFile))
                {
                    return GlobalAudioHandler.LoadCustomFile(audioFile, speed, 0, true, SongStem.Preview);
                }
            }
            return LoadAudio(speed, 0, enableCensoring, SongStem.Crowd);
        }

        public override YARGImage? LoadAlbumData()
        {
            var subFiles = GetSubFiles();
            if (!string.IsNullOrEmpty(_cover) && subFiles.TryGetValue(_cover, out var cover))
            {
                var image = YARGImage.Load(cover);
                if (image != null)
                {
                    return image;
                }
                YargLogger.LogFormatError("Image at {0} failed to load", cover);
            }

            foreach (string albumName in ALBUMART_FILES)
            {
                if (subFiles.TryGetValue(albumName, out var file))
                {
                    var image = YARGImage.Load(file);
                    if (image != null)
                    {
                        return image;
                    }
                    YargLogger.LogFormatError("Image at {0} failed to load", file);
                }
            }
            return null;
        }

        public override BackgroundResult? LoadBackground(bool enableCensoring, bool excludeYarground = false)
        {
            var subFiles = GetSubFiles();
            string censorSuffix = enableCensoring ? CLEAN_BACKGROUND_SUFFIX : EXPLICIT_BACKGROUND_SUFFIX;
            if (subFiles.TryGetValue("bg.yarground", out var file) && !excludeYarground)
            {
                var stream = File.OpenRead(file);
                return new BackgroundResult(BackgroundType.Yarground, stream);
            }

            if (subFiles.TryGetValue(_video, out var video))
            {
                var stream = File.OpenRead(video);
                return new BackgroundResult(BackgroundType.Video, stream);
            }

            foreach (var stem in BACKGROUND_FILENAMES)
            {
                foreach (var format in VIDEO_EXTENSIONS)
                {
                    if (subFiles.TryGetValue(stem + censorSuffix + format, out file))
                    {
                        var stream = File.OpenRead(file);
                        return new BackgroundResult(BackgroundType.Video, stream);
                    }
                    if (subFiles.TryGetValue(stem + format, out file))
                    {
                        var stream = File.OpenRead(file);
                        return new BackgroundResult(BackgroundType.Video, stream);
                    }
                }
            }

            if (subFiles.TryGetValue(_background, out file) || TryGetRandomBackgroundImage(subFiles, enableCensoring, out file))
            {
                var image = YARGImage.Load(file!);
                if (image != null)
                {
                    return new BackgroundResult(image);
                }
            }
            return null;
        }

        #nullable disable
        public override FixedArray<byte> LoadMiloData()
        {
            var subFiles = GetSubFiles();
            foreach (var name in subFiles.Keys)
            {
                if (name.EndsWith(".milo_xbox") || name.EndsWith(".milo"))
                {
                    if (subFiles.TryGetValue(name, out var file) && File.Exists(file))
                    {
                        return FixedArray.LoadFile(file);
                    }
                }
            }

            return null;
        }
        // this is included for completeness, but please do not use this
        public override FixedArray<byte> LoadVocData()
        {
            var subFiles = GetSubFiles();
            foreach (var name in subFiles.Keys)
            {
                if (name.EndsWith(".voc"))
                {
                    if (subFiles.TryGetValue(name, out var file) && File.Exists(file))
                    {
                        return FixedArray.LoadFile(file);
                    }
                }
            }

            return null;
        }

        protected override FixedArray<byte> GetChartData(string filename)
        {
            string chartPath = Path.Combine(_location, filename);
            if (!AbridgedFileInfo.Validate(chartPath, in _chartLastWrite))
            {
                return null;
            }

            string iniPath = Path.Combine(_location, "song.ini");
            if (_iniLastWrite.HasValue)
            {
                if (!AbridgedFileInfo.Validate(iniPath, _iniLastWrite.Value) && File.Exists(iniPath))
                {
                    return null;
                }
            }
            else if (File.Exists(iniPath))
            {
                return null;
            }

            return FixedArray.LoadFile(chartPath);
        }
        #nullable restore

        private Dictionary<string, string> GetSubFiles()
        {
            Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(_location))
            {
                foreach (var file in Directory.EnumerateFiles(_location))
                {
                    files.Add(file[(_location.Length + 1)..].ToLower(), file);
                }
            }
            return files;
        }

        private UnpackedIniEntry(string directory, in DateTime chartLastWrite, in DateTime? iniLastWrite, in ChartFormat format)
            : base(directory, in chartLastWrite, format)
        {
            _iniLastWrite = iniLastWrite;
        }

        public static ScanExpected<UnpackedIniEntry> ProcessNewEntry(string directory, FileInfo chartInfo, ChartFormat format, FileInfo? iniFile, string defaultPlaylist)
        {
            IniModifierCollection iniModifiers;
            DateTime? iniLastWrite = default;
            if (iniFile != null)
            {
                iniModifiers = SongIniHandler.ReadSongIniFile(iniFile.FullName);
                iniLastWrite = AbridgedFileInfo.NormalizedLastWrite(iniFile);
            }
            else
            {
                iniModifiers = new();
            }

            var entry = new UnpackedIniEntry(directory, AbridgedFileInfo.NormalizedLastWrite(chartInfo), in iniLastWrite, format);
            entry._metadata.Playlist = defaultPlaylist;

            using var file = FixedArray.LoadFile(chartInfo.FullName);

            iniModifiers.Extract("song_update_key", out string key);
            var result = ScanChart(entry, file, iniModifiers);
            if (result == ScanResult.Success && entry.NeedsFingerprint)
            {
                entry._fingerprinted = true;
                try { entry._fingerprint = FolderDrumFingerprint.Capture(file, key?.Trim() ?? ""); }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    YargLogger.LogException(ex, $"Skipping drum fingerprint for {directory}");
                }
            }
            return result == ScanResult.Success ? entry : new ScanUnexpected(result);
        }

        internal void ApplyElite(FolderDrumIndex? index)
        {
            if (_fingerprint == null) return;
            string? node = index?.Resolve(_fingerprint);
            if (index != null && node != null && node == EliteNode && _manifest == index.Package.ManifestHash)
            {
                _upgradePath = index.Path;
                return;
            }

            if (EliteNode.Length != 0)
            {
                _hash = _baseHash;
                _parts.EliteDrums.Intensity = _baseEliteTier;
                _metadata.CharterEliteDrums = _baseEliteCharter;
                _parts.EliteDrums.Difficulties = DifficultyMask.None;
                _parts.NativeEliteDrums = DifficultyMask.None;
                _parts.EliteDrumsDownchart.Difficulties = DifficultyMask.None;
                EliteNode = _manifest = _upgradePath = "";
            }
            if (node == null || index == null) return;

            var asset = index.Asset(node);
            byte[] bytes = index.Package.ReadAsset(asset.Path);
            using var data = SupplementalAssetSource.ToFixedArray(bytes);
            var midi = YARGMidiFile.Load(data);
            if (midi.Resolution != _fingerprint.Resolution || midi.Format != 1) return;
            DifficultyMask elite = DifficultyMask.None;
            DifficultyMask downchart = DifficultyMask.None;
            bool found = false;
            while (midi.GetNextTrack(out ushort number, out var track))
            {
                if (!track.FindTrackName(out var name)) return;
                if (name.GetString(Encoding.ASCII) != "PART ELITE_DRUMS") continue;
                if (found || number == 1) return;
                found = true;
                (elite, downchart) = Midi_EliteDrums_Preparser.Parse(track);
            }
            if (elite == DifficultyMask.None) return;

            _baseHash = _hash;
            _baseEliteTier = _parts.EliteDrums.Intensity;
            _baseEliteCharter = _metadata.CharterEliteDrums;
            var dta = index.Metadata(node);
            if (!HasEliteTierOverride && dta.Intensities.EliteDrums >= 0)
                _parts.EliteDrums.Intensity = RBCONEntry.GetEliteIntensity(dta.Intensities.EliteDrums);
            if (string.IsNullOrEmpty(_baseEliteCharter) && dta.CharterEliteDrums.HasValue)
                _metadata.CharterEliteDrums = YARGDTAReader.DecodeString(dta.CharterEliteDrums.Value, dta.MetadataEncoding);

            _hash = HashWrapper.Hash(Encoding.ASCII.GetBytes($"folder-elite-v1/{_baseHash}/{asset.Sha256}"));
            _parts.EliteDrums.Difficulties = _parts.NativeEliteDrums = elite;
            _parts.EliteDrumsDownchart.Difficulties = downchart;
            EliteNode = node;
            _upgradePath = index.Path;
            _manifest = index.Package.ManifestHash;
        }

        internal bool AttachElite(MidiFile midi, FixedArray<byte> data)
        {
            if (EliteNode.Length == 0) return true;
            if (!ValidateForScan() || !HashWrapper.Hash(data.ReadOnlySpan).Equals(_baseHash)) return false;
            try
            {
                using var package = SupplementPackage.Open(_upgradePath);
                if (package.ManifestHash != _manifest) return false;
                using var stream = new MemoryStream(package.ReadAsset(EliteNode + RBProUpgrade.UPGRADES_MIDI_EXT));
                var upgrade = MidFileLoader.LoadMidiFile(stream);
                var track = upgrade.GetTrackChunks().Single(t => t.GetTrackName() == "PART ELITE_DRUMS");
                midi.Chunks.Add(track);
                return true;
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                YargLogger.LogException(ex, $"Cannot load Elite upgrade for {_location}");
                return false;
            }
        }

        internal override bool ValidateForScan()
        {
            string chart = Path.Combine(_location, CHART_FILE_TYPES[(int) _chartFormat].Filename);
            string ini = Path.Combine(_location, "song.ini");
            return AbridgedFileInfo.Validate(chart, _chartLastWrite) &&
                (_iniLastWrite.HasValue ? AbridgedFileInfo.Validate(ini, _iniLastWrite.Value) : !File.Exists(ini));
        }

        public static UnpackedIniEntry? TryDeserialize(string baseDirectory, ref FixedArrayStream stream, CacheReadStrings strings)
        {
            var entry = ForceDeserialize(baseDirectory, ref stream, strings);
            return entry.ValidateForScan() ? entry : null;
        }

        public static UnpackedIniEntry ForceDeserialize(string baseDirectory, ref FixedArrayStream stream, CacheReadStrings strings)
        {
            string directory = Path.Combine(baseDirectory, stream.ReadString());
            ref readonly var chart = ref CHART_FILE_TYPES[stream.ReadByte()];
            var chartLastWrite = DateTime.FromBinary(stream.Read<long>(Endianness.Little));
            DateTime? iniLastWrite = stream.ReadBoolean() ? DateTime.FromBinary(stream.Read<long>(Endianness.Little)) : default;
            var entry = new UnpackedIniEntry(directory, in chartLastWrite, in iniLastWrite, chart.Format);
            entry.Deserialize(ref stream, strings);
            if (stream.Remaining == 0 || stream.ReadByte() != FolderDrumFingerprint.VERSION) return entry;
            entry._fingerprinted = true;
            if (!stream.ReadBoolean()) return entry;
            entry._fingerprint = new FolderDrumFingerprint(stream.ReadString(), stream.ReadString(),
                stream.ReadString(), stream.Read<ushort>(Endianness.Little));
            entry.EliteNode = stream.ReadString();
            if (entry.EliteNode.Length != 0)
            {
                entry._baseHash = HashWrapper.Deserialize(ref stream);
                entry._upgradePath = stream.ReadString();
                entry._manifest = stream.ReadString();
            }
            // Earlier fingerprint records only stored the tier inherited from the folder.
            entry._needsEliteMetadata = stream.Remaining == 0;
            if (!entry._needsEliteMetadata) entry.HasEliteTierOverride = stream.ReadBoolean();
            if (entry.EliteNode.Length != 0)
            {
                entry._baseEliteTier = entry._needsEliteMetadata ? entry._parts.EliteDrums.Intensity : unchecked((sbyte)stream.ReadByte());
                entry._baseEliteCharter = entry._needsEliteMetadata ? entry._metadata.CharterEliteDrums : stream.ReadString();
            }
            return entry;
        }
    }
}
