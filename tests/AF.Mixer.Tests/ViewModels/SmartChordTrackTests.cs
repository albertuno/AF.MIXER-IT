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
}
