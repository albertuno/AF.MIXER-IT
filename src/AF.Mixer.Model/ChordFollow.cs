namespace AF.Mixer.Model;

/// <summary>How an instrument follows the global chord track.</summary>
public enum ChordFollowMode
{
    Off,
    Bass,
    Harmony,
    Melody,
}

/// <summary>A scheduled MIDI note, in absolute project beats.</summary>
public sealed record ChordFollowNote(double StartBeat, double EndBeat, int NoteNumber, double Velocity, double Pan, NoteParameterLocks? Locks);

/// <summary>Builds an independent playback sequence without modifying the source clips.</summary>
public static class ChordFollow
{
    // Intervals are in degree order; Power retains the fifth, not a third.
    private static readonly int[][] _qualities =
    [
        [0, 4, 7], [0, 3, 7], [0, 3, 6], [0, 4, 8], [0, 2, 7], [0, 5, 7],
        [0, 4, 7, 10], [0, 4, 7, 11], [0, 3, 7, 10], [0, 3, 6, 10], [0, 7],
        [0, 3, 6, 9],
        [0, 3, 7, 11],
        [0, 4, 7, 9],
        [0, 3, 7, 9],
        [0, 4, 7, 2],
        [0, 3, 7, 2],
        [0, 4, 7, 5],
        [0, 3, 7, 5],
        [0, 4, 7, 9, 2],
        [0, 3, 7, 9, 2],
        [0, 4, 7, 10, 2],
        [0, 4, 7, 11, 2],
        [0, 3, 7, 10, 2],
        [0, 4, 7, 10, 2, 5],
        [0, 4, 7, 11, 2, 5],
        [0, 3, 7, 10, 2, 5],
        [0, 4, 7, 10, 2, 9],
        [0, 4, 7, 11, 2, 9],
        [0, 3, 7, 10, 2, 9],
        [0, 4, 6, 10],
        [0, 4, 8, 10],
        [0, 4, 7, 10, 1],
        [0, 4, 7, 10, 3],
        [0, 4, 7, 10, 6],
        [0, 4, 7, 10, 8],
        [0, 5, 7, 10],
        [0, 5, 7, 10, 2],
        [0, 4, 7, 11, 6],
        [0, 4, 8, 11],
        [0, 4, 6, 11],
        [0, 3, 7, 10, 1],
        [0, 3, 7, 11, 2],
        [0, 3, 8, 10],
    ];
    // Chord-degree mapping, not just array offsets (add9 and sixth chords have no seventh).
    private static readonly int[][] _degrees =
    [
        [0, 1, 2], [0, 1, 2], [0, 1, 2], [0, 1, 2], [0, 1, 2], [0, 1, 2],
        [0, 1, 2, 3], [0, 1, 2, 3], [0, 1, 2, 3], [0, 1, 2, 3], [0, 2],
        [0, 1, 2, 3],
        [0, 1, 2, 3],
        [0, 1, 2, 5],
        [0, 1, 2, 5],
        [0, 1, 2, 4],
        [0, 1, 2, 4],
        [0, 1, 2, 6],
        [0, 1, 2, 6],
        [0, 1, 2, 5, 4],
        [0, 1, 2, 5, 4],
        [0, 1, 2, 3, 4],
        [0, 1, 2, 3, 4],
        [0, 1, 2, 3, 4],
        [0, 1, 2, 3, 4, 6],
        [0, 1, 2, 3, 4, 6],
        [0, 1, 2, 3, 4, 6],
        [0, 1, 2, 3, 4, 5],
        [0, 1, 2, 3, 4, 5],
        [0, 1, 2, 3, 4, 5],
        [0, 1, 2, 3],
        [0, 1, 2, 3],
        [0, 1, 2, 3, 4],
        [0, 1, 2, 3, 4],
        [0, 1, 2, 3, 6],
        [0, 1, 2, 3, 5],
        [0, 1, 2, 3],
        [0, 1, 2, 3, 4],
        [0, 1, 2, 3, 6],
        [0, 1, 2, 3],
        [0, 1, 2, 3],
        [0, 1, 2, 3, 4],
        [0, 1, 2, 3, 4],
        [0, 1, 2, 3],
    ];

    public static bool CanFollow(TrackDefinition track) =>
        track.InstrumentKind != InstrumentKind.Audio && !track.IsDrumTrack()
        && !string.Equals(track.AccompanistPart, "drums", StringComparison.OrdinalIgnoreCase);

    public static bool IsEnabled(TrackDefinition track) =>
        CanFollow(track);

    // Keep saved explicit roles. Legacy Off is now automatic, not a bypass.
    public static ChordFollowMode EffectiveMode(TrackDefinition track)
    {
        if (!CanFollow(track))
        {
            return ChordFollowMode.Off;
        }

        if (track.ChordFollowMode is ChordFollowMode.Bass or ChordFollowMode.Harmony or ChordFollowMode.Melody)
        {
            return track.ChordFollowMode;
        }

        if (track.AccompanistPart.Equals("bass", StringComparison.OrdinalIgnoreCase)
            || track.Name.Contains("bass", StringComparison.OrdinalIgnoreCase)
            || track.PresetIdentifier.Contains("bass", StringComparison.OrdinalIgnoreCase)
            || (track.GmProgram() is { } gm && gm.Program is >= 32 and <= 39))
        {
            return ChordFollowMode.Bass;
        }

        if (track.Name.Contains("lead", StringComparison.OrdinalIgnoreCase)
            || track.Name.Contains("melod", StringComparison.OrdinalIgnoreCase))
        {
            return ChordFollowMode.Melody;
        }

        return ChordFollowMode.Harmony;
    }

    public static bool HasHarmony(ProjectDocument project) => project.ChordTrack.Any(IsValid);

    private static int QualityIndex(string quality) => quality switch
    {
        "Major" => 0, "Minor" => 1, "Diminished" => 2, "Augmented" => 3,
        "Suspended2" => 4, "Suspended4" => 5, "Dominant7" => 6, "Major7" => 7,
        "Minor7" => 8, "HalfDiminished7" => 9, "Power" => 10,
        "Diminished7" => 11,
        "MinorMajor7" => 12,
        "Major6" => 13,
        "Minor6" => 14,
        "Add9" => 15,
        "MinorAdd9" => 16,
        "Add11" => 17,
        "MinorAdd11" => 18,
        "SixNine" => 19,
        "MinorSixNine" => 20,
        "Dominant9" => 21,
        "Major9" => 22,
        "Minor9" => 23,
        "Dominant11" => 24,
        "Major11" => 25,
        "Minor11" => 26,
        "Dominant13" => 27,
        "Major13" => 28,
        "Minor13" => 29,
        "Dominant7Flat5" => 30,
        "Dominant7Sharp5" => 31,
        "Dominant7Flat9" => 32,
        "Dominant7Sharp9" => 33,
        "Dominant7Sharp11" => 34,
        "Dominant7Flat13" => 35,
        "Dominant7Sus4" => 36,
        "Dominant9Sus4" => 37,
        "Major7Sharp11" => 38,
        "AugmentedMajor7" => 39,
        "Major7Flat5" => 40,
        "Minor7Flat9" => 41,
        "MinorMajor9" => 42,
        "Minor7Sharp5" => 43,
        _ => -1,
    };

    private static bool IsValid(SongChord chord) =>
        chord.RootPitchClass is >= 0 and < 12 && chord.BassPitchClass is (null or (>= 0 and < 12)) && double.IsFinite(chord.StartBeat)
        && chord.StartBeat >= 0 && double.IsFinite(chord.LengthBeats) && chord.LengthBeats > 0
        && double.IsFinite(chord.StartBeat + chord.LengthBeats) && QualityIndex(chord.QualityKey) >= 0;

    private static int PitchClass(int pitch) => ((pitch % 12) + 12) % 12;

    private static int SignedInterval(int from, int to)
    {
        int distance = PitchClass(to - from);
        return distance > 6 ? distance - 12 : distance;
    }

    private readonly record struct Reference(int Root, int Quality);

    // Infer a local source chord from the ORIGINAL notes, never the previous output.
    private static Reference Infer(NoteDefinition[] notes, ProjectDocument project, ChordFollowMode mode)
    {
        int first = PitchClass(notes[0].NoteNumber);
        int key = PitchClass(project.KeyRootPitchClass);
        int keyQuality = project.KeyIsMinor ? 1 : 0;
        double[] weights = new double[12];
        foreach (NoteDefinition note in notes)
        {
            weights[PitchClass(note.NoteNumber)] += Math.Clamp(note.LengthBeats, 0.125, 4.0);
        }

        if (mode == ChordFollowMode.Melody)
        {
            return new Reference(key, keyQuality);
        }

        Reference best = new(first, keyQuality);
        double bestScore = double.NegativeInfinity;
        for (int root = 0; root < 12; root++)
        {
            if (mode == ChordFollowMode.Bass && root != first)
            {
                continue;
            }

            for (int quality = 0; quality <= 10; quality++)
            {
                int[] tones = _qualities[quality];
                double score = (root == first ? 0.20 : 0.0) + (root == key ? 0.12 : 0.0)
                    + (quality == keyQuality ? 0.06 : 0.0);
                if (quality == 10)
                {
                    score -= 0.15;
                }

                for (int pc = 0; pc < 12; pc++)
                {
                    bool belongs = tones.Contains(PitchClass(pc - root));
                    score += belongs ? (weights[pc] > 0 ? weights[pc] : -0.10) : -weights[pc];
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = new Reference(root, quality);
                }
            }
        }

        return best;
    }

    private static int MapPitch(int note, Reference source, SongChord target, ChordFollowMode mode)
    {
        // A slash chord explicitly requests this pitch in the bass part. Keep the rhythm and
        // nearest octave of each note, while harmony continues to use the written chord root.
        if (mode == ChordFollowMode.Bass && target.BassPitchClass is int bass)
        {
            return InMidiRange(note + SignedInterval(PitchClass(note), bass));
        }

        int[] sourceTones = _qualities[source.Quality];
        int targetQuality = QualityIndex(target.QualityKey);
        int[] targetTones = _qualities[targetQuality];
        int relative = PitchClass(note - source.Root);
        int index = Array.IndexOf(sourceTones, relative);
        int mapped = note + SignedInterval(source.Root, target.RootPitchClass);
        // Keep chord degrees (including changing major thirds to minor thirds).
        if (index >= 0)
        {
            int degree = _degrees[source.Quality][index];
            int targetIndex = Array.IndexOf(_degrees[targetQuality], degree);
            if (targetIndex >= 0)
            {
                mapped += SignedInterval(relative, targetTones[targetIndex]);
                return InMidiRange(mapped);
            }
        }
        else if (mode == ChordFollowMode.Melody)
        {
            return InMidiRange(mapped);
        }

        // Passing tones in bass/harmony are moved to the nearest available chord tone.
        int nearest = 0;
        int distance = int.MaxValue;
        foreach (int interval in targetTones)
        {
            int shift = SignedInterval(PitchClass(mapped), PitchClass(target.RootPitchClass + interval));
            if (Math.Abs(shift) < distance)
            {
                nearest = shift;
                distance = Math.Abs(shift);
            }
        }

        return InMidiRange(mapped + nearest);
    }

    private static int InMidiRange(int pitch)
    {
        while (pitch < 0)
        {
            pitch += 12;
        }

        while (pitch > 127)
        {
            pitch -= 12;
        }

        return pitch;
    }

    /// <summary>Builds timed notes, respecting swing, repeats, mute, probability, velocity and pan.</summary>
    public static IReadOnlyList<ChordFollowNote> Render(ProjectDocument project, TrackDefinition track, IEnumerable<MidiClipDefinition> clips)
    {
        ChordFollowMode mode = EffectiveMode(track);
        List<SongChord> harmony = [];
        if (mode != ChordFollowMode.Off)
        {
            foreach (SongChord chord in project.ChordTrack.Where(IsValid).OrderBy(chord => chord.StartBeat))
            {
                if (harmony.Count == 0 || chord.StartBeat >= harmony[^1].StartBeat + harmony[^1].LengthBeats)
                {
                    harmony.Add(chord);
                }
            }
        }

        MeterMap meter = MeterMap.FromProject(project);
        List<ChordFollowNote> result = [];
        foreach (MidiClipDefinition clip in clips.Where(clip => !clip.IsAudio))
        {
            List<SongChord> clipHarmony = clip.ChordFollowMaterialized ? [] : harmony;
            NoteDefinition[] notes = [.. clip.Notes.Where(note => note.StartBeat < clip.LengthBeats
                && note.NoteNumber is >= 0 and <= 127 && double.IsFinite(note.StartBeat)
                && double.IsFinite(note.LengthBeats) && note.LengthBeats > 0
                && NoteTiming.Sounds(clip, note, clip.StartBeat + note.StartBeat))
                .OrderBy(note => note.StartBeat).ThenBy(note => note.NoteNumber)];
            foreach (var group in notes.GroupBy(note => meter.BarAtBeat(Math.Max(0, clip.StartBeat + note.StartBeat))))
            {
                NoteDefinition[] barNotes = [.. group];
                Reference source = Infer(barNotes, project, mode);
                // Recognize explicit polyphonic attacks independently of the rest of the bar.
                foreach (var attack in barNotes.GroupBy(note => Math.Round(note.StartBeat * 960)))
                {
                    NoteDefinition[] attackNotes = [.. attack];
                    Reference local = mode == ChordFollowMode.Harmony
                        && attackNotes.Select(note => PitchClass(note.NoteNumber)).Distinct().Count() >= 3
                        ? Infer(attackNotes, project, mode) : source;
                    foreach (NoteDefinition note in attackNotes)
                    {
                        double start = clip.StartBeat + NoteTiming.PlayedStartBeat(clip, note);
                        double end = Math.Min(start + note.LengthBeats, clip.StartBeat + clip.LengthBeats);
                        if (!double.IsFinite(start) || !double.IsFinite(end) || end <= start)
                        {
                            continue;
                        }

                        int repeats = NoteTiming.RepeatCount(note);
                        double length = (end - start) / repeats;
                        for (int repeat = 0; repeat < repeats; repeat++)
                        {
                            double repeatStart = start + repeat * length;
                            double repeatEnd = repeat == repeats - 1 ? end : repeatStart + length * 0.9;
                            AddSegments(result, note, repeatStart, repeatEnd, local, clipHarmony, mode);
                        }
                    }
                }
            }
        }

        if (harmony.Count == 0)
        {
            return result;
        }

        // MIDI has a single note-off per pitch. Merge collisions to avoid premature note-offs.
        List<ChordFollowNote> merged = [];
        foreach (var group in result.GroupBy(note => note.NoteNumber))
        {
            ChordFollowNote? pending = null;
            foreach (ChordFollowNote note in group.OrderBy(note => note.StartBeat))
            {
                if (pending is not null && note.StartBeat < pending.EndBeat)
                {
                    pending = pending with { EndBeat = Math.Max(pending.EndBeat, note.EndBeat) };
                }
                else
                {
                    if (pending is not null)
                    {
                        merged.Add(pending);
                    }

                    pending = note;
                }
            }

            if (pending is not null)
            {
                merged.Add(pending);
            }
        }

        return [.. merged.OrderBy(note => note.StartBeat).ThenBy(note => note.NoteNumber)];
    }

    /// <summary>Update editable notes against a new harmonic guide. Existing manual edits in unchanged chord regions are untouched.</summary>
    public static bool ApplyEditableChords(ProjectDocument project, TrackDefinition track, MidiClipDefinition clip,
        IReadOnlyList<SongChord> newGuide, IReadOnlyList<SongChord>? oldGuide, ChordFollowMode? requestedMode = null)
    {
        ChordFollowMode mode = requestedMode is null or ChordFollowMode.Off ? EffectiveMode(track) : requestedMode.GetValueOrDefault();
        if (!CanFollow(track) || mode is ChordFollowMode.Off || clip.IsAudio || clip.IsRondo || clip.DrumLanes is not null)
        {
            return false;
        }

        SongChord[] target = [.. newGuide.Where(IsValid).OrderBy(chord => chord.StartBeat)];
        SongChord[] previous = clip.ChordFollowMaterialized && oldGuide is not null
            ? [.. oldGuide.Where(IsValid).OrderBy(chord => chord.StartBeat)] : [];
        if (!target.Any(chord => chord.StartBeat < clip.StartBeat + clip.LengthBeats
            && chord.StartBeat + chord.LengthBeats > clip.StartBeat)
            && !clip.ChordFollowMaterialized)
        {
            return false;
        }

        MeterMap meter = MeterMap.FromProject(project);
        List<NoteDefinition> result = [];
        bool changed = !clip.ChordFollowMaterialized;
        foreach (var group in clip.Notes.OrderBy(note => note.StartBeat).ThenBy(note => note.NoteNumber)
            .GroupBy(note => meter.BarAtBeat(Math.Max(0, clip.StartBeat + note.StartBeat))))
        {
            NoteDefinition[] barNotes = [.. group];
            Reference reference = Infer(barNotes, project, mode);
            foreach (var attack in barNotes.GroupBy(note => Math.Round(note.StartBeat * 960)))
            {
                NoteDefinition[] attackNotes = [.. attack];
                Reference local = mode == ChordFollowMode.Harmony
                    && attackNotes.Select(note => PitchClass(note.NoteNumber)).Distinct().Count() >= 3
                    ? Infer(attackNotes, project, mode) : reference;
                foreach (NoteDefinition note in attackNotes)
                {
                    double start = clip.StartBeat + note.StartBeat;
                    double end = start + note.LengthBeats;
                    if (!double.IsFinite(start) || !double.IsFinite(end) || end <= start || note.NoteNumber is < 0 or > 127)
                    {
                        result.Add(note.Clone());
                        continue;
                    }

                    // Split only at harmonic changes; preserve velocity, timing, swing and other note properties.
                    SortedSet<double> boundaries = [start, end];
                    foreach (SongChord chord in target.Concat(previous))
                    {
                        double chordEnd = chord.StartBeat + chord.LengthBeats;
                        if (chord.StartBeat > start && chord.StartBeat < end)
                        {
                            boundaries.Add(chord.StartBeat);
                        }

                        if (chordEnd > start && chordEnd < end)
                        {
                            boundaries.Add(chordEnd);
                        }
                    }

                    double[] points = [.. boundaries];
                    NoteDefinition? pending = null;
                    for (int i = 0; i + 1 < points.Length; i++)
                    {
                        double from = points[i];
                        double to = points[i + 1];
                        SongChord? oldChord = previous.FirstOrDefault(chord => chord.StartBeat <= from && from < chord.StartBeat + chord.LengthBeats);
                        SongChord? newChord = target.FirstOrDefault(chord => chord.StartBeat <= from && from < chord.StartBeat + chord.LengthBeats);
                        int pitch = note.NoteNumber;
                        if (newChord is not null && (oldChord is null || oldChord.RootPitchClass != newChord.RootPitchClass || oldChord.QualityKey != newChord.QualityKey
                            || (mode == ChordFollowMode.Bass && oldChord.BassPitchClass != newChord.BassPitchClass)))
                        {
                            Reference source = oldChord is null ? local : new Reference(mode == ChordFollowMode.Bass ? oldChord.BassPitchClass ?? oldChord.RootPitchClass : oldChord.RootPitchClass, QualityIndex(oldChord.QualityKey));
                            pitch = MapPitch(note.NoteNumber, source, newChord, mode);
                        }

                        if (pending is not null && pending.NoteNumber == pitch)
                        {
                            pending.LengthBeats = to - (clip.StartBeat + pending.StartBeat);
                        }
                        else
                        {
                            pending = note.Clone();
                            pending.StartBeat = from - clip.StartBeat;
                            pending.LengthBeats = to - from;
                            pending.NoteNumber = pitch;
                            result.Add(pending);
                        }
                    }

                    changed |= pitchChanged(note, pending);
                }
            }
        }

        if (changed)
        {
            clip.Notes = result;
            clip.ChordFollowMaterialized = true;
        }

        return changed;

        static bool pitchChanged(NoteDefinition original, NoteDefinition? last) =>
            last is not null && (last.NoteNumber != original.NoteNumber || Math.Abs(last.LengthBeats - original.LengthBeats) > 1e-8);
    }

    private static void AddSegments(List<ChordFollowNote> result, NoteDefinition note, double start, double end,
        Reference source, List<SongChord> harmony, ChordFollowMode mode)
    {
        int low = 0;
        int high = harmony.Count;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (harmony[mid].StartBeat + harmony[mid].LengthBeats <= start)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        ChordFollowNote? pending = null;
        void Add(double from, double to, int pitch)
        {
            if (to <= from)
            {
                return;
            }

            if (pending is not null && pending.NoteNumber == pitch && pending.EndBeat == from)
            {
                pending = pending with { EndBeat = to };
            }
            else
            {
                if (pending is not null)
                {
                    result.Add(pending);
                }

                pending = new ChordFollowNote(from, to, pitch, note.Velocity, note.Pan, note.Locks);
            }
        }

        double cursor = start;
        for (int i = low; i < harmony.Count && harmony[i].StartBeat < end; i++)
        {
            SongChord chord = harmony[i];
            double chordStart = Math.Max(cursor, chord.StartBeat);
            double chordEnd = Math.Min(end, chord.StartBeat + chord.LengthBeats);
            Add(cursor, chordStart, note.NoteNumber);
            Add(chordStart, chordEnd, MapPitch(note.NoteNumber, source, chord, mode));
            cursor = chordEnd;
        }

        Add(cursor, end, note.NoteNumber);
        if (pending is not null)
        {
            result.Add(pending);
        }
    }
}
