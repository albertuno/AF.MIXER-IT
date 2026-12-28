using SkiaSharp;

namespace AF.Mixer.Visuals;

/// <summary>Mitgelieferte Schriften des Visualizers.</summary>
internal static class VisualFonts
{
    private static readonly Lazy<SKTypeface> s_poster = new(() => load("Anton"));

    /// <summary>Schmale, fette Plakatschrift (Anton).</summary>
    public static SKTypeface Poster => s_poster.Value;

    private static SKTypeface load(string name)
    {
        using Stream? stream = typeof(VisualFonts).Assembly.GetManifestResourceStream("AF.Mixer.Visuals.Fonts." + name + ".ttf");
        return (stream is null ? null : SKTypeface.FromStream(stream)) ?? SKTypeface.Default;
    }
}
