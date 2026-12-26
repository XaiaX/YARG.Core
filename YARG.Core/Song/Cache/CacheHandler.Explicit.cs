// pattern: Mixed (needs refactoring)
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Security.Cryptography;
using Newtonsoft.Json;
using YARG.Core.IO;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Song.Supplements;

namespace YARG.Core.Song.Cache
{
    public partial class CacheHandler
    {
        private const int EXPLICIT_VERSION = 3;
        private SongSourceConfiguration? explicitSources;
        private readonly List<BaseDescriptor> baseDescriptors = new();
        private HashSet<string>? rebuildNodes;
        private ScanAssetCapture? scanAssets;
        private Inventory? appliedInventory;
        private RefreshCandidates? refresh;
        private LegacySongHashCache legacySongHashes = new();
        private readonly Dictionary<string, SupplementPackage> scanPackages = new(SongSourceConfiguration.PathComparer);
        private readonly HashSet<string> excludedSupplementRoots = new(SongSourceConfiguration.PathComparer);
        internal static Action<string>? ScanObservation;
        internal static Action? BeforeCacheCommit;
        internal static Action<string>? BeforeTemporaryDelete;

        private sealed class Dependency
        {
            public string Path = string.Empty;
            public long Length;
            public DateTime Modified;
            public static Dependency Capture(string path) => Capture(new FileInfo(path));
            public static Dependency Capture(FileInfo info)
            {
                return new Dependency { Path = info.FullName, Length = info.Exists ? info.Length : -1,
                    Modified = info.Exists ? AbridgedFileInfo.NormalizedLastWrite(info) : default };
            }
            public bool Matches(FileInfo info) => info.Exists
                ? Length == info.Length && Modified == AbridgedFileInfo.NormalizedLastWrite(info)
                : Length < 0;
            public bool Valid() => Matches(new FileInfo(Path));
        }
        private sealed class SourceSnapshot
        {
            [JsonIgnore] public string Label = string.Empty;
            public void Report(string phase, string file, int completed = 0, int total = 0) =>
                ReportSourceValidation(Label + ": " + phase, file, completed, total);
            public string Path = string.Empty;
            public byte[] Data = Array.Empty<byte>();
            public string? PackageManifest;
            public List<string> Nodes = new();
            public int DefinitionCount;
            public List<Dependency> Dependencies = new();
            public Dictionary<string, string> MidiHashes = new();
            public Dictionary<string, List<string>> NodeAssets = new();
            private bool PackageValid()
            {
                using var package = SupplementPackage.Open(Path);
                return package.ManifestHash == PackageManifest;
            }
            public bool ValidForNode(string node) => PackageManifest != null ? PackageValid() : string.IsNullOrEmpty(Path) ||
                (File.Exists(Path) && Data.SequenceEqual(File.ReadAllBytes(Path)) && Dependencies.Where(d =>
                    (NodeAssets.TryGetValue(node, out var assets) && assets.Contains(d.Path)) ||
                    System.IO.Path.GetFileName(d.Path) == node + RBProUpgrade.UPGRADES_MIDI_EXT ||
                    d.Path.StartsWith(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path)!, node) + System.IO.Path.DirectorySeparatorChar,
                        SongSourceConfiguration.PathComparer == StringComparer.OrdinalIgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)).All(d =>
                        d.Valid() && (!MidiHashes.TryGetValue(d.Path, out var hash) ||
                            File.Exists(d.Path) && Fingerprint(File.ReadAllBytes(d.Path)) == hash)));
        }

        // Shared by the validation and rebuild stages. Lazy values prevent concurrent
        // rebuilds of the same node from opening the same asset more than once.
        internal sealed class ScanAssetCapture
        {
            private readonly ConcurrentDictionary<string, Lazy<FileInfo>> _files = new(SongSourceConfiguration.PathComparer);
            private readonly ConcurrentDictionary<string, Lazy<byte[]>> _midis = new(SongSourceConfiguration.PathComparer);
            private readonly ConcurrentDictionary<string, Lazy<ScanResult?>> _moggs = new(SongSourceConfiguration.PathComparer);

            internal FileInfo FileMetadata(string path) => _files.GetOrAdd(path, p => new Lazy<FileInfo>(() =>
            {
                var info = new FileInfo(p);
                _ = info.Exists; // Populate the metadata before sharing the FileInfo.
                return info;
            })).Value;

            internal byte[] ReadMidi(string path) => _midis.GetOrAdd(path,
                p => new Lazy<byte[]>(() => File.ReadAllBytes(p))).Value;

            internal ScanResult? ReadMogg(string path, Func<Stream?> open) => _moggs.GetOrAdd(path,
                _ => new Lazy<ScanResult?>(() =>
                {
                    using var stream = open();
                    return stream == null ? null : RBCONEntry.ValidateMoggHeader(stream);
                })).Value;

            internal ScanResult? ReadLooseMogg(string path) =>
                ReadMogg(path, () => FileMetadata(path).Exists ? File.OpenRead(path) : null);
        }

        private sealed class RefreshCandidates
        {
            public readonly ConcurrentDictionary<string, IniSubEntry> Ini = new(SongSourceConfiguration.PathComparer);
            public readonly ConcurrentDictionary<string, CachedCONEntryGroup> Groups = new(SongSourceConfiguration.PathComparer);
            public readonly ConcurrentBag<BaseDescriptor> Packed = new();
            public readonly Dictionary<string, BaseDescriptor> Bases;

            public RefreshCandidates(Inventory prior)
            {
                Bases = prior.Bases.ToDictionary(b => b.Root, SongSourceConfiguration.PathComparer);
            }
        }

        private unsafe void ReadRefreshCandidates(FixedArray<byte> data, Inventory prior)
        {
            refresh = new RefreshCandidates(prior);
            var stream = data.ToValueStream();
            var strings = new CacheReadStrings(&stream);
            // Source groups are reconstructed from the current selections after discovery.
            for (int i = 0; i < 3; i++)
                foreach (var ignored in new CacheLoopable(&stream)) { }
            Parallel.ForEach(new CacheLoopable(&stream), node => QuickReadIniDirectory(node.Slice, strings));
            Parallel.ForEach(new CacheLoopable(&stream), node => QuickReadCONGroup(node.Slice, strings));
        }

        private bool TryReuseIni(string path, IniEntryGroup group)
        {
            if (refresh == null || !refresh.Ini.TryGetValue(path, out var entry) || !entry.ValidateForScan()) return false;
            if (entry is UnpackedIniEntry folder && folder.NeedsFingerprint &&
                SupplementalAssetSource.IsPackage(explicitSources!.UpgradesDtaPath)) return false;
            group.AddEntry(entry);
            if (entry is SngEntry) AddEntry(entry);
            return true;
        }

        private int ApplyFolderUpgrades(SourceSnapshot source, HashSet<string> matched, bool partial)
        {
            var folders = iniGroups.SelectMany(group => group.CachedEntries).OfType<UnpackedIniEntry>();
            FolderDrumIndex? index = null;
            int count = 0;
            foreach (var folder in folders)
            {
                if (source.PackageManifest != null && (folder.HasFingerprint || folder.NeedsFingerprint))
                {
                    index ??= new FolderDrumIndex(source.Path, scanPackages[source.Path],
                        unpackedUpgradeGroups.Single(g => SongSourceConfiguration.PathComparer.Equals(g.DtaPath, source.Path)));
                    if (folder.NeedsFingerprint && !index.IsEmpty)
                        throw new FullScanRequiredException("Scan Songs to index existing MIDI folders before applying upgrades.");
                }
                var previous = folder.Hash;
                var tier = folder[Instrument.EliteDrums].Intensity;
                var charter = folder.CharterEliteDrums;
                folder.ApplyElite(index);
                if (folder.EliteNode.Length != 0) matched.Add(folder.EliteNode);
                if (!previous.Equals(folder.Hash) || tier != folder[Instrument.EliteDrums].Intensity ||
                    charter != folder.CharterEliteDrums) count++;
                if (!partial) AddEntry(folder);
            }
            return count;
        }

        private bool DeferPackedGroup(FileInfo file, string playlist)
        {
            if (refresh == null || !refresh.Bases.TryGetValue(file.FullName, out var descriptor) ||
                descriptor.Type != CONEntryGroup.CONEntryType.PackedCONEntry || descriptor.Listings == null ||
                descriptor.Playlist != playlist || !descriptor.Identity.Matches(file) ||
                !refresh.Groups.ContainsKey(file.FullName)) return false;
            refresh.Packed.Add(descriptor);
            return true;
        }

        private void InvalidateSource(SourceSnapshot previous, SourceSnapshot current, HashSet<string> invalid)
        {
            if (previous.Path != current.Path || previous.PackageManifest != current.PackageManifest ||
                !previous.Data.SequenceEqual(current.Data))
            {
                invalid.UnionWith(previous.Nodes);
                invalid.UnionWith(current.Nodes);
                return;
            }

            var changed = new HashSet<string>(SongSourceConfiguration.PathComparer);
            foreach (var asset in previous.Dependencies)
            {
                if (!asset.Matches(scanAssets!.FileMetadata(asset.Path))) changed.Add(asset.Path);
            }
            foreach (var midi in current.MidiHashes)
            {
                if (!previous.MidiHashes.TryGetValue(midi.Key, out var hash) || hash != midi.Value)
                    changed.Add(midi.Key);
            }
            foreach (var path in previous.MidiHashes.Keys)
                if (!current.MidiHashes.ContainsKey(path)) changed.Add(path);
            if (changed.Count == 0) return;

            string root = Path.GetDirectoryName(current.Path)!;
            foreach (var node in current.Nodes)
            {
                if (changed.Contains(Path.Combine(root, node + RBProUpgrade.UPGRADES_MIDI_EXT)) ||
                    changed.Contains(Path.Combine(root, node, node + "_update.mid")) ||
                    (previous.NodeAssets.TryGetValue(node, out var assets) && assets.Any(changed.Contains)))
                    invalid.Add(node);
            }
        }

        private void RestoreGroups(Inventory prior, Inventory next)
        {
            var candidates = refresh!;
            var invalid = new HashSet<string>();
            InvalidateSource(prior.Updates, next.Updates, invalid);
            InvalidateSource(prior.Upgrades, next.Upgrades, invalid);
            Parallel.ForEach(candidates.Packed, descriptor =>
            {
                var cached = candidates.Groups[descriptor.Root];
                if (descriptor.EntryCount != cached.EffectiveEntries.Count() || descriptor.Nodes.Any(invalid.Contains))
                {
                    var group = CreateCONGroup(scanAssets!.FileMetadata(descriptor.Root), descriptor.Playlist).Entries;
                    if (group == null) throw new IOException("Cannot reopen changed song group " + descriptor.Root);
                    cached.CopyEntriesTo(group, invalid);
                    return;
                }
                foreach (var entry in cached.EffectiveEntries)
                {
                    var mods = GetCONMod(entry.NodeName);
                    entry.UpdateInfo(mods.UpdateDirectoryAndDtaLastWrite, mods.UpdateMidiLastWrite, mods.Upgrade, mods.UpdateLayers.ToArray());
                    AddEntry(entry);
                }
                lock (conEntryGroups) conEntryGroups.Add(cached);
                lock (baseDescriptors) baseDescriptors.Add(descriptor);
            });

            foreach (var group in conEntryGroups)
            {
                if (group.Type == CONEntryGroup.CONEntryType.PackedCONEntry ||
                    !candidates.Groups.TryGetValue(group.Root.FullName, out var cached)) continue;
                var descriptor = candidates.Bases[group.Root.FullName];
                if (descriptor.Type != group.Type || descriptor.Playlist != group.DefaultPlaylist ||
                    !descriptor.Identity.Matches(scanAssets!.FileMetadata(descriptor.Identity.Path))) continue;
                var stale = new HashSet<string>();
                foreach (var entry in cached.EffectiveEntries)
                {
                    if (!descriptor.EffectiveFiles.TryGetValue(entry.AssetSubName, out var files) ||
                        files.Any(d => !d.Matches(scanAssets!.FileMetadata(d.Path))))
                        stale.Add(entry.NodeName);
                }
                foreach (string name in stale) cached.RemoveEntries(name);
                cached.CopyEntriesTo(group, invalid);
            }
            refresh = null;
        }

        private sealed class BaseDescriptor
        {
            public string Root = string.Empty;
            public int EntryCount;
            public string Playlist = string.Empty;
            public CONEntryGroup.CONEntryType Type;
            public Dependency Identity = new();
            public List<string> Nodes = new();
            public Dictionary<string, List<Dependency>> Midi = new();
            public Dictionary<string, Dependency[]> EffectiveFiles = new();
            public List<CONFileListing>? Listings;
        }
        private sealed class Inventory
        {
            public int Version = EXPLICIT_VERSION;
            public bool FullPlaylists;
            public string PayloadHash = string.Empty;
            public string? LegacySongHashes;
            public List<string> Roots = new();
            public List<BaseDescriptor> Bases = new();
            public List<string> ExcludedRoots = new();
            public SourceSnapshot Updates = new();
            public SourceSnapshot Upgrades = new();
        }
        private sealed class ExplicitEntryException : Exception
        {
            public ExplicitEntryException(string message) : base(message) { }
        }
        private sealed class FullScanRequiredException : Exception
        {
            public FullScanRequiredException(string message) : base(message) { }
        }

        private bool IsSupplementDirectory(string directory)
        {
            if (explicitSources == null) return false;
            if (excludedSupplementRoots.Contains(directory)) return true;
            return new[] { explicitSources.UpdatesDtaPath, explicitSources.UpgradesDtaPath }
                .Where(p => p.Length > 0 && !SupplementalAssetSource.IsPackage(p)).Any(p => SongSourceConfiguration.PathComparer.Equals(Path.GetDirectoryName(p), directory));
        }

        private void RecordDescriptor(CONEntryGroup group)
        {
            if (explicitSources == null || rebuildNodes != null) return;
            string identity = group.Type == CONEntryGroup.CONEntryType.PackedCONEntry ? group.Root.FullName : Path.Combine(group.Root.FullName, CONEntryGroup.SONGS_DTA);
            var descriptor = new BaseDescriptor { Root = group.Root.FullName,
                Type = group.Type, Playlist = group.DefaultPlaylist, Identity = Dependency.Capture(scanAssets!.FileMetadata(identity)),
                EntryCount = group.Sum(n => n.Value.Count), Nodes = group.Select(n => n.Key).ToList(), Listings = (group as PackedCONEntryGroup)?.Listings };
            if (group.Type != CONEntryGroup.CONEntryType.PackedCONEntry)
            {
                foreach (var node in group)
                {
                    var dependencies = new List<Dependency>();
                    foreach (var container in node.Value)
                    {
                        var dta = DTAEntry.Create(node.Key, container);
                        if (dta.Location == null) continue;
                        string relative = dta.Location.StartsWith("songs/", StringComparison.Ordinal) ? dta.Location.Substring(6) : dta.Location;
                        dependencies.Add(Dependency.Capture(scanAssets!.FileMetadata(Path.Combine(group.Root.FullName, relative +
                            (group.Type == CONEntryGroup.CONEntryType.UnpackedPKGEntry ? ".mid.edat" : ".mid")))));
                    }
                    descriptor.Midi[node.Key] = dependencies;
                }
                string extension = group.Type == CONEntryGroup.CONEntryType.UnpackedPKGEntry ? ".mid.edat" : ".mid";
                foreach (var entry in group.EffectiveEntries)
                {
                    string name = entry.AssetSubName;
                    string prefix = Path.Combine(descriptor.Root, name, name);
                    descriptor.EffectiveFiles[name] = new[]
                    {
                        Dependency.Capture(scanAssets!.FileMetadata(prefix + extension)),
                        Dependency.Capture(scanAssets!.FileMetadata(prefix + ".mogg"))
                    };
                }
            }
            lock (baseDescriptors) baseDescriptors.Add(descriptor);
        }

        private SourceSnapshot LoadExplicitSource(string path, bool updates, HashSet<string> installedNodes, SourceSnapshot? applied = null)
        {
            var snapshot = new SourceSnapshot { Path = path, Label = updates ? "Updates" : "Upgrades" };
            if (path.Length == 0) return snapshot;
            bool packaged = SupplementalAssetSource.IsPackage(path);
            if (!packaged && !string.Equals(Path.GetExtension(path), ".dta", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Select a .dta or .yargup file for " + (updates ? "Updates." : "Upgrades."));
            var package = packaged ? SupplementPackage.Open(path) : null;
            if (package != null && package.Kind != (updates ? SupplementSourceKind.Updates : SupplementSourceKind.Upgrades))
            {
                package.Dispose();
                throw new IOException("Package source kind does not match the selected " + (updates ? "Updates" : "Upgrades") + " slot.");
            }
            if (package != null) scanPackages.Add(path, package);
            snapshot.PackageManifest = package?.ManifestHash;
            if (applied?.PackageManifest != null && applied.PackageManifest != snapshot.PackageManifest)
                throw new IOException("Applied package changed. Scan its source again.");
            snapshot.Report("Reading source definitions...", path);
            snapshot.Data = package?.DtaBytes ?? File.ReadAllBytes(path);
            if (applied != null)
            {
                if (package == null && !applied.Data.SequenceEqual(snapshot.Data))
                    throw new IOException("Applied " + snapshot.Label + " source changed. Scan its source again.");
                snapshot.Dependencies = applied.Dependencies;
                snapshot.MidiHashes = applied.MidiHashes;
                snapshot.NodeAssets = applied.NodeAssets;
                int checkedCount = 0;
                foreach (var dependency in applied.Dependencies)
                {
                    snapshot.Report("Checking applied source dependencies...", dependency.Path, checkedCount++, applied.Dependencies.Count);
                    var current = Dependency.Capture(scanAssets!.FileMetadata(dependency.Path));
                    if (current.Length != dependency.Length || current.Modified != dependency.Modified)
                        throw new IOException("Applied " + snapshot.Label + " source changed. Scan its source again: " + dependency.Path);
                }
            }

            var recorded = new HashSet<string>(snapshot.Dependencies.Select(d => d.Path), SongSourceConfiguration.PathComparer);
            Dependency CaptureAsset(string assetPath)
            {
                var dependency = Dependency.Capture(scanAssets!.FileMetadata(assetPath));
                if (applied == null && recorded.Add(dependency.Path)) snapshot.Dependencies.Add(dependency);
                return dependency;
            }

            DateTime? CaptureUpdateMidi(string node)
            {
                if (!installedNodes.Contains(node)) return null;
                string assetPath = Path.Combine(Path.GetDirectoryName(path)!, node, node + "_update.mid");
                var dependency = CaptureAsset(assetPath);
                return dependency.Length < 0 ? null : dependency.Modified;
            }

            string definition = System.Text.Encoding.UTF8.GetString(snapshot.Data).TrimStart('\uFEFF');
            string uncommented = string.Join("\n", definition.Replace('\r', '\n').Split('\n').Select(line => line.Split(';')[0]));
            if (string.IsNullOrWhiteSpace(uncommented)) return snapshot;
            if (!uncommented.TrimStart().StartsWith("(", StringComparison.Ordinal)) throw new IOException("Invalid DTA definition: " + path);
            ValidateDefinition(definition, path);
            // Parsing is performed by the existing production DTA readers and entry constructors.
            if (updates)
            {
                if (!CONUpdateGroup.Create(Path.GetDirectoryName(path)!, scanAssets!.FileMetadata(path), out var group, snapshot.Data, package, CaptureUpdateMidi))
                    throw new IOException("Cannot parse Updates DTA: " + path);
                group.ExplicitSource = true;
                updateGroups.Add(group);
                snapshot.Nodes.AddRange(group.Updates.Keys);
                snapshot.DefinitionCount = group.Updates.Values.Sum(node => node.Containers.Count);
                if (package == null && applied == null)
                {
                    var matched = snapshot.Nodes.Where(installedNodes.Contains).ToArray();
                    for (int i = 0; i < matched.Length; i++)
                    {
                        string node = matched[i];
                        string directory = Path.Combine(Path.GetDirectoryName(path)!, node);
                        snapshot.Report("Finding source assets...", directory, i, matched.Length);
                        CaptureAsset(Path.Combine(directory, node + "_update.mogg"));
                        CaptureAsset(Path.Combine(directory, node + ".voc"));
                        CaptureAsset(Path.Combine(directory, "gen", node + "_keep.png_xbox"));
                        CaptureAsset(Path.Combine(directory, "gen", node + ".milo_xbox"));
                    }
                }
            }
            else
            {
                var group = UnpackedCONUpgradeGroup.CreateExplicit(scanAssets!.FileMetadata(path), snapshot.Data, package,
                    midiPath =>
                    {
                        var dependency = CaptureAsset(midiPath);
                        return dependency.Length < 0 ? null : dependency.Modified;
                    });
                unpackedUpgradeGroups.Add(group);
                snapshot.Nodes.AddRange(group.Upgrades.Keys);
                snapshot.DefinitionCount = group.DefinitionCount;
            }

            if (applied == null) ValidateSelectedAssets(snapshot, snapshot.Dependencies, captureMidiHashes: true);
            return snapshot;
        }

        /// <summary>Runs an explicit-source transaction. Partial scopes never discover base songs.</summary>
        public static SongScanResult RunScan(SongScanScope scope, SongSourceConfiguration sources,
            bool tryQuickScan, string cacheLocation, string badSongsLocation, bool fullDirectoryPlaylists, bool deferCommit = false)
        {
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            if (!Enum.IsDefined(typeof(SongScanScope), scope)) throw new ArgumentOutOfRangeException(nameof(scope));
            bool partial = scope == SongScanScope.Updates || scope == SongScanScope.Upgrades;
            string? payload = null;
            string? candidate = null;
            GlobalAudioHandler.LogMixerStatus = false;
            try
            {
                _progress = default;
                ClearSourceValidation();
                Inventory? prior = null;
                byte[]? previousPayload = null;
                {
                    try
                    {
                        using var input = new BinaryReader(File.OpenRead(cacheLocation));
                        if (input.ReadString() != "YARG explicit sources" || input.ReadInt32() != EXPLICIT_VERSION)
                            throw new InvalidDataException();
                        prior = JsonConvert.DeserializeObject<Inventory>(input.ReadString());
                        int size = input.ReadInt32();
                        previousPayload = input.ReadBytes(size);
                        if (previousPayload.Length != size || input.BaseStream.Position != input.BaseStream.Length ||
                            prior == null || prior.PayloadHash != Fingerprint(previousPayload) || prior.Version != EXPLICIT_VERSION || prior.FullPlaylists != fullDirectoryPlaylists ||
                            !sources.SongFolders.SequenceEqual(prior.Roots, SongSourceConfiguration.PathComparer))
                            throw new InvalidDataException();
                    }
                    catch
                    {
                        if (partial) throw new FullScanRequiredException("A complete compatible song inventory is required. Run Scan All.");
                        prior = null;
                    }
                }
                if (prior != null)
                {
                    prior.Updates.Label = "Updates";
                    prior.Upgrades.Label = "Upgrades";
                }
                // Startup trusts the applied inventory. External edits are picked up by
                // explicit scans; per-song validation still guards playback of stale assets.
                if (tryQuickScan && !partial && prior != null &&
                    SongSourceConfiguration.PathComparer.Equals(sources.UpdatesDtaPath, prior.Updates.Path) &&
                    SongSourceConfiguration.PathComparer.Equals(sources.UpgradesDtaPath, prior.Upgrades.Path))
                {
                    using var quick = new CacheHandler(sources.SongFolders.ToList(), false) { explicitSources = sources, appliedInventory = prior };
                    using var data = LoadCacheToMemory(previousPayload!, fullDirectoryPlaylists, false);
                    if (data == null) throw new FullScanRequiredException("Invalid effective cache. Run Scan All.");
                    quick.Deserialize_Quick(data);
                    AttachValidation(quick.cache, prior);
                    return new SongScanResult(SongScanStatus.Success, quick.cache, string.Empty, sources,
                        updatesDefinitionCount: prior.Updates.DefinitionCount, upgradesDefinitionCount: prior.Upgrades.DefinitionCount);
                }
                var applied = partial && prior != null ? new SongSourceConfiguration(sources.SongFolders,
                    scope == SongScanScope.Updates ? sources.UpdatesDtaPath : prior.Updates.Path,
                    scope == SongScanScope.Upgrades ? sources.UpgradesDtaPath : prior.Upgrades.Path) : sources;
                using var handler = new CacheHandler(applied.SongFolders.ToList(), false) { explicitSources = applied, appliedInventory = prior, scanAssets = new ScanAssetCapture() };
                handler.legacySongHashes = LegacySongHashCache.Import(prior?.LegacySongHashes);
                var next = new Inventory { Roots = applied.SongFolders.ToList(), FullPlaylists = fullDirectoryPlaylists };
                if (prior != null) next.ExcludedRoots.AddRange(prior.ExcludedRoots);
                foreach (string path in new[] { applied.UpdatesDtaPath, applied.UpgradesDtaPath })
                    if (path.Length > 0 && !SupplementalAssetSource.IsPackage(path) && !next.ExcludedRoots.Contains(Path.GetDirectoryName(path)!)) next.ExcludedRoots.Add(Path.GetDirectoryName(path)!);
                handler.excludedSupplementRoots.UnionWith(next.ExcludedRoots);
                // Match against discovered base definitions, including songs an update could make playable.
                if (!partial)
                {
                    _progress.Stage = ScanStage.LoadingSongs;
                    if (prior != null)
                    {
                        using var data = LoadCacheToMemory(previousPayload!, fullDirectoryPlaylists, false);
                        if (data != null) handler.ReadRefreshCandidates(data, prior);
                    }
                    handler.DiscoverEntries(fullDirectoryPlaylists);
                }
                var installedNodes = new HashSet<string>(partial
                    ? prior!.Bases.SelectMany(b => b.Nodes)
                    : handler.conEntryGroups.SelectMany(group => group.Select(node => node.Key)));
                if (handler.refresh != null)
                    installedNodes.UnionWith(handler.refresh.Packed.SelectMany(b => b.Nodes));
                next.Updates = handler.LoadExplicitSource(applied.UpdatesDtaPath, true, installedNodes,
                    partial && scope == SongScanScope.Upgrades ? prior!.Updates : null);
                next.Upgrades = handler.LoadExplicitSource(applied.UpgradesDtaPath, false, installedNodes,
                    partial && scope == SongScanScope.Updates ? prior!.Upgrades : null);
                var matchedFolders = new HashSet<string>();
                int affected = 0;
                if (partial && prior != null)
                {
                    handler.rebuildNodes = new HashSet<string>((scope == SongScanScope.Updates ? prior.Updates.Nodes : prior.Upgrades.Nodes)
                        .Concat(scope == SongScanScope.Updates ? next.Updates.Nodes : next.Upgrades.Nodes));
                    using var data = LoadCacheToMemory(previousPayload!, fullDirectoryPlaylists, false);
                    if (data == null) throw new FullScanRequiredException("Invalid effective cache. Run Scan All.");
                    handler.Deserialize_Quick(data);
                    // Modifications are constructed lazily from the effective source groups, never cached metadata.
                    var retainedGroups = handler.conEntryGroups.ToArray();
                    handler.conEntryGroups.Clear();
                    foreach (var descriptor in prior.Bases)
                    {
                        var cached = retainedGroups.FirstOrDefault(g => SongSourceConfiguration.PathComparer.Equals(g.Root.FullName, descriptor.Root));
                        if (!descriptor.Nodes.Any(handler.rebuildNodes.Contains))
                        {
                            if (cached != null) handler.conEntryGroups.Add(cached);
                            continue;
                        }
                        bool Changed(Dependency dependency) => !dependency.Matches(handler.scanAssets!.FileMetadata(dependency.Path));
                        if (Changed(descriptor.Identity) || descriptor.Midi.Where(p => handler.rebuildNodes.Contains(p.Key))
                            .SelectMany(p => p.Value).Any(Changed))
                            throw new FullScanRequiredException("An affected base package changed or disappeared. Run Scan All.");
                        CONEntryGroup? group;
                        if (descriptor.Type == CONEntryGroup.CONEntryType.PackedCONEntry)
                            group = handler.CreateCONGroup(handler.scanAssets!.FileMetadata(descriptor.Root), descriptor.Playlist).Entries;
                        else
                        {
                            ScanObservation?.Invoke("base:" + descriptor.Root);
                            bool ok = descriptor.Type == CONEntryGroup.CONEntryType.UnpackedPKGEntry
                                ? UnpackedPKGEntryGroup.Create(descriptor.Root, handler.scanAssets!.FileMetadata(descriptor.Identity.Path), descriptor.Playlist, out group!)
                                : UnpackedCONEntryGroup.Create(descriptor.Root, handler.scanAssets!.FileMetadata(descriptor.Identity.Path), descriptor.Playlist, out group!);
                            if (ok) handler.conEntryGroups.Add(group!);
                        }
                        if (group == null) throw new FullScanRequiredException("An affected base package cannot be opened. Run Scan All.");
                        cached?.CopyEntriesTo(group, handler.rebuildNodes);
                        affected += group.Where(n => handler.rebuildNodes.Contains(n.Key)).Sum(n => n.Value.Count);
                    }
                    if (scope == SongScanScope.Upgrades)
                    {
                        affected += handler.ApplyFolderUpgrades(next.Upgrades, matchedFolders, true);
                    }
                    else
                    {
                        foreach (var folder in handler.iniGroups.SelectMany(g => g.CachedEntries).OfType<UnpackedIniEntry>())
                        {
                            if (folder.EliteNode.Length != 0) matchedFolders.Add(folder.EliteNode);
                        }
                    }
                    handler.cache.Entries.Clear();
                    foreach (var ini in handler.iniGroups) foreach (var entry in ini.CachedEntries) handler.AddEntry(entry);
                    foreach (var group in handler.conEntryGroups) foreach (var entry in group.EffectiveEntries) handler.AddEntry(entry);
                    ClearSourceValidation();
                    _progress.Stage = ScanStage.LoadingSongs;
                    handler.BuildCONEntries();
                    next.Bases = prior.Bases;
                }
                else
                {
                    ClearSourceValidation();
                    _progress.Stage = ScanStage.LoadingSongs;
                    affected = handler.ApplyFolderUpgrades(next.Upgrades, matchedFolders, false);
                    if (handler.refresh != null) handler.RestoreGroups(prior!, next);
                    handler.BuildCONEntries();
                    next.Bases = handler.baseDescriptors;
                    affected += next.Bases.Sum(b => b.Nodes.Count);
                }
                handler.CompleteUpdateAssetManifest(next.Updates, next.Bases, installedNodes, scope == SongScanScope.Upgrades);
                payload ??= TemporaryPath(cacheLocation);
                ClearSourceValidation();
                _progress.Stage = ScanStage.WritingCache;
                handler.Serialize(payload, fullDirectoryPlaylists);
                byte[] serializedPayload = File.ReadAllBytes(payload);
                next.PayloadHash = Fingerprint(serializedPayload);
                next.LegacySongHashes = handler.legacySongHashes.Export();
                candidate = TemporaryPath(cacheLocation);
                using (var output = new BinaryWriter(File.Open(candidate, FileMode.CreateNew, FileAccess.Write)))
                {
                    output.Write("YARG explicit sources");
                    output.Write(EXPLICIT_VERSION);
                    output.Write(JsonConvert.SerializeObject(next));
                    output.Write(serializedPayload.Length);
                    output.Write(serializedPayload);
                    output.Flush();
                    ((FileStream)output.BaseStream).Flush(true);
                }
                string retainedCandidate = candidate;
                var diagnosticEntries = handler.badSongs.ToArray();
                string? diagnosticText = diagnosticEntries.Length == 0 ? null :
                    string.Join(Environment.NewLine, diagnosticEntries.Select(p => p.Key + ": " + p.Value));
                AttachValidation(handler.cache, next);
                var result = new SongScanResult(SongScanStatus.Success, handler.cache, string.Empty, applied, affected,
                    next.Updates.Nodes.Concat(next.Upgrades.Nodes.Where(n => !matchedFolders.Contains(n))).Distinct().Count(n => !installedNodes.Contains(n)),
                    next.Updates.DefinitionCount, next.Upgrades.DefinitionCount);
                result.SetCandidate(() =>
                {
                    BeforeCacheCommit?.Invoke();
                    if (File.Exists(cacheLocation)) File.Replace(retainedCandidate, cacheLocation, null);
                    else File.Move(retainedCandidate, cacheLocation);
                    WriteExplicitDiagnostics(badSongsLocation, diagnosticText);
                }, () => CleanupTemporary(retainedCandidate));
                try
                {
                    if (!deferCommit) result.Commit();
                }
                catch { result.Dispose(); throw; }
                candidate = null;
                return result;
            }
            catch (AggregateException ex) when (ex.Flatten().InnerExceptions.Any(e => e is FullScanRequiredException))
            {
                string message = ex.Flatten().InnerExceptions.First(e => e is FullScanRequiredException).Message;
                WriteExplicitDiagnostics(badSongsLocation, message);
                return new SongScanResult(SongScanStatus.NeedsFullScan, null, message);
            }
            catch (FullScanRequiredException ex)
            {
                WriteExplicitDiagnostics(badSongsLocation, ex.Message);
                return new SongScanResult(SongScanStatus.NeedsFullScan, null, ex.Message);
            }
            catch (Exception ex)
            {
                string message = ex is AggregateException aggregate ?
                    string.Join("; ", aggregate.Flatten().InnerExceptions.Select(e => e.Message).Distinct()) : ex.Message;
                WriteExplicitDiagnostics(badSongsLocation, message);
                return new SongScanResult(SongScanStatus.SourceError, null, message);
            }
            finally
            {
                ClearSourceValidation();
                GlobalAudioHandler.LogMixerStatus = true;
                if (payload != null) CleanupTemporary(payload);
                if (candidate != null) CleanupTemporary(candidate);
            }
        }
        private void CompleteUpdateAssetManifest(SourceSnapshot source, List<BaseDescriptor> bases, HashSet<string> installedNodes, bool validateAppliedPathsOnly)
        {
            if (source.Path.Length == 0 || source.PackageManifest != null) return;
            int completed = 0;
            var newDependencies = new List<Dependency>();
            var matched = source.Nodes.Where(installedNodes.Contains).ToArray();
            var effectiveSubnames = cache.Entries.Values.SelectMany(v => v).OfType<RBCONEntry>()
                .ToLookup(e => e.NodeName, e => e.AssetSubName, StringComparer.Ordinal);
            var recorded = new HashSet<string>(source.Dependencies.Select(d => d.Path), SongSourceConfiguration.PathComparer);
            foreach (string node in matched)
            {
                source.Report("Checking update asset paths...", source.Path, completed++, matched.Length);
                var subnames = new HashSet<string>(effectiveSubnames[node], StringComparer.Ordinal);
                foreach (var descriptor in bases)
                    if (descriptor.Midi.TryGetValue(node, out var midis))
                        foreach (var midi in midis) subnames.Add(System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(midi.Path)!));
                var paths = new List<string>();
                foreach (string subname in subnames)
                {
                    string directory = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(source.Path)!, subname);
                    paths.Add(System.IO.Path.Combine(directory, subname + "_update.mogg"));
                    paths.Add(System.IO.Path.Combine(directory, subname + ".voc"));
                    paths.Add(System.IO.Path.Combine(directory, "gen", subname + "_keep.png_xbox"));
                    paths.Add(System.IO.Path.Combine(directory, "gen", subname + ".milo_xbox"));
                }
                if (validateAppliedPathsOnly)
                {
                    if (paths.Any(path => !source.NodeAssets.TryGetValue(node, out var appliedPaths) ||
                        !appliedPaths.Contains(path) || !recorded.Contains(path)))
                        throw new IOException("Upgrades changes runtime asset paths used by applied Updates. Run Scan Updates or Scan All before applying this location change.");
                    continue;
                }
                source.NodeAssets[node] = paths;
                foreach (string path in paths)
                    if (recorded.Add(path))
                    {
                        var dependency = Dependency.Capture(scanAssets!.FileMetadata(path));
                        source.Dependencies.Add(dependency);
                        newDependencies.Add(dependency);
                    }
            }
            if (!validateAppliedPathsOnly) ValidateSelectedAssets(source, newDependencies);
        }

        internal static void CleanupTemporary(string path)
        {
            try
            {
                BeforeTemporaryDelete?.Invoke(path);
                File.Delete(path);
            }
            catch (Exception ex) { YARG.Core.Logging.YargLogger.LogException(ex, "Could not delete temporary scan file: " + path); }
        }

        private static bool IsSupplementalError(ScanResult error) => error == ScanResult.MoggError_Update ||
            error == ScanResult.InvalidResolution_Update || error == ScanResult.InvalidResolution_Upgrade ||
            error == ScanResult.MultipleMidiTrackNames_Update || error == ScanResult.MultipleMidiTrackNames_Upgrade;

        private void ValidateSelectedAssets(SourceSnapshot source, IEnumerable<Dependency> selectedDependencies,
            bool captureMidiHashes = false)
        {
            var dependencies = selectedDependencies.Where(d => d.Length >= 0 &&
                (d.Path.EndsWith(".mid", StringComparison.OrdinalIgnoreCase) ||
                 d.Path.EndsWith(".mogg", StringComparison.OrdinalIgnoreCase))).ToArray();
            int completed = 0;
            foreach (var dependency in dependencies)
            {
                source.Report("Validating source assets...", dependency.Path, completed, dependencies.Length);
                try
                {
                    if (dependency.Path.EndsWith(".mid", StringComparison.OrdinalIgnoreCase))
                    {
                        var bytes = scanAssets!.ReadMidi(dependency.Path);
                        using var data = SupplementalAssetSource.ToFixedArray(bytes);
                        var parts = AvailableParts.Default;
                        var drums = DrumsType.ProDrums;
                        var result = SongEntry.ParseMidi(data, ref parts, ref drums);
                        if (!result) throw new InvalidDataException(result.Error.ToString());
                        using var stream = data.ToReferenceStream();
                        Melanchall.DryWetMidi.Core.MidiFile.Read(stream);
                        if (captureMidiHashes)
                        {
                            // Fingerprint the bytes already validated, without reopening the file.
                            source.MidiHashes[dependency.Path] = Fingerprint(bytes);
                        }
                    }
                    else if (dependency.Path.EndsWith(".mogg", StringComparison.OrdinalIgnoreCase))
                    {
                        var result = scanAssets!.ReadLooseMogg(dependency.Path);
                        if (result != ScanResult.Success) throw new InvalidDataException(result.ToString());
                    }
                }
                catch (Exception ex) { throw new IOException("Invalid selected supplemental asset " + dependency.Path + ": " + ex.Message, ex); }
                source.Report("Validating source assets...", dependency.Path, ++completed, dependencies.Length);
            }
        }

        private static void WriteExplicitDiagnostics(string location, string? text)
        {
            string? temporary = null;
            try
            {
                if (text == null) { File.Delete(location); return; }
                temporary = TemporaryPath(location);
                File.WriteAllText(temporary, text + Environment.NewLine);
                if (File.Exists(location)) File.Replace(temporary, location, null);
                else File.Move(temporary, location);
            }
            catch (Exception ex) { YARG.Core.Logging.YargLogger.LogException(ex, "Could not write scan diagnostics"); }
            finally
            {
                if (temporary != null)
                {
                    try { File.Delete(temporary); }
                    catch (Exception ex) { YARG.Core.Logging.YargLogger.LogException(ex); }
                }
            }
        }

        private static void ValidateDefinition(string text, string path)
        {
            int depth = 0;
            bool quoted = false, escaped = false, comment = false;
            foreach (char c in text)
            {
                if (comment) { if (c == '\n' || c == '\r') comment = false; continue; }
                if (escaped) { escaped = false; continue; }
                if (quoted && c == '\\') { escaped = true; continue; }
                if (c == '"') { quoted = !quoted; continue; }
                if (quoted) continue;
                if (c == ';') { comment = true; continue; }
                if (c == '(') depth++;
                else if (c == ')' && --depth < 0) throw new IOException("Unbalanced DTA definition: " + path);
            }
            if (quoted || depth != 0) throw new IOException("Truncated DTA definition: " + path);
        }

        private static void AttachValidation(SongCache cache, Inventory inventory)
        {
            foreach (var entry in cache.Entries.Values.SelectMany(v => v).OfType<RBCONEntry>())
            {
                var relevant = new[] { inventory.Updates, inventory.Upgrades }.Where(s => s.Nodes.Contains(entry.NodeName)).ToArray();
                entry.ScanPackages = null;
                entry.PackageManifests = relevant.Where(s => s.PackageManifest != null)
                    .ToDictionary(s => s.Path, s => s.PackageManifest!, SongSourceConfiguration.PathComparer);
                if (entry.UpgradeSource is UnpackedRBProUpgrade unpacked && entry.PackageManifests.TryGetValue(unpacked.DtaPath, out var manifest))
                    unpacked.ExpectedPackageManifest = manifest;
                entry.SupplementalValidation = () =>
                {
                    try { return relevant.All(s => s.ValidForNode(entry.NodeName)); }
                    catch { return false; }
                };
            }
        }

        private static string Fingerprint(byte[] data)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(data));
        }

        private static string TemporaryPath(string cacheLocation) => cacheLocation + "." + Guid.NewGuid().ToString("N") + ".tmp";
    }
}
