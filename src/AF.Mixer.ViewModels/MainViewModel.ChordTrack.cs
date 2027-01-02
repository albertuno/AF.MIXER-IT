using System.Globalization;
using AF.Mixer.Model;
using AF.Mixer.ViewModels.Editing;
using AF.Mixer.ViewModels.Menus;
using CommunityToolkit.Mvvm.Input;

namespace AF.Mixer.ViewModels;

public sealed partial class MainViewModel
{
    private IReadOnlyList<SongChord>? _smartChordClipboard;
    private double _smartChordClipboardLength;
    private ProjectDocument? _chordEditorProject;
    private readonly Dictionary<(double Start, double End), int> _chordEditorPages = [];

    private IReadOnlyList<MenuEntryViewModel> BuildChordMenu(double beat)
    {
        (double start, double end) = ChordBar(beat);
        List<MenuEntryViewModel> items =
        [
            MenuEntryViewModel.Item(_localizationService["SmartChord_Edit"], new RelayCommand(() => EditChordAt(beat))),
        ];
        if (HasChords(start, end))
        {
            items.Add(MenuEntryViewModel.Item(_localizationService["SmartChord_Delete"], new RelayCommand(() =>
            {
                if (ConfirmChordReplacement(start, end))
                {
                    ApplyChordTrack(SmartChordTrack.ReplaceRange(_project.ChordTrack, start, end, []));
                }
            })));
            items.Add(MenuEntryViewModel.Item(_localizationService["SmartChord_Copy"], new RelayCommand(() =>
            {
                _smartChordClipboardLength = end - start;
                _smartChordClipboard = SmartChordTrack.TransferBar(_project.ChordTrack, start, end, 0, _smartChordClipboardLength);
            })));
            items.Add(MenuEntryViewModel.Item(_localizationService["SmartChord_Move"], new RelayCommand(() => MoveChordBar(start, end))));
        }

        if (_smartChordClipboard is not null)
        {
            items.Add(MenuEntryViewModel.Item(_localizationService["SmartChord_Paste"], new RelayCommand(() => PasteChordBar(beat))));
        }

        items.Add(MenuEntryViewModel.Separator());
        if (SectionIndexAt(beat) >= 0)
        {
            items.Add(MenuEntryViewModel.Item(_localizationService["SmartChord_GenerateSection"], new RelayCommand(() => GenerateSectionChords(beat))));
        }

        items.Add(MenuEntryViewModel.Item(_localizationService["SmartChord_Generate4"], new RelayCommand(() => GenerateChordBars(beat, 4))));
        items.Add(MenuEntryViewModel.Item(_localizationService["SmartChord_Generate8"], new RelayCommand(() => GenerateChordBars(beat, 8))));
        return items;
    }

    private bool HasChords(double start, double end)
        => _project.ChordTrack.Where(SmartChordTrack.IsValid).Any(chord => chord.StartBeat < end && chord.StartBeat + chord.LengthBeats > start);

    private (double Start, double End) ChordBar(double beat)
    {
        MeterMap meter = MeterMap.FromProject(_project);
        int bar = meter.BarAtBeat(Math.Max(0, beat));
        return (meter.BarStartBeat(bar), meter.BarStartBeat(bar + 1));
    }

    private void EditChordAt(double beat)
    {
        MeterMap meter = MeterMap.FromProject(_project);
        int selectedBar = meter.BarAtBeat(Math.Max(0, beat));
        (double start, double end) = ChordBar(beat);
        string title = _localizationService["SmartChord_Title"];
        int sectionIndex = SectionIndexAt(beat);
        if (sectionIndex >= 0)
        {
            SongSection section = _project.Sections[sectionIndex];
            start = section.StartBeat;
            end = start + section.LengthBeats;
            title = string.IsNullOrWhiteSpace(section.CustomName) ? _localizationService["Section_" + section.KindKey] : section.CustomName;
        }
        else
        {
            // In an unnamed gap, only edit the available part of the clicked measure.
            foreach (SongSection neighbor in _project.Sections)
            {
                double neighborEnd = neighbor.StartBeat + neighbor.LengthBeats;
                if (neighborEnd <= beat)
                {
                    start = Math.Max(start, neighborEnd);
                }
                else if (neighbor.StartBeat > beat)
                {
                    end = Math.Min(end, neighbor.StartBeat);
                }
            }
        }

        if (!double.IsFinite(start) || !double.IsFinite(end) || end <= start)
        {
            return;
        }

        int firstBar = meter.BarAtBeat(start);
        int lastBar = Math.Max(firstBar, meter.BarAtBeat(Math.Max(start, end - 1e-7)));
        if (lastBar - firstBar >= 4096)
        {
            _dialogService.ShowMessage(_localizationService["SmartChord_Title"], _localizationService["SmartChord_InvalidRange"]);
            return;
        }

        List<ChordBarPage> pages = [];
        for (int bar = firstBar; bar <= lastBar; bar++)
        {
            pages.Add(SmartChordTrack.ReadPage(_project.ChordTrack, meter, bar, start, end));
        }

        ProjectDocument editingProject = _project;
        if (!ReferenceEquals(_chordEditorProject, editingProject))
        {
            _chordEditorProject = editingProject;
            _chordEditorPages.Clear();
        }

        List<SongChord> original = [.. editingProject.ChordTrack];
        (double Start, double End) region = (start, end);
        int pageIndex = Math.Clamp(selectedBar - firstBar, 0, pages.Count - 1);
        // Reopening at the start of a section returns to its last confirmed measure.
        // Clicking a later measure still opens that measure directly.
        if (pageIndex == 0 && _chordEditorPages.TryGetValue(region, out int remembered))
        {
            pageIndex = Math.Clamp(remembered, 0, pages.Count - 1);
        }

        var engine = _playbackEngine;
        ChordSectionAudition audition = new(Target, CanPlay, PlaySection, StopSong, Position,
            () => IsSessionValid() && engine?.IsPlaying == true,
            () => IsSessionValid() && _project.IsLoopEnabled,
            SetSectionLoop, IsSessionValid, this);
        _dialogService.PromptChordSection(
            title, _localizationService["SmartChord_BarHint"], _localizationService["SmartChord_Invalid"],
            _localizationService["SmartChord_OffGrid"], _localizationService["SmartChord_SaveFailed"],
            _localizationService["SmartChord_BarTitle"], pages, pageIndex, CommitSection,
            _project.KeyRootPitchClass, _project.KeyIsMinor ? 1 : 0, audition);

        bool IsSessionValid()
        {
            if (!ReferenceEquals(editingProject, _project) || !ReferenceEquals(engine, _playbackEngine)
                || !editingProject.ChordTrack.SequenceEqual(original))
            {
                return false;
            }

            // Section and meter edits can invalidate the saved grid. Refuse rather than write at the wrong position.
            if (sectionIndex >= 0 && (sectionIndex >= _project.Sections.Count
                || _project.Sections[sectionIndex].StartBeat != start
                || _project.Sections[sectionIndex].StartBeat + _project.Sections[sectionIndex].LengthBeats != end))
            {
                return false;
            }

            MeterMap current = MeterMap.FromProject(editingProject);
            return current.Segments.SequenceEqual(meter.Segments);
        }

        ChordSectionTarget? Target()
        {
            if (!IsSessionValid() || engine is null || _isRecording)
            {
                return null;
            }

            TrackViewModel[] soloTracks = [.. Tracks.Where(track => track.IsSoloed)];
            TrackViewModel? candidate = soloTracks.Length == 1 ? soloTracks[0]
                : soloTracks.Length == 0 || (SelectedTrack is { } selected && soloTracks.Contains(selected)) ? SelectedTrack : null;
            return candidate is not null && !candidate.IsMuted && ChordFollow.CanFollow(candidate.Runtime.Definition)
                ? new ChordSectionTarget(candidate.Runtime.Definition.Identifier, candidate.Name) : null;
        }

        bool TryStage(IReadOnlyDictionary<int, string[]> edits, out List<SongChord> after)
        {
            after = [];
            return IsSessionValid() && !_isRecording
                && SmartChordTrack.TryApplyPages(original, meter, start, end, pages, edits, out after);
        }

        bool CanPlay() => IsSessionValid() && engine is not null && !_isRecording;

        void SetSectionLoop(bool enabled, int page, int row, ChordLoopScope scope, int rows)
        {
            if (!CanPlay())
            {
                return;
            }

            var range = ChordSectionPreview.PlaybackRange(meter, start, end, page, row, scope, rows);
            if (enabled)
            {
                SetLoopRange(range.Start, range.End);
                // When enabling/re-targeting a loop during playback, seek only if outside it.
                if (engine!.IsPlaying && (engine.TargetPositionBeats < range.Start || engine.TargetPositionBeats >= range.End))
                {
                    engine.SeekToBeat(range.Start);
                }
            }
            else
            {
                bool wasLooping = IsLoopEnabled;
                IsLoopEnabled = false;
                if (wasLooping && engine!.IsPlaying && engine.TargetPositionBeats >= range.Start && engine.TargetPositionBeats < range.End)
                {
                    engine.SetPlaybackEnd(range.End);
                }
            }
        }

        void PlaySection(int page, int row, ChordLoopScope scope, int rows)
        {
            if (engine is null || !CanPlay() || engine.IsPlaying)
            {
                return;
            }

            ClipAudition.Stop();
            engine.StopPreview();
            if (_project.IsLoopEnabled)
            {
                SetSectionLoop(true, page, row, scope, rows);
                engine.SeekToBeat(_project.LoopStartBeat);
                engine.Play();
            }
            else
            {
                var range = ChordSectionPreview.PlaybackRange(meter, start, end, page, row, scope, rows);
                engine.SeekToBeat(range.Start);
                // One passage only. The audio thread stops at the exact end of the range.
                engine.PlayUntil(range.End);
            }
        }

        void StopSong()
        {
            if (CanPlay())
            {
                engine!.Stop();
            }
        }

        ChordPlaybackPosition? Position()
        {
            if (engine is null || !IsSessionValid() || !engine.IsPlaying)
            {
                return null;
            }

            // Use the same beat as Arrangement.UpdatePlayhead in the main UI.
            return ChordSectionPreview.LocatePlayback(meter, original, engine.PositionBeats, start, end);
        }

        IReadOnlyList<ChordBarPage>? CommitSection(int selectedPage, IReadOnlyDictionary<int, string[]> edits, IReadOnlyDictionary<Guid, int> octaveEdits)
        {
            if (!TryStage(edits, out List<SongChord> after))
            {
                return null;
            }

            if (!ApplyChordTrack(after, start, end, octaveEdits))
            {
                _dialogService.ShowMessage(title, _localizationService["SmartChord_OctaveRange"]);
                return null;
            }

            _chordEditorPages[region] = selectedPage;
            if (edits.Count > 0 || octaveEdits.Count > 0)
            {
                ShowStatus(_localizationService["SmartChord_Saved"]);
            }

            original = [.. editingProject.ChordTrack];
            pages = [.. Enumerable.Range(firstBar, lastBar - firstBar + 1)
                .Select(bar => SmartChordTrack.ReadPage(original, meter, bar, start, end))];
            return pages;
        }
    }

    private void PasteChordBar(double beat)
    {
        if (_smartChordClipboard is not { } chords)
        {
            return;
        }

        (double start, double end) = ChordBar(beat);
        if (ConfirmChordReplacement(start, end))
        {
            ApplyChordTrack(SmartChordTrack.ReplaceRange(_project.ChordTrack, start, end,
                SmartChordTrack.TransferBar(chords, 0, _smartChordClipboardLength, start, end)));
        }
    }

    private void MoveChordBar(double sourceStart, double sourceEnd)
    {
        MeterMap meter = MeterMap.FromProject(_project);
        int originalBar = meter.BarAtBeat(sourceStart) + 1;
        string? value = _dialogService.PromptText(_localizationService["SmartChord_Move"], _localizationService["SmartChord_MovePrompt"], originalBar.ToString(CultureInfo.InvariantCulture));
        if (value is null)
        {
            return;
        }

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bar) || bar is < 1 or > 10000)
        {
            _dialogService.ShowMessage(_localizationService["SmartChord_Title"], _localizationService["SmartChord_InvalidBar"]);
            return;
        }

        if (bar == originalBar)
        {
            return;
        }

        double start = meter.BarStartBeat(bar - 1);
        double end = meter.BarStartBeat(bar);
        if (!ConfirmChordReplacement(start, end))
        {
            return;
        }

        List<SongChord> moved = SmartChordTrack.TransferBar(_project.ChordTrack, sourceStart, sourceEnd, start, end);
        List<SongChord> without = SmartChordTrack.ReplaceRange(_project.ChordTrack, sourceStart, sourceEnd, []);
        ApplyChordTrack(SmartChordTrack.ReplaceRange(without, start, end, moved));
    }

    private void GenerateSectionChords(double beat)
    {
        int sectionIndex = SectionIndexAt(beat);
        if (sectionIndex >= 0)
        {
            SongSection section = _project.Sections[sectionIndex];
            GenerateChords(section.StartBeat, section.StartBeat + section.LengthBeats);
        }
    }

    private void GenerateChordBars(double beat, int bars)
    {
        MeterMap meter = MeterMap.FromProject(_project);
        int firstBar = meter.BarAtBeat(Math.Max(0, beat));
        GenerateChords(meter.BarStartBeat(firstBar), meter.BarStartBeat(firstBar + bars));
    }

    private void GenerateChords(double start, double end)
    {
        if (!ConfirmChordReplacement(start, end))
        {
            return;
        }

        try
        {
            List<SongChord> generated = SmartChordTrack.Generate(_project, start, end, _project.KeyIsMinor ? 1 : 0, Random.Shared);
            ApplyChordTrack(SmartChordTrack.ReplaceRange(_project.ChordTrack, start, end, generated));
        }
        catch (ArgumentOutOfRangeException)
        {
            _dialogService.ShowMessage(_localizationService["SmartChord_Title"], _localizationService["SmartChord_InvalidRange"]);
        }
    }

    private bool ConfirmChordReplacement(double start, double end)
        => !_project.ChordTrack.Where(SmartChordTrack.IsValid).Any(chord => chord.StartBeat < end && chord.StartBeat + chord.LengthBeats > start)
            || _dialogService.Confirm(_localizationService["SmartChord_Title"], _localizationService["SmartChord_Replace"]);

    private bool ApplyChordTrack(List<SongChord> after, double start = 0, double end = 0, IReadOnlyDictionary<Guid, int>? octaveEdits = null)
    {
        List<SongChord> before = [.. _project.ChordTrack];
        bool harmonyChanged = !before.SequenceEqual(after);
        if (!harmonyChanged && (octaveEdits is null || octaveEdits.Count == 0))
        {
            return true;
        }

        List<(Guid TrackId, List<MidiClipDefinition> Before, List<MidiClipDefinition> After)> edits = [];
        foreach (TrackViewModel track in Tracks.Where(track => ChordFollow.IsEnabled(track.Runtime.Definition)))
        {
            List<MidiClipDefinition> original = ClipSnapshots.CloneAll(track.Runtime.Definition.Clips);
            List<MidiClipDefinition> updated = ClipSnapshots.CloneAll(original);
            bool changed = false;
            int octaves = octaveEdits?.GetValueOrDefault(track.Runtime.Definition.Identifier) ?? 0;
            foreach (MidiClipDefinition clip in updated)
            {
                if (harmonyChanged || (octaves != 0 && !clip.ChordFollowMaterialized))
                {
                    changed |= ChordFollow.ApplyEditableChords(_project, track.Runtime.Definition, clip, after, before);
                }
            }

            if (octaves != 0)
            {
                if (!ChordSectionPreview.TryShiftOctave(updated, start, end, octaves))
                {
                    return false;
                }

                changed = true;
            }

            if (changed)
            {
                edits.Add((track.Runtime.Definition.Identifier, original, updated));
            }
        }

        if (octaveEdits is not null && octaveEdits.Any(pair => pair.Value != 0 && !edits.Any(edit => edit.TrackId == pair.Key)))
        {
            return false;
        }

        void Apply(List<SongChord> snapshot, bool useAfter)
        {
            _project.ChordTrack = [.. snapshot];
            foreach (var edit in edits)
            {
                if (Tracks.FirstOrDefault(track => track.Runtime.Definition.Identifier == edit.TrackId) is { } current)
                {
                    current.RestoreChordNotes(useAfter ? edit.After : edit.Before);
                }
            }

            markEdited();
            RefreshChordFollowers();
            Arrangement.ReloadChordTrack(_project);
            Arrangement.RefreshProjectLength(_project);
        }

        Apply(after, true);
        UndoHistory.Record(new DelegateEdit(() => Apply(before, false), () => Apply(after, true), "SmartChord_Edit"));
        return true;
    }
}
