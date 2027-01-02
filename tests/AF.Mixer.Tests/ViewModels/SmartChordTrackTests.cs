using AF.Mixer.Model;
using AF.Mixer.ViewModels.Editing;
using Xunit;

namespace AF.Mixer.Tests.ViewModels;

public sealed class SmartChordTrackTests
{
    [Theory]
    [InlineData("C", 0, "Major")]
    [InlineData("Am", 9, "Minor")]
    [InlineData("F#maj7", 6, "Major7")]
    [InlineData("B♭7", 10, "Dominant7")]
    [InlineData("Dm7b5", 2, "HalfDiminished7")]
    public void ParseSymbols(string symbol, int root, string quality)
    {
        Assert.True(SmartChordTrack.TryParseSymbol(symbol, 0, 4, out SongChord? chord));
        Assert.Equal(new SongChord(0, 4, root, quality), chord);
        Assert.True(SmartChordTrack.TryParseSymbol(SmartChordTrack.Symbol(chord!), 0, 4, out SongChord? roundTrip));
        Assert.Equal(chord, roundTrip);
    }

    [Fact]
    public void InvalidSymbolDoesNotBecomeAChord()
        => Assert.False(SmartChordTrack.TryParseSymbol("???", 0, 4, out _));

    [Fact]
    public void ReplacingRangePreservesBothSides()
    {
        SongChord first = new(0, 12, 0, "Major");
        SongChord replacement = new(4, 4, 9, "Minor");
        List<SongChord> result = SmartChordTrack.ReplaceRange([first], 4, 8, [replacement]);
        Assert.Equal(new SongChord(0, 4, 0, "Major"), result[0]);
        Assert.Equal(replacement, result[1]);
        Assert.Equal(new SongChord(8, 4, 0, "Major"), result[2]);
        Assert.Equal(replacement, SmartChordTrack.AtBeat(result, 4));
        Assert.Null(SmartChordTrack.AtBeat(result, 12));
    }

    [Fact]
    public void GenerationUsesActualMeterAndPartialSection()
    {
        ProjectDocument project = new() { KeyRootPitchClass = 0, TimeSignatureNumerator = 6, TimeSignatureDenominator = 8 };
        List<SongChord> chords = SmartChordTrack.Generate(project, 1, 8, 0, new Random(7));
        Assert.Equal(3, chords.Count);
        Assert.Equal(1.0, chords[0].StartBeat);
        Assert.Equal(2.0, chords[0].LengthBeats);
        Assert.Equal(3.0, chords[1].StartBeat);
        Assert.Equal(3.0, chords[1].LengthBeats);
        Assert.Equal(6.0, chords[2].StartBeat);
        Assert.Equal(2.0, chords[2].LengthBeats);
        Assert.All(chords, chord => Assert.Contains(ChordProgressionGenerator.Harmonize(0, 0),
            allowed => allowed.RootPitchClass == chord.RootPitchClass && allowed.Quality.ToString() == chord.QualityKey));
    }

    [Fact]
    public void FourQuarterMeasureUsesThirtyTwoSlots()
    {
        string[] slots = Enumerable.Repeat(string.Empty, 32).ToArray();
        slots[0] = "C";
        slots[8] = "Am";
        slots[16] = "F";
        slots[24] = "G7";
        Assert.True(SmartChordTrack.TryBuildBar(slots, 4, 8, 4, out List<SongChord> chords));
        Assert.Equal(4, chords.Count);
        Assert.Equal(new SongChord(4, 1, 0, "Major"), chords[0]);
        Assert.Equal(new SongChord(5, 1, 9, "Minor"), chords[1]);
        Assert.Equal(new SongChord(6, 1, 5, "Major"), chords[2]);
        Assert.Equal(new SongChord(7, 1, 7, "Dominant7"), chords[3]);
        Assert.True(SmartChordTrack.TryReadBar(chords, 4, 8, 4, out string[] restored));
        Assert.Equal(slots, restored);
    }

    [Fact]
    public void MoveChordToEmptyCellChangesTheStartWithoutDuplicatingIt()
    {
        string[] slots = Enumerable.Repeat(string.Empty, 32).ToArray();
        slots[0] = "C";
        slots[8] = "Am";
        ChordBarPage page = new(1, 4, 4, 0, 32, slots);
        Assert.True(SmartChordTrack.TryMoveChordSlot(page, slots, 8, 12));
        Assert.Equal(string.Empty, slots[8]);
        Assert.Equal("Am", slots[12]);
        Assert.True(SmartChordTrack.TryBuildBar(slots, 0, 4, 4, out var chords));
        Assert.Equal(new SongChord(0, 1.5, 0, "Major"), chords[0]);
        Assert.Equal(new SongChord(1.5, 2.5, 9, "Minor"), chords[1]);
    }

    [Fact]
    public void MoveChordSwapsOccupiedCellAndProtectsStopAndOutOfSectionCells()
    {
        string[] slots = Enumerable.Repeat(string.Empty, 32).ToArray();
        slots[8] = "C";
        slots[16] = "Am";
        slots[24] = "-";
        ChordBarPage page = new(1, 4, 4, 8, 32, slots);
        Assert.True(SmartChordTrack.TryMoveChordSlot(page, slots, 8, 16));
        Assert.Equal("Am", slots[8]);
        Assert.Equal("C", slots[16]);
        string[] snapshot = [.. slots];
        Assert.False(SmartChordTrack.TryMoveChordSlot(page, slots, 8, 0));
        Assert.False(SmartChordTrack.TryMoveChordSlot(page, slots, 8, 24));
        Assert.False(SmartChordTrack.TryMoveChordSlot(page with { Slots = null }, slots, 8, 17));
        Assert.Equal(snapshot, slots);
    }

    [Fact]
    public void ChordCanBeginLaterWithinAQuarter()
    {
        string[] slots = Enumerable.Repeat(string.Empty, 32).ToArray();
        slots[3] = "C";
        slots[13] = "-";
        slots[26] = "Am";
        Assert.True(SmartChordTrack.TryBuildBar(slots, 0, 4, 4, out List<SongChord> chords));
        Assert.Equal(new SongChord(0.375, 1.25, 0, "Major"), chords[0]);
        Assert.Null(SmartChordTrack.AtBeat(chords, 2));
        Assert.Equal(new SongChord(3.25, 0.75, 9, "Minor"), chords[1]);
        Assert.True(SmartChordTrack.TryReadBar(chords, 0, 4, 4, out string[] restored));
        Assert.Equal(slots, restored);
    }

    [Fact]
    public void SixEightMeterUsesFortyEightSlots()
    {
        MeterMap meter = MeterMap.Constant(6, 8);
        ChordBarPage page = SmartChordTrack.ReadPage([], meter, 0, 0, 3);
        Assert.Equal(6, page.Beats);
        Assert.Equal(48, page.Slots!.Count);
        string[] slots = Enumerable.Repeat("C", 48).ToArray();
        Assert.True(SmartChordTrack.TryBuildBar(slots, 0, 3, 6, out List<SongChord> chords));
        Assert.Equal(48, chords.Count);
        Assert.All(chords, chord => Assert.Equal(0.0625, chord.LengthBeats));
    }

    [Fact]
    public void PartialSectionProtectsOutsideSlots()
    {
        MeterMap meter = MeterMap.Constant(4, 4);
        ChordBarPage page = SmartChordTrack.ReadPage([new SongChord(0, 4, 0, "Major")], meter, 0, 1, 3);
        Assert.Equal(8, page.FirstSlot);
        Assert.Equal(24, page.EndSlot);
        Assert.Equal("C", page.Slots![8]);
        Assert.All(page.Slots.Take(8), value => Assert.Empty(value));
        Assert.All(page.Slots.Skip(24), value => Assert.Empty(value));
    }

    [Fact]
    public void OffGridPageIsProtected()
    {
        MeterMap meter = MeterMap.Constant(4, 4);
        Assert.Null(SmartChordTrack.ReadPage([new SongChord(0.1, 1, 0, "Major")], meter, 0, 0, 4).Slots);
        Assert.Null(SmartChordTrack.ReadPage([], meter, 0, 0.1, 4).Slots);
    }

    [Fact]
    public void ConfirmSeveralPagesPreservesAllChordsAfterReopening()
    {
        MeterMap meter = MeterMap.Constant(4, 4);
        List<SongChord> original = [new SongChord(8, 4, 7, "Major")];
        ChordBarPage[] pages = [SmartChordTrack.ReadPage(original, meter, 0, 0, 8), SmartChordTrack.ReadPage(original, meter, 1, 0, 8)];
        string[] first = [.. pages[0].Slots!];
        string[] second = [.. pages[1].Slots!];
        first[0] = "C";
        first[7] = "Am";
        first[29] = "F";
        second[0] = "Dm";
        second[13] = "G7";
        second[31] = "C";
        Dictionary<int, string[]> edits = new() { [1] = first, [2] = second };
        Assert.True(SmartChordTrack.TryApplyPages(original, meter, 0, 8, pages, edits, out List<SongChord> result));
        Assert.Single(original);
        Assert.Equal(7, result.Count);
        Assert.Equal(original[0], result[^1]);
        Assert.Equal(first, SmartChordTrack.ReadPage(result, meter, 0, 0, 8).Slots!.ToArray());
        Assert.Equal(second, SmartChordTrack.ReadPage(result, meter, 1, 0, 8).Slots!.ToArray());
        ProjectDocument project = new() { ChordTrack = result };
        ProjectDocument reopened = ProjectSerializer.FromJson(ProjectSerializer.ToJson(project));
        Assert.Equal(first, SmartChordTrack.ReadPage(reopened.ChordTrack, meter, 0, 0, 8).Slots!.ToArray());
        Assert.Equal(second, SmartChordTrack.ReadPage(reopened.ChordTrack, meter, 1, 0, 8).Slots!.ToArray());
    }

    [Fact]
    public void InvalidLaterPageDoesNotCommitEarlierPage()
    {
        MeterMap meter = MeterMap.Constant(4, 4);
        List<SongChord> original = [new SongChord(0, 4, 0, "Major")];
        ChordBarPage[] pages = [SmartChordTrack.ReadPage(original, meter, 0, 0, 8), SmartChordTrack.ReadPage(original, meter, 1, 0, 8)];
        string[] first = [.. pages[0].Slots!];
        string[] second = [.. pages[1].Slots!];
        first[0] = "Am";
        second[0] = "???";
        Assert.False(SmartChordTrack.TryApplyPages(original, meter, 0, 8, pages, new Dictionary<int, string[]> { [1] = first, [2] = second }, out List<SongChord> result));
        Assert.Equal(original, result);
        Assert.Single(original);
    }

    [Fact]
    public void ProjectRoundTripAndLegacyCompatibility()
    {
        ProjectDocument project = new();
        project.ChordTrack.Add(new SongChord(4, 4, 9, "Minor"));
        ProjectDocument restored = ProjectSerializer.FromJson(ProjectSerializer.ToJson(project));
        Assert.Equal(project.ChordTrack, restored.ChordTrack);
        Assert.Empty(ProjectSerializer.FromJson("{}").ChordTrack);
        Assert.Empty(ProjectSerializer.FromJson("{\"chordTrack\":null}").ChordTrack);
    }

    [Fact]
    public void GenerateInsidePagesWithTwoChordsPerBar()
    {
        ChordBarPage[] pages = [.. Enumerable.Range(1, 4).Select(bar => new ChordBarPage(bar, 4, 4, 0, 32, new string[32]))];
        Assert.True(SmartChordTrack.TryGeneratePages(pages, 0, 4, 0, 0, 2, new Random(42), out var edits));
        Assert.Equal(4, edits.Count);
        Assert.Equal("C", edits[1][0]);
        Assert.All(edits.Values, slots =>
        {
            Assert.Equal(2, slots.Count(value => value.Length > 0));
            Assert.NotEmpty(slots[0]);
        });
        Assert.False(SmartChordTrack.TryGeneratePages(pages, 1, 4, 0, 0, 1, new Random(42), out _));
    }
    [Fact]
    public void ExpandedChordSymbolsRoundTripAndFitScale()
    {
        foreach (ChordQuality quality in Enum.GetValues<ChordQuality>())
        {
            for (int root = 0; root < 12; root++)
            {
                string symbol = new Chord(root, quality, 0).Name(CultureInfo.InvariantCulture);
                Assert.True(SmartChordTrack.TryParseSymbol(symbol, 0, 1, out SongChord? chord), symbol);
                Assert.Equal(root, chord!.RootPitchClass);
                Assert.Equal(quality.ToString(), chord.QualityKey);
                ProjectDocument project = new() { ChordTrack = [chord] };
                Assert.True(ChordFollow.HasHarmony(project));
            }
        }

        Assert.Equal(0, ChordProgressionGenerator.OutsideScaleCount(0, ChordQuality.Major9, 0, 0));
        Assert.Equal(1, ChordProgressionGenerator.OutsideScaleCount(0, ChordQuality.Dominant7, 0, 0));
        Assert.Equal(2, ChordProgressionGenerator.OutsideScaleCount(0, ChordQuality.Dominant7Flat9, 0, 0));
    }

    [Fact]
    public void EveryStyleHonorsScaleAndFirstCellAndExplicitDensity()
    {
        ChordBarPage[] pages = [.. Enumerable.Range(1, 8).Select(bar => new ChordBarPage(bar, 4, 4, 0, 32, new string[32]))];
        foreach (ChordGenerationStyle style in Enum.GetValues<ChordGenerationStyle>())
        {
            for (int scale = 0; scale < 9; scale++)
            {
                int tonic = (scale * 5 + (int)style) % 12;
                Assert.True(SmartChordTrack.TryGeneratePages(pages, 0, 4, tonic, scale, 4,
                    new Random(scale), out var edits, style));
                Assert.Equal(4, edits.Count);
                foreach (string[] slots in edits.Values)
                {
                    Assert.NotEmpty(slots[0]);
                    Assert.Equal(4, slots.Count(value => value.Length > 0));
                    foreach (string symbol in slots.Where(value => value.Length > 0))
                    {
                        Assert.True(SmartChordTrack.TryParseSymbol(symbol, 0, 1, out SongChord? chord));
                        Assert.Equal(0, ChordProgressionGenerator.OutsideScaleCount(chord!.RootPitchClass,
                            Enum.Parse<ChordQuality>(chord.QualityKey), tonic, scale));
                    }
                }
            }
        }
    }

    [Fact]
    public void StylesHaveDifferentHarmonicRhythmsAndChordColors()
    {
        ChordBarPage[] pages = [.. Enumerable.Range(1, 8).Select(bar => new ChordBarPage(bar, 4, 4, 0, 32, new string[32]))];
        (int Starts, int Rich, int Offbeat, int Holds) Sample(ChordGenerationStyle style, int density)
        {
            int starts = 0;
            int rich = 0;
            int offbeat = 0;
            int holds = 0;
            for (int seed = 0; seed < 100; seed++)
            {
                Assert.True(SmartChordTrack.TryGeneratePages(pages, 0, 8, 0, 0, density, new Random(seed), out var edits, style));
                int previousRoot = -1;
                foreach (string[] slots in edits.Values)
                {
                    for (int slot = 0; slot < slots.Length; slot++)
                    {
                        if (slots[slot].Length == 0)
                        {
                            continue;
                        }

                        Assert.True(SmartChordTrack.TryParseSymbol(slots[slot], 0, 1, out SongChord? chord));
                        starts++;
                        if (slot != 0 && slot % 8 == 4)
                        {
                            offbeat++;
                        }

                        if (slot == 0 && chord!.RootPitchClass == previousRoot)
                        {
                            holds++;
                        }

                        previousRoot = chord!.RootPitchClass;
                        if (Enum.Parse<ChordQuality>(chord.QualityKey) is not
                            (ChordQuality.Major or ChordQuality.Minor or ChordQuality.Diminished or ChordQuality.Augmented))
                        {
                            rich++;
                        }
                    }
                }
            }

            return (starts, rich, offbeat, holds);
        }

        var techno = Sample(ChordGenerationStyle.Techno, 0);
        var jazz = Sample(ChordGenerationStyle.Jazz, 0);
        var rock = Sample(ChordGenerationStyle.Rock, 3);
        var house = Sample(ChordGenerationStyle.House, 3);
        Assert.True(jazz.Starts > 2 * techno.Starts);
        Assert.True(techno.Holds > jazz.Holds);
        Assert.True(house.Offbeat > rock.Offbeat);
        Assert.True(jazz.Rich * rock.Starts > rock.Rich * jazz.Starts);
        Assert.True(house.Rich > rock.Rich);
    }

    [Fact]
    public void MusicalGenerationFavorsQuarterAndEighthBeatsAndCadences()
    {
        ChordBarPage[] pages = [.. Enumerable.Range(1, 8).Select(bar => new ChordBarPage(bar, 4, 4, 0, 32, new string[32]))];
        int strong = 0;
        int eighth = 0;
        int other = 0;
        int typical = 0;
        for (int seed = 0; seed < 100; seed++)
        {
            Assert.True(SmartChordTrack.TryGeneratePages(pages, 0, 8, 0, 0, 0, new Random(seed), out var edits));
            foreach (string[] slots in edits.Values)
            {
                Assert.NotEmpty(slots[0]);
                int count = 0;
                for (int i = 0; i < slots.Length; i++)
                {
                    if (slots[i].Length == 0)
                    {
                        continue;
                    }

                    count++;
                    if (i % 8 == 0)
                    {
                        strong++;
                    }
                    else if (i % 8 == 4)
                    {
                        eighth++;
                    }
                    else
                    {
                        other++;
                    }

                    Assert.True(SmartChordTrack.TryParseSymbol(slots[i], 0, 1, out SongChord? chord));
                    Assert.Equal(0, ChordProgressionGenerator.OutsideScaleCount(chord!.RootPitchClass,
                        Enum.Parse<ChordQuality>(chord.QualityKey), 0, 0));
                }

                if (count is >= 2 and <= 4)
                {
                    typical++;
                }
            }

            for (int bar = 4; bar <= 8; bar += 4)
            {
                string last = edits[bar].Last(value => value.Length > 0);
                Assert.True(last is "C" or "F" or "G");
            }
        }

        Assert.True(strong > 2 * (eighth + other));
        Assert.True(eighth > other);
        Assert.True(other > 0);
        Assert.True(typical > 560);
    }

    [Fact]
    public void MusicalGenerationStaysInsidePartialMeasuresAndHonorsExplicitDensity()
    {
        ChordBarPage[] pages = [new ChordBarPage(1, 4, 4, 5, 13, new string[32])];
        Assert.True(SmartChordTrack.TryGeneratePages(pages, 0, 1, 0, 0, 8, new Random(2), out var edits));
        Assert.All(edits[1].Take(5), value => Assert.Empty(value));
        Assert.All(edits[1].Skip(5).Take(8), value => Assert.NotEmpty(value));
        Assert.All(edits[1].Skip(13), value => Assert.Empty(value));
    }

    [Fact]
    public void GenerationUsesVariablePositionsAndLeavesOtherMeasuresUntouched()
    {
        ChordBarPage[] pages = [.. Enumerable.Range(1, 8).Select(bar => new ChordBarPage(bar, 4, 4, 0, 32, new string[32]))];
        Assert.True(SmartChordTrack.TryGeneratePages(pages, 0, 4, 0, 0, 4, new Random(7), out var edits));
        Assert.Equal(new[] { 1, 2, 3, 4 }, edits.Keys);
        Assert.All(edits.Values, slots =>
        {
            Assert.NotEmpty(slots[0]);
            Assert.Equal(4, slots.Count(value => value.Length > 0));
        });
        Assert.True(SmartChordTrack.TryGeneratePages(pages, 0, 8, 0, 0, 0, new Random(8), out var random));
        Assert.Equal(8, random.Count);
        Assert.All(random.Values, slots => Assert.InRange(slots.Count(value => value.Length > 0), 1, 8));
        Assert.True(random.Values.Select(slots => slots.Count(value => value.Length > 0)).Distinct().Count() > 1);
    }

    [Fact]
    public void FourAndEightRowsGenerateOneAndTwoMeasures_NotFourAndEightRepeats()
    {
        ChordBarPage[] pages = [.. Enumerable.Range(1, 8).Select(bar =>
            new ChordBarPage(bar, 4, 4, 0, 32, Enumerable.Repeat(string.Empty, 32).ToArray()))];
        Assert.True(SmartChordTrack.TryGenerateRows(pages, 4, 0, 0, 4, new Random(11), out var four));
        Assert.Equal(new[] { 1 }, four.Keys);
        Assert.Equal(4, four[1].Count(value => !string.IsNullOrEmpty(value)));
        Assert.True(SmartChordTrack.TryGenerateRows(pages, 8, 0, 0, 4, new Random(11), out var eight));
        Assert.Equal(new[] { 1, 2 }, eight.Keys);
    }

    [Fact]
    public void Rows_CutInsideMeasureAndPreserveFollowingHarmony()
    {
        string[] old = Enumerable.Repeat(string.Empty, 48).ToArray();
        old[0] = "G";
        old[40] = "Am";
        ChordBarPage[] pages = [new(1, 6, 8, 0, 48, old)];
        Assert.True(SmartChordTrack.TryGenerateRows(pages, 4, 0, 0, 2, new Random(12), out var edits));
        Assert.Equal("G", edits[1][32]);
        Assert.Equal("Am", edits[1][40]);
        Assert.Equal(2, edits[1].Take(32).Count(value => !string.IsNullOrEmpty(value)));
        Assert.False(SmartChordTrack.TryGenerateRows(pages, 8, 0, 0, 0, new Random(12), out _));
    }

    [Theory]
    [InlineData("C/F", 5, "Major", 0)]
    [InlineData("G#/Am7", 9, "Minor7", 8)]
    [InlineData("E/C6/9", 0, "SixNine", 4)]
    [InlineData("D/Bbmaj7", 10, "Major7", 2)]
    [InlineData("C/F7", 5, "Dominant7", 0)]
    public void SlashChordRoundTrips(string symbol, int root, string quality, int bass)
    {
        Assert.True(SmartChordTrack.TryParseSymbol(symbol, 0, 4, out SongChord? chord));
        Assert.Equal(new SongChord(0, 4, root, quality) { BassPitchClass = bass }, chord);
        Assert.True(SmartChordTrack.TryParseSymbol(SmartChordTrack.Symbol(chord!), 0, 4, out SongChord? restored));
        Assert.Equal(chord, restored);
        Assert.Equal(chord, Assert.Single(ProjectSerializer.FromJson(
            ProjectSerializer.ToJson(new ProjectDocument { ChordTrack = [chord!] })).ChordTrack));
    }

    [Theory]
    [InlineData("C/")]
    [InlineData("Cm/F")]
    [InlineData("/F")]
    [InlineData("C/Ab/Bb")]
    [InlineData("C/10")]
    public void InvalidSlashChordIsRejected(string symbol)
        => Assert.False(SmartChordTrack.TryParseSymbol(symbol, 0, 1, out _));

    [Fact]
    public void ColumnPercentagesControlExactPositionsIndependentOfStyle()
    {
        var meter = MeterMap.Constant(4, 4);
        ChordBarPage page = SmartChordTrack.ReadPage([], meter, 0, 0, 4);
        int[] all = [100, 100, 100, 100, 100, 100, 100, 100];
        foreach (var style in Enum.GetValues<ChordGenerationStyle>())
        {
            Assert.True(SmartChordTrack.TryGenerateRows([page], 4, 0, 0, 0, new Random(11), out var edits, style, all));
            Assert.All(edits[1], value => Assert.False(string.IsNullOrEmpty(value)));
        }
        int[] sparse = [100, 1, 1, 1, 100, 1, 1, 1];
        Assert.True(SmartChordTrack.TryGenerateRows([page], 4, 0, 1, 0, new Random(42), out var selected, ChordGenerationStyle.Jazz, sparse));
        for (int row = 0; row < 4; row++)
        {
            Assert.False(string.IsNullOrEmpty(selected[1][row * 8]));
            Assert.False(string.IsNullOrEmpty(selected[1][row * 8 + 4]));
        }
        Assert.Contains(string.Empty, selected[1]);
        // A fixed total must remain exact and honor the selected 100% columns.
        int[] downbeats = [100, 1, 1, 1, 1, 1, 1, 1];
        foreach (var style in Enum.GetValues<ChordGenerationStyle>())
        {
            Assert.True(SmartChordTrack.TryGenerateRows([page], 4, 0, 0, 4, new Random(42), out var four, style, downbeats));
            Assert.Equal(new[] { 0, 8, 16, 24 }, Enumerable.Range(0, 32).Where(slot => four[1][slot].Length > 0));
            Assert.True(SmartChordTrack.TryGenerateRows([page], 4, 0, 0, 8, new Random(42), out var eight, style, sparse));
            Assert.Equal(new[] { 0, 4, 8, 12, 16, 20, 24, 28 }, Enumerable.Range(0, 32).Where(slot => eight[1][slot].Length > 0));
            // Moving the priority to another column moves the generated starts, except the anchor.
            int[] shifted = [1, 1, 100, 1, 1, 1, 1, 1];
            Assert.True(SmartChordTrack.TryGenerateRows([page], 4, 0, 0, 4, new Random(42), out var moved, style, shifted));
            Assert.Equal(4, moved[1].Count(value => value.Length > 0));
            Assert.All(Enumerable.Range(1, 31).Where(slot => moved[1][slot].Length > 0), slot => Assert.Equal(2, slot % 8));
        }
        // A full probability column is filled on each row, even an offbeat column.
        int[] offbeat = [1, 100, 1, 1, 1, 1, 1, 100];
        foreach (var style in Enum.GetValues<ChordGenerationStyle>())
        {
            Assert.True(SmartChordTrack.TryGenerateRows([page], 4, 0, 0, 0, new Random(42), out var result, style, offbeat));
            for (int row = 0; row < 4; row++)
            {
                Assert.False(string.IsNullOrEmpty(result[1][row * 8 + 1]));
                Assert.False(string.IsNullOrEmpty(result[1][row * 8 + 7]));
            }

            Assert.Contains(string.Empty, result[1]);
            Assert.True(SmartChordTrack.TryApplyPages([], meter, 0, 4, [page], result, out var saved));
            Assert.Equal(result[1], SmartChordTrack.ReadPage(saved, meter, 0, 0, 4).Slots!.ToArray());
        }
        Assert.False(SmartChordTrack.TryGenerateRows([page], 4, 0, 0, 0, new Random(11), out _, columnPercentages: [0, 1, 1, 1, 1, 1, 1, 1]));
    }
}
