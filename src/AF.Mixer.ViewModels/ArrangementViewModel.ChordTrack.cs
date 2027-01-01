using AF.Mixer.Model;
using AF.Mixer.ViewModels.Editing;
using AF.Mixer.ViewModels.Menus;

namespace AF.Mixer.ViewModels;

public sealed partial class ArrangementViewModel
{
    private SongChord? _activeChord;
    private double _activeChordRegionStart = -1;
    public double ActiveChordRegionStart => _activeChordRegionStart;

    public IReadOnlyList<SongChord> ChordTrack { get; private set; } = [];
    public SongChord? ActiveChord => _activeChord;
    public string ActiveChordText => _activeChord is null ? "—" : SmartChordTrack.Symbol(_activeChord);
    public Func<double, IReadOnlyList<MenuEntryViewModel>>? ChordMenuProvider { get; set; }
    public Action<double>? EditChordRequested { get; set; }

    public void ReloadChordTrack(ProjectDocument project)
    {
        ChordTrack = [.. project.ChordTrack.Where(SmartChordTrack.IsValid).OrderBy(chord => chord.StartBeat)];
        OnPropertyChanged(nameof(ChordTrack));
        RefreshActiveChord();
    }

    private void RefreshActiveChord()
    {
        SongChord? current = SmartChordTrack.AtBeat(ChordTrack, PlayheadBeat);
        double regionStart = -1;
        if (current is not null)
        {
            SectionViewModel? section = Sections.FirstOrDefault(item => item.StartBeat <= PlayheadBeat && PlayheadBeat < item.StartBeat + item.LengthBeats);
            if (section is not null)
            {
                regionStart = section.StartBeat;
            }
            else
            {
                regionStart = Meter.BarStartBeat(Meter.BarAtBeat(Math.Max(0, PlayheadBeat)));
                foreach (SectionViewModel neighbor in Sections)
                {
                    double end = neighbor.StartBeat + neighbor.LengthBeats;
                    if (end <= PlayheadBeat)
                    {
                        regionStart = Math.Max(regionStart, end);
                    }
                }
            }
        }

        SetProperty(ref _activeChordRegionStart, regionStart, nameof(ActiveChordRegionStart));
        if (SetProperty(ref _activeChord, current, nameof(ActiveChord)))
        {
            OnPropertyChanged(nameof(ActiveChordText));
        }
    }

    public IReadOnlyList<MenuEntryViewModel> ChordMenuAt(double beat) => ChordMenuProvider?.Invoke(beat) ?? [];
    public void EditChordAt(double beat) => EditChordRequested?.Invoke(beat);
}
