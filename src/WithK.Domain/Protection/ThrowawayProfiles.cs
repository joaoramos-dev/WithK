using System.Text.RegularExpressions;

namespace WithK.Domain.Protection;

/// <summary>
/// Perfis de navegador que o Puppeteer e o Playwright criam em %TEMP% para uma única execução e deveriam apagar ao
/// terminar. O nome é só um dos sinais: quem usa isto também confere o local, os processos abertos e a inatividade.
/// </summary>
public static partial class ThrowawayProfiles
{
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "chrome-headless-shell", "chromium", "msedge", "firefox", "brave", "opera", "vivaldi", "playwright",
    };

    public static bool IsMatch(string folderName) => Pattern().IsMatch(folderName);

    public static bool IsBrowser(string processName) => Browsers.Contains(processName);

    [GeneratedRegex("^(puppeteer_dev_(chrome|firefox)_profile|playwright_(chromium|firefox|webkit)dev_profile)-[A-Za-z0-9]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
