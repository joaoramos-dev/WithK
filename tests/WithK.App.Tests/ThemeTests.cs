using System.Windows;
using System.Windows.Media;
using WithK.App.Design;

namespace WithK.App.Tests;

[Collection("ui")]
public class ThemeTests(UiFixture ui)
{
    [Fact]
    public Task High_contrast_uses_the_colors_chosen_in_windows() => ui.Run(() =>
    {
        var resources = new ResourceDictionary();
        Theme.Apply(resources, highContrast: true, animations: true);
        Assert.Equal(SystemColors.WindowColor, ((SolidColorBrush)resources["Brush.Bg"]).Color);
        Assert.Equal(SystemColors.WindowTextColor, ((SolidColorBrush)resources["Brush.TextTertiary"]).Color);
        // Nenhuma cor do tema escuro pode sobrar em um pincel.
        var dark = new ResourceDictionary();
        Theme.Apply(dark, highContrast: false, animations: true);
        var brushes = dark.MergedDictionaries[0].Keys.OfType<string>().Where(k => k.StartsWith("Brush.", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(brushes);
        Assert.All(brushes, k => Assert.True(resources.MergedDictionaries[1].Contains(k), k));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Animations_follow_the_windows_setting() => ui.Run(() =>
    {
        var on = new ResourceDictionary();
        Theme.Apply(on, highContrast: false, animations: true);
        Assert.True(((Duration)on["Motion.Fast"]).TimeSpan > TimeSpan.Zero);
        var off = new ResourceDictionary();
        Theme.Apply(off, highContrast: false, animations: false);
        Assert.Equal(TimeSpan.Zero, ((Duration)off["Motion.Fast"]).TimeSpan);
        return Task.CompletedTask;
    });
}
