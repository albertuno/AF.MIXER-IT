using AF.Mixer.Model;
using AF.Mixer.ViewModels.Editing;
using Xunit;

namespace AF.Mixer.Tests.ViewModels;

public sealed class ChordSectionPreviewTests
{
    [Fact]
    public void PlaybackCursorMovesWhileTheChordStaysLit()
    {
        MeterMap meter = MeterMap.FromProject(new ProjectDocument());
        SongChord[] harmony = [new(0, 1.5, 0, "Major"), new(1.5, 3.5, 7, "Major"), new(6, 2, 9, "Minor")];
        Assert.Equal(new ChordPlaybackPosition(0, 1, 0, 0, "C"),
            ChordSectionPreview.LocatePlayback(meter, harmony, 0, 0, 8));
        Assert.Equal(new ChordPlaybackPosition(0, 1, 11, 0, "C"),
            ChordSectionPreview.LocatePlayback(meter, harmony, 1.375, 0, 8));
        Assert.Equal(new ChordPlaybackPosition(0, 1, 12, 12, "G"),
            ChordSectionPreview.LocatePlayback(meter, harmony, 1.5, 0, 8));
        Assert.Equal(new ChordPlaybackPosition(1, 2, 5, 0, "G"),
            ChordSectionPreview.LocatePlayback(meter, harmony, 4.625, 0, 8));
        Assert.Equal(new ChordPlaybackPosition(1, 2, 12, -1, null),
            ChordSectionPreview.LocatePlayback(meter, harmony, 5.5, 0, 8));
        Assert.Equal(new ChordPlaybackPosition(1, 2, 16, 16, "Am"),
            ChordSectionPreview.LocatePlayback(meter, harmony, 6, 0, 8));
        Assert.Null(ChordSectionPreview.LocatePlayback(meter, harmony, 8, 0, 8));
    }

    [Fact]
    public void PlaybackRespectsPartialSectionsMeterAndOffGridChords()
    {
        ProjectDocument project = new();
        project.TimeSignatureChanges.Add(new TimeSignatureChangeDefinition { Bar = 1, Numerator = 6, Denominator = 8 });
        MeterMap meter = MeterMap.FromProject(project);
        SongChord[] harmony = [new(0, 4.25, 0, "Major"), new(4.25, 1.0, 5, "Major"), new(5.3, 0.7, 7, "Major")];
        Assert.Equal(new ChordPlaybackPosition(0, 2, 4, 4, "F"),
            ChordSectionPreview.LocatePlayback(meter, harmony, 4.25, 4.125, 7));
        Assert.Equal(new ChordPlaybackPosition(0, 2, 21, -1, "G"),
            ChordSectionPreview.LocatePlayback(meter, harmony, 5.3125, 4.125, 7));
        Assert.Null(ChordSectionPreview.LocatePlayback(meter, harmony, 4, 4.125, 7));
    }

    [Fact]
    public void ShiftChangesOnlyOnsetsInsideSectionAndPreservesGroove()
    {
        MidiClipDefinition clip = new()
        {
            StartBeat = 2,
            LengthBeats = 8,
            Notes = [
                new() { StartBeat = 0, NoteNumber = 36, LengthBeats = 1 },
                new() { StartBeat = 2.25, NoteNumber = 43, LengthBeats = 0.5, Velocity = 0.61, Repeats = 2 },
                new() { StartBeat = 6, NoteNumber = 48, LengthBeats = 1 },
            ],
        };
        Assert.True(ChordSectionPreview.TryShiftOctave([clip], 4, 8, 1));
        Assert.Equal(new[] { 36, 55, 48 }, clip.Notes.Select(note => note.NoteNumber));
        Assert.Equal(2.25, clip.Notes[1].StartBeat);
        Assert.Equal(0.5, clip.Notes[1].LengthBeats);
        Assert.Equal(0.61, clip.Notes[1].Velocity);
        Assert.Equal(2, clip.Notes[1].Repeats);
    }

    [Fact]
    public void OutOfRangeShiftIsRejectedWithoutChangingAnyNote()
    {
        MidiClipDefinition clip = new()
        {
            LengthBeats = 4,
            Notes = [
                new() { StartBeat = 0, NoteNumber = 60, LengthBeats = 1 },
                new() { StartBeat = 1, NoteNumber = 126, LengthBeats = 1 },
            ],
        };
        Assert.False(ChordSectionPreview.TryShiftOctave([clip], 0, 4, 1));
        Assert.Equal(new[] { 60, 126 }, clip.Notes.Select(note => note.NoteNumber));
    }

    [Fact]
    public void ClipOctaveChangesOnlyThatClipAndIncludesTrimmedNotes()
    {
        MidiClipDefinition selected = new()
        {
            LengthBeats = 4,
            Notes = [new() { StartBeat = 0, NoteNumber = 48 }, new() { StartBeat = 5, NoteNumber = 60 }],
        };
        MidiClipDefinition other = selected.Clone();
        Assert.True(ChordSectionPreview.TryShiftClipOctave(selected, -1));
        Assert.Equal(new[] { 36, 48 }, selected.Notes.Select(note => note.NoteNumber));
        Assert.Equal(new[] { 48, 60 }, other.Notes.Select(note => note.NoteNumber));
        Assert.True(ChordSectionPreview.TryShiftClipOctave(selected, 1));
        Assert.Equal(new[] { 48, 60 }, selected.Notes.Select(note => note.NoteNumber));
    }

    [Fact]
    public void PreviewUsesCopiedAdaptedNotesAndPreservesAbsoluteTiming()
    {
        ProjectDocument project = new() { TempoBeatsPerMinute = 120, TempoChanges = [new() { Beat = 4, BeatsPerMinute = 60 }] };
        MidiClipDefinition clip = new()
        {
            LengthBeats = 8,
            Notes = [
                new() { StartBeat = 0, NoteNumber = 36, LengthBeats = 0.5 },
                new() { StartBeat = 4, NoteNumber = 36, LengthBeats = 0.5 },
            ],
        };
        TrackDefinition track = new() { ChordFollowMode = ChordFollowMode.Bass, Clips = [clip] };
        MidiClipDefinition copy = clip.Clone();
        Assert.True(ChordFollow.ApplyEditableChords(project, track, copy, [new(0, 8, 5, "Major")], null));
        Assert.True(ChordSectionPreview.TryShiftOctave([copy], 0, 8, 1));
        MidiClipDefinition preview = ChordSectionPreview.Build(project, track, [copy], 0, 8);
        Assert.Equal(new[] { 53, 53 }, preview.Notes.Select(note => note.NoteNumber));
        Assert.Equal(0.0, preview.Notes[0].StartBeat);
        // 4 beats at 120 BPM take 2s of the 6s section; the synthetic clip uses a constant ratio.
        Assert.Equal(8.0 / 3.0, preview.Notes[1].StartBeat, 8);
        Assert.Equal(new[] { 36, 36 }, clip.Notes.Select(note => note.NoteNumber));
    }

    [Fact]
    public void PlaybackRangeCountsRowsOnceAndHonorsSectionBounds()
    {
        MeterMap meter = MeterMap.Constant(4, 4);
        Assert.Equal((8.0, 12.0), ChordSectionPreview.PlaybackRange(meter, 8, 24, 0, 0, ChordLoopScope.Selection, 4));
        Assert.Equal((8.0, 16.0), ChordSectionPreview.PlaybackRange(meter, 8, 24, 0, 0, ChordLoopScope.Selection, 8));
        Assert.Equal((8.0, 14.0), ChordSectionPreview.PlaybackRange(meter, 8, 14, 0, 0, ChordLoopScope.Selection, 8));
        Assert.Equal((13.0, 14.0), ChordSectionPreview.PlaybackRange(meter, 8, 24, 1, 1, ChordLoopScope.Beat));
        Assert.Equal((12.0, 16.0), ChordSectionPreview.PlaybackRange(meter, 8, 24, 1, 1, ChordLoopScope.Measure));
        Assert.Equal((8.0, 24.0), ChordSectionPreview.PlaybackRange(meter, 8, 24, 1, 1, ChordLoopScope.Section));
        Assert.Equal((0.5, 2.0), ChordSectionPreview.PlaybackRange(meter, 0.5, 8, 0, 0, ChordLoopScope.Selection, 2));
        Assert.Equal((0.0, 2.0), ChordSectionPreview.PlaybackRange(MeterMap.Constant(6, 8), 0, 9, 0, 0, ChordLoopScope.Selection, 4));
    }
}
