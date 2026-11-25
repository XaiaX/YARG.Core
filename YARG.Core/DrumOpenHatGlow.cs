namespace YARG.Core
{
    public enum DrumOpenHatGlow : byte
    {
        Static = 0,
        Radial = 1,
        WholeSurface = 2,
        CircularSweep = 3,
        StaticShadow = 4,
        PulsingShadow = 5
    }

    public enum DrumOpenHatPulseCadence
    {
        Auto = 0,
        Quarter = 1,
        Eighth = 2
    }

    public static class DrumOpenHatGlowExtensions
    {
        public const DrumOpenHatGlow DEFAULT_MODE = DrumOpenHatGlow.PulsingShadow;

        public static bool UsesPulseCadence(this DrumOpenHatGlow mode) =>
            mode is not (DrumOpenHatGlow.Static or DrumOpenHatGlow.StaticShadow);
    }
}
