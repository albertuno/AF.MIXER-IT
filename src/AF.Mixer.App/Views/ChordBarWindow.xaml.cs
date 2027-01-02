using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using AF.Mixer.App.Controls;
using AF.Mixer.App.Services;
using AF.Mixer.ViewModels.Editing;

namespace AF.Mixer.App.Views;

/// <summary>Section chord editor: one measure at a time, eight equal subdivisions in each beat.</summary>
public partial class ChordBarWindow : ChromeWindow
{
    private readonly List<TextBox> _fields = [];
    private readonly List<TextBox> _probabilityFields = [];
    private static readonly Brush EvenColumnBrush = new SolidColorBrush(Color.FromRgb(89, 92, 99));
    private static readonly int[] s_columnPercentages = LoadColumnPercentages();
    private static string ProbabilityPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AF.MIXER", "ChordColumnPercentages.txt");

    private static int[] LoadColumnPercentages()
    {
        try
        {
            int[] values = File.ReadAllText(ProbabilityPath).Split(',').Select(value =>
                int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : 0).ToArray();
            if (values.Length == SmartChordTrack.SlotsPerBeat && values.All(value => value is >= 1 and <= 100))
            {
                return values;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return [65, 1, 5, 1, 25, 1, 5, 1];
    }

    private void BuildProbabilityFields()
    {
        for (int column = 0; column < SmartChordTrack.SlotsPerBeat; column++)
        {
            var field = new TextBox
            {
                Style = (Style)FindResource("ChordCell"),
                Text = s_columnPercentages[column].ToString(CultureInfo.InvariantCulture),
                TextAlignment = TextAlignment.Center,
                MinHeight = 28, Margin = new Thickness(3, 0, 3, 0), MaxLength = 3,
                ToolTip = LocalizationService.Instance["SmartChord_ColumnProbabilityHint"],
            };
            if (column % 2 == 1)
            {
                field.Background = EvenColumnBrush;
                field.Foreground = Brushes.White;
            }
            System.Windows.Automation.AutomationProperties.SetName(field, LocalizationService.Instance["SmartChord_ColumnProbability"] + " " + (column + 1));
            _probabilityFields.Add(field);
            field.LostKeyboardFocus += (_, _) => SaveProbabilities();
            field.PreviewKeyDown += (_, args) =>
            {
                if (args.Key == Key.Enter)
                {
                    args.Handled = true;
                    SaveProbabilities();
                }
            };
            ProbabilityHost.Children.Add(field);
        }
    }

    private bool SaveProbabilities()
    {
        int[] values = _probabilityFields.Select(field =>
            int.TryParse(field.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : 0).ToArray();
        if (values.Length != SmartChordTrack.SlotsPerBeat || values.Any(value => value is < 1 or > 100))
        {
            ValidationText.Text = LocalizationService.Instance["SmartChord_InvalidProbability"];
            ValidationText.Visibility = Visibility.Visible;
            return false;
        }
        if (ValidationText.Text == LocalizationService.Instance["SmartChord_InvalidProbability"])
        {
            ValidationText.Visibility = Visibility.Collapsed;
        }
        if (values.SequenceEqual(s_columnPercentages))
        {
            return true;
        }

        values.CopyTo(s_columnPercentages, 0);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ProbabilityPath)!);
            File.WriteAllText(ProbabilityPath, string.Join(",", values));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return true;
    }
    private readonly Dictionary<int, string[]> _edits = [];
    private IReadOnlyList<ChordBarPage> _pages;
    private readonly string _invalidMessage;
    private readonly string _lockedMessage;
    private readonly string _saveFailedMessage;
    private readonly Func<int, IReadOnlyDictionary<int, string[]>, IReadOnlyDictionary<Guid, int>, IReadOnlyList<ChordBarPage>?> _commit;
    private readonly string _pageFormat;
    private int _pageIndex;
    private TextBox? _selectedField;
    private readonly ChordSectionAudition? _audition;
    private readonly DispatcherTimer _auditionTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private ChordSectionTarget? _target;
    private readonly Dictionary<Guid, int> _octaveEdits = [];
    private int Octaves => _target is { } target ? _appliedOctaves.GetValueOrDefault(target.Identifier) + _octaveEdits.GetValueOrDefault(target.Identifier) : 0;
    private int _highlightedSlot = -1;
    private int _highlightedChordSlot = -1;
    private ChordPlaybackPosition? _displayedPlayback;
    private readonly Dictionary<Guid, int> _appliedOctaves = [];
    private bool _ready;
    private static bool s_showExplanations = true;
    private const string ChordDragFormat = "AF.Mixer.SmartChordSlot";
    private TextBox? _pendingDragSource;
    private TextBox? _dragSource;
    private Point _dragStart;
    private int _dropSlot = -1;
    private const string PaletteDragFormat = "AF.Mixer.PaletteChord";
    private Button? _pendingPaletteSource;
    private Point _paletteDragStart;
    private string? _paletteDragSymbol;
    private bool IsChordDragActive => _pendingDragSource is not null || _dragSource is not null
        || _pendingPaletteSource is not null || _paletteDragSymbol is not null;
    private ChordLoopScope LoopScope => (ChordLoopScope)Math.Max(0, LoopScopeBox.SelectedIndex);
    private int SelectedRows => RangeBox.SelectedIndex switch { 0 => 4, 1 => 8, _ => 0 };
    private int SelectedRow => _selectedField is null ? 0 : Math.Max(0, _fields.IndexOf(_selectedField)) / SmartChordTrack.SlotsPerBeat;

    public ChordBarWindow(string title, string hint, string invalidMessage, string lockedMessage, string saveFailedMessage,
        string pageFormat, IReadOnlyList<ChordBarPage> pages, int selectedPage, Func<int, IReadOnlyDictionary<int, string[]>, IReadOnlyDictionary<Guid, int>, IReadOnlyList<ChordBarPage>?> commit, int tonic = 0, int scaleIndex = 0, ChordSectionAudition? audition = null)
    {
        InitializeComponent();
        Title = title;
        HintText.Text = hint + Environment.NewLine + LocalizationService.Instance["SmartChord_MouseHint"];
        ShowHelpBox.IsChecked = s_showExplanations;
        UpdateHelpVisibility();
        _invalidMessage = invalidMessage;
        _lockedMessage = lockedMessage;
        _saveFailedMessage = saveFailedMessage;
        _commit = commit;
        _audition = audition;
        ChordTempoControl.DataContext = audition?.TempoOwner;
        BuildProbabilityFields();
        MaxHeight = Math.Min(760, SystemParameters.WorkArea.Height - 24);
        Width = Math.Min(1100, SystemParameters.WorkArea.Width - 24);
        AuditionTrackText.Text = LocalizationService.Instance["SmartChord_SoloRequired"];
        AuditionStatusText.Text = LocalizationService.Instance["SmartChord_AuditionHint"];

        _auditionTimer.Tick += (_, _) => UpdateAudition();
        Closed += (_, _) =>
        {
            _ready = false;
            _auditionTimer.Stop();
        };
        _pageFormat = pageFormat;
        _pages = pages;
        _pageIndex = Math.Clamp(selectedPage, 0, pages.Count - 1);
        RootBox.ItemsSource = Enumerable.Range(0, 12).Select(pitch => ChordTheory.PitchClassName(pitch, CultureInfo.InvariantCulture)).ToArray();
        string[] scaleKeys = ["Major", "NaturalMinor", "HarmonicMinor", "MelodicMinor", "Dorian", "Phrygian", "Lydian", "Mixolydian", "Locrian"];
        ScaleBox.ItemsSource = scaleKeys.Select(key => LocalizationService.Instance["ChordGenerator_" + key]).ToArray();
        StyleBox.ItemsSource = Enum.GetValues<ChordGenerationStyle>()
            .Select(style => LocalizationService.Instance["SmartChord_Style_" + style]).ToArray();
        StyleBox.SelectedIndex = 0;
        BassBox.ItemsSource = new[] { LocalizationService.Instance["SmartChord_NoBassNote"] }
            .Concat(Enumerable.Range(0, 12).Select(pitch => ChordTheory.PitchClassName(pitch, CultureInfo.InvariantCulture))).ToArray();
        BassBox.SelectedIndex = 0;
        int rows = pages.Sum(SmartChordTrack.RowCount);
        FirstFour.IsEnabled = rows >= 4;
        FirstEight.IsEnabled = rows >= 8;
        RangeBox.SelectedIndex = rows >= 4 ? 0 : 2;
        RootBox.SelectedIndex = Math.Clamp(tonic, 0, 11);
        ScaleBox.SelectedIndex = Math.Clamp(scaleIndex, 0, 8);
        ShowPage();
        RefreshTarget();
        UpdateTransportControls();
        RangeBox.SelectionChanged += LoopScopeChanged;
        _ready = true;
        _auditionTimer.Start();
        Loaded += (_, _) => FocusFirst();
    }

    private void ShowPage()
    {
        ChordBarPage page = _pages[_pageIndex];
        PageText.Text = string.Format(CultureInfo.CurrentUICulture, _pageFormat, page.BarNumber, page.Beats, page.Denominator, _pageIndex + 1, _pages.Count);
        PreviousButton.IsEnabled = _pageIndex > 0;
        NextButton.IsEnabled = _pageIndex + 1 < _pages.Count;
        ClearButton.IsEnabled = page.Slots is not null;
        ValidationText.Text = page.Slots is null ? _lockedMessage : string.Empty;
        ValidationText.Visibility = page.Slots is null ? Visibility.Visible : Visibility.Collapsed;

        _selectedField = null;
        ClearHighlight();
        _fields.Clear();
        RowsHost.Children.Clear();
        IReadOnlyList<string>? values = _edits.TryGetValue(page.BarNumber, out string[]? edited) ? edited : page.Slots;

        DockPanel header = new() { Margin = new Thickness(0, 0, 0, 5) };
        Border spacer = new() { Width = 42 };
        DockPanel.SetDock(spacer, Dock.Left);
        header.Children.Add(spacer);
        UniformGrid numbers = new() { Rows = 1, Columns = SmartChordTrack.SlotsPerBeat };
        for (int column = 0; column < SmartChordTrack.SlotsPerBeat; column++)
        {
            numbers.Children.Add(new TextBlock
            {
                Text = (column + 1).ToString(CultureInfo.CurrentUICulture),
                Style = (Style)FindResource("Text.Caption"),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }

        header.Children.Add(numbers);
        RowsHost.Children.Add(header);

        for (int row = 0; row < page.Beats; row++)
        {
            DockPanel line = new() { Margin = new Thickness(0, 0, 0, 6) };
            string rowNumber = (row + 1).ToString(CultureInfo.CurrentUICulture);
            TextBlock caption = new() { Text = rowNumber, Width = 42, VerticalAlignment = VerticalAlignment.Center, Style = (Style)FindResource("Text.Caption") };
            DockPanel.SetDock(caption, Dock.Left);
            line.Children.Add(caption);
            UniformGrid cells = new() { Rows = 1, Columns = SmartChordTrack.SlotsPerBeat };
            for (int column = 0; column < SmartChordTrack.SlotsPerBeat; column++)
            {
                int slot = row * SmartChordTrack.SlotsPerBeat + column;
                TextBox field = new()
                {
                    Text = values is null ? string.Empty : values[slot],
                    Style = (Style)FindResource("ChordCell"),
                    TextAlignment = TextAlignment.Center,
                    MinHeight = 38,
                    Margin = new Thickness(3, 0, 3, 0),
                    IsEnabled = page.Slots is not null && slot >= page.FirstSlot && slot < page.EndSlot,
                    AllowDrop = true,
                    Tag = slot,
                };
                System.Windows.Automation.AutomationProperties.SetName(field, rowNumber + "." + (column + 1).ToString(CultureInfo.CurrentUICulture));
                field.GotKeyboardFocus += (_, _) => SelectField(field);
                field.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, args) => BeginChordPointer(field, args)), true);
                field.AddHandler(UIElement.PreviewMouseMoveEvent, new MouseEventHandler((_, args) => MoveChordPointer(field, args)), true);
                field.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, args) => EndChordPointer(field, args)), true);
                field.LostMouseCapture += (_, _) =>
                {
                    if (ReferenceEquals(_pendingDragSource, field))
                    {
                        _pendingDragSource = null;
                    }
                };
                field.AddHandler(UIElement.PreviewMouseRightButtonDownEvent, new MouseButtonEventHandler((_, args) =>
                {
                    args.Handled = true;
                    RemoveChord(field);
                }), true);
                field.AddHandler(UIElement.PreviewMouseRightButtonUpEvent, new MouseButtonEventHandler((_, args) => args.Handled = true), true);
                field.ContextMenuOpening += (_, args) => args.Handled = true;
                field.AddHandler(DragDrop.PreviewDragEnterEvent, new DragEventHandler((_, args) => ChordDragOver(field, args)), true);
                field.AddHandler(DragDrop.PreviewDragOverEvent, new DragEventHandler((_, args) => ChordDragOver(field, args)), true);
                field.AddHandler(DragDrop.PreviewDropEvent, new DragEventHandler((_, args) => DropChord(field, args)), true);
                field.PreviewKeyDown += (_, args) =>
                {
                    if (args.Key == System.Windows.Input.Key.Enter)
                    {
                        args.Handled = true;
                        CommitChanges();
                    }
                };
                ColorField(field);
                field.TextChanged += (_, _) =>
                {
                    if (_highlightedChordSlot >= 0)
                    {
                        ClearHighlight();
                    }

                    ColorField(field);
                    // Allow editing while the song runs; don't remove the field under the typing cursor.
                    if (_audition?.IsSongPlaying() == true)
                    {
                        FollowPlaybackBox.IsChecked = false;
                    }

                };
                cells.Children.Add(field);
                _fields.Add(field);
            }

            line.Children.Add(cells);
            RowsHost.Children.Add(line);
        }

        SelectField(_fields.FirstOrDefault(field => field.IsEnabled));
    }

    private bool CanEditCells => _ready && ApplyButton.IsEnabled && (_audition?.IsValidSession() ?? true);

    // A click selects the whole symbol. Only moving beyond the system drag threshold starts a drag.
    private void BeginChordPointer(TextBox field, MouseButtonEventArgs args)
    {
        if (!CanEditCells || !field.IsEnabled || args.ClickCount != 1
            || Keyboard.Modifiers != ModifierKeys.None || !SmartChordTrack.TryParseSymbol(field.Text, 0, 1, out _))
        {
            return;
        }

        args.Handled = true;
        field.Focus();
        SelectField(field);
        field.SelectAll();
        _pendingDragSource = field;
        _dragStart = args.GetPosition(this);
        if (!field.CaptureMouse())
        {
            _pendingDragSource = null;
        }
    }

    private void EndChordPointer(TextBox field, MouseButtonEventArgs args)
    {
        if (!ReferenceEquals(_pendingDragSource, field))
        {
            return;
        }

        _pendingDragSource = null;
        field.ReleaseMouseCapture();
        args.Handled = true;
    }

    private void MoveChordPointer(TextBox field, MouseEventArgs args)
    {
        if (!ReferenceEquals(_pendingDragSource, field))
        {
            return;
        }

        if (args.LeftButton != MouseButtonState.Pressed)
        {
            _pendingDragSource = null;
            field.ReleaseMouseCapture();
            return;
        }

        Vector movement = args.GetPosition(this) - _dragStart;
        if (Math.Abs(movement.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(movement.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _pendingDragSource = null;
        field.ReleaseMouseCapture();
        int sourceSlot = _fields.IndexOf(field);
        if (!CanEditCells || sourceSlot < 0 || !SavePage())
        {
            return;
        }

        // DoDragDrop runs its own event loop. Prevent playback-follow from rebuilding the grid mid-drag.
        _dragSource = field;
        _dropSlot = -1;
        args.Handled = true;
        try
        {
            DragDropEffects result = DragDrop.DoDragDrop(field, new DataObject(ChordDragFormat, sourceSlot), DragDropEffects.Move);
            if (result == DragDropEffects.Move && _dropSlot >= 0 && CanEditCells)
            {
                MoveChord(sourceSlot, _dropSlot);
            }
        }
        finally
        {
            _dragSource = null;
            _dropSlot = -1;
        }
    }

    // Palette buttons copy a symbol; cells move/swap their existing symbol.
    private DragDropEffects ChordDropEffect(TextBox field, DragEventArgs args)
    {
        if (!CanEditCells || !field.IsEnabled || !_fields.Contains(field))
        {
            return DragDropEffects.None;
        }

        bool validDestination = string.IsNullOrWhiteSpace(field.Text)
            || SmartChordTrack.TryParseSymbol(field.Text, 0, 1, out _);
        if (_paletteDragSymbol is not null && args.Data.GetDataPresent(PaletteDragFormat, false)
            && (args.AllowedEffects & DragDropEffects.Copy) != 0
            && (validDestination || field.Text.Trim() == "-"))
        {
            // Like choosing an item by clicking: replace the destination, never the palette item.
            return DragDropEffects.Copy;
        }

        if (validDestination && _dragSource is { } source && !ReferenceEquals(field, source)
            && _fields.Contains(source) && args.Data.GetDataPresent(ChordDragFormat)
            && (args.AllowedEffects & DragDropEffects.Move) != 0)
        {
            return DragDropEffects.Move;
        }

        return DragDropEffects.None;
    }

    private void ChordDragOver(TextBox field, DragEventArgs args)
    {
        args.Effects = ChordDropEffect(field, args);
        args.Handled = true;
    }

    private void DropChord(TextBox field, DragEventArgs args)
    {
        // Record only; apply after the nested drag operation completes.
        args.Effects = ChordDropEffect(field, args);
        if (args.Effects != DragDropEffects.None)
        {
            _dropSlot = _fields.IndexOf(field);
        }

        args.Handled = true;
    }

    private void BeginPalettePointer(Button button, MouseButtonEventArgs args)
    {
        if (CanEditCells && args.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            // Leave mouse-down unhandled so ButtonBase keeps normal focus, capture and click behavior.
            _pendingPaletteSource = button;
            _paletteDragStart = args.GetPosition(this);
        }
    }

    private void EndPalettePointer(Button button)
    {
        if (ReferenceEquals(_pendingPaletteSource, button))
        {
            _pendingPaletteSource = null;
        }
    }

    private void MovePalettePointer(Button button, string symbol, MouseEventArgs args)
    {
        if (!ReferenceEquals(_pendingPaletteSource, button))
        {
            return;
        }

        if (args.LeftButton != MouseButtonState.Pressed)
        {
            _pendingPaletteSource = null;
            return;
        }

        Vector movement = args.GetPosition(this) - _paletteDragStart;
        if (Math.Abs(movement.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(movement.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        // Release ButtonBase capture before dragging; this cancels its pending click.
        // On a normal click the threshold is never reached and the old click handler still runs.
        _pendingPaletteSource = null;
        button.ReleaseMouseCapture();
        args.Handled = true;
        if (!CanEditCells || !SmartChordTrack.TryParseSymbol(symbol, 0, 1, out _) || !SavePage())
        {
            return;
        }

        _paletteDragSymbol = symbol;
        _dropSlot = -1;
        try
        {
            DragDropEffects result = DragDrop.DoDragDrop(button, new DataObject(PaletteDragFormat, symbol), DragDropEffects.Copy);
            if (result == DragDropEffects.Copy && _dropSlot >= 0 && _dropSlot < _fields.Count
                && CanEditCells && _fields[_dropSlot].IsEnabled)
            {
                TextBox destination = _fields[_dropSlot];
                destination.Text = symbol;
                FinishCellEdit(destination);
            }
        }
        finally
        {
            _paletteDragSymbol = null;
            _dropSlot = -1;
        }
    }

    private void MoveChord(int from, int to)
    {
        ChordBarPage page = _pages[_pageIndex];
        string[] values = [.. _fields.Select(field => field.IsEnabled ? field.Text.Trim() : string.Empty)];
        if (!SmartChordTrack.TryMoveChordSlot(page, values, from, to))
        {
            return;
        }

        _fields[from].Text = values[from];
        _fields[to].Text = values[to];
        FinishCellEdit(_fields[to]);
    }

    private void RemoveChord(TextBox field)
    {
        if (!CanEditCells || !field.IsEnabled || !_fields.Contains(field) || string.IsNullOrWhiteSpace(field.Text))
        {
            return;
        }

        field.Clear();
        FinishCellEdit(field);
    }

    private void FinishCellEdit(TextBox field)
    {
        SelectField(field);
        field.Focus();
        field.SelectAll();
        if (_audition?.IsSongPlaying() == true)
        {
            CommitChanges();
        }
        else
        {
            SavePage();
        }
    }

    private void ShowHelpBox_Click(object sender, RoutedEventArgs args)
    {
        s_showExplanations = ShowHelpBox.IsChecked == true;
        UpdateHelpVisibility();
    }

    private void UpdateHelpVisibility()
    {
        Visibility visibility = s_showExplanations ? Visibility.Visible : Visibility.Collapsed;
        HintText.Visibility = visibility;
        PaletteHintText.Visibility = visibility;
        ColorLegend.Visibility = visibility;
        AuditionStatusText.Visibility = visibility;
        // The popup service also respects this inherited flag for the dynamic fields and palette.
        ContextHelp.SetIsSuppressed(this, !s_showExplanations);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            if (!e.IsRepeat && _ready && !IsChordDragActive && _audition?.CanPlay() == true)
            {
                if (_audition.IsSongPlaying())
                {
                    StopPlayback();
                }
                else
                {
                    StartPlayback();
                }
            }

            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private void SelectField(TextBox? field)
    {
        _selectedField = field;
        Palette.IsEnabled = field is not null;
        int slot = field is null ? -1 : _fields.IndexOf(field);
        SlotText.Text = slot < 0 ? string.Empty : string.Format(CultureInfo.CurrentUICulture,
            LocalizationService.Instance["SmartChord_SelectedSlot"], slot / SmartChordTrack.SlotsPerBeat + 1, slot % SmartChordTrack.SlotsPerBeat + 1);
    }

    private static readonly Brush[] ChordColors =
    [
        new SolidColorBrush(Color.FromRgb(38, 91, 69)),
        new SolidColorBrush(Color.FromRgb(120, 82, 16)),
        new SolidColorBrush(Color.FromRgb(119, 56, 66)),
    ];

    private static readonly string[] ColorKeys = ["SmartChord_ColorGreen", "SmartChord_ColorAmber", "SmartChord_ColorRed"];

    private int Compatibility(int root, ChordQuality quality, int? bass = null)
    {
        int outside = ChordProgressionGenerator.OutsideScaleCount(root, quality, RootBox.SelectedIndex, ScaleBox.SelectedIndex);
        if (bass is int pitch && !ChordTheory.IntervalsOf(quality).Any(interval => (root + interval) % 12 == pitch)
            && !ChordProgressionGenerator.Harmonize(RootBox.SelectedIndex, ScaleBox.SelectedIndex).Any(chord => chord.RootPitchClass == pitch))
        {
            outside++;
        }

        return Math.Min(2, outside);
    }

    private void ColorField(TextBox field)
    {
        bool evenColumn = field.Tag is int slot && slot % SmartChordTrack.SlotsPerBeat % 2 == 1;
        bool active = _highlightedChordSlot >= 0 && _highlightedChordSlot < _fields.Count
            && ReferenceEquals(field, _fields[_highlightedChordSlot]);
        if (evenColumn)
        {
            field.Background = EvenColumnBrush;
            field.Foreground = active ? Brushes.Gold : Brushes.White;
            field.CaretBrush = Brushes.White;
            if (active)
            {
                field.BorderBrush = Brushes.Gold;
                field.BorderThickness = new Thickness(3);
            }
            if (RootBox.SelectedIndex >= 0 && ScaleBox.SelectedIndex >= 0
                && SmartChordTrack.TryParseSymbol(field.Text, 0, 1, out var evenChord) && evenChord is not null)
            {
                field.ToolTip = LocalizationService.Instance[ColorKeys[Compatibility(evenChord.RootPitchClass, Enum.Parse<ChordQuality>(evenChord.QualityKey), evenChord.BassPitchClass)]];
            }
            else
            {
                field.ClearValue(FrameworkElement.ToolTipProperty);
            }
            return;
        }

        if (active)
        {
            field.Background = Brushes.Gold;
            field.Foreground = Brushes.Black;
            field.CaretBrush = Brushes.Black;
            return;
        }

        if (RootBox.SelectedIndex >= 0 && ScaleBox.SelectedIndex >= 0
            && SmartChordTrack.TryParseSymbol(field.Text, 0, 1, out var chord) && chord is not null)
        {
            int color = Compatibility(chord.RootPitchClass, Enum.Parse<ChordQuality>(chord.QualityKey), chord.BassPitchClass);
            field.Background = ChordColors[color];
            field.Foreground = Brushes.White;
            field.CaretBrush = Brushes.White;
            field.ToolTip = LocalizationService.Instance[ColorKeys[color]];
        }
        else
        {
            field.ClearValue(Control.BackgroundProperty);
            field.ClearValue(Control.ForegroundProperty);
            field.ClearValue(TextBox.CaretBrushProperty);
            field.ClearValue(FrameworkElement.ToolTipProperty);
        }
    }

    private void ScaleChanged(object sender, SelectionChangedEventArgs eventArguments)
    {
        if (RootBox is null || ScaleBox is null || Palette is null
            || BassBox is null || RootBox.SelectedIndex < 0 || ScaleBox.SelectedIndex < 0 || BassBox.SelectedIndex < 0)
        {
            return;
        }

        Palette.Children.Clear();
        int? bass = BassBox.SelectedIndex == 0 ? null : BassBox.SelectedIndex - 1;
        // Use the tonic and scale from the main selectors. Keep chromatic roots
        // and every chord quality available, with compatible chords first.
        IEnumerable<int> roots = ChordProgressionGenerator.Harmonize(RootBox.SelectedIndex, ScaleBox.SelectedIndex)
            .Select(chord => chord.RootPitchClass)
            .Concat(Enumerable.Range(0, 12))
            .Distinct();
        ChordQuality[] qualities = Enum.GetValues<ChordQuality>();
        var options = roots.SelectMany(root => qualities.Select(quality =>
            (Root: root, Quality: quality, Color: Compatibility(root, quality, bass))))
            .OrderBy(option => option.Color);
        foreach (var (root, quality, color) in options)
        {
            string symbol = SmartChordTrack.Symbol(new AF.Mixer.Model.SongChord(0, 1, root, quality.ToString()) { BassPitchClass = bass });
            Button button = new()
            {
                Content = symbol, Style = (Style)FindResource("Button.Secondary"), Margin = new Thickness(2),
                MinWidth = 65, MinHeight = 32, Background = ChordColors[color], Foreground = Brushes.White,
                ToolTip = LocalizationService.Instance[ColorKeys[color]],
            };
            button.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, args) => BeginPalettePointer(button, args)), true);
            button.AddHandler(UIElement.PreviewMouseMoveEvent, new MouseEventHandler((_, args) => MovePalettePointer(button, symbol, args)), true);
            button.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, _) => EndPalettePointer(button)), true);
            button.LostMouseCapture += (_, _) => EndPalettePointer(button);
            button.Click += (_, _) =>
            {
                if (CanEditCells && _paletteDragSymbol is null && _selectedField is { IsEnabled: true } field)
                {
                    field.Text = symbol;
                    field.Focus();
                    field.SelectAll();
                    if (_audition?.IsSongPlaying() == true)
                    {
                        CommitChanges();
                    }
                }
            };
            Palette.Children.Add(button);
        }

        foreach (TextBox field in _fields)
        {
            ColorField(field);
        }
    }

    private void GenerateButton_Click(object sender, RoutedEventArgs eventArguments)
    {
        if (!SaveProbabilities() || !SavePage())
        {
            return;
        }

        int count = SelectedRows > 0 ? SelectedRows : _pages.Sum(SmartChordTrack.RowCount);
        int density = DensityBox.SelectedIndex == 1 ? 8 : 4;
        ChordGenerationStyle style = (ChordGenerationStyle)Math.Max(0, StyleBox.SelectedIndex);
        ChordBarPage[] effective = [.. _pages.Select(page => _edits.TryGetValue(page.BarNumber, out string[]? values)
            ? page with { Slots = values } : page)];
        if (!SmartChordTrack.TryGenerateRows(effective, count, RootBox.SelectedIndex, ScaleBox.SelectedIndex,
            density, Random.Shared, out Dictionary<int, string[]> generated, style, s_columnPercentages))
        {
            ValidationText.Text = LocalizationService.Instance["SmartChord_GenerateRangeError"];
            ValidationText.Visibility = Visibility.Visible;
            return;
        }

        // During playback apply immediately; otherwise stage until Play, Apply or OK.
        foreach (var pair in generated)
        {
            _edits[pair.Key] = pair.Value;
        }

        _pageIndex = 0;
        ShowPage();
        FocusFirst();
        ValidationText.Text = string.Format(CultureInfo.CurrentUICulture,
            LocalizationService.Instance["SmartChord_GeneratedBars"], count);
        ValidationText.Visibility = Visibility.Visible;
        if (_audition?.IsSongPlaying() == true)
        {
            CommitChanges();
        }
    }

    private void FocusFirst()
    {
        TextBox? first = _fields.FirstOrDefault(field => field.IsEnabled);
        if (first is not null)
        {
            first.Focus();
            first.SelectAll();
        }
    }

    // Navigation stages edits without committing the project. Cancel discards every edited measure.
    private bool SavePage()
    {
        ChordBarPage page = _pages[_pageIndex];
        if (page.Slots is null)
        {
            return true;
        }

        foreach (TextBox field in _fields.Where(field => field.IsEnabled))
        {
            string value = field.Text.Trim();
            if (value.Length > 0 && value != "-" && !SmartChordTrack.TryParseSymbol(value, 0, 1, out _))
            {
                ValidationText.Text = _invalidMessage;
                ValidationText.Visibility = Visibility.Visible;
                field.Focus();
                field.SelectAll();
                return false;
            }
        }

        string[] values = [.. _fields.Select(field => field.IsEnabled ? field.Text.Trim() : string.Empty)];
        if (page.Slots.SequenceEqual(values))
        {
            _edits.Remove(page.BarNumber);
        }
        else
        {
            _edits[page.BarNumber] = values;
        }

        return true;
    }

    private void Navigate(int delta)
    {
        int next = _pageIndex + delta;
        if (next < 0 || next >= _pages.Count || !SavePage())
        {
            return;
        }

        if (_audition?.IsSongPlaying() == true)
        {
            FollowPlaybackBox.IsChecked = false;
        }

        _pageIndex = next;
        ShowPage();
        FocusFirst();
    }

    private void PreviousButton_Click(object sender, RoutedEventArgs routedEventArguments) => Navigate(-1);
    private void NextButton_Click(object sender, RoutedEventArgs routedEventArguments) => Navigate(1);

    private void ClearButton_Click(object sender, RoutedEventArgs routedEventArguments)
    {
        foreach (TextBox field in _fields.Where(field => field.IsEnabled))
        {
            field.Clear();
        }

        ValidationText.Visibility = Visibility.Collapsed;
        FocusFirst();
    }

    private void PlayButton_Click(object sender, RoutedEventArgs eventArguments) => StartPlayback();

    private void StartPlayback()
    {
        if (_audition?.CanPlay() != true)
        {
            return;
        }

        int page = _pageIndex;
        int row = SelectedRow;
        if (!CommitChanges())
        {
            return;
        }

        FollowPlaybackBox.IsChecked = true;
        _audition.Play(page, row, LoopScope, SelectedRows);
        AuditionStatusText.Text = LocalizationService.Instance["SmartChord_Playing"];
        UpdateTransportControls();
    }

    private void StopButton_Click(object sender, RoutedEventArgs eventArguments) => StopPlayback();

    private void StopPlayback()
    {
        _audition?.StopSong();
        ClearHighlight();
        UpdateTransportControls();
    }

    private void LoopButton_Click(object sender, RoutedEventArgs eventArguments)
    {
        if (_audition?.CanPlay() == true)
        {
            _audition.SetLoop(LoopButton.IsChecked == true, _pageIndex, SelectedRow, LoopScope, SelectedRows);
        }

        UpdateTransportControls();
    }

    private void LoopScopeChanged(object sender, SelectionChangedEventArgs eventArguments)
    {
        if (_ready && LoopButton.IsChecked == true && _audition?.CanPlay() == true)
        {
            _audition.SetLoop(true, _pageIndex, SelectedRow, LoopScope, SelectedRows);
        }
    }

    private void RefreshTarget()
    {
        ChordSectionTarget? target = _audition?.Target();
        if (_target == target)
        {
            return;
        }

        _target = target;
        AuditionTrackText.Text = target is null ? LocalizationService.Instance["SmartChord_SoloRequired"]
            : string.Format(CultureInfo.CurrentUICulture, LocalizationService.Instance["SmartChord_SoloTrack"], target.Name);
        OctaveText.Text = Octaves.ToString("+0;-0;0", CultureInfo.CurrentUICulture);
    }

    private void UpdateTransportControls()
    {
        bool songPlaying = _audition?.IsSongPlaying() == true;
        bool canPlay = _audition?.CanPlay() == true;
        PlayButton.Tag = songPlaying;
        PlayButton.IsEnabled = canPlay;
        StopButton.IsEnabled = canPlay && songPlaying;
        LoopButton.IsEnabled = canPlay;
        LoopButton.IsChecked = _audition?.IsLooping() == true;
        LoopScopeBox.IsEnabled = canPlay;
        OctaveDownButton.IsEnabled = canPlay && _target is not null && Octaves > -3;
        OctaveUpButton.IsEnabled = canPlay && _target is not null && Octaves < 3;
    }

    private void ClearHighlight()
    {
        if (_highlightedSlot >= 0 && _highlightedSlot < _fields.Count)
        {
            _fields[_highlightedSlot].ClearValue(Control.BorderBrushProperty);
            _fields[_highlightedSlot].ClearValue(Control.BorderThicknessProperty);
        }

        _highlightedSlot = -1;
        int previousChordSlot = _highlightedChordSlot;
        _highlightedChordSlot = -1;
        if (previousChordSlot >= 0 && previousChordSlot < _fields.Count)
        {
            _fields[previousChordSlot].ClearValue(Control.BorderBrushProperty);
            _fields[previousChordSlot].ClearValue(Control.BorderThicknessProperty);
            ColorField(_fields[previousChordSlot]);
        }

        _displayedPlayback = null;
        PlaybackIndicator.Visibility = Visibility.Hidden;
    }

    private void DisplayPlayback(ChordPlaybackPosition position)
    {
        if (_displayedPlayback == position)
        {
            return;
        }

        int previousRow = _highlightedSlot < 0 ? -1 : _highlightedSlot / SmartChordTrack.SlotsPerBeat;
        ClearHighlight();
        _displayedPlayback = position;
        string symbol = position.Symbol ?? "—";
        PlaybackText.Text = string.Format(CultureInfo.CurrentUICulture,
            LocalizationService.Instance["SmartChord_PlaybackPosition"], position.BarNumber,
            position.Slot / SmartChordTrack.SlotsPerBeat + 1,
            position.Slot % SmartChordTrack.SlotsPerBeat + 1, symbol);
        PlaybackIndicator.Visibility = Visibility.Visible;

        if (position.Page != _pageIndex || position.Slot < 0 || position.Slot >= _fields.Count)
        {
            return;
        }

        // The chord stays illuminated over its full duration, and the outline tracks each subdivision.
        // On the main transport, pending edits may differ from the committed chord: never label them as sounding.
        if (position.Symbol is not null && position.ChordSlot >= 0 && position.ChordSlot < _fields.Count
            && SmartChordTrack.TryParseSymbol(_fields[position.ChordSlot].Text, 0, 1, out var shown) && shown is not null
            && SmartChordTrack.Symbol(shown) == position.Symbol)
        {
            _highlightedChordSlot = position.ChordSlot;
            ColorField(_fields[_highlightedChordSlot]);
        }

        _highlightedSlot = position.Slot;
        _fields[_highlightedSlot].BorderBrush = Brushes.Gold;
        _fields[_highlightedSlot].BorderThickness = new Thickness(3);
        if (FollowPlaybackBox.IsChecked == true && _pendingDragSource is null && _dragSource is null
            && previousRow != position.Slot / SmartChordTrack.SlotsPerBeat)
        {
            _fields[_highlightedSlot].BringIntoView();
        }
    }

    private void UpdateAudition()
    {
        if (_audition is not null && !_audition.IsValidSession())
        {
            ClearHighlight();
            _target = null;
            UpdateTransportControls();
            ValidationText.Text = LocalizationService.Instance["SmartChord_SessionChanged"];
            ValidationText.Visibility = Visibility.Visible;
            ApplyButton.IsEnabled = false;
            OkButton.IsEnabled = false;
            GenerateButton.IsEnabled = false;
            ChordTempoControl.IsEnabled = false;
            _auditionTimer.Stop();
            return;
        }

        RefreshTarget();
        UpdateTransportControls();
        TimeSpan refreshInterval = TimeSpan.FromMilliseconds(_audition?.IsSongPlaying() == true ? 33 : 100);
        if (_auditionTimer.Interval != refreshInterval)
        {
            _auditionTimer.Interval = refreshInterval;
        }

        if (_audition?.IsSongPlaying() != true)
        {
            ClearHighlight();
            return;
        }

        if (_audition?.Position() is not { } position)
        {
            ClearHighlight();
            return;
        }

        if (position.Page != _pageIndex && FollowPlaybackBox.IsChecked == true
            && !IsChordDragActive)
        {
            // Validate and stage the current page before following either transport.
            // If validation fails, keep the page and let the user correct it.
            if (SavePage())
            {
                _pageIndex = position.Page;
                ShowPage();
            }
            else
            {
                FollowPlaybackBox.IsChecked = false;
            }
        }

        DisplayPlayback(position);
    }

    private void OctaveDown_Click(object sender, RoutedEventArgs eventArguments) => ChangeOctave(-1);
    private void OctaveUp_Click(object sender, RoutedEventArgs eventArguments) => ChangeOctave(1);

    private void ChangeOctave(int delta)
    {
        RefreshTarget();
        if (_audition?.CanPlay() != true || _target is not { } target)
        {
            return;
        }

        if (Octaves + delta is < -3 or > 3)
        {
            return;
        }

        int previous = _octaveEdits.GetValueOrDefault(target.Identifier);
        int pending = previous + delta;
        if (pending == 0)
        {
            _octaveEdits.Remove(target.Identifier);
        }
        else
        {
            _octaveEdits[target.Identifier] = pending;
        }

        // Apply to actual MIDI notes at the current position; do not jump or restart.
        if (!CommitChanges())
        {
            if (previous == 0)
            {
                _octaveEdits.Remove(target.Identifier);
            }
            else
            {
                _octaveEdits[target.Identifier] = previous;
            }

            return;
        }

        OctaveText.Text = Octaves.ToString("+0;-0;0", CultureInfo.CurrentUICulture);
        AuditionStatusText.Text = LocalizationService.Instance["SmartChord_OctaveLive"];
        UpdateTransportControls();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs routedEventArguments) => Close();

    private void ApplyButton_Click(object sender, RoutedEventArgs routedEventArguments) => Commit(false);

    private void OkButton_Click(object sender, RoutedEventArgs routedEventArguments) => Commit(true);

    private bool CommitChanges()
    {
        if (!SavePage())
        {
            return false;
        }

        if (_commit(_pageIndex, _edits, _octaveEdits) is not { } refreshed)
        {
            ValidationText.Text = _saveFailedMessage;
            ValidationText.Visibility = Visibility.Visible;
            return false;
        }

        foreach (var pair in _octaveEdits)
        {
            _appliedOctaves[pair.Key] = _appliedOctaves.GetValueOrDefault(pair.Key) + pair.Value;
        }

        _pages = refreshed;
        _edits.Clear();
        _octaveEdits.Clear();
        OctaveText.Text = Octaves.ToString("+0;-0;0", CultureInfo.CurrentUICulture);
        // Keep the selected cell, navigation and playback cursor; normalize cached page text.
        int selected = _selectedField is null ? -1 : _fields.IndexOf(_selectedField);
        bool restoreFocus = _selectedField?.IsKeyboardFocusWithin == true;
        ShowPage();
        if (selected >= 0 && selected < _fields.Count && _fields[selected].IsEnabled)
        {
            SelectField(_fields[selected]);
            if (restoreFocus)
            {
                _fields[selected].Focus();
                _fields[selected].SelectAll();
            }
        }

        ValidationText.Text = LocalizationService.Instance["SmartChord_Saved"];
        ValidationText.Visibility = Visibility.Visible;
        return true;
    }

    private void Commit(bool close)
    {
        if (!CommitChanges())
        {
            return;
        }

        if (close)
        {
            Close();
        }
        else
        {
            RefreshTarget();
            UpdateTransportControls();
        }
    }
}
