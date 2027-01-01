using System.Collections;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AF.Mixer.Model;
using AF.Mixer.ViewModels;
using AF.Mixer.ViewModels.Editing;

namespace AF.Mixer.App.Controls;

/// <summary>Global chord lane synchronized with the arrangement timeline.</summary>
public sealed class ChordLaneView : TimelineElementBase
{
    public static readonly DependencyProperty ChordTrackProperty = DependencyProperty.Register(
        nameof(ChordTrack), typeof(IReadOnlyList<SongChord>), typeof(ChordLaneView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ActiveChordRegionStartProperty = DependencyProperty.Register(
        nameof(ActiveChordRegionStart), typeof(double), typeof(ChordLaneView),
        new FrameworkPropertyMetadata(-1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SectionsProperty = DependencyProperty.Register(
        nameof(Sections), typeof(IEnumerable), typeof(ChordLaneView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSectionsChanged));

    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(ChordLaneView),
        new FrameworkPropertyMetadata(Brushes.Goldenrod, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<SongChord>? ChordTrack
    {
        get => (IReadOnlyList<SongChord>?)GetValue(ChordTrackProperty);
        set => SetValue(ChordTrackProperty, value);
    }

    public double ActiveChordRegionStart
    {
        get => (double)GetValue(ActiveChordRegionStartProperty);
        set => SetValue(ActiveChordRegionStartProperty, value);
    }

    public IEnumerable? Sections
    {
        get => (IEnumerable?)GetValue(SectionsProperty);
        set => SetValue(SectionsProperty, value);
    }

    private static void OnSectionsChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs changeArguments)
        => ((ChordLaneView)dependencyObject).ObserveItems(changeArguments.NewValue as IEnumerable);

    public Brush AccentBrush
    {
        get => (Brush)GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public event EventHandler<double>? ContextMenuRequestedAtBeat;
    public event EventHandler<double>? EditRequestedAtBeat;

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        drawingContext.DrawRectangle(Background, null, new Rect(0, 0, ActualWidth, ActualHeight));
        DrawBeatGrid(drawingContext, 0, ActualHeight);
        IReadOnlyList<SongChord>? chords = ChordTrack;
        if (chords is null || ActualHeight < 8)
        {
            return;
        }

        Pen ordinary = CreateFrozenPen(WithOpacity(AccentBrush, 0.65), 1);
        Pen active = CreateFrozenPen(AccentBrush, 2);
        Brush fill = WithOpacity(AccentBrush, 0.17);
        Brush activeFill = WithOpacity(AccentBrush, 0.42);
        MeterMap meter = EffectiveMeter;
        (double firstBeat, double lastBeat) = VisibleBeatRange();
        List<SectionViewModel> sections = Sections is null ? [] : [.. Sections.OfType<SectionViewModel>()
            .Where(section => section.LengthBeats > 0 && double.IsFinite(section.StartBeat + section.LengthBeats))
            .OrderBy(section => section.StartBeat)];
        foreach (SectionViewModel section in sections)
        {
            DrawRegion(section.StartBeat, section.StartBeat + section.LengthBeats);
        }

        // Without a named section, use measure blocks, excluding the regions already drawn.
        int firstBar = Math.Max(0, meter.BarAtBeat(Math.Max(0, firstBeat)));
        for (int bar = firstBar; bar < int.MaxValue; bar++)
        {
            double start = meter.BarStartBeat(bar);
            double end = meter.BarStartBeat(bar + 1);
            if (start >= lastBeat || end <= start)
            {
                break;
            }

            double cursor = start;
            foreach (SectionViewModel section in sections)
            {
                double sectionEnd = section.StartBeat + section.LengthBeats;
                if (sectionEnd <= cursor)
                {
                    continue;
                }

                if (section.StartBeat >= end)
                {
                    break;
                }

                if (section.StartBeat > cursor)
                {
                    DrawRegion(cursor, section.StartBeat);
                }

                cursor = Math.Max(cursor, sectionEnd);
                if (cursor >= end)
                {
                    break;
                }
            }

            if (cursor < end)
            {
                DrawRegion(cursor, end);
            }
        }

        void DrawRegion(double start, double end)
        {
            if (end <= firstBeat || start >= lastBeat || end <= start)
            {
                return;
            }

            SongChord? firstChord = chords.FirstOrDefault(chord => chord.StartBeat < end && chord.StartBeat + chord.LengthBeats > start);
            if (firstChord is null)
            {
                return;
            }

            // Only the first chord in the region is drawn, at its actual musical position
            // and duration. The rest of the lane remains an editable hit target.
            double chordStart = Math.Max(start, firstChord.StartBeat);
            double chordEnd = Math.Min(end, firstChord.StartBeat + firstChord.LengthBeats);
            double originalLeft = BeatToPixel(chordStart);
            double left = Math.Max(0, originalLeft);
            double right = Math.Min(ActualWidth, BeatToPixel(chordEnd));
            double width = right - left;
            if (width <= 0)
            {
                return;
            }

            bool isActive = Math.Abs(start - ActiveChordRegionStart) < 1e-7;
            if (width > 3)
            {
                Rect block = new(left + 1, 3, width - 2, ActualHeight - 6);
                drawingContext.DrawRoundedRectangle(isActive ? activeFill : fill,
                    isActive ? active : ordinary, block, 3, 3);
            }
            else
            {
                // Very short subdivisions remain visible without widening their duration.
                drawingContext.DrawRectangle(AccentBrush, null, new Rect(left, 3, width, ActualHeight - 6));
            }

            if (originalLeft < -0.5)
            {
                return;
            }

            string symbol = SmartChordTrack.Symbol(firstChord);
            FormattedText label = CreateLabel(symbol, TextBrush, LabelFontSize, FontWeights.SemiBold);
            double textLeft = left + 5;
            double textWidth = Math.Min(92, right - textLeft - 4);
            // If the actual chord is too narrow, put the symbol immediately beside it
            // when space permits. Never extend the yellow block to accommodate text.
            double outsideLeft = right + 4;
            double outsideWidth = Math.Min(92, Math.Min(ActualWidth, BeatToPixel(end)) - outsideLeft - 2);
            if (label.Width > textWidth && outsideWidth >= Math.Max(8, Math.Min(92, label.Width)))
            {
                textLeft = outsideLeft;
                textWidth = outsideWidth;
            }

            if (textWidth < 8)
            {
                return;
            }

            if (label.Width > textWidth)
            {
                label = CreateLabel(symbol, TextBrush, Math.Max(8, LabelFontSize * textWidth / label.Width), FontWeights.SemiBold);
            }

            label.MaxTextWidth = textWidth;
            label.MaxLineCount = 1;
            label.Trimming = TextTrimming.CharacterEllipsis;
            drawingContext.DrawText(label, new Point(textLeft, (ActualHeight - label.Height) / 2));
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ClickCount == 2)
        {
            EditRequestedAtBeat?.Invoke(this, Math.Max(0, PixelToBeat(e.GetPosition(this).X)));
            e.Handled = true;
        }
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        ContextMenuRequestedAtBeat?.Invoke(this, Math.Max(0, PixelToBeat(e.GetPosition(this).X)));
        e.Handled = true;
    }
}
