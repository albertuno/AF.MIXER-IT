using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AF.Mixer.App.Controls;
using AF.Mixer.ViewModels.Editing;

namespace AF.Mixer.App.Views;

/// <summary>Section chord editor: one measure at a time, eight equal subdivisions in each beat.</summary>
public partial class ChordBarWindow : ChromeWindow
{
    private readonly List<TextBox> _fields = [];
    private readonly Dictionary<int, string[]> _edits = [];
    private readonly IReadOnlyList<ChordBarPage> _pages;
    private readonly string _invalidMessage;
    private readonly string _lockedMessage;
    private readonly string _saveFailedMessage;
    private readonly Func<int, IReadOnlyDictionary<int, string[]>, bool> _commit;
    private readonly string _pageFormat;
    private int _pageIndex;

    public ChordBarWindow(string title, string hint, string invalidMessage, string lockedMessage, string saveFailedMessage,
        string pageFormat, IReadOnlyList<ChordBarPage> pages, int selectedPage, Func<int, IReadOnlyDictionary<int, string[]>, bool> commit)
    {
        InitializeComponent();
        Title = title;
        HintText.Text = hint;
        _invalidMessage = invalidMessage;
        _lockedMessage = lockedMessage;
        _saveFailedMessage = saveFailedMessage;
        _commit = commit;
        _pageFormat = pageFormat;
        _pages = pages;
        _pageIndex = Math.Clamp(selectedPage, 0, pages.Count - 1);
        ShowPage();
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
                    Style = (Style)FindResource("TextBox.Field"),
                    TextAlignment = TextAlignment.Center,
                    MinHeight = 38,
                    Margin = new Thickness(3, 0, 3, 0),
                    IsEnabled = page.Slots is not null && slot >= page.FirstSlot && slot < page.EndSlot,
                };
                System.Windows.Automation.AutomationProperties.SetName(field, rowNumber + "." + (column + 1).ToString(CultureInfo.CurrentUICulture));
                cells.Children.Add(field);
                _fields.Add(field);
            }

            line.Children.Add(cells);
            RowsHost.Children.Add(line);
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

    private void OkButton_Click(object sender, RoutedEventArgs routedEventArguments)
    {
        if (!SavePage())
        {
            return;
        }

        // Do not close the window or discard its staged values until the project accepts them.
        if (!_commit(_pageIndex, _edits))
        {
            ValidationText.Text = _saveFailedMessage;
            ValidationText.Visibility = Visibility.Visible;
            return;
        }

        DialogResult = true;
    }
}
