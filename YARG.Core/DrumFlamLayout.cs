// pattern: Functional Core
namespace YARG.Core
{
    /// <summary>Model and width of an Elite flat pad flam.</summary>
    public enum EliteFlatFlamStyle : byte
    {
        Classic = 0,
        CenterBandWide = 1,
        CenterBandRegular = 2
    }

    /// <summary>Presentation of the two gems in a regular drum flam.</summary>
    public enum DrumFlamLayout : byte
    {
        // Serialized in profiles and replays; do not reorder.
        V = 0,
        Bucket = 1,
        Parallel = 2
    }
}
