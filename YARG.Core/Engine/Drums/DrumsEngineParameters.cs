// pattern: Imperative Shell
using System;
using System.IO;
using YARG.Core.Extensions;
using YARG.Core.Chart;
using YARG.Core.IO;
using YARG.Core.Replays;

namespace YARG.Core.Engine.Drums
{
    public class DrumsEngineParameters : BaseEngineParameters
    {
        public const byte LEGACY_ELITE_FILL_RULESET = 0;
        public const byte LEGACY_CLASSIC_ARTICULATIONS = 0;
        public const byte CLASSIC_ARTICULATIONS_V1 = 1;
        public const byte CLASSIC_ARTICULATIONS_V2 = 2;
        public const byte CURRENT_CLASSIC_ARTICULATIONS = CLASSIC_ARTICULATIONS_V2;
        public readonly byte ClassicArticulationRuleset;
        /// <summary>Recorded cymbal target and input-alias policy; independent of display preferences.</summary>
        public readonly byte EliteCymbalMergePolicy;
        /// <summary>Selects corrected generated disco geometry; old recordings retain their historical conversion.</summary>
        public readonly bool CorrectedDrumStemRouting;
        public const byte ELITE_FILL_RULESET_V1 = 1;
        public const float DEFAULT_ENTRY_GRACE_MULTIPLIER = 2f;
        public const double DEFAULT_HI_HAT_CLOSURE_WINDOW = .030;

        public const byte DEFAULT_CLATTER_EARLY_MS = 50;
        public const byte DEFAULT_CLATTER_LATE_MS = 15;
        public readonly byte ClatterEarlyMs;
        public readonly byte ClatterLateMs;

        public readonly byte EliteHiHatSustains;
        public readonly bool HiHatClosureSuppression;
        public readonly bool LenientHiHatArticulation;
        public readonly bool AlternateGhostScoring;
        /// <summary>Accept pedal closures and discrete stomps for splash gems; frozen for replay compatibility.</summary>
        public readonly bool StompSatisfiesSplash;
        public enum NativeLaneRules : byte
        {
            RequireOpener,
            AllowLateEntry,
            ProtectPlayableInterval
        }

        public readonly NativeLaneRules LaneRules;
        /// <summary>Physical seconds, before song-speed conversion.</summary>
        public readonly double HiHatClosureWindow;

        public enum DrumMode : byte
        {
            NonProFourLane,
            ProFourLane,
            FiveLane,
            Elite
        }

        /// <summary>
        /// What mode the inputs should be processed in.
        /// </summary>
        public readonly DrumMode Mode;

        //Ghost notes are below this threshold, Accent notes are above 1 - threshold
        public readonly float VelocityThreshold;

        // The maximum allowed time (seconds) between notes to use context-sensitive velocity scoring
        public readonly float SituationalVelocityWindow;

        // Whether or not we can earn more star power while its already active
        public readonly bool NoStarPowerOverlap;

        /// <summary>Version of the Elite hand-fill rules used by this parameter payload.</summary>
        public readonly byte EliteFillRuleset;

        /// <summary>Multiplier applied to the V1 fill entry grace window.</summary>
        public readonly float EntryGraceMultiplier;

        public DrumsEngineParameters(HitWindowSettings hitWindow, int maxMultiplier, float[] starMultiplierThresholds, float[] soloBonusStarMultiplierThresholds,
            DrumMode mode, bool noStarPowerOverlap, bool enableLanes, byte eliteFillRuleset = 0,
            float entryGraceMultiplier = DEFAULT_ENTRY_GRACE_MULTIPLIER,
            bool hiHatClosureSuppression = false, double hiHatClosureWindow = DEFAULT_HI_HAT_CLOSURE_WINDOW,
            byte classicArticulationRuleset = CURRENT_CLASSIC_ARTICULATIONS,
            byte eliteCymbalMergePolicy = EliteDrumsCymbalProjection.CURRENT_POLICY,
            byte eliteHiHatSustains = 2, bool lenientHiHatArticulation = false, bool alternateGhostScoring = false,
            NativeLaneRules laneRules = NativeLaneRules.ProtectPlayableInterval, bool stompSatisfiesSplash = true,
            bool correctedDrumStemRouting = true, byte clatterEarlyMs = DEFAULT_CLATTER_EARLY_MS,
            byte clatterLateMs = DEFAULT_CLATTER_LATE_MS)
            : base(hitWindow, maxMultiplier, 0, 0, starMultiplierThresholds, soloBonusStarMultiplierThresholds, enableLanes)
        {
            ClatterEarlyMs = clatterEarlyMs;
            ClatterLateMs = clatterLateMs;
            ValidateClatterWindows();
            EliteHiHatSustains = eliteHiHatSustains;
            if (eliteHiHatSustains > 2) throw new ArgumentOutOfRangeException(nameof(eliteHiHatSustains));
            Mode = mode;
            VelocityThreshold = 0.35f;
            SituationalVelocityWindow = 1.5f;
            NoStarPowerOverlap = noStarPowerOverlap;
            EliteFillRuleset = eliteFillRuleset;
            EntryGraceMultiplier = entryGraceMultiplier;
            HiHatClosureSuppression = hiHatClosureSuppression;
            LenientHiHatArticulation = lenientHiHatArticulation;
            AlternateGhostScoring = alternateGhostScoring;
            StompSatisfiesSplash = stompSatisfiesSplash;
            CorrectedDrumStemRouting = correctedDrumStemRouting;
            LaneRules = laneRules;
            if (LaneRules > NativeLaneRules.ProtectPlayableInterval)
                throw new ArgumentOutOfRangeException(nameof(laneRules));
            HiHatClosureWindow = hiHatClosureWindow;
            ClassicArticulationRuleset = classicArticulationRuleset;
            EliteCymbalMergePolicy = eliteCymbalMergePolicy;
            EliteDrumsCymbalProjection.ValidatePolicy(EliteCymbalMergePolicy);
            ValidateClassicArticulations();
            ValidateEliteFillParameters();
            ValidateHiHatClosureWindow();
        }

        public DrumsEngineParameters(ref FixedArrayStream stream, int version)
            : base(ref stream, version)
        {
            Mode = (DrumMode) stream.ReadByte();
            VelocityThreshold = stream.Read<float>(Endianness.Little);
            SituationalVelocityWindow = stream.Read<float>(Endianness.Little);
            if (version >= 9) {
                NoStarPowerOverlap = stream.ReadBoolean();
            }

            // Replay v20 adds Elite fill parameters after the existing drum payload.
            // Older payloads are intentionally interpreted as legacy behavior.
            if (version >= ReplayIO.ELITE_FILL_MIN)
            {
                EliteFillRuleset = stream.ReadByte();
                EntryGraceMultiplier = stream.Read<float>(Endianness.Little);
                ValidateEliteFillParameters();
            }
            else
            {
                EliteFillRuleset = LEGACY_ELITE_FILL_RULESET;
                EntryGraceMultiplier = DEFAULT_ENTRY_GRACE_MULTIPLIER;
            }
            if (version >= ReplayIO.HI_HAT_CLOSURE_MIN)
            {
                HiHatClosureSuppression = stream.ReadBoolean();
                HiHatClosureWindow = stream.Read<double>(Endianness.Little);
                ValidateHiHatClosureWindow();
            }
            else
            {
                HiHatClosureSuppression = false;
                HiHatClosureWindow = DEFAULT_HI_HAT_CLOSURE_WINDOW;
            }
            ClassicArticulationRuleset = version >= ReplayIO.CLASSIC_DRUM_ARTICULATIONS_MIN
                ? stream.ReadByte() : LEGACY_CLASSIC_ARTICULATIONS;
            ValidateClassicArticulations();
            EliteCymbalMergePolicy = version >= ReplayIO.ELITE_CYMBAL_MERGES_MIN
                ? stream.ReadByte() : EliteDrumsCymbalProjection.LEGACY_POLICY;
            EliteDrumsCymbalProjection.ValidatePolicy(EliteCymbalMergePolicy);
            EliteHiHatSustains = version >= ReplayIO.HI_HAT_SUSTAINS_MIN ? stream.ReadByte() : (byte)0;
            if (EliteHiHatSustains > 2) throw new InvalidDataException("Unsupported hi-hat sustain ruleset.");
            if (version >= ReplayIO.EXPERIMENTAL_DRUM_SCORING_MIN)
            {
                LenientHiHatArticulation = stream.ReadBoolean();
                AlternateGhostScoring = stream.ReadBoolean();
            }
            if (version >= ReplayIO.PLAYABLE_LANE_PROTECTION_MIN)
            {
                LaneRules = (NativeLaneRules) stream.ReadByte();
                if (LaneRules > NativeLaneRules.ProtectPlayableInterval)
                    throw new InvalidDataException($"Unsupported Elite drum lane ruleset: {LaneRules}");
            }
            else if (version >= ReplayIO.LATE_DRUM_LANE_ENTRY_MIN && stream.ReadBoolean())
            {
                LaneRules = NativeLaneRules.AllowLateEntry;
            }
            StompSatisfiesSplash = version >= ReplayIO.HI_HAT_PEDAL_HIT_MIN && stream.ReadBoolean();
            CorrectedDrumStemRouting = version >= ReplayIO.CORRECTED_DRUM_STEM_ROUTING_MIN && stream.ReadBoolean();
            if (version >= ReplayIO.HAT_CLATTER_MIN)
            {
                ClatterEarlyMs = stream.ReadByte();
                ClatterLateMs = stream.ReadByte();
                ValidateClatterWindows();
            }
        }

        public override void Serialize(BinaryWriter writer)
        {
            base.Serialize(writer);

            writer.Write((byte) Mode);
            writer.Write(VelocityThreshold);
            writer.Write(SituationalVelocityWindow);
            writer.Write(NoStarPowerOverlap);
            writer.Write(EliteFillRuleset);
            writer.Write(EntryGraceMultiplier);
            writer.Write(HiHatClosureSuppression);
            writer.Write(HiHatClosureWindow);
            writer.Write(ClassicArticulationRuleset);
            writer.Write(EliteCymbalMergePolicy);
            writer.Write(EliteHiHatSustains);
            writer.Write(LenientHiHatArticulation);
            writer.Write(AlternateGhostScoring);
            writer.Write((byte) LaneRules);
            writer.Write(StompSatisfiesSplash);
            writer.Write(CorrectedDrumStemRouting);
            writer.Write(ClatterEarlyMs);
            writer.Write(ClatterLateMs);
        }

        private void ValidateClatterWindows()
        {
            if (ClatterEarlyMs > 100 || ClatterLateMs > 100)
                throw new InvalidDataException("Hi-hat clatter windows must be between 0 and 100 ms.");
        }

        private void ValidateClassicArticulations()
        {
            if (ClassicArticulationRuleset > CURRENT_CLASSIC_ARTICULATIONS)
                throw new InvalidDataException($"Unsupported classic drum articulation ruleset: {ClassicArticulationRuleset}");
        }

        private void ValidateHiHatClosureWindow()
        {
            if (double.IsNaN(HiHatClosureWindow) || double.IsInfinity(HiHatClosureWindow) ||
                HiHatClosureWindow <= 0 || HiHatClosureWindow > .1)
                throw new InvalidDataException($"Invalid hi-hat closure window: {HiHatClosureWindow}");
        }

        private void ValidateEliteFillParameters()
        {
            if (EliteFillRuleset > ELITE_FILL_RULESET_V1)
            {
                throw new InvalidDataException($"Unsupported Elite fill ruleset: {EliteFillRuleset}");
            }

            if (float.IsNaN(EntryGraceMultiplier) || float.IsInfinity(EntryGraceMultiplier) ||
                EntryGraceMultiplier <= 0)
            {
                throw new InvalidDataException($"Invalid Elite entry grace multiplier: {EntryGraceMultiplier}");
            }
        }

        public override string ToString()
        {
            return
                $"{base.ToString()}\n" +
                $"Velocity threshold: {VelocityThreshold}\n" +
                $"Situational velocity window: {SituationalVelocityWindow}\n" +
                $"No star power overlap: {NoStarPowerOverlap}";
        }
    }
}
