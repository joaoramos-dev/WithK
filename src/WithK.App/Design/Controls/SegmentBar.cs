using System.Windows;
using System.Windows.Media;

namespace WithK.App.Design.Controls;

/// <summary>Barra horizontal com dois trechos sobre um trilho. Decorativa: o valor sempre aparece também em texto.</summary>
public sealed class SegmentBar : FrameworkElement
{
    public static readonly DependencyProperty MaximumProperty = Register(nameof(Maximum), 1d);
    public static readonly DependencyProperty ValueProperty = Register(nameof(Value), 0d);
    public static readonly DependencyProperty SecondaryProperty = Register(nameof(Secondary), 0d);
    public static readonly DependencyProperty TrackProperty = Register<Brush?>(nameof(Track), null);
    public static readonly DependencyProperty FillProperty = Register<Brush?>(nameof(Fill), null);
    public static readonly DependencyProperty SecondaryFillProperty = Register<Brush?>(nameof(SecondaryFill), null);

    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>Trecho que vem depois de <see cref="Value"/>.</summary>
    public double Secondary { get => (double)GetValue(SecondaryProperty); set => SetValue(SecondaryProperty, value); }

    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public Brush? SecondaryFill { get => (Brush?)GetValue(SecondaryFillProperty); set => SetValue(SecondaryFillProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var size = RenderSize;
        var radius = size.Height / 2;
        drawingContext.PushClip(new RectangleGeometry(new Rect(size), radius, radius));
        drawingContext.DrawRectangle(Track, null, new Rect(size));
        var first = WidthOf(Value, size.Width);
        var second = Math.Min(WidthOf(Secondary, size.Width), size.Width - first);
        drawingContext.DrawRectangle(Fill, null, new Rect(0, 0, first, size.Height));
        drawingContext.DrawRectangle(SecondaryFill, null, new Rect(first, 0, second, size.Height));
        drawingContext.Pop();
    }

    /// <summary>Um valor pequeno, mas maior que zero, continua visível.</summary>
    private double WidthOf(double value, double width) =>
        value <= 0 || Maximum <= 0 ? 0 : Math.Clamp(width * value / Maximum, Math.Min(2, width), width);

    private static DependencyProperty Register<T>(string name, T value) =>
        DependencyProperty.Register(name, typeof(T), typeof(SegmentBar), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));
}
