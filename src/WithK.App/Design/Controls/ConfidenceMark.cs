using System.Windows;
using System.Windows.Media;

namespace WithK.App.Design.Controls;

/// <summary>Três traços crescentes: a confiança se lê pela forma, e não só pela cor. O texto fica ao lado.</summary>
public sealed class ConfidenceMark : FrameworkElement
{
    private const double BarWidth = 3, Gap = 2;

    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(int), typeof(ConfidenceMark), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(ConfidenceMark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EmptyFillProperty = DependencyProperty.Register(
        nameof(EmptyFill), typeof(Brush), typeof(ConfidenceMark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>De 1 (baixa) a 3 (alta).</summary>
    public int Level { get => (int)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public Brush? EmptyFill { get => (Brush?)GetValue(EmptyFillProperty); set => SetValue(EmptyFillProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new((3 * BarWidth) + (2 * Gap), 11);

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        for (var i = 0; i < 3; i++)
        {
            var height = 5 + (i * 3);
            drawingContext.DrawRoundedRectangle(i < Level ? Fill : EmptyFill, null, new Rect(i * (BarWidth + Gap), 11 - height, BarWidth, height), 1, 1);
        }
    }
}
