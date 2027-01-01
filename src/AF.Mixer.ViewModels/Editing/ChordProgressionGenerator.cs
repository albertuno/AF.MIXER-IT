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

    /// <summary>Number of distinct chord tones outside the selected scale (zero is fully diatonic).</summary>
    public static int OutsideScaleCount(int root, ChordQuality quality, int tonic, int scaleIndex)
    {
        int[] scale = Scales[scaleIndex];
        return ChordTheory.IntervalsOf(quality).Select(interval => (root + interval - tonic + 12) % 12)
            .Distinct().Count(pitch => !scale.Contains(pitch));
    }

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

    /// <summary>Original diatonic progression starting on the tonic. Optional phrase ends guide cadences in the arranger.</summary>
    public static IReadOnlyList<Chord> Generate(int tonic, int scaleIndex, int bars, Random random, IReadOnlySet<int>? phraseEnds = null,
        ChordGenerationStyle style = ChordGenerationStyle.Musical, IReadOnlySet<int>? barStarts = null)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (bars is < 1 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(bars));
        }

        ChordStyleProfile profile = ChordStyleProfile.For(style);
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

            profile.BiasTransitions(weights, previous);
            // Electronic and sustained styles may deliberately keep the same harmony across bar lines.
            if (barStarts?.Contains(i) == true)
            {
                weights[previous - 1] += profile.HoldAtBar;
            }

            // Prefer a stable return to the tonic at the end; avoid consecutive duplicates.
            if (i == bars - 1)
            {
                if (previous != 1)
                {
                    weights[0] += 12 * profile.FunctionWeight;
                }

                if (previous != 5)
                {
                    weights[4] += 5 * profile.FunctionWeight;
                }
            }

            // On the approach to a phrase boundary, favor dominant and predominant functions.
            if (phraseEnds?.Contains(i + 1) == true)
            {
                if (previous != 5)
                {
                    weights[4] += 12 * profile.FunctionWeight;
                }

                if (previous != 4)
                {
                    weights[3] += 6 * profile.FunctionWeight;
                }

                if (previous != 2)
                {
                    weights[1] += 3 * profile.FunctionWeight;
                }
            }

            // Close four-bar phrases with a stable diatonic function, not an arbitrary weak-degree chord.
            if (phraseEnds?.Contains(i) == true)
            {
                bool stableDominant = scale[4].Quality is ChordQuality.Major or ChordQuality.Minor;
                bool stableSubdominant = scale[3].Quality is ChordQuality.Major or ChordQuality.Minor;
                bool hold = barStarts?.Contains(i) == true && profile.HoldAtBar > 0;
                weights = [previous != 1 || hold ? profile.CadenceTonic : 0, 0, 0,
                    (previous != 4 || hold) && stableSubdominant ? profile.CadenceSubdominant : 0,
                    (previous != 5 || hold) && stableDominant ? profile.CadenceDominant : 0, 0, 0];
                // Some modal scales have neither a stable IV nor V. Keep the tonic as the modal anchor.
                if (weights.Sum() == 0)
                {
                    weights[0] = 1;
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



/// <summary>Harmonic and rhythmic character of an original generated progression.</summary>
public enum ChordGenerationStyle
{
    Musical,
    Pop,
    Rock,
    Ballad,
    Jazz,
    FunkSoul,
    Dance,
    Techno,
    House,
    Trance,
    Latin,
    Reggae,
    Ambient,
}

/// <summary>Data-driven genre tendencies, not rigid progressions or copied songs. All tones obey the selected scale.</summary>
internal sealed record ChordStyleProfile(
    int[] DensityCumulative, int[] DegreeBias,
    int Quarter, int MiddleQuarter, int Eighth, int Weak, int Other,
    int ColorPercent, int MinimumColorSlots, ChordQuality[] Colors,
    int CadenceTonic, int CadenceSubdominant, int CadenceDominant,
    int HoldAtBar, int FunctionWeight, ChordGenerationStyle Style)
{
    private static readonly ChordQuality[] BasicColors = [
        ChordQuality.Dominant7, ChordQuality.Major7, ChordQuality.Minor7,
        ChordQuality.HalfDiminished7, ChordQuality.Major6, ChordQuality.Minor6,
        ChordQuality.Add9, ChordQuality.MinorAdd9, ChordQuality.Major9, ChordQuality.Minor9];
    private static readonly ChordQuality[] PopColors = [
        ChordQuality.Add9, ChordQuality.MinorAdd9, ChordQuality.Major7, ChordQuality.Minor7,
        ChordQuality.Major6, ChordQuality.Minor6];
    private static readonly ChordQuality[] RockColors = [
        ChordQuality.Add9, ChordQuality.MinorAdd9, ChordQuality.Dominant7];
    private static readonly ChordQuality[] JazzColors = [
        ChordQuality.Dominant7, ChordQuality.Major7, ChordQuality.Minor7, ChordQuality.HalfDiminished7,
        ChordQuality.MinorMajor7, ChordQuality.Dominant9, ChordQuality.Major9, ChordQuality.Minor9,
        ChordQuality.Dominant13, ChordQuality.Major13, ChordQuality.Minor11,
        ChordQuality.Major7Sharp11, ChordQuality.Major6, ChordQuality.Minor6,
        ChordQuality.SixNine, ChordQuality.MinorSixNine];
    private static readonly ChordQuality[] SoulColors = [
        ChordQuality.Major7, ChordQuality.Minor7, ChordQuality.Dominant7, ChordQuality.Major9,
        ChordQuality.Minor9, ChordQuality.Dominant9, ChordQuality.Minor11, ChordQuality.Dominant13];
    private static readonly ChordQuality[] AirColors = [
        ChordQuality.Add9, ChordQuality.MinorAdd9, ChordQuality.Major9, ChordQuality.Minor9,
        ChordQuality.Major7, ChordQuality.Minor7, ChordQuality.SixNine, ChordQuality.MinorSixNine];

    // Density thresholds for 1, 2, 3, 4, 5, 6 chord starts per bar. Beat weights retain the downbeat
    // and favor quarters/eighths. Degree bias follows roman degrees, so transposition is automatic.
    private static readonly ChordStyleProfile[] Profiles = [
        new([6,31,61,88,97,100], [1,1,1,1,1,1,1], 140,180,26,4,1, 20,8,BasicColors, 20,6,12,0,1,ChordGenerationStyle.Musical),
        new([18,56,86,98,100,100],[4,2,1,4,4,4,1],150,200,30,4,1, 32,8,PopColors, 24,12,14,0,3,ChordGenerationStyle.Pop),
        new([32,72,93,100,100,100],[5,1,1,5,5,2,3],180,260,18,3,1, 10,8,RockColors, 22,14,20,12,3,ChordGenerationStyle.Rock),
        new([46,85,98,100,100,100],[4,3,2,3,4,4,1],175,280,12,2,1, 55,8,AirColors, 38,5,10,5,3,ChordGenerationStyle.Ballad),
        new([6,32,63,88,98,100],[4,5,3,2,5,4,2],155,190,42,6,1, 88,4,JazzColors, 40,7,18,0,4,ChordGenerationStyle.Jazz),
        new([30,72,93,99,100,100],[4,4,2,4,3,4,2],110,150,78,10,2, 72,4,SoulColors, 28,10,12,26,3,ChordGenerationStyle.FunkSoul),
        new([54,85,97,100,100,100],[5,1,1,4,4,5,2],205,300,18,2,1, 25,8,PopColors, 26,8,14,35,3,ChordGenerationStyle.Dance),
        new([86,98,100,100,100,100],[7,1,1,2,2,2,3],210,300,15,2,1, 12,8,RockColors, 50,5,8,145,2,ChordGenerationStyle.Techno),
        new([45,80,97,100,100,100],[5,3,1,4,3,5,2],130,165,65,6,1, 65,4,SoulColors, 30,12,10,60,3,ChordGenerationStyle.House),
        new([63,90,99,100,100,100],[5,1,2,4,4,5,3],200,290,15,2,1, 48,8,AirColors, 32,10,16,30,3,ChordGenerationStyle.Trance),
        new([15,45,79,96,100,100],[4,4,2,4,5,3,1],130,170,65,8,2, 48,4,BasicColors, 32,9,20,0,3,ChordGenerationStyle.Latin),
        new([44,80,97,100,100,100],[5,2,1,4,4,3,2],110,150,77,5,1, 25,8,PopColors, 32,12,12,32,3,ChordGenerationStyle.Reggae),
        new([83,98,100,100,100,100],[7,2,2,4,2,4,1],175,310,8,1,1, 80,8,AirColors, 55,8,5,120,2,ChordGenerationStyle.Ambient),
    ];

    public static ChordStyleProfile For(ChordGenerationStyle style)
    {
        if ((uint)style >= (uint)Profiles.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(style));
        }

        return Profiles[(int)style];
    }

    public int Density(Random random)
    {
        int draw = random.Next(100);
        for (int i = 0; i < DensityCumulative.Length; i++)
        {
            if (draw < DensityCumulative[i])
            {
                return i + 1;
            }
        }

        return DensityCumulative.Length;
    }

    public int PlacementWeight(int slot, int beats) => (slot % SmartChordTrack.SlotsPerBeat) switch
    {
        0 => slot / SmartChordTrack.SlotsPerBeat == Math.Max(1, beats / 2) ? MiddleQuarter : Quarter,
        4 => Eighth,
        2 or 6 => Weak,
        _ => Other,
    };

    public void BiasTransitions(int[] weights, int previous)
    {
        for (int i = 0; i < weights.Length; i++)
        {
            weights[i] *= DegreeBias[i];
        }

        // Reinforce genre-typical harmonic functions without prescribing a fixed progression.
        switch (Style)
        {
            case ChordGenerationStyle.Pop or ChordGenerationStyle.Dance or ChordGenerationStyle.Trance or ChordGenerationStyle.House:
                if (previous == 1)
                {
                    weights[5] += 12;
                }
                if (previous == 6)
                {
                    weights[3] += 18;
                }
                if (previous == 4)
                {
                    weights[4] += 15;
                }
                if (previous == 5)
                {
                    weights[0] += 18;
                }
                break;
            case ChordGenerationStyle.Rock or ChordGenerationStyle.Reggae:
                if (previous == 1)
                {
                    weights[3] += 22;
                }
                if (previous == 4)
                {
                    weights[0] += 20;
                }
                if (previous == 5)
                {
                    weights[3] += 18;
                }
                break;
            case ChordGenerationStyle.Jazz or ChordGenerationStyle.Latin:
                if (previous == 3)
                {
                    weights[5] += 20;
                }
                if (previous == 6)
                {
                    weights[1] += 25;
                }
                if (previous == 2)
                {
                    weights[4] += 42;
                }
                if (previous == 5)
                {
                    weights[0] += 40;
                }
                break;
            case ChordGenerationStyle.Ballad:
                if (previous == 1)
                {
                    weights[5] += 16;
                }
                if (previous == 6)
                {
                    weights[1] += 18;
                }
                if (previous == 2)
                {
                    weights[4] += 20;
                }
                if (previous == 5)
                {
                    weights[0] += 24;
                }
                break;
            case ChordGenerationStyle.FunkSoul:
                if (previous == 2)
                {
                    weights[4] += 20;
                }
                if (previous == 6)
                {
                    weights[1] += 18;
                }
                if (previous == 5)
                {
                    weights[0] += 12;
                }
                break;
        }
    }

    public Chord ApplyColor(Chord chord, int length, int tonic, int scaleIndex, Random random)
    {
        if (length < MinimumColorSlots || random.Next(100) >= ColorPercent)
        {
            return chord;
        }

        ChordQuality[] compatible = [.. Colors.Where(quality =>
            ChordProgressionGenerator.OutsideScaleCount(chord.RootPitchClass, quality, tonic, scaleIndex) == 0
            && chord.Intervals.All(interval => ChordTheory.IntervalsOf(quality).Any(tone => tone % 12 == interval % 12)))];
        return compatible.Length == 0 ? chord : chord with { Quality = compatible[random.Next(compatible.Length)] };
    }
}
