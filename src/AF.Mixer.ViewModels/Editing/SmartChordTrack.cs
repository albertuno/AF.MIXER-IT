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
            && chord.BassPitchClass is (null or (>= 0 and <= 11))
            && Enum.TryParse(chord.QualityKey, out ChordQuality quality) && Enum.IsDefined(quality);

    public static string Symbol(SongChord chord)
        // AF.MIXER IT notation: bass first, harmony after the slash.
        => (chord.BassPitchClass is int bass ? ChordTheory.PitchClassName(bass, CultureInfo.InvariantCulture) + "/" : string.Empty)
            + new Chord(chord.RootPitchClass, Enum.Parse<ChordQuality>(chord.QualityKey), 0).Name(CultureInfo.InvariantCulture);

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

        // AF.MIXER IT uses bass/chord (C/F = C bass and F major).
        // A slash followed by 9 belongs to the chord quality 6/9, not the bass prefix.
        int? bass = null;
        int slash = symbol.IndexOf('/');
        if (slash >= 0 && (slash + 1 == symbol.Length || symbol[slash + 1] != '9'))
        {
            string note = symbol[..slash].Trim();
            if (note.Length == 0)
            {
                return false;
            }
            int pitch = char.ToUpperInvariant(note[0]) switch
            {
                'C' => 0, 'D' => 2, 'E' => 4, 'F' => 5, 'G' => 7, 'A' => 9, 'B' => 11, _ => -1,
            };
            if (pitch < 0 || note.Length > 2 || (note.Length == 2 && note[1] is not ('#' or 'b')))
            {
                return false;
            }

            bass = (pitch + (note.Length == 1 ? 0 : note[1] == '#' ? 1 : 11)) % 12;
            symbol = symbol[(slash + 1)..].Trim();
            if (symbol.Length == 0)
            {
                return false;
            }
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
            "dim7" or "°7" => ChordQuality.Diminished7,
            "mMaj7" => ChordQuality.MinorMajor7,
            "6" => ChordQuality.Major6,
            "m6" => ChordQuality.Minor6,
            "add9" => ChordQuality.Add9,
            "madd9" => ChordQuality.MinorAdd9,
            "add11" => ChordQuality.Add11,
            "madd11" => ChordQuality.MinorAdd11,
            "6/9" => ChordQuality.SixNine,
            "m6/9" => ChordQuality.MinorSixNine,
            "9" => ChordQuality.Dominant9,
            "maj9" => ChordQuality.Major9,
            "m9" => ChordQuality.Minor9,
            "11" => ChordQuality.Dominant11,
            "maj11" => ChordQuality.Major11,
            "m11" => ChordQuality.Minor11,
            "13" => ChordQuality.Dominant13,
            "maj13" => ChordQuality.Major13,
            "m13" => ChordQuality.Minor13,
            "7b5" => ChordQuality.Dominant7Flat5,
            "7#5" => ChordQuality.Dominant7Sharp5,
            "7b9" => ChordQuality.Dominant7Flat9,
            "7#9" => ChordQuality.Dominant7Sharp9,
            "7#11" => ChordQuality.Dominant7Sharp11,
            "7b13" => ChordQuality.Dominant7Flat13,
            "7sus4" => ChordQuality.Dominant7Sus4,
            "9sus4" => ChordQuality.Dominant9Sus4,
            "maj7#11" => ChordQuality.Major7Sharp11,
            "maj7#5" => ChordQuality.AugmentedMajor7,
            "maj7b5" => ChordQuality.Major7Flat5,
            "m7b9" => ChordQuality.Minor7Flat9,
            "mMaj9" => ChordQuality.MinorMajor9,
            "m7#5" => ChordQuality.Minor7Sharp5,
            _ => null,
        };
        if (quality is null)
        {
            return false;
        }

        chord = new SongChord(start, length, root, quality.Value.ToString()) { BassPitchClass = bass };
        return IsValid(chord);
    }

    public const int SlotsPerBeat = 8;

    /// <summary>Move a chord start within its editable measure. Swap occupied chord cells, preserving stop markers.</summary>
    public static bool TryMoveChordSlot(ChordBarPage page, string[] slots, int source, int destination)
    {
        if (page.Slots is null || slots.Length != page.Slots.Count || source == destination
            || source < page.FirstSlot || source >= page.EndSlot || destination < page.FirstSlot || destination >= page.EndSlot
            || (uint)source >= (uint)slots.Length || (uint)destination >= (uint)slots.Length
            || !TryParseSymbol(slots[source], 0, 1, out _)
            || (!string.IsNullOrWhiteSpace(slots[destination]) && !TryParseSymbol(slots[destination], 0, 1, out _)))
        {
            return false;
        }

        (slots[source], slots[destination]) = (slots[destination], slots[source]);
        return true;
    }

    /// <summary>Count visible metric rows (each consists of eight subdivisions).</summary>
    public static int RowCount(ChordBarPage page) => Math.Max(0,
        (page.EndSlot + SlotsPerBeat - 1) / SlotsPerBeat - page.FirstSlot / SlotsPerBeat);

    /// <summary>Generate exactly the first N metric rows, not N complete measures or repetitions.</summary>
    public static bool TryGenerateRows(IReadOnlyList<ChordBarPage> pages, int rows, int tonic, int scaleIndex,
        int density, Random random, out Dictionary<int, string[]> edits, ChordGenerationStyle style = ChordGenerationStyle.Musical, IReadOnlyList<int>? columnPercentages = null)
    {
        edits = [];
        if (rows < 1 || rows > pages.Sum(RowCount))
        {
            return false;
        }

        List<ChordBarPage> limited = [];
        int remaining = rows;
        foreach (ChordBarPage page in pages)
        {
            if (remaining <= 0)
            {
                break;
            }

            int count = Math.Min(remaining, RowCount(page));
            if (count <= 0)
            {
                continue;
            }

            int end = Math.Min(page.EndSlot, (page.FirstSlot / SlotsPerBeat + count) * SlotsPerBeat);
            limited.Add(page with { EndSlot = end });
            remaining -= count;
        }

        if (remaining != 0 || !TryGeneratePages(limited, 0, limited.Count, tonic, scaleIndex, density, random, out edits, style, columnPercentages))
        {
            return false;
        }

        // If this range ends part-way through a measure, restore the original state at the
        // cut, then all subsequent existing chord changes. A generated chord must not leak out.
        ChordBarPage last = limited[^1];
        ChordBarPage original = pages.First(page => page.BarNumber == last.BarNumber);
        if (last.EndSlot < original.EndSlot && original.Slots is { } source)
        {
            string[] target = edits[last.BarNumber];
            for (int slot = last.EndSlot; slot < original.EndSlot; slot++)
            {
                target[slot] = source[slot];
            }

            if (string.IsNullOrWhiteSpace(target[last.EndSlot]))
            {
                string state = "-";
                for (int slot = last.EndSlot - 1; slot >= original.FirstSlot; slot--)
                {
                    if (!string.IsNullOrWhiteSpace(source[slot]))
                    {
                        state = source[slot];
                        break;
                    }
                }

                target[last.EndSlot] = state;
            }
        }

        return true;
    }

    /// <summary>Stage a new progression in the selected measures, without touching other pages.</summary>
    public static bool TryGeneratePages(IReadOnlyList<ChordBarPage> pages, int startPage, int count,
        int tonic, int scaleIndex, int chordsPerBar, Random random, out Dictionary<int, string[]> edits,
        ChordGenerationStyle style = ChordGenerationStyle.Musical, IReadOnlyList<int>? columnPercentages = null)
    {
        edits = [];
        if (startPage < 0 || startPage >= pages.Count || count < 1 || count > pages.Count - startPage
            || chordsPerBar is < 0 or > 8 || tonic is < 0 or > 11 || scaleIndex is < 0 or > 8
            || !Enum.IsDefined(style)
            || (columnPercentages is not null && (columnPercentages.Count != SlotsPerBeat || columnPercentages.Any(value => value is < 1 or > 100))))
        {
            return false;
        }

        // Percentages control placement without style-dependent weighting. Fixed density selects
        // exactly that many starts; with density zero each slot has an independent chance.
        ChordStyleProfile profile = ChordStyleProfile.For(style);
        List<int[]> placements = [];
        int total = 0;
        HashSet<int> phraseEnds = [];
        HashSet<int> barStarts = [];
        for (int i = startPage; i < startPage + count; i++)
        {
            ChordBarPage page = pages[i];
            int available = page.EndSlot - page.FirstSlot;
            if (page.Slots is null || available < Math.Max(1, chordsPerBar))
            {
                return false;
            }

            int[] positions;
            if (columnPercentages is not null)
            {
                positions = chordsPerBar == 0
                    ? ProbabilityPlacements(page, random, columnPercentages)
                    : WeightedPlacements(page, chordsPerBar, random, columnPercentages);
            }
            else
            {
                positions = MusicalPlacements(page, chordsPerBar == 0 ? Math.Min(available, profile.Density(random)) : chordsPerBar, random, profile);
            }
            barStarts.Add(total);
            total += positions.Length;
            if (total > 4096)
            {
                return false;
            }

            placements.Add(positions);
            if ((i - startPage + 1) % 4 == 0 || i == startPage + count - 1)
            {
                phraseEnds.Add(total - 1);
            }
        }

        IReadOnlyList<Chord> chords = ChordProgressionGenerator.Generate(tonic, scaleIndex, total, random, phraseEnds, style, barStarts);
        int chordIndex = 0;
        for (int i = 0; i < count; i++)
        {
            ChordBarPage page = pages[startPage + i];
            string[] slots = new string[page.Beats * SlotsPerBeat];
            Array.Fill(slots, string.Empty);
            int[] positions = placements[i];
            for (int j = 0; j < positions.Length; j++)
            {
                int slot = positions[j];
                int length = (j + 1 < positions.Length ? positions[j + 1] : page.EndSlot) - slot;
                Chord chord = chords[chordIndex];
                // Default retains its plain opening and cadences. Jazz and other colored styles may
                // also decorate the tonic or final chord, without changing its degree or going outside the scale.
                if (style != ChordGenerationStyle.Musical || (chordIndex > 0 && !phraseEnds.Contains(chordIndex)))
                {
                    chord = profile.ApplyColor(chord, length, tonic, scaleIndex, random);
                }

                slots[slot] = chord.Name(CultureInfo.InvariantCulture);
                chordIndex++;
            }

            edits.Add(page.BarNumber, slots);
        }

        return true;
    }

    // Every eligible subdivision gets its own absolute percentage draw.
    // The first available cell remains an anchor, as in the original generator.
    private static int[] ProbabilityPlacements(ChordBarPage page, Random random, IReadOnlyList<int> percentages)
    {
        List<int> chosen = [page.FirstSlot];
        for (int slot = page.FirstSlot + 1; slot < page.EndSlot; slot++)
        {
            if (random.Next(100) < percentages[slot % SlotsPerBeat])
            {
                chosen.Add(slot);
            }
        }

        return [.. chosen];
    }

    // The first available cell anchors the measure. With a fixed count, give 100% cells
    // priority whenever there is room; sample remaining cells without replacement using the
    // exact user weights, without genre or adjacency modifiers.
    private static int[] WeightedPlacements(ChordBarPage page, int density, Random random, IReadOnlyList<int> percentages)
    {
        List<int> chosen = [page.FirstSlot];
        List<int> candidates = [.. Enumerable.Range(page.FirstSlot + 1, page.EndSlot - page.FirstSlot - 1)];
        while (chosen.Count < density)
        {
            int[] preferred = [.. candidates.Where(slot => percentages[slot % SlotsPerBeat] == 100)];
            int slot;
            if (preferred.Length > 0)
            {
                slot = preferred[random.Next(preferred.Length)];
            }
            else
            {
                int total = candidates.Sum(candidate => percentages[candidate % SlotsPerBeat]);
                int draw = random.Next(total);
                int index = 0;
                while (draw >= percentages[candidates[index] % SlotsPerBeat])
                {
                    draw -= percentages[candidates[index] % SlotsPerBeat];
                    index++;
                }

                slot = candidates[index];
            }

            chosen.Add(slot);
            candidates.Remove(slot);
        }

        return [.. chosen.Order()];
    }

    // Metrical accents first: quarters (slot 1), then eighths (slot 5).
    // Rare subdivisions make syncopations possible, but short adjacent changes are penalized.
    // Always retain the first available cell, including partial measures.
    private static int[] MusicalPlacements(ChordBarPage page, int density, Random random, ChordStyleProfile profile)
    {
        List<int> chosen = [page.FirstSlot];
        int[] candidates = [.. Enumerable.Range(page.FirstSlot + 1, page.EndSlot - page.FirstSlot - 1)];
        int[] weights = new int[candidates.Length];
        while (chosen.Count < density)
        {
            int total = 0;
            for (int i = 0; i < candidates.Length; i++)
            {
                int slot = candidates[i];
                if (chosen.Contains(slot))
                {
                    weights[i] = 0;
                    continue;
                }

                int weight = profile.PlacementWeight(slot, page.Beats);
                int distance = page.EndSlot - slot;
                foreach (int previous in chosen)
                {
                    distance = Math.Min(distance, Math.Abs(slot - previous));
                }

                weight = Math.Max(1, weight / (distance switch { 1 => 16, 2 => 5, 3 => 2, _ => 1 }));
                weights[i] = weight;
                total += weight;
            }

            int draw = random.Next(total);
            for (int i = 0; i < weights.Length; i++)
            {
                if (draw < weights[i])
                {
                    chosen.Add(candidates[i]);
                    break;
                }

                draw -= weights[i];
            }
        }

        return [.. chosen.Order()];
    }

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
