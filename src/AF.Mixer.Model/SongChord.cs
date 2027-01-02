namespace AF.Mixer.Model;

/// <summary>A chord in the song's harmonic guide, in project beats.</summary>
/// <param name="StartBeat">Absolute start in quarter-note beats.</param>
/// <param name="LengthBeats">Duration in quarter-note beats.</param>
/// <param name="RootPitchClass">Root from C = 0 to B = 11.</param>
/// <param name="QualityKey">Stable chord quality identifier.</param>
public sealed record SongChord(double StartBeat, double LengthBeats, int RootPitchClass, string QualityKey)
{
    /// <summary>Optional explicit bass pitch class, independent of the chord root (slash chord).</summary>
    public int? BassPitchClass { get; init; }
}
