namespace AF.Mixer.ViewModels.Editing;

/// <summary>Independent heptatonic scale harmonization and original diatonic progressions.</summary>
public static class ChordProgressionGenerator
{
    // Order matches the scale selector in PianoRollView.
    private static readonly int[][] Scales =
    [
        [0, 2, 4, 5, 7, 9, 11], // Major
        [0, 2, 3, 5, 7, 8, 10], // Natural minor
        [0, 2, 3, 5, 7, 8, 11], // Harmonic minor
        [0, 2, 3, 5, 7, 9, 11], // Melodic minor (ascending)
        [0, 2, 3, 5, 7, 9, 10], // Dorian
        [0, 1, 3, 5, 7, 8, 10], // Phrygian
        [0, 2, 4, 6, 7, 9, 11], // Lydian
        [0, 2, 4, 5, 7, 9, 10], // Mixolydian
        [0, 1, 3, 5, 6, 8, 10], // Locrian
    ];

    public static IReadOnlyList<Chord> Harmonize(int tonic, int scaleIndex)
    {
        if (tonic is < 0 or > 11)
        {
            throw new ArgumentOutOfRangeException(nameof(tonic));
        }

        if (scaleIndex < 0 || scaleIndex >= Scales.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(scaleIndex));
        }

        int[] scale = Scales[scaleIndex];
        List<Chord> chords = [];
        for (int i = 0; i < 7; i++)
        {
            int root = scale[i];
            int third = (scale[(i + 2) % 7] - root + 12) % 12;
            int fifth = (scale[(i + 4) % 7] - root + 12) % 12;
            ChordQuality quality = (third, fifth) switch
            {
                (4, 7) => ChordQuality.Major,
                (3, 7) => ChordQuality.Minor,
                (3, 6) => ChordQuality.Diminished,
                (4, 8) => ChordQuality.Augmented,
                _ => throw new InvalidOperationException("Unsupported triad."),
            };
            chords.Add(new Chord((tonic + root) % 12, quality, i + 1));
        }

        return chords;
    }

    /// <summary>One chord per bar, starting on the tonic. Each choice stays inside the selected scale.</summary>
    public static IReadOnlyList<Chord> Generate(int tonic, int scaleIndex, int bars, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (bars is < 1 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(bars));
        }

        IReadOnlyList<Chord> scale = Harmonize(tonic, scaleIndex);
        List<Chord> progression = [scale[0]];
        for (int i = 1; i < bars; i++)
        {
            int previous = progression[^1].Degree;
            // Relative weights favor familiar diatonic movements without copying any composition.
            int[] weights = previous switch
            {
                1 => [0, 3, 2, 5, 5, 4, 1],
                2 => [2, 0, 1, 3, 6, 2, 2],
                3 => [2, 2, 0, 4, 2, 5, 2],
                4 => [5, 3, 2, 0, 6, 3, 2],
                5 => [7, 1, 2, 3, 0, 5, 2],
                6 => [3, 4, 3, 5, 4, 0, 2],
                _ => [6, 2, 5, 3, 3, 2, 0],
            };

            // Prefer a stable return to the tonic at the end; avoid consecutive duplicates.
            if (i == bars - 1)
            {
                if (previous != 1)
                {
                    weights[0] += 12;
                }

                if (previous != 5)
                {
                    weights[4] += 5;
                }
            }

            // In modes with a diminished or augmented fifth-degree triad, use it more cautiously.
            for (int j = 0; j < weights.Length; j++)
            {
                if (j != 0 && scale[j].Quality is (ChordQuality.Diminished or ChordQuality.Augmented))
                {
                    weights[j] /= 2;
                }
            }

            int draw = random.Next(weights.Sum());
            int choice = 0;
            while (draw >= weights[choice])
            {
                draw -= weights[choice++];
            }

            progression.Add(scale[choice]);
        }

        return progression;
    }
}


