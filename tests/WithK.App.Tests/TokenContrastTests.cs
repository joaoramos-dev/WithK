using System.Windows.Media;

namespace WithK.App.Tests;

/// <summary>WCAG AA: 4,5:1 para texto. Vale para todo par de cores de texto e fundo usado nas telas.</summary>
[Collection("ui")]
public class TokenContrastTests(UiFixture ui)
{
    private static readonly string[] Surfaces = ["Bg", "Surface", "SurfaceRaised", "SurfaceHover"];

    [Theory]
    [InlineData("Text")]
    [InlineData("TextSecondary")]
    [InlineData("TextTertiary")]
    [InlineData("Accent")]
    [InlineData("Success")]
    [InlineData("Warning")]
    [InlineData("Danger")]
    [InlineData("Protected")]
    public Task Text_is_readable_on_every_surface(string text) => ui.Run(() =>
    {
        Assert.All(Surfaces, surface => AssertReadable(text, surface));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Button_label_is_readable() => ui.Run(() =>
    {
        AssertReadable("OnAccent", "AccentFill");
        AssertReadable("OnAccent", "AccentFillHover");
        return Task.CompletedTask;
    });

    private static void AssertReadable(string text, string surface)
    {
        var (a, b) = (Luminance(text), Luminance(surface));
        var ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        Assert.True(ratio >= 4.5, $"{text} sobre {surface}: {ratio:0.00}:1");
    }

    private static double Luminance(string token)
    {
        var c = ((SolidColorBrush)System.Windows.Application.Current.FindResource("Brush." + token)).Color;
        static double Linear(byte v) => v / 255d is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        return (0.2126 * Linear(c.R)) + (0.7152 * Linear(c.G)) + (0.0722 * Linear(c.B));
    }
}
