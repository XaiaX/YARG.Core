// pattern: Mixed (needs refactoring)
#nullable disable
using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using YARG.Core.Chart;
using YARG.Core.Utility;
using YARG.Core.Extensions;
using System.Linq;
using System.Runtime.Serialization;
using YARG.Core.IO;

namespace YARG.Core.Game
{
    public enum EliteKickEdgeCue { Off, Rails, Embers }
    public enum EliteKickBeaterCue { Off, Always, FullMultiplier }
    public enum ElitePedalMode { Required, Optional, Removed }
    public enum EliteHiHatMapping { SeparateNotes, StrikeAndPedalReport, StrikeAndLivePedal, Mixed }
    public enum EliteRowArrangement { Single, Staggered, ThinBands, Triangles }
    public enum EliteMarkerFrequency { DuringExpansion, Always, Never }
    public enum EliteFretGradient { Interlocking, Vertical, Diagonal }
    public enum EliteFretActivityMode { Off, FullyDynamic, HybridDynamic }
    public enum EliteRapidAlternation { None, Sixteenth, Eighth, Quarter, Auto }

    public partial class YargProfile
    {
        /// <summary>
        /// The current version for profile serialization.
        /// Increment this when adding new fields to the profile that may affect deserialization.
        /// </summary>
        /// <remarks>
        /// 14 reunifies the forked profile history (see the YOLO line's party-vocals
        /// fields below): versions 9-13 follow the upstream layout, and the YOLO-only
        /// fields (Party Vocals chart preference, Elite Drums downchart target) are
        /// serialized starting at 14. This is the *replay* profile version — it only
        /// ever appears inside ReplayFrame serialization, never in JSON persistence.
        /// 17 appends the Elite Drums layout identity plus an optional resolved-layout
        /// content snapshot; older versions read as the built-in Compact layout.
        /// </remarks>
        private const int PROFILE_VERSION = 20;

        public int Version;

        public Guid Id;
        public string Name;

        public bool IsBot;

        private EliteRowArrangement _eliteRows;
        public EliteRowArrangement EliteRows
        {
            get => _eliteRows;
            // Profiles saved with the old bar-kick stagger retain a split board.
            set => _eliteRows = value == EliteRowArrangement.Staggered ? EliteRowArrangement.ThinBands : value;
        }
        public bool AnchorFrets;
        public bool CompactFlamGems;
        public bool MoveThinBands;
        public bool ReduceTriangleGems;
        public bool FullRowHiHat;
        public bool CymbalsLeftOfDrums;

        // Existing profiles express conditional versus permanent markers with AlwaysShowFretDots.
        private EliteMarkerFrequency? _markerFrequency;
        public EliteMarkerFrequency MarkerFrequency
        {
            get => _markerFrequency ?? (AlwaysShowFretDots == true ? EliteMarkerFrequency.Always : EliteMarkerFrequency.DuringExpansion);
            set => _markerFrequency = value is EliteMarkerFrequency.Always or EliteMarkerFrequency.Never
                ? value : EliteMarkerFrequency.DuringExpansion;
        }
        public bool ShouldSerializeMarkerFrequency() => _markerFrequency.HasValue;

        public bool DynamicFretWidths = true;
        private EliteFretActivityMode _fretActivityMode;
        public EliteFretActivityMode FretActivityMode
        {
            get => _fretActivityMode;
            set => _fretActivityMode = value is EliteFretActivityMode.FullyDynamic or EliteFretActivityMode.HybridDynamic
                ? value : EliteFretActivityMode.Off;
        }

        public const float MIN_ACTIVITY_FRET_SCALE = 1f;
        public const float MAX_ACTIVITY_FRET_SCALE = 3f;
        private float _maxDynamicFretScale;
        // Zero preserves the unrestricted widths of existing profiles.
        public float MaxDynamicFretScale
        {
            get => _maxDynamicFretScale;
            set => _maxDynamicFretScale = value > 0 && !float.IsInfinity(value)
                ? Math.Clamp(value, MIN_ACTIVITY_FRET_SCALE, MAX_ACTIVITY_FRET_SCALE) : 0f;
        }

        public const float MIN_INACTIVE_FRET_WEIGHT = .05f;
        public const float DEFAULT_INACTIVE_FRET_WEIGHT = EliteDrumsLayoutPreset.MIN_FRET_WEIGHT;
        private float _inactiveFretWeight = DEFAULT_INACTIVE_FRET_WEIGHT;
        public float InactiveFretWeight
        {
            get => _inactiveFretWeight;
            set => _inactiveFretWeight = float.IsNaN(value) || float.IsInfinity(value)
                ? DEFAULT_INACTIVE_FRET_WEIGHT : Math.Clamp(value, MIN_INACTIVE_FRET_WEIGHT, DEFAULT_INACTIVE_FRET_WEIGHT);
        }

        public bool ExpandFretsForFlams;
        private EliteRapidAlternation? _rapidAlternationThreshold;
        public EliteRapidAlternation RapidAlternationThreshold
        {
            get => _rapidAlternationThreshold ?? EliteRapidAlternation.None;
            set => _rapidAlternationThreshold = value is >= EliteRapidAlternation.None and <= EliteRapidAlternation.Auto
                ? value : EliteRapidAlternation.None;
        }

        [JsonProperty("ExpandFretsForRapidAlternation")]
        private bool LegacyExpandFretsForRapidAlternation
        {
            set => _rapidAlternationThreshold ??= value ? EliteRapidAlternation.Eighth : EliteRapidAlternation.None;
        }
        public bool AutomaticFretColors;
        public EliteFretGradient FretGradient;
        public bool? AlwaysShowFretDots = false;
        public bool? ColoredFretDots = false;
        public bool? MarkExpandingFrets = true;
        public int? FretDotSubdivision = 32;

        public bool DiamondFretDots;
        public int FretDotSizePercent = 100;
        private bool? _dynamicMarkerSize;
        public bool DynamicMarkerSize
        {
            get => _dynamicMarkerSize ?? false;
            set => _dynamicMarkerSize = value;
        }
        [JsonProperty("MarkCollisionFrets")]
        private bool LegacyMarkCollisionFrets
        {
            set
            {
                MarkExpandingFrets ??= value;
                _dynamicMarkerSize ??= !value;
            }
        }
        private bool? _legacyHeldCenterDots;
        [JsonProperty("ColoredHeldFretDots")]
        private bool? LegacyHeldCenterDots { set => _legacyHeldCenterDots = value; }
        public float SmallFretDotPercent
        {
            get => _smallFretDotPercent ?? 50f;
            set => _smallFretDotPercent = value;
        }
        private float? _smallFretDotPercent;
        [JsonProperty("FretDotStartPercentOfFull")]
        private int? LegacyFretDotStart { set => _legacyFretDotStart = value; }
        private int? _legacyFretDotStart;

        /// <summary>
        /// Whether Maestro should keep this profile out of newly started songs.
        /// This is a local profile preference, not replay state.
        /// </summary>
        public bool MaestroSittingOut;

        public GameMode GameMode;

        public float NoteSpeed;
        public float HighwayLength;

        public bool LeftyFlip;

        public bool RangeEnabled;

        public int FourLaneDrumsHighwayOrderingLength;
        public DrumsHighwayItem[] FourLaneDrumsHighwayOrdering;

        public int ProDrumsHighwayOrderingLength;
        public DrumsHighwayItem[] ProDrumsHighwayOrdering;

        public int FiveLaneDrumsHighwayOrderingLength;
        public DrumsHighwayItem[] FiveLaneDrumsHighwayOrdering;

        public bool UseCymbalModels;

        public const bool DEFAULT_USE_VOLUME_CYMBALS = true;

        /// <summary>Local MIDI Drumkit profile preference for the volume-based Elite cymbal models.</summary>
        public bool UseVolumeCymbals = DEFAULT_USE_VOLUME_CYMBALS;

        private EliteFlatFlamStyle _flatFlamStyle;
        public EliteFlatFlamStyle FlatFlamStyle
        {
            get => _flatFlamStyle;
            set => _flatFlamStyle = value is EliteFlatFlamStyle.CenterBandWide or EliteFlatFlamStyle.CenterBandRegular
                ? value : EliteFlatFlamStyle.Classic;
        }

        /// <summary>Local presentation of the experimental open hi-hat well.</summary>
        public DrumOpenHatGlow OpenHatGlow = DrumOpenHatGlowExtensions.DEFAULT_MODE;
        private DrumOpenHatPulseCadence? _openHatPulseCadence;
        public DrumOpenHatPulseCadence OpenHatPulseCadence
        {
            get => _openHatPulseCadence ?? DrumOpenHatPulseCadence.Auto;
            set => _openHatPulseCadence = value is DrumOpenHatPulseCadence.Quarter or DrumOpenHatPulseCadence.Eighth
                ? value : DrumOpenHatPulseCadence.Auto;
        }

        // Older profiles saved the checkbox. An explicit new choice wins in either JSON key order.
        [JsonProperty("EighthNoteOpenHatPulse")]
        private bool LegacyEighthNoteOpenHatPulse
        {
            set => _openHatPulseCadence ??= value ? DrumOpenHatPulseCadence.Eighth : DrumOpenHatPulseCadence.Quarter;
        }

        public OpenLaneDisplayType OpenLaneDisplayType;

        private StarPowerActivationType _starPowerActivationType;
        public StarPowerActivationType StarPowerActivationType
        {
            get => _starPowerActivationType;
            set => _starPowerActivationType = value.ToSupportedActivationType();
        }

        public int? AutoConnectOrder;

        public long InputCalibrationMilliseconds;
        public double InputCalibrationSeconds
        {
            get => InputCalibrationMilliseconds / 1000.0;
            set => InputCalibrationMilliseconds = (long) (value * 1000);
        }

        public bool HasValidInstrument => GameMode.PossibleInstruments().Contains(CurrentInstrument);

        public Guid EnginePreset;

        public Guid ThemePreset;
        public Guid ColorProfile;
        public Guid CameraPreset;
        public Guid HighwayPreset;
        public Guid RockMeterPreset;

        /// <summary>
        /// The Elite Drums layout preset this profile plays with, identified by preset
        /// ID like the other preset selections. Defaults to the built-in Compact layout.
        /// The GUID alone is only an external identity: replay playback supplements it
        /// with <see cref="ReplayEliteDrumsLayout"/>, the resolved layout content
        /// captured at record time (see there for why the GUID is not sufficient).
        /// </summary>
        public Guid EliteDrumsLayout;
        /// <summary>Local display preference; never changes targets, score category, or shared layout data.</summary>
        public bool KeepOriginalCymbalColors;
        /// <summary>Display only: constrain the hi-hat tail to its receptor's column.</summary>
        public bool OneFretHiHatSustains;
        /// <summary>Display only: hide hi-hat tails and sustained receptor effects.</summary>
        public bool HideHiHatSustains;
        public bool ConnectSequentialOpenHats = true;
        public bool StandingHiHatRings;
        public bool UseSplashColorForPedalLanes = true;
        public bool ShowStompLeadIns = true;
        public bool RoundedHiHatRings;
        private int _hiHatWaveSubdivision = 16;
        public int HiHatWaveSubdivision
        {
            get => _hiHatWaveSubdivision;
            set => _hiHatWaveSubdivision = value is 32 or 16 or 8 or 4 or 2 ? value : 16;
        }

        /// <summary>
        /// The selected instrument.
        /// </summary>
        public Instrument CurrentInstrument;

        /// <summary>
        /// The user's preferred instrument, which may differ from CurrentInstrument when the preferred instrument
        /// is not available for a given chart. This should only be modified when the user explicitly changes their
        /// instrument selection when the previous PreferredInstrument is also available.
        /// </summary>
        public Instrument PreferredInstrument;

        /// <summary>
        /// The output format explicitly chosen through the experimental "Elite (To …)"
        /// options in difficulty select (<see cref="Instrument.FourLaneDrums"/>,
        /// <see cref="Instrument.ProDrums"/>, or <see cref="Instrument.FiveLaneDrums"/>),
        /// or null when the player is on a native chart. When set, the player plays the
        /// Elite Drums chart downcharted to this instrument, and <see cref="CurrentInstrument"/>
        /// is kept equal to it so gameplay (engine mode, highway, visuals, scoring) follows
        /// the chosen output. Songs without an Elite Drums chart fall back to native
        /// resolution for that song.
        /// <para>
        /// Transient session state as far as the <b>profile</b> is concerned: the property
        /// is <c>[JsonIgnore]</c>, so it never reaches normal profile persistence. It *is*
        /// written to the replay-only binary form (<see cref="Serialize(BinaryWriter)"/>),
        /// because it determines which chart a replay of this session must load in order to
        /// reproduce the run deterministically.
        /// </para>
        /// </summary>
        [JsonIgnore]
        public Instrument? EliteDrumsDownchartTarget { get; set; }

        /// <summary>Recorded chart policy only; live song state belongs to the player.</summary>
        [JsonIgnore]
        public ResolvedDrumPlayback ReplayDrumPlayback { get; set; }

        /// <summary>
        /// The resolved Elite Drums layout content captured for replay playback:
        /// a deep copy of the layout the player actually used, recorded instead of
        /// (not derived from) <see cref="EliteDrumsLayout"/>.
        /// <para>
        /// The external GUID is not sufficient to reproduce a run: the referenced
        /// preset lives in the player's local preset container, can be renamed,
        /// deleted, or edited after the fact, and custom layouts are not portable
        /// across machines. The recording caller therefore populates this snapshot
        /// with the resolved content (typically via the <c>ReplayFrame</c>
        /// constructor), and replay playback prefers it over re-resolving the GUID.
        /// </para>
        /// <para>
        /// Transient replay state: <c>[JsonIgnore]</c> keeps it out of JSON profile
        /// persistence; it is written to the replay-only binary form
        /// (<see cref="Serialize(BinaryWriter)"/>, profile version 17+) only when it
        /// passes <see cref="EliteDrumsLayoutValidator"/> as structurally complete
        /// and runtime supported — a layout the runtime cannot activate is never
        /// recorded or activated on read, and older profiles carry no snapshot.
        /// </para>
        /// </summary>
        [JsonIgnore]
        public EliteDrumsLayoutPreset ReplayEliteDrumsLayout { get; set; }

        /// <summary>Whether this session is playing an unconverted native Elite Drums chart.</summary>
        [JsonIgnore]
        public bool IsNativeEliteDrums => GameMode == GameMode.EliteDrums &&
            CurrentInstrument == Instrument.EliteDrums && EliteDrumsDownchartTarget is null;

        // Live hardware preference. Replays store resolved pedal state and strike events.
        public EliteHiHatMapping? HiHatInputMapping;
        /// <summary>Automatically handle the hi-hat pedal in native Elite gameplay.</summary>
        public bool AutoHiHatPedal;

        /// <summary>Remove playable hi-hat pedal notes from native Elite gameplay.</summary>
        public bool NoHiHatPedal;

        // Keep the two historical JSON and replay fields as the wire representation.
        [JsonIgnore]
        public ElitePedalMode PedalMode
        {
            get => NoHiHatPedal ? ElitePedalMode.Removed : AutoHiHatPedal ? ElitePedalMode.Optional : ElitePedalMode.Required;
            set
            {
                NoHiHatPedal = value == ElitePedalMode.Removed;
                AutoHiHatPedal = value == ElitePedalMode.Optional;
            }
        }

        // Null inherits the installation default. Replays store the resolved engine parameters.
        public bool? HiHatClosureForgiveness;
        public int? HiHatClosureWindowMs;
        public int? HatClatterEarlyMs;
        public int? HatClatterLateMs;
        public bool? LenientHatArticulation;
        public bool? MissedGhostPreservesStreak;

        // Null follows the shared double-kick warning preferences.
        public EliteKickEdgeCue? KickEdgeCue;
        public EliteKickBeaterCue? KickBeaterCue;
        public bool? KickWarningThroughMeasures;
        public bool? KickWarningSparks;
        public bool? StaggerKickWarningSparks;

        [JsonProperty]
        private int _midiDrumModifierVersion;

        /// <summary>Initialize live MIDI preferences once; never called by binary replay decoding.</summary>
        public void InitializeLiveMidiDrumModifiers()
        {
            if (GameMode != GameMode.EliteDrums) return;
            // The unused cymbal-removal option was retired before release.
            _savedModifiers &= ~Modifier.NoHiHat;
            CurrentModifiers &= ~Modifier.NoHiHat;
            if (_midiDrumModifierVersion >= 1) return;
            const Modifier preferences = Modifier.EnableEliteUpconversion | Modifier.Enable2xKicks |
                Modifier.PreferEliteDowncharts;
            _savedModifiers = (_savedModifiers & ~preferences) | Modifier.EnableEliteUpconversion;
            CurrentModifiers = (CurrentModifiers & ~preferences) | Modifier.EnableEliteUpconversion;
            _midiDrumModifierVersion = 1;
        }

        /// <summary>Effective auto-pedal setting, excluding non-native tracks and removed pedals.</summary>
        [JsonIgnore]
        public bool EffectiveAutoHiHatPedal => IsNativeEliteDrums && PedalMode == ElitePedalMode.Optional;

        /// <summary>
        /// The selected difficulty.
        /// </summary>
        public Difficulty CurrentDifficulty;

        /// <summary>
        /// The difficulty to be saved in the profile.
        ///
        /// If a song does not contain this difficulty, so long as the player
        /// does not *explicitly* and *manually* change the difficulty, this value
        /// should remain unchanged.
        /// </summary>
        public Difficulty DifficultyFallback;

        /// <summary>
        /// The harmony part the player last *explicitly* selected. Mirrors
        /// <see cref="DifficultyFallback"/>: songs with fewer parts never overwrite it,
        /// so the preference survives visiting a song where it isn't available.
        /// Serialized as "HarmonyIndex" for compatibility with existing profiles.
        /// </summary>
        [JsonProperty("HarmonyIndex")]
        private byte _harmonyIndexFallback;

        private byte _harmonyIndex;

        /// <summary>
        /// The harmony index, used for determining what harmony part the player selected.
        /// Does nothing if <see cref="CurrentInstrument"/> is not a harmony.
        /// Setting this counts as an explicit selection and updates the fallback;
        /// use <see cref="ResolveHarmonyIndex"/> for per-song adjustment.
        /// </summary>
        [JsonIgnore]
        public byte HarmonyIndex
        {
            // Expose the stored index when playing Harmony OR Party Vocals.
            get => (CurrentInstrument == Instrument.Harmony || CurrentInstrument == Instrument.PartyVocals) ? _harmonyIndex : (byte) 0;
            set => _harmonyIndex = _harmonyIndexFallback = value;
        }

        /// <summary>
        /// Recomputes the effective harmony index for a song with
        /// <paramref name="harmonyPartCount"/> parts from the player's last explicit
        /// selection, clamping to the highest available part rather than resetting to
        /// zero. The explicit selection itself is left untouched, so a song with fewer
        /// parts doesn't erase the preference (same behavior as
        /// <see cref="DifficultyFallback"/> for Expert+). Operates on the raw backing
        /// field so it works regardless of <see cref="CurrentInstrument"/>.
        /// </summary>
        /// <summary>
        /// The explicitly saved harmony preference, independent of the effective index
        /// resolved for the current song.
        /// </summary>
        public byte HarmonyIndexFallback => _harmonyIndexFallback;

        /// <summary>
        /// The effective harmony index resolved for the current song, including when
        /// the profile is temporarily on a non-vocal instrument.
        /// </summary>
        public byte EffectiveHarmonyIndex => _harmonyIndex;

        /// <summary>
        /// Restores both harmony-index values after a transactional setup attempt.
        /// Normal gameplay/menu code should use <see cref="HarmonyIndex"/> and
        /// <see cref="ResolveHarmonyIndex"/> instead.
        /// </summary>
        public void RestoreHarmonyIndexState(byte effectiveIndex, byte fallbackIndex)
        {
            _harmonyIndex = effectiveIndex;
            _harmonyIndexFallback = fallbackIndex;
        }

        public void ResolveHarmonyIndex(int harmonyPartCount)
        {
            if (harmonyPartCount <= 0)
                return;

            _harmonyIndex = _harmonyIndexFallback < harmonyPartCount
                ? _harmonyIndexFallback
                : (byte) (harmonyPartCount - 1);
        }

        // 0 = Auto (one synthetic vocalist per HARM part in the chart, the default
        // behavior). 1-7 = explicit override for testing edge cases like 3 mics vs
        // 2 parts or 1 mic vs 3 semi-overlapping parts. JSON-only — not serialized
        // to replays since it's a test/dev knob.
        [JsonProperty]
        private byte _partyVocalsMicCountOverride;

        /// <summary>
        /// Party Vocals bot mic-count override. 0 = Auto (one mic per HARM part in
        /// the chart). 1-7 forces that many synthetic vocalists regardless of part
        /// count — useful for testing scoring/rollback behavior with mismatched
        /// mic-to-part ratios. Has no effect for human players.
        /// </summary>
        [JsonIgnore]
        public byte PartyVocalsMicCountOverride
        {
            get => _partyVocalsMicCountOverride;
            set => _partyVocalsMicCountOverride = value;
        }

        // Sticky Solo-vs-HARM preference for Party Vocals. Persisted in JSON AND in the
        // binary replay (unlike the mic-count knob) because it determines which notes are
        // scored. Resolution (VocalChartSelection.ResolveMultitrack) applies graceful
        // fallback but never writes this field, which is what lets it spring back when a
        // later song supports the preferred chart. It is written only by an explicit user
        // choice OR by the difficulty-select lock that copies the first Party Vocals
        // player's choice onto later players (they share one VocalTrack, so the chart must
        // match) — never by resolution fallback.
        [JsonProperty]
        private byte _partyVocalsChartPreference;

        /// <summary>
        /// Sticky Solo-vs-HARM chart preference for Party Vocals. Defaults to
        /// <see cref="PartyVocalsChartPreference.Harmony"/>. Honored by
        /// VocalChartSelection.ResolveMultitrack; has no effect outside Party Vocals.
        /// </summary>
        [JsonIgnore]
        public PartyVocalsChartPreference PartyVocalsChartPreference
        {
            get => (PartyVocalsChartPreference) _partyVocalsChartPreference;
            set => _partyVocalsChartPreference = (byte) value;
        }

        /// <summary>
        /// Checks if this profile is currently using free vocals mode.
        /// </summary>
        public bool IsFreeVocals => CurrentInstrument == Instrument.PartyVocals;

        /// <summary>
        /// The modifiers the player explicitly selected, as saved in the profile.
        /// Serialized under the same property name as the old combined value so
        /// existing profiles load unchanged.
        /// </summary>
        [JsonProperty("CurrentModifiers")]
        private Modifier _savedModifiers;

        /// <summary>
        /// The modifiers in effect for gameplay, as a flag.
        /// Use <see cref="AddSingleModifier"/> and <see cref="RemoveModifiers"/> to modify;
        /// these also update the saved selection. <see cref="ApplySessionModifiers"/> changes
        /// only this value, leaving the saved selection intact.
        /// </summary>
        [JsonIgnore]
        public Modifier CurrentModifiers { get; private set; }

        /// <summary>
        /// The last time this profile was used.
        /// </summary>
        public DateTime LastUsed;

        public YargProfile()
        {
            Id = Guid.NewGuid();
            Name = "Default";
            GameMode = GameMode.FiveFretGuitar;
            NoteSpeed = 6;
            HighwayLength = 1;
            LeftyFlip = false;
            RangeEnabled = true;
            FourLaneDrumsHighwayOrderingLength = 4;
            FourLaneDrumsHighwayOrdering = DEFAULT_FOUR_LANE_ORDERING;
            ProDrumsHighwayOrderingLength = 4;
            ProDrumsHighwayOrdering = DEFAULT_FOUR_LANE_ORDERING;
            FiveLaneDrumsHighwayOrderingLength = 5;
            FiveLaneDrumsHighwayOrdering = DEFAULT_FIVE_LANE_ORDERING;
            UseCymbalModels = true;
            StarPowerActivationType = StarPowerActivationType.RightmostNote;
            OpenLaneDisplayType = OpenLaneDisplayType.Never;

            // Set preset IDs to default
            ColorProfile = Game.ColorProfile.Default.Id;
            CameraPreset = Game.CameraPreset.Default.Id;
            HighwayPreset = Game.HighwayPreset.Default.Id;
            RockMeterPreset = Game.RockMeterPreset.Normal.Id;
            EliteDrumsLayout = EliteDrumsLayoutPreset.CompactId;

            CurrentModifiers = Modifier.None;
            _savedModifiers = Modifier.None;
        }

        public YargProfile(Guid id) : this()
        {
            Id = id;
        }

        public YargProfile(ref FixedArrayStream stream)
        {
            Version = stream.Read<int>(Endianness.Little);
            if (Version < 1 || Version > PROFILE_VERSION)
                throw new InvalidDataException($"Unsupported replay profile version {Version}");

            Name = stream.ReadString();

            EnginePreset = stream.ReadGuid();

            ThemePreset = stream.ReadGuid();
            ColorProfile = stream.ReadGuid();
            CameraPreset = stream.ReadGuid();

            if (Version >= 2)
            {
                HighwayPreset = stream.ReadGuid();
            }
            // This uses CurrentInstrument instead of PreferredInstrument because in replays we only care
            // what instrument is actually being used for the current chart
            CurrentInstrument = (Instrument) stream.ReadByte();
            CurrentDifficulty = (Difficulty) stream.ReadByte();
            CurrentModifiers = (Modifier) stream.Read<ulong>(Endianness.Little);
            _savedModifiers = CurrentModifiers;
            _harmonyIndex = _harmonyIndexFallback = stream.ReadByte();

            NoteSpeed = stream.Read<float>(Endianness.Little);
            HighwayLength = stream.Read<float>(Endianness.Little);
            LeftyFlip = stream.ReadBoolean();

            if (Version >= 3)
            {
                RangeEnabled = stream.ReadBoolean();
            }

            if (Version >= 4)
            {
                UseCymbalModels = stream.ReadBoolean();
                byte legacySplit = stream.ReadByte();
                byte legacySnare = stream.ReadByte();
                byte legacyCrash = stream.ReadByte();
                var splitProTomsAndCymbals = legacySplit != 0;
                var swapSnareAndHiHat = legacySnare != 0;
                var swapCrashAndRide = legacyCrash != 0;
                // Modern profiles no longer interpret these legacy ordering bytes.
                // A tagged marker retains bot identity without changing the replay format.
                IsBot = Version >= 17 && legacySplit == 0x59 && legacySnare == 0x42 && legacyCrash == 1;

                if (Version < 8) // Interpret the old split-all and single-swap settings into highway orderings
                {
                    FourLaneDrumsHighwayOrderingLength = 4;
                    FourLaneDrumsHighwayOrdering = DEFAULT_FOUR_LANE_ORDERING;

                    ProDrumsHighwayOrderingLength = splitProTomsAndCymbals ? 7 : 4;
                    ProDrumsHighwayOrdering = splitProTomsAndCymbals ? new DrumsHighwayItem[]
                    {
                        swapSnareAndHiHat ?  DrumsHighwayItem.YellowCymbal : DrumsHighwayItem.Red,
                        swapSnareAndHiHat ?  DrumsHighwayItem.Red : DrumsHighwayItem.YellowCymbal,
                        DrumsHighwayItem.YellowDrum,
                        swapCrashAndRide ? DrumsHighwayItem.GreenCymbal : DrumsHighwayItem.BlueCymbal,
                        DrumsHighwayItem.BlueDrum,
                        swapCrashAndRide ? DrumsHighwayItem.BlueCymbal : DrumsHighwayItem.GreenCymbal,
                        DrumsHighwayItem.GreenDrum,
                    } : DEFAULT_FOUR_LANE_ORDERING;

                    FiveLaneDrumsHighwayOrderingLength = 5;
                    FiveLaneDrumsHighwayOrdering = new DrumsHighwayItem[]
                    {
                        swapSnareAndHiHat ? DrumsHighwayItem.Yellow : DrumsHighwayItem.Red,
                        swapSnareAndHiHat ? DrumsHighwayItem.Red : DrumsHighwayItem.Yellow,
                        DrumsHighwayItem.Blue,
                        DrumsHighwayItem.Orange,
                        DrumsHighwayItem.Green
                    };
                }
            } else
            {
                FourLaneDrumsHighwayOrderingLength = 4;
                FourLaneDrumsHighwayOrdering = DEFAULT_FOUR_LANE_ORDERING;
                ProDrumsHighwayOrderingLength = 4;
                ProDrumsHighwayOrdering = DEFAULT_FOUR_LANE_ORDERING;
                FiveLaneDrumsHighwayOrderingLength = 5;
                FiveLaneDrumsHighwayOrdering = DEFAULT_FIVE_LANE_ORDERING;
            }

            if (Version >= 5)
            {
                StarPowerActivationType = (StarPowerActivationType) stream.ReadByte();
            }
            else
            {
                StarPowerActivationType = StarPowerActivationType.RightmostNote;
            }

            if (Version >= 6)
            {
                GameMode = (GameMode) stream.ReadByte();
            }
            else
            {
                GameMode = CurrentInstrument.ToNativeGameMode();
            }
            // The reserved-byte marker is defined only for native Elite bot recordings.
            IsBot &= GameMode == GameMode.EliteDrums;

            if (Version >= 7)
            {
                OpenLaneDisplayType = (OpenLaneDisplayType) stream.ReadByte();
            }
            else
            {
                OpenLaneDisplayType = OpenLaneDisplayType.Never;
            }

            if (Version >= 8)
            {
                FourLaneDrumsHighwayOrderingLength = stream.ReadByte();
                FourLaneDrumsHighwayOrdering = new DrumsHighwayItem[FourLaneDrumsHighwayOrderingLength];
                for (var i = 0; i < FourLaneDrumsHighwayOrderingLength; i++)
                {
                    FourLaneDrumsHighwayOrdering[i] = (DrumsHighwayItem)stream.ReadByte();
                }

                ProDrumsHighwayOrderingLength = stream.ReadByte();
                ProDrumsHighwayOrdering = new DrumsHighwayItem[ProDrumsHighwayOrderingLength];
                for (var i = 0; i < ProDrumsHighwayOrderingLength; i++)
                {
                    ProDrumsHighwayOrdering[i] = (DrumsHighwayItem) stream.ReadByte();
                }

                FiveLaneDrumsHighwayOrderingLength = stream.ReadByte();
                FiveLaneDrumsHighwayOrdering = new DrumsHighwayItem[FiveLaneDrumsHighwayOrderingLength];
                for (var i = 0; i < FiveLaneDrumsHighwayOrderingLength; i++)
                {
                    FiveLaneDrumsHighwayOrdering[i] = (DrumsHighwayItem) stream.ReadByte();
                }
            }

            if (Version >= 9)
            {
                RockMeterPreset = stream.ReadGuid();
            }

            // Version 14 reunifies the forked profile history: versions 9-13 were
            // independently claimed by the YOLO party-vocals line and by upstream
            // (RockMeterPreset at 9). This build follows the upstream interpretation
            // for <= 13 and serializes the YOLO-only fields starting at 14.
            if (Version >= 14)
            {
                _partyVocalsChartPreference = stream.ReadByte();
            }
            else
            {
                _partyVocalsChartPreference = (byte) PartyVocalsChartPreference.Harmony;
            }

            if (Version >= 14)
            {
                // Written as a presence flag followed by the instrument byte because
                // 0 is a valid Instrument value (FiveFretGuitar) and must not be
                // mistaken for "no target". Profiles from older replays predate the
                // explicit "Elite (To …)" options entirely, so they read as null and
                // keep loading whatever native track CurrentInstrument names. A value
                // outside the valid target domain (only 4-lane/Pro/5-lane — see
                // EliteDrumsDownchartRules) is a malformed or stale value, not a
                // playable target: it is read and discarded rather than trusted.
                EliteDrumsDownchartTarget = stream.ReadBoolean()
                    ? ReadValidDownchartTarget(ref stream)
                    : null;
            }

            // Version 15 adds native Elite hi-hat controls. Older replays use their defaults.
            AutoHiHatPedal = Version >= 15 ? stream.ReadBoolean() : true;
            NoHiHatPedal = Version >= 15 && stream.ReadBoolean();
            if (Version >= 16)
            {
                byte present = stream.ReadByte();
                if (present > 1) throw new InvalidDataException("Invalid resolved drum state presence flag");
                ReplayDrumPlayback = present != 0 ? ResolvedDrumPlayback.Deserialize(ref stream) : null;
                if (ReplayDrumPlayback != null && (GameMode != GameMode.EliteDrums ||
                    CurrentInstrument != ReplayDrumPlayback.RequestedOutput ||
                    CurrentDifficulty != ReplayDrumPlayback.BaseDifficulty || EliteDrumsDownchartTarget != null))
                    throw new InvalidDataException("Resolved drum state does not match replay profile");
            }

            // Version 17 appends the Elite Drums layout identity and, when the recorder
            // captured it, the resolved layout content. Replays from older versions
            // predate selectable layouts entirely: they read as the built-in Compact
            // layout with no content snapshot, and playback resolves from that identity.
            if (Version >= 17)
            {
                EliteDrumsLayout = stream.ReadGuid();
                byte layoutPresent = stream.ReadByte();
                if (layoutPresent > 1) throw new InvalidDataException("Invalid Elite Drums layout presence flag");
                ReplayEliteDrumsLayout = layoutPresent != 0 ? ReadEliteDrumsLayoutSnapshot(ref stream) : null;
            }
            else
            {
                EliteDrumsLayout = EliteDrumsLayoutPreset.CompactId;
            }

            // Historical replays have an explicit V default and never inherit
            // a current machine's global-setting migration.
            if (Version >= 18)
            {
                var layout = (DrumFlamLayout) stream.ReadByte();
                if (!IsValidFlamLayout(layout))
                    throw new InvalidDataException($"unsupported drum flam layout: {(byte)layout}");
                FlamLayout = layout;
            }
            KeepOriginalCymbalColors = Version >= 19 && stream.ReadBoolean();
            OneFretHiHatSustains = Version >= 20 && stream.ReadBoolean();
            HideHiHatSustains = Version >= 20 && stream.ReadBoolean();
        }

        /// <summary>
        /// Reads one serialized downchart target byte, accepting it only when it names
        /// a real target format (see <see cref="EliteDrumsDownchartRules.IsValidTarget"/>).
        /// Malformed or stale bytes read as "no target" so they can never pin gameplay
        /// to a track that does not exist. The stream is passed by ref because
        /// FixedArrayStream is a struct — a by-value copy would silently desynchronize
        /// the caller's read position.
        /// </summary>
        private static Instrument? ReadValidDownchartTarget(ref FixedArrayStream stream)
        {
            var target = (Instrument) stream.ReadByte();
            return EliteDrumsDownchartRules.IsValidTarget(target) ? target : null;
        }

        /// <summary>Bound, in UTF-8 bytes, for one serialized layout snapshot. Valid
        /// ten-slot layouts are far below this; anything larger is malformed, not a layout.</summary>
        private const int MAX_LAYOUT_SNAPSHOT_JSON_BYTES = 16 * 1024;

        /// <summary>Nesting bound for the snapshot document. A valid layout is three
        /// levels deep (object → slots array → slot object); anything past this is hostile.</summary>
        private const int MAX_LAYOUT_SNAPSHOT_JSON_DEPTH = 16;

        private static readonly Encoding STRICT_UTF8 = new UTF8Encoding(false, true);

        /// <summary>
        /// Reads one layout content snapshot: a presence-gated, length-prefixed JSON
        /// document. The length prefix is untrusted — it is checked against the byte
        /// bound and the bytes actually remaining before anything is decoded — and the
        /// decoded document must be strictly valid UTF-8, bounded-depth, free of
        /// duplicate properties, and must validate as structurally complete and
        /// runtime supported. Anything failing that is never activated: the replay is
        /// rejected as corrupt rather than replayed against a different layout.
        /// </summary>
        private static EliteDrumsLayoutPreset ReadEliteDrumsLayoutSnapshot(ref FixedArrayStream stream)
        {
            int length;
            try
            {
                length = stream.Read7BitEncodedInt();
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidDataException("Truncated Elite Drums layout snapshot length prefix", ex);
            }

            if (length < 0 || length > MAX_LAYOUT_SNAPSHOT_JSON_BYTES || length > stream.Remaining)
            {
                throw new InvalidDataException($"Invalid Elite Drums layout snapshot length {length}");
            }

            var bytes = new byte[length];
            for (int i = 0; i < length; i++)
            {
                bytes[i] = stream.ReadByte();
            }

            string json;
            try
            {
                json = STRICT_UTF8.GetString(bytes);
            }
            catch (DecoderFallbackException ex)
            {
                throw new InvalidDataException("Elite Drums layout snapshot is not valid UTF-8", ex);
            }

            EliteDrumsLayoutPreset layout;
            try
            {
                using var textReader = new StringReader(json);
                using var jsonReader = new JsonTextReader(textReader)
                {
                    MaxDepth = MAX_LAYOUT_SNAPSHOT_JSON_DEPTH
                };
                // JObject.Load with duplicate-property errors, then ToObject: a plain
                // DeserializeObject call would silently take the last duplicate value.
                var document = JObject.Load(jsonReader,
                    new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                while (jsonReader.Read())
                {
                    if (jsonReader.TokenType != JsonToken.Comment)
                    {
                        throw new JsonReaderException("Unexpected trailing content after the Elite Drums layout snapshot.");
                    }
                }
                layout = document.ToObject<EliteDrumsLayoutPreset>();
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                throw new InvalidDataException("Malformed Elite Drums layout snapshot", ex);
            }

            if (!EliteDrumsLayoutValidator.Validate(layout).IsRuntimeSupported)
            {
                throw new InvalidDataException(
                    "Elite Drums layout snapshot is not structurally complete and runtime supported");
            }
            return layout!;
        }

        /// <summary>
        /// Writes the layout content snapshot when one is captured. Only layouts the
        /// runtime could have played are recorded; the JSON is bounded by its UTF-8
        /// byte count (the reader's bound), so a write can never produce a replay
        /// this build refuses to read back.
        /// </summary>
        private void WriteEliteDrumsLayoutSnapshot(BinaryWriter writer)
        {
            if (ReplayEliteDrumsLayout is null)
            {
                writer.Write((byte) 0);
                return;
            }

            if (!EliteDrumsLayoutValidator.Validate(ReplayEliteDrumsLayout).IsRuntimeSupported)
            {
                throw new InvalidDataException(
                    "Cannot record an Elite Drums layout snapshot that is not runtime supported");
            }

            var json = JsonConvert.SerializeObject(ReplayEliteDrumsLayout);
            if (Encoding.UTF8.GetByteCount(json) > MAX_LAYOUT_SNAPSHOT_JSON_BYTES)
            {
                throw new InvalidDataException("Elite Drums layout snapshot JSON exceeds the size bound");
            }

            writer.Write((byte) 1);
            writer.Write(json);
        }

        public void AddSingleModifier(Modifier modifier)
        {
            // Remove conflicting modifiers first
            RemoveModifiers(ModifierConflicts.FromSingleModifier(modifier));
            CurrentModifiers |= modifier;
            _savedModifiers = CurrentModifiers;
        }

        public void RemoveModifiers(Modifier modifier)
        {
            CurrentModifiers &= ~modifier;
            _savedModifiers = CurrentModifiers;
        }

        public bool IsModifierActive(Modifier modifier)
        {
            return (CurrentModifiers & modifier) == modifier;
        }

        public void CopyModifiers(YargProfile profile)
        {
            // The modifiers of the other profile are guaranteed to be correct
            CurrentModifiers = profile.CurrentModifiers;
            _savedModifiers = CurrentModifiers;
        }

        /// <summary>
        /// Takes on another profile's modifiers for the current session only:
        /// gameplay (and anything else reading <see cref="CurrentModifiers"/>) sees
        /// the source profile's modifiers, while this profile's saved selection is
        /// left untouched and will be restored on the next load.
        /// </summary>
        public void ApplySessionModifiers(YargProfile profile)
        {
            CurrentModifiers = profile.CurrentModifiers;
        }

        /// <summary>
        /// Restores the gameplay-only modifier value after a transactional setup attempt.
        /// The saved modifier selection remains unchanged.
        /// </summary>
        public void RestoreSessionModifiers(Modifier modifiers)
        {
            CurrentModifiers = modifiers;
        }

        /// <summary>Copies saved and effective modifiers, including live MIDI initialization state,
        /// without running JSON load callbacks or changing either profile's instrument preference.</summary>
        public void CopyModifierState(YargProfile source)
        {
            _savedModifiers = source._savedModifiers;
            CurrentModifiers = source.CurrentModifiers;
            _midiDrumModifierVersion = source._midiDrumModifierVersion;
        }

        public const Modifier MIDI_DRUM_PREFERENCES = Modifier.EnableEliteUpconversion |
            Modifier.Enable2xKicks | Modifier.PreferEliteDowncharts;

        /// <summary>Persists only the MIDI preferences; ordinary Maestro adjustments remain session-only.</summary>
        public void CopyLiveMidiDrumPreferences(YargProfile source)
        {
            _savedModifiers = (_savedModifiers & ~MIDI_DRUM_PREFERENCES) |
                (source._savedModifiers & MIDI_DRUM_PREFERENCES);
            CurrentModifiers = (CurrentModifiers & ~MIDI_DRUM_PREFERENCES) |
                (source.CurrentModifiers & MIDI_DRUM_PREFERENCES);
            _midiDrumModifierVersion = source._midiDrumModifierVersion;
        }

        /// <summary>
        /// Discards any session-scoped modifiers (see <see cref="ApplySessionModifiers"/>)
        /// and puts the player's saved selection back in effect. Call when starting a
        /// fresh modifier-selection session so a previous song's imposed modifiers don't
        /// linger on the in-memory profile.
        /// </summary>
        public void RestoreSavedModifiers()
        {
            CurrentModifiers = _savedModifiers;
        }

        public void ApplyModifiers<TNote>(InstrumentDifficulty<TNote> track, SyncTrack syncTrack) where TNote : Note<TNote>
        {
            switch (GameMode)
            {
                case GameMode.FiveFretGuitar:
                case GameMode.SixFretGuitar:
                    if (track is not InstrumentDifficulty<GuitarNote> guitarTrack)
                    {
                        throw new InvalidOperationException("Cannot apply guitar modifiers to non-guitar track " +
                            $"with notes of {typeof(TNote)}!");
                    }

                    if (IsModifierActive(Modifier.OpensToGreens))
                    {
                        guitarTrack.ConvertFromOpenToGreen(syncTrack);
                    }
                    if (IsModifierActive(Modifier.AllStrums))
                    {
                        guitarTrack.ConvertToGuitarType(GuitarNoteType.Strum);
                    }
                    else if (IsModifierActive(Modifier.AllHopos))
                    {
                        guitarTrack.ConvertToGuitarType(GuitarNoteType.Hopo);
                    }
                    else if (IsModifierActive(Modifier.AllTaps))
                    {
                        guitarTrack.ConvertToGuitarType(GuitarNoteType.Tap);
                    }
                    else if (IsModifierActive(Modifier.HoposToTaps))
                    {
                        guitarTrack.ConvertFromTypeToType(GuitarNoteType.Hopo, GuitarNoteType.Tap);
                    }
                    else if (IsModifierActive(Modifier.TapsToHopos))
                    {
                        guitarTrack.ConvertFromTypeToType(GuitarNoteType.Tap, GuitarNoteType.Hopo);
                    }
                    else if (IsModifierActive(Modifier.RangeCompress))
                    {
                        guitarTrack.CompressGuitarRange();
                    }

                    break;
                case GameMode.EliteDrums:
                    if (track is InstrumentDifficulty<EliteDrumNote> eliteDrumsTrack && IsNativeEliteDrums)
                    {
                        if (IsModifierActive(Modifier.NoKicks)) eliteDrumsTrack.RemoveEliteKickDrumNotes();
                        if (NoHiHatPedal) eliteDrumsTrack.RemoveEliteHiHatPedalNotes();
                        if (IsModifierActive(Modifier.NoDynamics)) eliteDrumsTrack.RemoveEliteDynamics();
                        break;
                    }
                    // Generated targets and resolved native Pro/Four/Five fallbacks use
                    // the existing DrumNote modifier path unchanged.
                    if (track is InstrumentDifficulty<DrumNote> fallbackDrumsTrack &&
                        CurrentInstrument is Instrument.ProDrums or Instrument.FourLaneDrums or Instrument.FiveLaneDrums)
                    {
                        if (IsModifierActive(Modifier.NoKicks)) fallbackDrumsTrack.RemoveKickDrumNotes();
                        if (IsModifierActive(Modifier.NoDynamics)) fallbackDrumsTrack.RemoveDynamics();
                        else if (IsModifierActive(Modifier.NoKickDynamics)) fallbackDrumsTrack.RemoveKickDynamics();
                        break;
                    }
                    throw new InvalidOperationException("Cannot apply Elite drum modifiers to track " +
                        $"with notes of {typeof(TNote)} for {CurrentInstrument}!");
                case GameMode.FourLaneDrums:
                case GameMode.FiveLaneDrums:
                    if (track is not InstrumentDifficulty<DrumNote> drumsTrack)
                    {
                        throw new InvalidOperationException("Cannot apply drum modifiers to non-drums track " +
                            $"with notes of {typeof(TNote)}!");
                    }

                    if (IsModifierActive(Modifier.NoKicks))
                    {
                        drumsTrack.RemoveKickDrumNotes();
                    }

                    if (IsModifierActive(Modifier.NoDynamics))
                    {
                        drumsTrack.RemoveDynamics();
                    }
                    else if (IsModifierActive(Modifier.NoKickDynamics))
                    {
                        drumsTrack.RemoveKickDynamics();
                    }

                    break;
                case GameMode.ProKeys:
                    if (track is InstrumentDifficulty<ProKeysNote> proKeysTrack)
                    {
                        // Apply Pro Keys modifiers (none exist currently)
                        break;
                    }

                    if (track is InstrumentDifficulty<GuitarNote> fiveLaneKeysTrack)
                    {
                        // Apply Five-Lane Keys modifiers
                        if (IsModifierActive(Modifier.RangeCompress))
                        {
                            fiveLaneKeysTrack.CompressGuitarRange();
                        }
                        if (IsModifierActive(Modifier.OpensToGreens))
                        {
                            fiveLaneKeysTrack.ConvertFromOpenToGreen(syncTrack);
                        }
                        break;
                    }

                    else
                    {
                        throw new InvalidOperationException("Cannot apply keys modifiers to non-keys and non-guitar " +
                            $"track with notes of {typeof(TNote)}!");
                    }
                case GameMode.Vocals:
                case GameMode.PartyVocals:
                            throw new InvalidOperationException("For vocals, use ApplyVocalModifiers instead!");
                        }
        }

        public void ApplyVocalModifiers(VocalsPart vocalsPart, int partIndex)
        {
            var unpitchedForPart = partIndex switch
            {
                0 => Modifier.UnpitchedOnly,
                1 => Modifier.UnpitchedHarm2,
                2 => Modifier.UnpitchedHarm3,
                _ => Modifier.None,
            };

            if (IsModifierActive(unpitchedForPart))
            {
                vocalsPart.ConvertAllToUnpitched();
            }

            if (IsModifierActive(Modifier.NoVocalPercussion))
            {
                vocalsPart.RemovePercussion();
            }
        }

        public void EnsureValidInstrument()
        {
            if (!HasValidInstrument)
            {
                CurrentInstrument = GameMode.PossibleInstruments()[0];
            }

            ValidatePreferredInstrument();
        }

        [OnDeserialized]
        public void ValidateJsonDeserialization(StreamingContext context)
        {
            MarkExpandingFrets ??= _legacyHeldCenterDots;
            if (_legacyFretDotStart.HasValue && !_smallFretDotPercent.HasValue)
            {
                SmallFretDotPercent = Math.Clamp(FretDotSizePercent, 25, 200) *
                    Math.Clamp(_legacyFretDotStart.Value, 25, 100) / 100f;
            }
            if (OpenHatGlow is not (DrumOpenHatGlow.Static or DrumOpenHatGlow.Radial or DrumOpenHatGlow.WholeSurface or DrumOpenHatGlow.CircularSweep
                or DrumOpenHatGlow.StaticShadow or DrumOpenHatGlow.PulsingShadow))
                OpenHatGlow = DrumOpenHatGlowExtensions.DEFAULT_MODE;

            // Seed the effective harmony index from the saved preference; it is
            // re-resolved against each song's part count in difficulty select.
            _harmonyIndex = _harmonyIndexFallback;

            ValidatePreferredInstrument();

            // The saved modifier selection is the serialized source of truth;
            // a freshly loaded profile starts with it in effect.
            CurrentModifiers = _savedModifiers;
            InitializeLiveMidiDrumModifiers();
        }

        private void ValidatePreferredInstrument()
        {
            if (!GameMode.PossibleInstruments().Contains(PreferredInstrument))
            {
                PreferredInstrument = HasValidInstrument ? CurrentInstrument : GameMode.PossibleInstruments()[0];
            }
        }

        public void ClaimProfile()
        {
            LastUsed = DateTime.Now;
        }

        /// <summary>Capture replay profile values without sharing mutable live profile state.</summary>
        public YargProfile CreateReplaySnapshot()
        {
            var snapshot = (YargProfile) MemberwiseClone();
            snapshot.FourLaneDrumsHighwayOrdering = (DrumsHighwayItem[]) FourLaneDrumsHighwayOrdering.Clone();
            snapshot.ProDrumsHighwayOrdering = (DrumsHighwayItem[]) ProDrumsHighwayOrdering.Clone();
            snapshot.FiveLaneDrumsHighwayOrdering = (DrumsHighwayItem[]) FiveLaneDrumsHighwayOrdering.Clone();
            snapshot.ReplayDrumPlayback = ReplayDrumPlayback?.Copy();
            snapshot.ReplayEliteDrumsLayout = ReplayEliteDrumsLayout?.Copy();
            return snapshot;
        }

        // For replay serialization
        public void Serialize(BinaryWriter writer)
        {
            writer.Write(PROFILE_VERSION);

            writer.Write(Name);

            writer.Write(EnginePreset);

            writer.Write(ThemePreset);
            writer.Write(ColorProfile);
            writer.Write(CameraPreset);
            writer.Write(HighwayPreset);

            // This uses CurrentInstrument instead of PreferredInstrument because in replays we only care
            // what instrument is actually being used for the current chart
            writer.Write((byte) CurrentInstrument);
            writer.Write((byte) CurrentDifficulty);
            writer.Write((ulong) CurrentModifiers);
            writer.Write(_harmonyIndex);

            writer.Write(NoteSpeed);
            writer.Write(HighwayLength);
            writer.Write(LeftyFlip);

            writer.Write(RangeEnabled);

            writer.Write(UseCymbalModels);
            // Superseded ordering bytes carry a tagged native Elite bot marker.
            // Length and version stay unchanged; old readers ignore these modern-profile bytes.
            bool eliteBot = IsBot && GameMode == GameMode.EliteDrums;
            writer.Write(eliteBot ? (byte)0x59 : (byte)0);
            writer.Write(eliteBot ? (byte)0x42 : (byte)0);
            writer.Write(eliteBot ? (byte)1 : (byte)0);

            writer.Write((byte) StarPowerActivationType);

            writer.Write((byte) GameMode);

            writer.Write((byte) OpenLaneDisplayType);

            writer.Write((byte) FourLaneDrumsHighwayOrdering.Length);
            foreach (var item in FourLaneDrumsHighwayOrdering)
            {
                writer.Write((byte) item);
            }

            writer.Write((byte) ProDrumsHighwayOrdering.Length);
            foreach (var item in ProDrumsHighwayOrdering)
            {
                writer.Write((byte) item);
            }

            writer.Write((byte) FiveLaneDrumsHighwayOrdering.Length);
            foreach (var item in FiveLaneDrumsHighwayOrdering)
            {
                writer.Write((byte) item);
            }

            writer.Write(RockMeterPreset);

            // Version 14+: Party Vocals chart preference (Solo vs HARM). Determines
            // scored notes, so it must be captured for deterministic replay playback.
            writer.Write(_partyVocalsChartPreference);

            // Version 14+: the explicit "Elite (To …)" downchart output target, when one
            // is active. It selects which drums track the run was played on, so a replay
            // must reproduce it or it would re-simulate against a different chart.
            if (EliteDrumsDownchartTarget is { } downchartTarget)
            {
                writer.Write(true);
                writer.Write((byte) downchartTarget);
            }
            else
            {
                writer.Write(false);
            }

            // Version 15+: native Elite pedal settings affect the played chart and inputs.
            writer.Write(AutoHiHatPedal);
            writer.Write(NoHiHatPedal);

            // Version 16 appends the resolved chart policy without changing the v15 prefix.
            writer.Write(ReplayDrumPlayback != null);
            ReplayDrumPlayback?.Serialize(writer);

            // Version 17 appends the Elite Drums layout identity and, when captured,
            // the resolved layout content needed to reproduce the recorded lanes.
            writer.Write(EliteDrumsLayout);
            WriteEliteDrumsLayoutSnapshot(writer);

            // Version 18 appends the profile-owned visual flam layout.
            writer.Write((byte) FlamLayout);
            // Version 19 appends the local merged-cymbal color preference.
            writer.Write(KeepOriginalCymbalColors);
            writer.Write(OneFretHiHatSustains);
            writer.Write(HideHiHatSustains);
        }

        private static DrumsHighwayItem[] DEFAULT_FOUR_LANE_ORDERING = new DrumsHighwayItem[] {
            DrumsHighwayItem.Red,
            DrumsHighwayItem.Yellow,
            DrumsHighwayItem.Blue,
            DrumsHighwayItem.Green
        };

        private static DrumsHighwayItem[] DEFAULT_FIVE_LANE_ORDERING = new DrumsHighwayItem[] {
            DrumsHighwayItem.Red,
            DrumsHighwayItem.Yellow,
            DrumsHighwayItem.Blue,
            DrumsHighwayItem.Orange,
            DrumsHighwayItem.Green
        };
    }
}
