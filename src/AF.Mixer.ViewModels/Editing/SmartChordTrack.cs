using System.Globalization;
using AF.Mixer.Model;

namespace AF.Mixer.ViewModels.Editing;

/// <summary>Non-destructive editing and generation of the global harmonic guide.</summary>
public static class SmartChordTrack
{
    private const double Epsilon = 1e-8;

    public static bool IsValid(SongChord? chord)
        => chord is not null && double.IsFinite(chord.StartBeat) && double.IsFinite(chord.LengthBeats)
            && chord.StartBeat >= 0 && chord.LengthBeats > Epsilon
            && double.IsFinite(chord.StartBeat + chord.LengthBeats)
            && chord.RootPitchClass is >= 0 and <= 11
            && Enum.TryParse(chord.QualityKey, out ChordQuality quality) && Enum.IsDefined(quality);

    public static string Symbol(SongChord chord)
        => new Chord(chord.RootPitchClass, Enum.Parse<ChordQuality>(chord.QualityKey), 0).Name(CultureInfo.InvariantCulture);

    public static SongChord? AtBeat(IEnumerable<SongChord> chords, double beat)
        => chords.FirstOrDefault(chord => IsValid(chord) && chord.StartBeat <= beat && beat < chord.StartBeat + chord.LengthBeats);

    public static bool TryParseSymbol(string text, double start, double length, out SongChord? chord)
    {
        chord = null;
        string symbol = text.Trim().Replace('♯', '#').Replace('♭', 'b');
        if (symbol.Length == 0)
        {
            return false;
        }

        int root = char.ToUpperInvariant(symbol[0]) switch
        {
            'C' => 0, 'D' => 2, 'E' => 4, 'F' => 5, 'G' => 7, 'A' => 9, 'B' => 11, _ => -1,
        };
        if (root < 0)
        {
            return false;
        }

        int index = 1;
        if (symbol.Length > 1 && symbol[1] is '#' or 'b')
        {
            root = (root + (symbol[1] == '#' ? 1 : 11)) % 12;
            index++;
        }

        ChordQuality? quality = symbol[index..] switch
        {
            "" or "maj" or "M" => ChordQuality.Major,
            "m" or "min" => ChordQuality.Minor,
            "dim" or "°" => ChordQuality.Diminished,
            "aug" or "+" => ChordQuality.Augmented,
            "sus2" => ChordQuality.Suspended2,
            "sus" or "sus4" => ChordQuality.Suspended4,
            "7" => ChordQuality.Dominant7,
            "maj7" or "M7" => ChordQuality.Major7,
            "m7" or "min7" => ChordQuality.Minor7,
            "m7b5" or "ø7" or "ø" => ChordQuality.HalfDiminished7,
            "5" => ChordQuality.Power,
            _ => null,
        };
        if (quality is null)
        {
            return false;
        }

        chord = new SongChord(start, length, root, quality.Value.ToString());
        return IsValid(chord);
    }

    public const int SlotsPerBeat = 8;

    /// <summary>Read eight equal subdivisions per metric beat, without rounding existing chord boundaries.</summary>
    public static bool TryReadBar(IEnumerable<SongChord> chords, double start, double end, int beats, out string[] slots)
    {
        slots = [];
        if (beats is < 1 or > 32)
        {
            return false;
        }

        int count = beats * SlotsPerBeat;
        slots = new string[count];
        Array.Fill(slots, string.Empty);
        double width = (end - start) / count;
        if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || width <= Epsilon)
        {
            return false;
        }

        double previousEnd = start;
        foreach (SongChord chord in chords.Where(IsValid).OrderBy(chord => chord.StartBeat))
        {
            double from = Math.Max(start, chord.StartBeat);
            double to = Math.Min(end, chord.StartBeat + chord.LengthBeats);
            if (to <= from + Epsilon)
            {
                continue;
            }

            int first = (int)Math.Round((from - start) / width);
            int last = (int)Math.Round((to - start) / width);
            if (Math.Abs(from - (start + first * width)) > Epsilon
                || Math.Abs(to - (start + last * width)) > Epsilon
                || from < previousEnd - Epsilon || first < 0 || last > count || first >= last)
            {
                return false;
            }

            slots[first] = Symbol(chord);
            if (last < count)
            {
                slots[last] = "-";
            }

            previousEnd = to;
        }

        return true;
    }

    /// <summary>Empty slots sustain the previous chord; a dash ends it. Each filled slot starts a new chord.</summary>
    public static bool TryBuildBar(IReadOnlyList<string> slots, double start, double end, int beats, out List<SongChord> chords)
    {
        chords = [];
        if (beats is < 1 or > 32)
        {
            return false;
        }

        int count = beats * SlotsPerBeat;
        double width = (end - start) / count;
        if (slots.Count != count || !double.IsFinite(start) || !double.IsFinite(end) || start < 0 || width <= Epsilon)
        {
            return false;
        }

        for (int i = 0; i < slots.Count; i++)
        {
            string value = slots[i].Trim();
            if (value.Length == 0 || value == "-")
            {
                continue;
            }

            int next = i + 1;
            while (next < slots.Count && string.IsNullOrWhiteSpace(slots[next]))
            {
                next++;
            }

            if (!TryParseSymbol(value, start + i * width, (next - i) * width, out SongChord? chord) || chord is null)
            {
                chords.Clear();
                return false;
            }

            chords.Add(chord);
        }

        return true;
    }

    /// <summary>Build a section page; cells outside the section are disabled. Non-grid boundaries remain protected.</summary>
    public static ChordBarPage ReadPage(IEnumerable<SongChord> chords, MeterMap meter, int zeroBasedBar, double sectionStart, double sectionEnd)
    {
        MeterSegment segment = meter.SegmentAtBar(zeroBasedBar);
        double start = meter.BarStartBeat(zeroBasedBar);
        double end = meter.BarStartBeat(zeroBasedBar + 1);
        double from = Math.Max(start, sectionStart);
        double to = Math.Min(end, sectionEnd);
        int count = segment.Numerator * SlotsPerBeat;
        double width = (end - start) / count;
        int first = Math.Clamp((int)Math.Round((from - start) / width), 0, count);
        int last = Math.Clamp((int)Math.Round((to - start) / width), 0, count);
        if (first >= last || Math.Abs(from - (start + first * width)) > Epsilon || Math.Abs(to - (start + last * width)) > Epsilon)
        {
            return new ChordBarPage(zeroBasedBar + 1, segment.Numerator, segment.Denominator, first, last, null);
        }

        List<SongChord> selected = TransferBar(chords, from, to, from, to);
        if (!TryReadBar(selected, start, end, segment.Numerator, out string[] slots))
        {
            return new ChordBarPage(zeroBasedBar + 1, segment.Numerator, segment.Denominator, first, last, null);
        }

        for (int slot = 0; slot < slots.Length; slot++)
        {
            if (slot < first || slot >= last)
            {
                slots[slot] = string.Empty;
            }
        }

        return new ChordBarPage(zeroBasedBar + 1, segment.Numerator, segment.Denominator, first, last, slots);
    }

    /// <summary>Validate and apply all changed pages atomically. Failed validation returns the original track.</summary>
    public static bool TryApplyPages(IReadOnlyList<SongChord> original, MeterMap meter, double sectionStart, double sectionEnd,
        IReadOnlyList<ChordBarPage> pages, IReadOnlyDictionary<int, string[]> edits, out List<SongChord> result)
    {
        result = [.. original];
        List<SongChord> candidate = [.. original];
        int handled = 0;
        foreach (ChordBarPage page in pages)
        {
            if (!edits.TryGetValue(page.BarNumber, out string[]? values))
            {
                continue;
            }

            handled++;
            if (page.Slots is null || values is null || page.Slots.Count != values.Length
                || values.Where((value, slot) => slot < page.FirstSlot || slot >= page.EndSlot).Any(value => !string.IsNullOrWhiteSpace(value)))
            {
                return false;
            }

            if (page.Slots.SequenceEqual(values))
            {
                continue;
            }

            double barStart = meter.BarStartBeat(page.BarNumber - 1);
            double barEnd = meter.BarStartBeat(page.BarNumber);
            double from = Math.Max(sectionStart, barStart);
            double to = Math.Min(sectionEnd, barEnd);
            ChordBarPage current = ReadPage(original, meter, page.BarNumber - 1, sectionStart, sectionEnd);
            if (current.Slots is null || !current.Slots.SequenceEqual(page.Slots)
                || current.FirstSlot != page.FirstSlot || current.EndSlot != page.EndSlot
                || !TryBuildBar(values, barStart, barEnd, page.Beats, out List<SongChord> replacement))
            {
                return false;
            }

            List<SongChord> expected = TransferBar(replacement, from, to, from, to);
            candidate = ReplaceRange(candidate, from, to, expected);
            // Confirm the actual stored chords, including every subdivision, before committing.
            if (!TransferBar(candidate, from, to, from, to).SequenceEqual(expected)
                || ReadPage(candidate, meter, page.BarNumber - 1, sectionStart, sectionEnd).Slots is null)
            {
                return false;
            }
        }

        if (handled != edits.Count)
        {
            return false;
        }

        result = candidate;
        return true;
    }

    /// <summary>Copy an interval to a new interval, preserving relative positions in different meters.</summary>
    public static List<SongChord> TransferBar(IEnumerable<SongChord> chords, double sourceStart, double sourceEnd, double targetStart, double targetEnd)
    {
        double ratio = (targetEnd - targetStart) / (sourceEnd - sourceStart);
        List<SongChord> result = [];
        foreach (SongChord chord in chords.Where(IsValid))
        {
            double from = Math.Max(sourceStart, chord.StartBeat);
            double to = Math.Min(sourceEnd, chord.StartBeat + chord.LengthBeats);
            if (to > from + Epsilon)
            {
                result.Add(chord with { StartBeat = targetStart + (from - sourceStart) * ratio, LengthBeats = (to - from) * ratio });
            }
        }

        return result;
    }

    /// <summary>Replace only the selected interval, preserving both sides of any crossing chord.</summary>
    public static List<SongChord> ReplaceRange(IEnumerable<SongChord> chords, double start, double end, IEnumerable<SongChord> replacement)
    {
        List<SongChord> result = [];
        foreach (SongChord chord in chords.Where(IsValid))
        {
            double chordEnd = chord.StartBeat + chord.LengthBeats;
            if (chordEnd <= start || chord.StartBeat >= end)
            {
                result.Add(chord);
                continue;
            }

            if (chord.StartBeat < start - Epsilon)
            {
                result.Add(chord with { LengthBeats = start - chord.StartBeat });
            }

            if (chordEnd > end + Epsilon)
            {
                result.Add(chord with { StartBeat = end, LengthBeats = chordEnd - end });
            }
        }

        result.AddRange(replacement.Where(IsValid));
        return [.. result.OrderBy(chord => chord.StartBeat)];
    }

    /// <summary>Generate one original diatonic chord per actual measure, clipped to the selected interval.</summary>
    public static List<SongChord> Generate(ProjectDocument project, double start, double end, int scaleIndex, Random random)
    {
        MeterMap meter = MeterMap.FromProject(project);
        List<(double Start, double Length)> ranges = [];
        for (double position = start; position < end - Epsilon;)
        {
            double next = Math.Min(end, meter.BarStartBeat(meter.BarAtBeat(position) + 1));
            if (next <= position + Epsilon || ranges.Count >= 4096)
            {
                throw new ArgumentOutOfRangeException(nameof(end));
            }

            ranges.Add((position, next - position));
            position = next;
        }

        if (ranges.Count == 0)
        {
            return [];
        }

        IReadOnlyList<Chord> progression = ChordProgressionGenerator.Generate(((project.KeyRootPitchClass % 12) + 12) % 12, scaleIndex, ranges.Count, random);
        return [.. ranges.Select((range, i) => new SongChord(range.Start, range.Length, progression[i].RootPitchClass, progression[i].Quality.ToString()))];
    }

    public static double TimelineLength(ProjectDocument project)
        => Math.Max(project.CalculateLengthInBeats(), project.ChordTrack.Where(IsValid).Select(chord => chord.StartBeat + chord.LengthBeats).DefaultIfEmpty(0.0).Max());
}

/// <summary>One editable measure within a song section; null slots indicate a protected off-grid measure.</summary>
public sealed record ChordBarPage(int BarNumber, int Beats, int Denominator, int FirstSlot, int EndSlot, IReadOnlyList<string>? Slots);
