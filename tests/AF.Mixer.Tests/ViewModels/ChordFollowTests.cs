using AF.Mixer.Model;
using AF.Mixer.Model.Interchange;
using AF.Mixer.ViewModels.Editing;
using Xunit;

namespace AF.Mixer.Tests.ViewModels;

public sealed class ChordFollowTests
{
    private static NoteDefinition Note(int pitch, double start, double length) =>
        new() { NoteNumber = pitch, StartBeat = start, LengthBeats = length, Velocity = 0.7 };

    [Fact]
    public void BassRetainsGrooveAndOriginalNotes()
    {
        ProjectDocument project = new() { ChordTrack = [new(0, 4, 5, "Major")] };
        MidiClipDefinition clip = new()
        {
            LengthBeats = 4,
            Notes = [Note(36, 0, 0.5), Note(43, 1.5, 0.25), Note(48, 2.75, 0.5)],
        };
        TrackDefinition track = new() { ChordFollowMode = ChordFollowMode.Bass, Clips = [clip] };
        project.Tracks.Add(track);
        IReadOnlyList<ChordFollowNote> result = ChordFollow.Render(project, track, track.Clips);
        Assert.Equal(new[] { 41, 48, 53 }, result.Select(note => note.NoteNumber));
        Assert.Equal(new[] { 0.0, 1.5, 2.75 }, result.Select(note => note.StartBeat));
        Assert.Equal(new[] { 0.5, 1.75, 3.25 }, result.Select(note => note.EndBeat));
        Assert.All(result, note => Assert.Equal(0.7, note.Velocity));
        Assert.Equal(new[] { 36, 43, 48 }, clip.Notes.Select(note => note.NoteNumber));
    }

    [Fact]
    public void ChordQualityAndChangeInsideNotes()
    {
        ProjectDocument project = new() { ChordTrack = [new(0, 1.5, 0, "Major"), new(1.5, 2.5, 2, "Minor")] };
        MidiClipDefinition clip = new() { LengthBeats = 4, Notes = [Note(60, 0, 4), Note(64, 0, 4), Note(67, 0, 4)] };
        TrackDefinition track = new() { ChordFollowMode = ChordFollowMode.Harmony, Clips = [clip] };
        IReadOnlyList<ChordFollowNote> notes = ChordFollow.Render(project, track, track.Clips);
        Assert.Equal(new[] { 60, 64, 67 }, notes.Where(note => note.StartBeat == 0).Select(note => note.NoteNumber));
        Assert.Equal(new[] { 62, 65, 69 }, notes.Where(note => note.StartBeat == 1.5).Select(note => note.NoteNumber));
        Assert.All(notes.Where(note => note.StartBeat == 0), note => Assert.Equal(1.5, note.EndBeat));
        Assert.All(notes.Where(note => note.StartBeat == 1.5), note => Assert.Equal(4.0, note.EndBeat));
    }

    [Fact]
    public void GapsAndDrumsKeepOriginalPitch()
    {
        ProjectDocument project = new() { ChordTrack = [new(1, 1, 2, "Major")] };
        MidiClipDefinition clip = new() { LengthBeats = 4, Notes = [Note(60, 0, 4)] };
        TrackDefinition track = new() { ChordFollowMode = ChordFollowMode.Bass, Clips = [clip] };
        Assert.Equal(new[] { 60, 62, 60 }, ChordFollow.Render(project, track, track.Clips).Select(note => note.NoteNumber));
        track.ChordFollowMode = ChordFollowMode.Off;
        Assert.True(ChordFollow.IsEnabled(track));
        Assert.Equal(new[] { 60, 62, 60 }, ChordFollow.Render(project, track, track.Clips).Select(note => note.NoteNumber));
        track.ChordFollowMode = ChordFollowMode.Bass;
        track.InstrumentKind = InstrumentKind.DrumMachine;
        Assert.False(ChordFollow.IsEnabled(track));
        Assert.Equal(60, Assert.Single(ChordFollow.Render(project, track, track.Clips)).NoteNumber);
    }

    [Fact]
    public void AutomaticBassAndExtendedHarmony()
    {
        ProjectDocument project = new() { ChordTrack = [new(0, 4, 5, "Minor9")] };
        MidiClipDefinition clip = new() { LengthBeats = 4, Notes = [Note(36, 0, 1), Note(43, 2, 1)] };
        TrackDefinition track = new() { Name = "Basso", Clips = [clip] };
        Assert.Equal(ChordFollowMode.Bass, ChordFollow.EffectiveMode(track));
        Assert.True(ChordFollow.ApplyEditableChords(project, track, clip, project.ChordTrack, null));
        Assert.Equal(new[] { 41, 48 }, clip.Notes.Select(note => note.NoteNumber));
        Assert.Equal(ChordFollowMode.Harmony, ChordFollow.EffectiveMode(new TrackDefinition { Name = "Piano" }));
    }

    [Fact]
    public void SavesModeAndExportsAdaptedPitches()
    {
        ProjectDocument project = new() { ChordTrack = [new(0, 4, 5, "Major")] };
        TrackDefinition track = new()
        {
            ChordFollowMode = ChordFollowMode.Bass,
            Clips = [new MidiClipDefinition { LengthBeats = 4, Notes = [Note(36, 0, 1)] }],
        };
        project.Tracks.Add(track);
        ProjectDocument loaded = ProjectSerializer.FromJson(ProjectSerializer.ToJson(project));
        Assert.Equal(ChordFollowMode.Bass, loaded.Tracks[0].ChordFollowMode);
        Assert.Equal(36, loaded.Tracks[0].Clips[0].Notes[0].NoteNumber);
        Assert.Contains(MidiFileExport.FromProject(loaded).Tracks[1].Events,
            midiEvent => midiEvent.Kind == MidiFileEventKind.NoteOn && midiEvent.Data1 == 41);
    }

    [Fact]
    public void ActualNotesRemainEditableAndOnlyChangedHarmonyIsRemapped()
    {
        ProjectDocument project = new() { ChordTrack = [new(0, 4, 5, "Major"), new(4, 4, 0, "Major")] };
        MidiClipDefinition clip = new() { LengthBeats = 8, Notes = [Note(36, 0, 0.5), Note(43, 1.5, 0.25), Note(36, 4, 0.5)] };
        TrackDefinition track = new() { ChordFollowMode = ChordFollowMode.Bass, Clips = [clip] };
        project.Tracks.Add(track);
        Assert.True(ChordFollow.ApplyEditableChords(project, track, clip, project.ChordTrack, null));
        Assert.True(clip.ChordFollowMaterialized);
        Assert.Equal(new[] { 41, 48, 36 }, clip.Notes.Select(note => note.NoteNumber));
        Assert.Equal(new[] { 41, 48, 36 }, ChordFollow.Render(project, track, track.Clips).Select(note => note.NoteNumber));
        clip.Notes[2].NoteNumber = 40; // manual correction in the unchanged second bar
        List<SongChord> next = [new(0, 4, 7, "Major"), new(4, 4, 0, "Major")];
        Assert.True(ChordFollow.ApplyEditableChords(project, track, clip, next, project.ChordTrack));
        project.ChordTrack = next;
        Assert.Equal(new[] { 43, 50, 40 }, clip.Notes.Select(note => note.NoteNumber));
        Assert.Equal(new[] { 0.0, 1.5, 4.0 }, clip.Notes.Select(note => note.StartBeat));
        ProjectDocument loaded = ProjectSerializer.FromJson(ProjectSerializer.ToJson(project));
        Assert.True(loaded.Tracks[0].Clips[0].ChordFollowMaterialized);
        Assert.Equal(40, loaded.Tracks[0].Clips[0].Notes[2].NoteNumber);
    }

    [Fact]
    public void SlashChordChangesActualBassWithoutChangingHarmony()
    {
        var plain = new SongChord(0, 4, 5, "Major");
        Assert.True(SmartChordTrack.TryParseSymbol("C/F", 0, 4, out SongChord? parsed));
        var slash = Assert.IsType<SongChord>(parsed);
        Assert.Equal(5, slash.RootPitchClass);
        Assert.Equal(0, slash.BassPitchClass);
        ProjectDocument project = new() { ChordTrack = [plain] };
        MidiClipDefinition bass = new() { LengthBeats = 4, Notes = [Note(41, 0, 1), Note(48, 2, 1)] };
        MidiClipDefinition harmony = new() { LengthBeats = 4, Notes = [Note(65, 0, 4), Note(69, 0, 4), Note(72, 0, 4)] };
        TrackDefinition bassTrack = new() { Name = "Bass", Clips = [bass] };
        TrackDefinition harmonyTrack = new() { Name = "Piano", Clips = [harmony] };
        project.Tracks.AddRange([bassTrack, harmonyTrack]);
        Assert.True(ChordFollow.ApplyEditableChords(project, bassTrack, bass, [plain], null));
        Assert.True(ChordFollow.ApplyEditableChords(project, harmonyTrack, harmony, [plain], null));
        Assert.True(ChordFollow.ApplyEditableChords(project, bassTrack, bass, [slash], [plain]));
        Assert.All(bass.Notes, note => Assert.Equal(0, note.NoteNumber % 12));
        Assert.False(ChordFollow.ApplyEditableChords(project, harmonyTrack, harmony, [slash], [plain]));
        Assert.Equal(new[] { 65, 69, 72 }, harmony.Notes.Select(note => note.NoteNumber));
        project.ChordTrack = [slash];
        Assert.All(ChordFollow.Render(project, bassTrack, bassTrack.Clips), note => Assert.Equal(0, note.NoteNumber % 12));
        Assert.Equal(new[] { 0.0, 2.0 }, bass.Notes.Select(note => note.StartBeat));
        Assert.True(ChordFollow.ApplyEditableChords(project, bassTrack, bass, [plain], [slash]));
        Assert.All(bass.Notes, note => Assert.Equal(5, note.NoteNumber % 12));
    }
}
