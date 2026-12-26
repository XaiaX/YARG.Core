using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using YARG.Core.IO;
using YARG.Core.Logging;
using YARG.Core.Song.Cache;

namespace YARG.Core.Song.Supplements
{
    internal sealed class FolderDrumFingerprint
    {
        internal const byte VERSION = 1;
        private static readonly byte[] DRUMS = Encoding.ASCII.GetBytes("PART DRUMS");
        private static readonly byte[] ELITE = Encoding.ASCII.GetBytes("PART ELITE_DRUMS");
        internal readonly string Key;
        internal readonly string Timing;
        internal readonly string Drums;
        internal readonly ushort Resolution;

        internal FolderDrumFingerprint(string key, string timing, string drums, ushort resolution)
        {
            Key = key;
            Timing = timing;
            Drums = drums;
            Resolution = resolution;
        }

        internal static FolderDrumFingerprint? Capture(FixedArray<byte> data, string key)
        {
            var file = YARGMidiFile.Load(data);
            if (file.Format != 1 || file.Resolution == 0 || file.Resolution > short.MaxValue) return null;
            string? timing = null;
            string? drums = null;
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);
            using var hash = SHA256.Create();
            string Digest()
            {
                byte[] digest = hash.ComputeHash(buffer.GetBuffer(), 0, (int) buffer.Length);
                return BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();
            }
            while (file.GetNextTrack(out ushort number, out var track))
            {
                if (!track.FindTrackName(out var name)) return null;
                if (name.Span.SequenceEqual(ELITE)) return null;
                if (number == 1)
                {
                    writer.Write(file.Resolution);
                    var stats = new MidiStats();
                    while (track.ParseEvent(ref stats))
                    {
                        if (stats.Type != MidiEventType.Tempo && stats.Type != MidiEventType.Time_Sig) continue;
                        var bytes = track.ExtractTextOrSysEx().Span;
                        writer.Write(stats.Position);
                        writer.Write((byte) stats.Type);
                        if (stats.Type == MidiEventType.Tempo)
                        {
                            if (bytes.Length != 3) return null;
                            writer.Write((long) ((bytes[0] << 16) | (bytes[1] << 8) | bytes[2]));
                        }
                        else
                        {
                            if (bytes.Length != 4 || bytes[1] > 7) return null;
                            writer.Write(bytes[0]);
                            writer.Write((byte) (1 << bytes[1]));
                        }
                    }
                    timing = Digest();
                }
                if (!name.Span.SequenceEqual(DRUMS)) continue;
                if (number == 1 || drums != null) return null;
                buffer.SetLength(0);
                writer.Write(file.Resolution);
                if (!WriteGems(track, writer)) return null;
                drums = Digest();
            }
            return timing == null || drums == null ? null : new FolderDrumFingerprint(key, timing, drums, file.Resolution);
        }

        private static bool WriteGems(YARGMidiTrack track, BinaryWriter writer)
        {
            var stats = new MidiStats();
            var note = new MidiNote();
            var chord = new List<byte>();
            long tick = -1;
            bool regular = false;
            void Flush()
            {
                chord.Sort();
                foreach (byte pitch in chord)
                {
                    writer.Write(tick);
                    writer.Write(pitch);
                }
                chord.Clear();
            }
            while (track.ParseEvent(ref stats))
            {
                if (stats.Type != MidiEventType.Note_On) continue;
                track.ExtractMidiNote(ref note);
                if (note.Velocity == 0) continue;
                if (note.Value != 95)
                {
                    if (note.Value < 60 || note.Value > 100 || (note.Value - 60) % 12 > 4) continue;
                    regular = true;
                }
                if (stats.Position != tick)
                {
                    Flush();
                    tick = stats.Position;
                }
                chord.Add(note.Value);
            }
            Flush();
            return regular;
        }
    }

    internal sealed class FolderDrumIndex
    {
        private readonly Dictionary<(string Timing, string Drums), string?> _nodes = new();
        private readonly Dictionary<string, SupplementAsset> _assets = new(StringComparer.Ordinal);
        internal readonly SupplementPackage Package;
        internal readonly string Path;

        private readonly UnpackedCONUpgradeGroup _group;

        internal FolderDrumIndex(string path, SupplementPackage package, UnpackedCONUpgradeGroup group)
        {
            _group = group;
            Path = path;
            Package = package;
            foreach (string node in package.Definitions)
            {
                if (!package.TryGetAsset(node + RBProUpgrade.UPGRADES_MIDI_EXT, out var asset) ||
                    asset.EliteDrumMatchV1 == null) continue;
                _assets[node] = asset;
                foreach (var reference in asset.EliteDrumMatchV1.Groups())
                foreach (string drums in reference.Drums)
                {
                    var key = (reference.Timing, drums);
                    if (!_nodes.TryGetValue(key, out string? previous)) _nodes.Add(key, node);
                    else if (previous != null && _assets[previous].Sha256 != asset.Sha256) _nodes[key] = null;
                }
            }
        }

        internal DTAEntry Metadata(string node) => DTAEntry.Create(node, _group.Upgrades[node].Container);

        internal bool IsEmpty => _assets.Count == 0;
        internal SupplementAsset Asset(string node) => _assets[node];

        internal string? Resolve(FolderDrumFingerprint signature)
        {
            if (signature.Key.Length != 0)
            {
                if (_assets.TryGetValue(signature.Key, out var asset) &&
                    asset.EliteDrumMatchV1!.Groups().Any(group => group.Timing == signature.Timing)) return signature.Key;
                YargLogger.LogFormatWarning("Unknown or incompatible song_update_key '{0}'", signature.Key);
                return null;
            }
            return _nodes.TryGetValue((signature.Timing, signature.Drums), out string? node) ? node : null;
        }
    }
}
