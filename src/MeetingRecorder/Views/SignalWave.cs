using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MeetingRecorder.Views;

/// <summary>Draws a waveform from recent or saved audio levels.</summary>
internal sealed class SignalWave : Control
{
    /// <summary>Chronological amplitude samples, from zero to one.</summary>
    public IReadOnlyList<double>? Samples {
        get => (IReadOnlyList<double>?)GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (Samples is not { Count: > 0 } samples || ActualWidth < PITCH || ActualHeight < MIN_HEIGHT)
        {
            return;
        }

        var count = Math.Min(samples.Count, (int)(ActualWidth / PITCH));
        var spacing = ActualWidth / count;
        var width = Math.Min(MAX_WIDTH, spacing * FILL);
        var middle = ActualHeight * HALF;
        for (var i = 0; i < count; i++)
        {
            var level = 0d;
            for (var j = i * samples.Count / count; j < (i + 1) * samples.Count / count; j++)
            {
                level = Math.Max(level, samples[j]);
            }
            var height = Math.Max(MIN_HEIGHT, level * ActualHeight);
            var left = (i * spacing) + ((spacing - width) * HALF);
            drawingContext.DrawRoundedRectangle(Foreground, null,
                new Rect(left, middle - (height * HALF), width, height), width * HALF, width * HALF);
        }
    }

    private const double HALF = 0.5;
    private const int PITCH = 4;
    private const double MAX_WIDTH = 4;
    private const double FILL = 0.62;
    private const double MIN_HEIGHT = 2;
    public static DependencyProperty SamplesProperty { get; } = DependencyProperty.Register(
        nameof(Samples), typeof(IReadOnlyList<double>), typeof(SignalWave),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
}
