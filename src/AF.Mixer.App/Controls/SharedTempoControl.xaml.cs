using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AF.Mixer.ViewModels;

namespace AF.Mixer.App.Controls;

/// <summary>Two views edit the same actual project tempo. Dragging commits once on release.</summary>
public partial class SharedTempoControl : UserControl
{
    private MainViewModel? _main;
    private bool _sync;
    private bool _dragging;
    private bool _textDirty;

    public SharedTempoControl()
    {
        InitializeComponent();
        Loaded += (_, _) => Connect();
        DataContextChanged += (_, _) => Connect();
        Unloaded += (_, _) => Disconnect();
        TempoSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _dragging = true));
        TempoSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, args) =>
        {
            _dragging = false;
            if (args.Canceled)
            {
                Refresh();
            }
            else
            {
                Apply(TempoSlider.Value);
            }
        }));
    }

    private void Connect()
    {
        if (!IsLoaded)
        {
            return;
        }

        Disconnect();
        _main = DataContext as MainViewModel;
        IsEnabled = _main is not null;
        if (_main is not null)
        {
            PropertyChangedEventManager.AddHandler(_main, TempoChanged, nameof(MainViewModel.TempoText));
        }

        Refresh();
    }

    private void Disconnect()
    {
        if (_main is not null)
        {
            PropertyChangedEventManager.RemoveHandler(_main, TempoChanged, nameof(MainViewModel.TempoText));
        }
        _main = null;
        _dragging = false;
        _textDirty = false;
    }

    private void TempoChanged(object? sender, PropertyChangedEventArgs args) => Refresh();

    private void Refresh()
    {
        if (_main is null || _dragging || _sync)
        {
            return;
        }

        double tempo = _main.CurrentTempo;
        _sync = true;
        try
        {
            TempoSlider.Value = Math.Clamp(tempo, TempoSlider.Minimum, TempoSlider.Maximum);
            if (!_textDirty)
            {
                TempoInput.Text = tempo.ToString("0.##", CultureInfo.CurrentCulture);
            }
        }
        finally
        {
            _sync = false;
        }
    }

    private void Apply(double value)
    {
        if (_main is null || !double.IsFinite(value))
        {
            return;
        }

        _textDirty = false;
        double tempo = Math.Clamp(value, 30, 200);
        _sync = true;
        try
        {
            if (Math.Abs(_main.CurrentTempo - tempo) > 0.001)
            {
                _main.ChangeTempo(tempo);
            }
        }
        finally
        {
            _sync = false;
        }

        Refresh();
    }

    private void TempoSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (_sync || _main is null)
        {
            return;
        }

        _textDirty = false;
        _sync = true;
        try
        {
            TempoInput.Text = args.NewValue.ToString("0", CultureInfo.CurrentCulture);
        }
        finally
        {
            _sync = false;
        }

        // Do not repeatedly rebuild the engine's tempo map during a thumb drag.
        if (!_dragging)
        {
            Apply(args.NewValue);
        }
    }

    private void TempoInput_TextChanged(object sender, TextChangedEventArgs args)
    {
        if (!_sync && _main is not null)
        {
            _textDirty = true;
        }
    }

    private void CommitText()
    {
        if (!_textDirty)
        {
            return;
        }
        _textDirty = false;
        if (double.TryParse(TempoInput.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double tempo)
            && double.IsFinite(tempo))
        {
            Apply(tempo);
        }
        else
        {
            Refresh();
        }
    }

    private void TempoInput_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs args) => CommitText();

    private void TempoInput_PreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter)
        {
            args.Handled = true;
            CommitText();
        }
        else if (args.Key == Key.Escape)
        {
            args.Handled = true;
            _textDirty = false;
            Refresh();
        }
    }
}
