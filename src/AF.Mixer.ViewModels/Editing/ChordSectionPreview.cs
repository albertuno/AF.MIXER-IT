using AF.Mixer.Model;

namespace AF.Mixer.ViewModels.Editing;

/// <summary>Staged section audition and octave edits. All input clips must be independent snapshots.</summary>
public static class ChordSectionPreview
{
    /// <summary>Resolve the section, displayed measure or selected row to the real, clipped song range.</summary>
    public static (double Start, double End) PlaybackRange(MeterMap meter, double sectionStart, double sectionEnd,
        int page, int row, ChordLoopScope scope, int rows = 0)
    {
        if (scope == ChordLoopScope.Selection)
        {
            if (rows <= 0)
            {
                return (sectionStart, sectionEnd);
            }

            double cursor = sectionStart;
            for (int i = 0; i < rows && cursor < sectionEnd - 1e-7; i++)
            {
                int measure = meter.BarAtBeat(cursor + 1e-7);
                double measureStart = meter.BarStartBeat(measure);
                double unit = meter.SegmentAtBar(measure).BeatUnitBeats;
                int nextRow = (int)Math.Floor((cursor - measureStart + 1e-7) / unit) + 1;
                cursor = Math.Min(sectionEnd, measureStart + nextRow * unit);
            }

            return (sectionStart, cursor);
        }

        if (scope == ChordLoopScope.Section)
        {
            return (sectionStart, sectionEnd);
        }

        int first = meter.BarAtBeat(sectionStart);
        int last = meter.BarAtBeat(Math.Max(sectionStart, sectionEnd - 1e-7));
        int bar = first + Math.Clamp(page, 0, last - first);
        double start = meter.BarStartBeat(bar);
        double end = meter.BarStartBeat(bar + 1);
        if (scope == ChordLoopScope.Beat)
        {
            MeterSegment segment = meter.SegmentAtBar(bar);
            double beat = segment.BeatUnitBeats;
            int firstRow = Math.Clamp((int)Math.Floor((Math.Max(start, sectionStart) - start) / beat), 0, segment.Numerator - 1);
            int lastRow = Math.Clamp((int)Math.Ceiling((Math.Min(end, sectionEnd) - start) / beat) - 1, firstRow, segment.Numerator - 1);
            start += Math.Clamp(row, firstRow, lastRow) * beat;
            end = start + beat;
        }

        return (Math.Max(sectionStart, start), Math.Min(sectionEnd, end));
    }

    /// <summary>Map the actual playback beat to a visible cell and the currently sounding harmonic guide.</summary>
    public static ChordPlaybackPosition? LocatePlayback(MeterMap meter, IReadOnlyList<SongChord> harmony,
        double beat, double sectionStart, double sectionEnd)
    {
        if (!double.IsFinite(beat) || beat < sectionStart || beat >= sectionEnd)
        {
            return null;
        }

        int bar = meter.BarAtBeat(beat);
        double barStart = meter.BarStartBeat(bar);
        int slots = meter.SegmentAtBar(bar).Numerator * SmartChordTrack.SlotsPerBeat;
        double width = (meter.BarStartBeat(bar + 1) - barStart) / slots;
        if (width <= 0 || !double.IsFinite(width))
        {
            return null;
        }

        int slot = Math.Clamp((int)Math.Floor((beat - barStart) / width), 0, slots - 1);
        SongChord? active = null;
        foreach (SongChord chord in harmony)
        {
            if (chord.StartBeat <= beat && beat < chord.StartBeat + chord.LengthBeats
                && (active is null || chord.StartBeat >= active.StartBeat) && SmartChordTrack.IsValid(chord))
            {
                active = chord;
            }
        }

        int chordSlot = -1;
        string? symbol = null;
        if (active is not null)
        {
            symbol = SmartChordTrack.Symbol(active);
            double onset = Math.Max(Math.Max(barStart, sectionStart), active.StartBeat);
            int candidate = (int)Math.Round((onset - barStart) / width);
            // Do not falsely illuminate a rounded cell for off-grid (protected) harmony.
            if (candidate >= 0 && candidate <= slot && Math.Abs(onset - (barStart + candidate * width)) < 1e-7)
            {
                chordSlot = candidate;
            }
        }

        return new ChordPlaybackPosition(bar - meter.BarAtBeat(sectionStart), bar + 1, slot, chordSlot, symbol);
    }

    /// <summary>Move only editable MIDI notes whose onsets are inside this section; preserve duration and rhythm.</summary>
    public static bool TryShiftOctave(IEnumerable<MidiClipDefinition> clips, double start, double end, int octaves)
    {
        if (octaves == 0)
        {
            return true;
        }

        if (octaves is < -3 or > 3)
        {
            return false;
        }

        NoteDefinition[] notes = [.. clips.Where(clip => !clip.IsAudio && !clip.IsRondo && clip.DrumLanes is null)
            .SelectMany(clip => clip.Notes.Where(note => note.StartBeat < clip.LengthBeats
                && clip.StartBeat + note.StartBeat >= start && clip.StartBeat + note.StartBeat < end))];
        return TryShiftNotes(notes, octaves);
    }

    /// <summary>Shift all notes in one ordinary MIDI clip, including notes outside a trimmed clip edge.</summary>
    public static bool TryShiftClipOctave(MidiClipDefinition clip, int octaves)
        => !clip.IsAudio && !clip.IsRondo && clip.DrumLanes is null
            && octaves is -1 or 1 && TryShiftNotes([.. clip.Notes], octaves);

    private static bool TryShiftNotes(NoteDefinition[] notes, int octaves)
    {
        int shift = octaves * 12;
        if (notes.Length == 0 || notes.Any(note => note.NoteNumber + shift is < 0 or > 127))
        {
            return false;
        }

        foreach (NoteDefinition note in notes)
        {
            note.NoteNumber += shift;
        }

        return true;
    }

    /// <summary>Build a temporary clip from the audible notes of the section, including swing and repeats.</summary>
    public static MidiClipDefinition Build(ProjectDocument project, TrackDefinition track, IEnumerable<MidiClipDefinition> clips,
        double start, double end)
    {
        TempoMap tempo = TempoMap.FromProject(project);
        double duration = tempo.DurationSeconds(start, end);
        double length = end - start;
        MidiClipDefinition audition = new() { StartBeat = start, LengthBeats = length, ChordFollowMaterialized = true };
        if (duration <= 0 || length <= 0)
        {
            return audition;
        }

        // Clip audition uses a single samples-per-beat ratio. Convert actual times to its internal beat grid,
        // so tempo changes and ramps still sound at the same times as the arrangement.
        double startSeconds = tempo.BeatToSeconds(start);
        double AuditionBeat(double beat) => (tempo.BeatToSeconds(beat) - startSeconds) * length / duration;
        foreach (ChordFollowNote note in ChordFollow.Render(project, track, clips))
        {
            double from = Math.Max(start, note.StartBeat);
            double to = Math.Min(end, note.EndBeat);
            if (to <= from)
            {
                continue;
            }

            double playedStart = Math.Clamp(AuditionBeat(from), 0, length);
            double playedEnd = Math.Clamp(AuditionBeat(to), 0, length);
            audition.Notes.Add(new NoteDefinition
            {
                StartBeat = playedStart,
                LengthBeats = playedEnd - playedStart,
                NoteNumber = note.NoteNumber,
                Velocity = note.Velocity,
                Pan = note.Pan,
                Locks = note.Locks?.Clone(),
            });
        }

        return audition;
    }
}

/// <summary>The current selected or soloed instrument for the chord editor.</summary>
public sealed record ChordSectionTarget(Guid Identifier, string Name);

/// <summary>Actual playhead position and harmonic guide, including a held chord from an earlier cell.</summary>
public readonly record struct ChordPlaybackPosition(int Page, int BarNumber, int Slot, int ChordSlot, string? Symbol);

/// <summary>Loop range shared with the arrangement transport.</summary>
public enum ChordLoopScope { Selection, Section, Measure, Beat }

/// <summary>Callbacks for the actual arrangement transport, not a detached instrument preview.</summary>
public sealed record ChordSectionAudition(
    Func<ChordSectionTarget?> Target,
    Func<bool> CanPlay,
    Action<int, int, ChordLoopScope, int> Play,
    Action StopSong,
    Func<ChordPlaybackPosition?> Position,
    Func<bool> IsSongPlaying,
    Func<bool> IsLooping,
    Action<bool, int, int, ChordLoopScope, int> SetLoop,
    Func<bool> IsValidSession,
    MainViewModel? TempoOwner = null);
