using AF.Mixer.Model;
using AF.Mixer.ViewModels.Editing;
using CommunityToolkit.Mvvm.Input;

namespace AF.Mixer.ViewModels;

public sealed partial class PianoRollViewModel
{
    private static readonly CultureInfo GeneratorCulture = CultureInfo.GetCultureInfo("en");
    private int _generatorRoot;
    private int _generatorScaleIndex;
    private int _generatorLengthIndex;
    private IReadOnlyList<Chord> _generatedProgression = [];
    private IRelayCommand? _generateProgressionCommand;
    private IRelayCommand? _previewGeneratedProgressionCommand;
    private IRelayCommand? _insertGeneratedProgressionCommand;

    public IReadOnlyList<string> GeneratorRoots { get; } =
        [.. Enumerable.Range(0, 12).Select(pitch => ChordTheory.PitchClassName(pitch, GeneratorCulture))];

    public int GeneratorRoot
    {
        get => _generatorRoot;
        set
        {
            if (value is >= 0 and <= 11 && SetProperty(ref _generatorRoot, value))
            {
                ResetGeneratedProgression();
                OnPropertyChanged(nameof(GeneratorChords));
            }
        }
    }

    public int GeneratorScaleIndex
    {
        get => _generatorScaleIndex;
        set
        {
            if (value is >= 0 and <= 8 && SetProperty(ref _generatorScaleIndex, value))
            {
                ResetGeneratedProgression();
                OnPropertyChanged(nameof(GeneratorChords));
            }
        }
    }

    public int GeneratorLengthIndex
    {
        get => _generatorLengthIndex;
        set
        {
            if (value is >= 0 and <= 1 && SetProperty(ref _generatorLengthIndex, value))
            {
                ResetGeneratedProgression();
            }
        }
    }

    public IReadOnlyList<ChordChoiceViewModel> GeneratorChords =>
        [.. ChordProgressionGenerator.Harmonize(_generatorRoot, _generatorScaleIndex)
            .Select(chord => new ChordChoiceViewModel(chord, GeneratorCulture, isSuggestion: false))];

    public string GeneratedProgressionText =>
        string.Join("  |  ", _generatedProgression.Select(chord => chord.Name(GeneratorCulture)));

    public bool HasGeneratedProgression => _generatedProgression.Count > 0;

    public IRelayCommand GenerateProgressionCommand =>
        _generateProgressionCommand ??= new RelayCommand(GenerateProgression);

    public IRelayCommand PreviewGeneratedProgressionCommand =>
        _previewGeneratedProgressionCommand ??= new RelayCommand(PreviewGeneratedProgression);

    public IRelayCommand InsertGeneratedProgressionCommand =>
        _insertGeneratedProgressionCommand ??= new RelayCommand(InsertGeneratedProgression);

    private void ResetGeneratedProgression()
    {
        _generatedProgression = [];
        NotifyGeneratedProgression();
    }

    private void NotifyGeneratedProgression()
    {
        OnPropertyChanged(nameof(GeneratedProgressionText));
        OnPropertyChanged(nameof(HasGeneratedProgression));
    }

    private void GenerateProgression()
    {
        int bars = _generatorLengthIndex == 1 ? 8 : 4;
        IReadOnlyList<Chord> next = ChordProgressionGenerator.Generate(_generatorRoot, _generatorScaleIndex, bars, Random.Shared);
        // Keep a reroll meaningful even when chance produces the same sequence.
        for (int attempt = 0; attempt < 8 && next.SequenceEqual(_generatedProgression); attempt++)
        {
            next = ChordProgressionGenerator.Generate(_generatorRoot, _generatorScaleIndex, bars, Random.Shared);
        }

        _generatedProgression = next;
        NotifyGeneratedProgression();
    }

    private void PreviewGeneratedProgression()
    {
        if (!HasGeneratedProgression || IsDrumTrack ||
            (_external?.Sound ?? _track?.Runtime.Definition) is not { } sound)
        {
            return;
        }

        List<NoteDefinition> notes = [];
        for (int bar = 0; bar < _generatedProgression.Count; bar++)
        {
            foreach (int pitch in _generatedProgression[bar].Voicing())
            {
                notes.Add(new NoteDefinition
                {
                    StartBeat = bar * _beatsPerBar,
                    LengthBeats = _beatsPerBar,
                    NoteNumber = pitch,
                    Velocity = 0.75,
                });
            }
        }

        PreviewNotes?.Invoke(sound, notes);
    }

    private void InsertGeneratedProgression()
    {
        if (!HasGeneratedProgression || !HasClip || !hasOwner() || IsDrumTrack || IsExternalClip)
        {
            return;
        }

        InsertChords(_generatedProgression, ChordInsertBeat(), "Edit_InsertProgression");
    }
}
