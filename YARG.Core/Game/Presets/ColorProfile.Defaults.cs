using System.Collections.Generic;
using System.Drawing;
using YARG.Core.Game.Settings;

namespace YARG.Core.Game
{
    public partial class ColorProfile
    {
        #region Default Colors

        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultPurple = Color.FromArgb(0xFF, 0xC8, 0x00, 0xFF); // #C800FF
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultGreen  = Color.FromArgb(0xFF, 0x79, 0xD3, 0x04); // #79D304
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultRed    = Color.FromArgb(0xFF, 0xFF, 0x1D, 0x23); // #FF1D23
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultYellow = Color.FromArgb(0xFF, 0xFF, 0xE9, 0x00); // #FFE900
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultBlue   = Color.FromArgb(0xFF, 0x00, 0xBF, 0xFF); // #00BFFF
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultOrange = Color.FromArgb(0xFF, 0xFF, 0x84, 0x00); // #FF8400
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultSilver = Color.FromArgb(0xFF, 0x20, 0x20, 0x20); // #202020
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultWildcard = Color.FromArgb(0xFF, 0xA0, 0xD0, 0x10); // #A0D010 (only lightness really matters)

        // Values bright enough to look good on silver frets make silver notes look white like SP notes,
        // so silver gets separate fret and note colors
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultSilverFret = Color.FromArgb(0xFF, 0xBF, 0xBF, 0xBF); // #AAAAAA

        // By default, use these colors for notes only, not fret coloring or particles
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultRedCymbal    = Color.FromArgb(0xFF, 0xF0, 0x20, 0x40); // #F02040
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultYellowCymbal = Color.FromArgb(0xFF, 0xFF, 0xD0, 0x10); // #FFD010
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultBlueCymbal   = Color.FromArgb(0xFF, 0x20, 0x90, 0xFF); // #2090FF
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultGreenCymbal  = Color.FromArgb(0xFF, 0xA0, 0xD0, 0x10); // #A0D010

        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultStarpower = Color.White; // #FFFFFF
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultWildcardStarpower = Color.FromArgb(0xFF, 0xFF, 0x80, 0xFF);

        // Overly saturate colors compared to the defaults for activations
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultPurpleActivationNote = Color.FromArgb(0xFF, 0xFF, 0x00, 0xFF); // #FFFF00
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultRedActivationNote    = Color.FromArgb(0xFF, 0xFF, 0x00, 0x00); // #FF0000
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultYellowActivationNote = Color.FromArgb(0xFF, 0xFF, 0xFF, 0x00); // #FFFF00
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultBlueActivationNote   = Color.FromArgb(0xFF, 0x00, 0xAA, 0xFF); // #00AAFF
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultOrangeActivationNote = Color.FromArgb(0xFF, 0xFF, 0xA5, 0x00); // #FFA500
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultGreenActivationNote  = Color.FromArgb(0xFF, 0x00, 0xFF, 0x00); // #00FF00
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultSilverActivationNote = Color.FromArgb(0xFF, 0xDD, 0xDD, 0xDD); // #DDDDDD

        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultMetal          = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF); // #FFFFFF
        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultMetalStarPower = Color.FromArgb(0xFF, 0xFF, 0xD7, 0x00); // #FFD700

        [SettingType(SettingType.Ignore)]
        public static readonly Color DefaultMiss = Color.FromArgb(0xFF, 0x90, 0x90, 0x90); // #909090

        #endregion

        #region Circular Colors

        private static readonly Color CircularPurple = Color.FromArgb(0xFF, 0xBE, 0x0F, 0xFF); // #BE0FFF
        private static readonly Color CircularGreen  = Color.FromArgb(0xFF, 0x00, 0xC9, 0x0E); // #00C90E
        private static readonly Color CircularRed    = Color.FromArgb(0xFF, 0xC3, 0x00, 0x00); // #C30000
        private static readonly Color CircularYellow = Color.FromArgb(0xFF, 0xF5, 0xD0, 0x00); // #F5D000
        private static readonly Color CircularBlue   = Color.FromArgb(0xFF, 0x00, 0x5C, 0xF5); // #005CF5
        private static readonly Color CircularOrange = Color.FromArgb(0xFF, 0xFF, 0x84, 0x00); // #FF8400

        private static readonly Color CircularStarpower = Color.FromArgb(0xFF, 0x13, 0xD9, 0xEA); // #13D9EA

        #endregion

        #region April Fools Colors

        private static readonly Color AprilFoolsGreen  = Color.FromArgb(0xFF, 0x24, 0xB9, 0x00); // #24B900
        private static readonly Color AprilFoolsRed    = Color.FromArgb(0xFF, 0xD1, 0x13, 0x00); // #D11300
        private static readonly Color AprilFoolsYellow = Color.FromArgb(0xFF, 0xD1, 0xA7, 0x00); // #D1A700
        private static readonly Color AprilFoolsBlue   = Color.FromArgb(0xFF, 0x00, 0x1A, 0xDC); // #001ADC
        private static readonly Color AprilFoolsPurple = Color.FromArgb(0xFF, 0xEB, 0x00, 0xD1); // #EB00D1

        #endregion

        public static ColorProfile Default = new("Default", true);

        public static readonly ColorProfile EliteCompact = new("Elite Compact", true)
        {
            EliteDrums = new EliteDrumsColors
            {
                HatIndifferentNote = Color.FromArgb(0xFF, 0xC4, 0x08),
                HatOpenNote = Color.FromArgb(0xFF, 0xCE, 0x00),
                HatClosedNote = Color.FromArgb(0xFF, 0xAE, 0x10),
                LeftCrashNote = Color.FromArgb(0xB0, 0x00, 0xFF),
                RightCrashNote = Color.FromArgb(0x79, 0xD3, 0x04),
                Tom1Note = Color.FromArgb(0x50, 0xA0, 0xFF),
                Tom2Note = Color.FromArgb(0x40, 0x70, 0xFF),
                Tom3Note = Color.FromArgb(0x00, 0x00, 0xC0),
                KickNote = Color.FromArgb(0xFF, 0x84, 0x00),
                DoubleKickNote = Color.FromArgb(0x09, 0x07, 0x00),
                KickFlamNote = Color.FromArgb(0xD5, 0x00, 0xFF),
                StompNote = Color.FromArgb(0x00, 0x7B, 0xFF),
                SplashNote = Color.FromArgb(0xC0, 0x00, 0xC0),
                SnareStarpower = Color.FromArgb(0xFF, 0xD0, 0xD0),
                HatOpenStarpower = Color.FromArgb(0xE0, 0xF8, 0xFF),
                HatClosedStarpower = Color.FromArgb(0xFF, 0xF0, 0xCE),
                LeftCrashStarpower = Color.FromArgb(0xFF, 0xE0, 0xFF),
                RideStarpower = Color.FromArgb(0xFF, 0xE0, 0xCC),
                RightCrashStarpower = Color.FromArgb(0xE0, 0xFF, 0xE0),
                StompStarpower = Color.FromArgb(0xD0, 0xD0, 0xFF),
                SplashStarpower = Color.FromArgb(0xFF, 0xD0, 0xFF),
                LeftCrashInputEffect = Color.FromArgb(0xB0, 0x00, 0xFF),
                Tom1InputEffect = Color.FromArgb(0x50, 0xA0, 0xFF),
                Tom2InputEffect = Color.FromArgb(0x30, 0x60, 0xE0),
                Tom3InputEffect = Color.FromArgb(0x10, 0x20, 0xD0),
                KickInputEffect = Color.FromArgb(0xFF, 0x84, 0x00),
                StompInputEffect = Color.FromArgb(0x00, 0x7B, 0xFF),
                SplashInputEffect = Color.FromArgb(0xC0, 0x00, 0xC0),
                Fret6 = Color.FromArgb(0xAA, 0x00, 0xFF),
                Fret7 = Color.FromArgb(0x00, 0x00, 0xA0),
                Fret8 = Color.FromArgb(0xD0, 0xD0, 0xD0),
                Fret9 = Color.FromArgb(0x70, 0x70, 0x70),
                Fret10 = Color.FromArgb(0x40, 0x40, 0x40),
                Fret6Inner = Color.FromArgb(0xAA, 0x00, 0xFF),
                Fret7Inner = Color.FromArgb(0x00, 0x00, 0xA0),
                Fret8Inner = Color.FromArgb(0xA0, 0xA0, 0xA0),
                Fret9Inner = Color.FromArgb(0x70, 0x70, 0x70),
                Fret10Inner = Color.FromArgb(0x40, 0x40, 0x40),
            }
        };

        /// <summary>Resolve the built-in Default selection for Compact, including a renamed copy of the layout.</summary>
        public static ColorProfile ForEliteLayout(ColorProfile selected, EliteDrumsLayoutPreset? layout)
        {
            if (selected != Default) return selected;
            if (layout == null) return EliteCompact;
            var compact = EliteDrumsLayoutPreset.Compact;
            if (layout.Slots.Length != compact.Slots.Length) return selected;
            for (int i = 0; i < compact.Slots.Length; i++)
            {
                var slot = layout.Slots[i];
                var expected = compact.Slots[i];
                if (slot?.Kind != expected.Kind || slot.Drum != expected.Drum || slot.Cymbal != expected.Cymbal)
                    return selected;
            }
            return EliteCompact;
        }

        public static readonly ColorProfile Fiesta = CreateQuincenaColors();
        public static readonly ColorProfile Elite = CreateEliteColors();

        private static ColorProfile CreateQuincenaColors()
        {
            var profile = new ColorProfile("Fourteen Night Fiesta", true) { Name = "Quincena Fiesta" };
            var kit = profile.EliteDrums;
            kit.HatIndifferentNote = DefaultYellow;
            kit.HatOpenNote = kit.HatClosedNote = Color.FromArgb(0xFF, 0xC0, 0x00);
            kit.LeftCrashNote = kit.LeftCrashInputEffect = Color.FromArgb(0x80, 0x00, 0xFF);
            kit.RightCrashNote = Color.FromArgb(0x00, 0xD0, 0x00);
            kit.Tom1Note = kit.Tom1InputEffect = DefaultYellow;
            kit.Tom2Note = kit.Tom2InputEffect = DefaultBlue;
            kit.Tom3Note = Color.FromArgb(0x00, 0xB0, 0x00);
            kit.KickNote = kit.KickFret = Color.FromArgb(0xA0, 0x60, 0x00);
            kit.DoubleKickNote = kit.DoubleKickFret = Color.FromArgb(0x70, 0x40, 0x00);
            kit.KickInputEffect = kit.DoubleKickInputEffect = Color.FromArgb(0xFF, 0x80, 0x00);
            kit.StompNote = Color.FromArgb(0x80, 0xFF, 0xC0);
            kit.SplashNote = Color.FromArgb(0xFF, 0x80, 0xC0);
            kit.Metal = Color.FromArgb(0xB0, 0xB0, 0xB0);
            kit.NormalKickGlow = 0.15f;
            kit.SecondKickGlow = 0.1f;
            kit.AccentGlowPercent = 115f;

            var starPower = Color.FromArgb(0xD0, 0xF0, 0xFF);
            var peach = Color.FromArgb(0xFF, 0x85, 0x51);

            var guitar = profile.FiveFretGuitar;
            guitar.TapStripEmission = 0f;
            guitar.OpenNoteGlow = 0.3f;
            guitar.OpenNoteStarPowerGlow = guitar.OpenHopoStarPowerGlow = 0.7f;
            guitar.OpenHopoGlow = 0.2f;
            guitar.HopoGlowPercent = 112f;
            guitar.OpenFret = guitar.OpenFretInner = guitar.OpenParticles = Color.FromArgb(0xA0, 0x00, 0xFF);
            guitar.OpenNote = Color.FromArgb(0xA0, 0x00, 0xFF);
            guitar.GreenFret = guitar.GreenParticles = guitar.GreenNote = Color.FromArgb(0x00, 0xFF, 0x04);
            guitar.RedFret = guitar.RedParticles = guitar.RedNote = Color.FromArgb(0xFF, 0x00, 0x00);
            guitar.YellowFret = guitar.YellowParticles = guitar.YellowNote = Color.FromArgb(0xFF, 0xD0, 0x00);
            guitar.BlueFret = guitar.BlueParticles = guitar.BlueNote = Color.FromArgb(0x00, 0x20, 0xF0);
            guitar.OrangeFret = guitar.OrangeParticles = guitar.OrangeNote = Color.FromArgb(0xFF, 0x70, 0x00);
            guitar.GreenFretInner = Color.FromArgb(0x40, 0xFF, 0x04);
            guitar.RedFretInner = Color.FromArgb(0xF0, 0x20, 0x20);
            guitar.YellowFretInner = Color.FromArgb(0xFF, 0xD0, 0x80);
            guitar.BlueFretInner = Color.FromArgb(0x00, 0xBF, 0xFF);
            guitar.OrangeFretInner = Color.FromArgb(0xFF, 0x80, 0x40);
            guitar.OpenNoteStarPower = guitar.GreenNoteStarPower = guitar.RedNoteStarPower = starPower;
            guitar.YellowNoteStarPower = guitar.BlueNoteStarPower = guitar.OrangeNoteStarPower = starPower;
            guitar.OpenHopoNote = Color.FromArgb(0xFF, 0x00, 0xA0);
            guitar.OpenHopoNoteStarPower = Color.FromArgb(0xA0, 0xC0, 0xC0);
            guitar.Metal = Color.FromArgb(0x80, 0x80, 0x80);
            guitar.MetalStarPower = peach;
            guitar.Miss = Color.FromArgb(0x90, 0x90, 0x90);

            var four = profile.FourLaneDrums;
            four.KickFret = four.KickParticles = four.KickNote = Color.FromArgb(0xFF, 0x70, 0x00);
            four.RedFret = four.RedParticles = four.RedDrum = Color.FromArgb(0xFF, 0x00, 0x00);
            four.RedPadActivationNote = four.RedCymbalActivationNote = Color.FromArgb(0xFF, 0x00, 0x00);
            four.YellowFret = four.YellowParticles = four.YellowDrum = Color.FromArgb(0xFF, 0xD0, 0x00);
            four.BlueFret = four.BlueParticles = four.BlueDrum = Color.FromArgb(0x00, 0x20, 0xF0);
            four.GreenFret = four.GreenParticles = four.GreenDrum = Color.FromArgb(0x00, 0xFF, 0x04);
            four.RedCymbalFret = four.RedCymbalParticles = four.RedCymbal = Color.FromArgb(0xC0, 0x00, 0x00);
            four.YellowCymbalFret = four.YellowCymbalParticles = four.YellowCymbal = Color.FromArgb(0xBF, 0x9C, 0x00);
            four.BlueCymbalFret = four.BlueCymbalParticles = four.BlueCymbal = Color.FromArgb(0x00, 0x18, 0xB4);
            four.GreenCymbalFret = four.GreenCymbalParticles = four.GreenCymbal = Color.FromArgb(0x00, 0xB0, 0x00);
            four.DoubleKickFret = four.DoubleKickFretInner = four.DoubleKickParticles = Color.FromArgb(0xA0, 0x00, 0xFF);
            four.DoubleKickNote = Color.FromArgb(0xA0, 0x00, 0xFF);
            four.KickFretInner = Color.FromArgb(0xFF, 0x80, 0x40);
            four.RedFretInner = Color.FromArgb(0xF0, 0x20, 0x20);
            four.YellowFretInner = Color.FromArgb(0xFF, 0xD0, 0x80);
            four.BlueFretInner = Color.FromArgb(0x00, 0xBF, 0xFF);
            four.GreenFretInner = Color.FromArgb(0x40, 0xFF, 0x04);
            four.RedCymbalFretInner = Color.FromArgb(0xB5, 0x18, 0x18);
            four.YellowCymbalFretInner = Color.FromArgb(0xBF, 0x9C, 0x60);
            four.BlueCymbalFretInner = Color.FromArgb(0x00, 0x8F, 0xBF);
            four.GreenCymbalFretInner = Color.FromArgb(0x2C, 0xB0, 0x03);
            four.KickStarpower = four.RedDrumStarpower = four.YellowDrumStarpower = starPower;
            four.BlueDrumStarpower = four.GreenDrumStarpower = four.RedCymbalStarpower = starPower;
            four.YellowCymbalStarpower = four.BlueCymbalStarpower = four.GreenCymbalStarpower = starPower;
            four.DoubleKickStarpower = starPower;
            four.KickActivationNote = Color.FromArgb(0xFF, 0xA5, 0x00);
            four.YellowPadActivationNote = four.YellowCymbalActivationNote = Color.FromArgb(0xFF, 0xFF, 0x00);
            four.BluePadActivationNote = four.BlueCymbalActivationNote = Color.FromArgb(0x00, 0xAA, 0xFF);
            four.GreenPadActivationNote = four.GreenCymbalActivationNote = Color.FromArgb(0x00, 0xFF, 0x00);
            four.DoubleKickActivationNote = Color.FromArgb(0xFF, 0x00, 0xFF);
            four.GhostStripEmission = 0f;
            four.Metal = four.Miss = Color.FromArgb(0x90, 0x90, 0x90);
            four.MetalStarPower = peach;
            four.NormalKickGlow = four.SecondKickGlow = 0.3f;
            four.StarPowerKickGlow = four.StarPowerSecondKickGlow = 0.7f;
            four.AccentGlowPercent = 113f;

            var five = profile.FiveLaneDrums;
            five.KickFret = five.KickFretInner = five.KickParticles = Color.FromArgb(0xA0, 0x00, 0xFF);
            five.KickNote = Color.FromArgb(0xA0, 0x00, 0xFF);
            five.RedFret = five.RedParticles = five.RedNote = Color.FromArgb(0xFF, 0x00, 0x00);
            five.RedActivationNote = Color.FromArgb(0xFF, 0x00, 0x00);
            five.YellowFret = five.YellowParticles = five.YellowNote = Color.FromArgb(0xFF, 0xD0, 0x00);
            five.BlueFret = five.BlueParticles = five.BlueNote = Color.FromArgb(0x00, 0x20, 0xF0);
            five.OrangeFret = five.OrangeParticles = five.OrangeNote = Color.FromArgb(0xFF, 0x70, 0x00);
            five.GreenFret = five.GreenParticles = five.GreenNote = Color.FromArgb(0x00, 0xFF, 0x04);
            five.DoubleKickFret = five.DoubleKickFretInner = five.DoubleKickParticles = Color.FromArgb(0xBF, 0xBF, 0xBF);
            five.RedFretInner = Color.FromArgb(0xF0, 0x20, 0x20);
            five.YellowFretInner = Color.FromArgb(0xFF, 0xD0, 0x80);
            five.BlueFretInner = Color.FromArgb(0x00, 0xBF, 0xFF);
            five.OrangeFretInner = Color.FromArgb(0xFF, 0x80, 0x40);
            five.GreenFretInner = Color.FromArgb(0x40, 0xFF, 0x04);
            five.DoubleKickNote = Color.FromArgb(0x20, 0x20, 0x20);
            five.KickStarpower = five.RedStarpower = five.YellowStarpower = starPower;
            five.BlueStarpower = five.OrangeStarpower = five.GreenStarpower = starPower;
            five.DoubleKickStarpower = five.DoubleKickActivationNote = starPower;
            five.KickActivationNote = Color.FromArgb(0xFF, 0x00, 0xFF);
            five.YellowActivationNote = Color.FromArgb(0xFF, 0xFF, 0x00);
            five.BlueActivationNote = Color.FromArgb(0x00, 0xAA, 0xFF);
            five.OrangeActivationNote = Color.FromArgb(0xFF, 0xA5, 0x00);
            five.GreenActivationNote = Color.FromArgb(0x00, 0xFF, 0x00);
            five.GhostStripEmission = 0f;
            five.Metal = five.Miss = Color.FromArgb(0x90, 0x90, 0x90);
            five.MetalStarPower = peach;
            five.NormalKickGlow = five.SecondKickGlow = 0.2f;
            five.StarPowerKickGlow = five.StarPowerSecondKickGlow = 0.7f;
            five.AccentGlowPercent = 100f;
            return profile;
        }

        private static ColorProfile CreateEliteColors()
        {
            var profile = CreateChartingColors("Elite", Color.FromArgb(0x53, 0x53, 0x53));
            var drums = profile.EliteDrums;
            drums.Metal = DefaultMetal;
            drums.HatIndifferentNote = Color.FromArgb(0xF8, 0xC8, 0x00);
            drums.HatOpenNote = Color.FromArgb(0xFF, 0xE0, 0x00);
            drums.HatClosedNote = Color.FromArgb(0xF0, 0xB0, 0x00);
            drums.Tom1Note = Color.FromArgb(0xD0, 0xC0, 0x00);
            drums.Tom3Note = drums.Tom3InputEffect = Color.FromArgb(0x00, 0xBF, 0x00);
            drums.HatIndifferentInputEffect = drums.HatOpenInputEffect =
                drums.HatClosedInputEffect = drums.Tom1InputEffect = Color.FromArgb(0xFF, 0xFF, 0x00);
            drums.SplashNote = Color.FromArgb(0xF6, 0x37, 0xC8);

            drums.KickNote = drums.KickFret = drums.DoubleKickInputEffect = Color.FromArgb(0xE0, 0x90, 0x00);
            drums.DoubleKickNote = drums.DoubleKickFret = Color.FromArgb(0xA0, 0x50, 0x00);
            drums.KickInputEffect = Color.FromArgb(0xFF, 0x84, 0x00);
            drums.KickStarpower = Color.FromArgb(0xF8, 0xD8, 0xA8);
            drums.DoubleKickStarpower = Color.FromArgb(0xD0, 0xB0, 0x80);
            drums.NormalKickGlow = .4021653f;
            drums.SecondKickGlow = .379405677f;
            drums.StarPowerKickGlow = drums.StarPowerSecondKickGlow = 1f;
            drums.AccentGlowPercent = 110f;
            drums.DrumHead = Color.FromArgb(0, 0, 0);
            drums.DrumHeadMatteBlend = .5f;
            drums.GhostShellBrightnessPercent = 75f;
            return profile;
        }

        private static ColorProfile CreateChartingColors(string name, Color metal)
        {
            // REAPER pitch-class swatches: unselected strip, bottom row of the charting team's
            // colormap_elitedrums_new.png, also bundled by YACHT. Dynamics share the pad color.
            var pedal = Color.FromArgb(0xF6, 0xC8, 0x37);
            var secondKick = Color.FromArgb(0x5B, 0x5B, 0x5B);
            var kick = Color.FromArgb(0x72, 0x56, 0x00);
            var snare = Color.FromArgb(0xFF, 0x00, 0x00);
            var hat = Color.FromArgb(0xF2, 0xE2, 0x00);
            var leftCrash = Color.FromArgb(0xB2, 0x0E, 0xFF);
            var tom1 = Color.FromArgb(0x26, 0x6C, 0xFF);
            var tom2 = Color.FromArgb(0x00, 0x00, 0xFF);
            var tom3 = Color.FromArgb(0x08, 0x16, 0x8C);
            var ride = Color.FromArgb(0xFF, 0x7E, 0x00);
            var rightCrash = Color.FromArgb(0x00, 0xFF, 0x00);

            return new ColorProfile(name, true)
            {
                FourLaneDrums = new FourLaneDrumsColors { Metal = metal },
                FiveLaneDrums = new FiveLaneDrumsColors { Metal = metal },
                EliteDrums = new EliteDrumsColors
                {
                    Metal = metal,
                    SnareNote = snare, SnareInputFret = snare, SnareInputEffect = snare,
                    HatIndifferentNote = hat, HatIndifferentInputFret = hat, HatIndifferentInputEffect = hat,
                    HatClosedNote = hat, HatClosedInputFret = hat, HatClosedInputEffect = hat,
                    HatOpenNote = hat, HatOpenInputFret = hat, HatOpenInputEffect = hat,
                    LeftCrashNote = leftCrash, LeftCrashInputFret = leftCrash, LeftCrashInputEffect = leftCrash,
                    RideNote = ride, RideInputFret = ride, RideInputEffect = ride,
                    RightCrashNote = rightCrash, RightCrashInputFret = rightCrash, RightCrashInputEffect = rightCrash,
                    Tom1Note = tom1, Tom1InputFret = tom1, Tom1InputEffect = tom1,
                    Tom2Note = tom2, Tom2InputFret = tom2, Tom2InputEffect = tom2,
                    Tom3Note = tom3, Tom3InputFret = tom3, Tom3InputEffect = tom3,
                    StompNote = pedal, StompInputFret = pedal, StompInputEffect = pedal,
                    SplashNote = pedal, SplashInputFret = pedal, SplashInputEffect = pedal,
                    KickNote = kick, KickInputFret = kick, KickInputEffect = kick,
                    DoubleKickNote = secondKick, DoubleKickInputFret = secondKick, DoubleKickInputEffect = secondKick,
                    KickFlamNote = secondKick, KickFlamInputFret = secondKick, KickFlamInputEffect = secondKick,
                    HandFlamNote = snare, HandFlamInputFret = snare, HandFlamInputEffect = snare,
                    KickFret = kick, KickFretInner = kick, KickParticles = kick,
                    DoubleKickFret = secondKick, DoubleKickFretInner = secondKick, DoubleKickParticles = secondKick
                }
            };
        }

        public static ColorProfile CircularDefault = new("Circular", true)
        {
            EliteDrums = new EliteDrumsColors(),
            FiveFretGuitar = new FiveFretGuitarColors
            {
                OpenFret   = CircularPurple,
                GreenFret  = CircularGreen,
                RedFret    = CircularRed,
                YellowFret = CircularYellow,
                BlueFret   = CircularBlue,
                OrangeFret = CircularOrange,

                OpenFretInner   = CircularPurple,
                GreenFretInner  = CircularGreen,
                RedFretInner    = CircularRed,
                YellowFretInner = CircularYellow,
                BlueFretInner   = CircularBlue,
                OrangeFretInner = CircularOrange,

                OpenNote   = CircularPurple,
                GreenNote  = CircularGreen,
                RedNote    = CircularRed,
                YellowNote = CircularYellow,
                BlueNote   = CircularBlue,
                OrangeNote = CircularOrange,

                OpenNoteStarPower   = CircularStarpower,
                GreenNoteStarPower  = CircularStarpower,
                RedNoteStarPower    = CircularStarpower,
                YellowNoteStarPower = CircularStarpower,
                BlueNoteStarPower   = CircularStarpower,
                OrangeNoteStarPower = CircularStarpower,
            }
        };

        public static ColorProfile AprilFoolsDefault = new("YARG on Fire", true)
        {
            EliteDrums = new EliteDrumsColors(),
            FiveFretGuitar = new FiveFretGuitarColors
            {
                OpenFret   = CircularOrange,
                GreenFret  = AprilFoolsGreen,
                RedFret    = AprilFoolsRed,
                YellowFret = AprilFoolsYellow,
                BlueFret   = AprilFoolsBlue,
                OrangeFret = AprilFoolsPurple,

                OpenFretInner   = CircularOrange,
                GreenFretInner  = AprilFoolsGreen,
                RedFretInner    = AprilFoolsRed,
                YellowFretInner = AprilFoolsYellow,
                BlueFretInner   = AprilFoolsBlue,
                OrangeFretInner = AprilFoolsPurple,

                OpenNote   = CircularOrange,
                GreenNote  = AprilFoolsGreen,
                RedNote    = AprilFoolsRed,
                YellowNote = AprilFoolsYellow,
                BlueNote   = AprilFoolsBlue,
                OrangeNote = AprilFoolsPurple,

                OpenNoteStarPower   = CircularStarpower,
                GreenNoteStarPower  = CircularStarpower,
                RedNoteStarPower    = CircularStarpower,
                YellowNoteStarPower = CircularStarpower,
                BlueNoteStarPower   = CircularStarpower,
                OrangeNoteStarPower = CircularStarpower,
            },
            FourLaneDrums = new FourLaneDrumsColors
            {
                KickFret   = AprilFoolsPurple,
                RedFret    = AprilFoolsRed,
                YellowFret = AprilFoolsYellow,
                BlueFret   = AprilFoolsBlue,
                GreenFret  = AprilFoolsGreen,
                YellowCymbalFret = AprilFoolsYellow,
                BlueCymbalFret = AprilFoolsBlue,
                GreenCymbalFret = AprilFoolsGreen,

                KickFretInner   = AprilFoolsPurple,
                RedFretInner    = AprilFoolsRed,
                YellowFretInner = AprilFoolsYellow,
                BlueFretInner   = AprilFoolsBlue,
                GreenFretInner  = AprilFoolsGreen,
                YellowCymbalFretInner = AprilFoolsYellow,
                BlueCymbalFretInner = AprilFoolsBlue,
                GreenCymbalFretInner = AprilFoolsGreen,

                KickNote = AprilFoolsPurple,

                RedDrum    = AprilFoolsRed,
                YellowDrum = AprilFoolsYellow,
                BlueDrum   = AprilFoolsBlue,
                GreenDrum  = AprilFoolsGreen,

                RedCymbal    = AprilFoolsRed,
                YellowCymbal = AprilFoolsYellow,
                BlueCymbal   = AprilFoolsBlue,
                GreenCymbal  = AprilFoolsGreen,

                KickStarpower = CircularStarpower,

                RedDrumStarpower    = CircularStarpower,
                YellowDrumStarpower = CircularStarpower,
                BlueDrumStarpower   = CircularStarpower,
                GreenDrumStarpower  = CircularStarpower,

                RedCymbalStarpower    = CircularStarpower,
                YellowCymbalStarpower = CircularStarpower,
                BlueCymbalStarpower   = CircularStarpower,
                GreenCymbalStarpower  = CircularStarpower,
            },
            FiveLaneDrums = new FiveLaneDrumsColors
            {
                KickFret   = CircularOrange,
                RedFret    = AprilFoolsRed,
                YellowFret = AprilFoolsYellow,
                BlueFret   = AprilFoolsBlue,
                OrangeFret = AprilFoolsPurple,
                GreenFret  = AprilFoolsGreen,

                KickFretInner   = CircularOrange,
                RedFretInner    = AprilFoolsRed,
                YellowFretInner = AprilFoolsYellow,
                BlueFretInner   = AprilFoolsBlue,
                OrangeFretInner = AprilFoolsPurple,
                GreenFretInner  = AprilFoolsGreen,

                KickNote   = CircularOrange,
                RedNote    = AprilFoolsRed,
                YellowNote = AprilFoolsYellow,
                BlueNote   = AprilFoolsBlue,
                OrangeNote = AprilFoolsPurple,
                GreenNote  = AprilFoolsGreen,

                KickStarpower   = CircularStarpower,
                RedStarpower    = CircularStarpower,
                YellowStarpower = CircularStarpower,
                BlueStarpower   = CircularStarpower,
                OrangeStarpower = CircularStarpower,
                GreenStarpower  = CircularStarpower,
            }
        };

        public static readonly List<ColorProfile> Defaults = new()
        {
            Default,
            CircularDefault,
            AprilFoolsDefault,
            EliteCompact,
            Fiesta,
            Elite
        };
    }
}
