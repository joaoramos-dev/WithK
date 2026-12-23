using WithK.Domain.Protection;
using WithK.Infrastructure.Apps;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Apps;

/// <summary>Catálogo real (rules/apps) avaliado sobre um sistema fictício: cada regra tem casos de "libera" e "não libera".</summary>
public class CatalogRulesTests
{
    private const string L = SyntheticSystem.Local;
    private const string R = SyntheticSystem.Roaming;
    private const string Teams = L + @"\Packages\MSTeams_8wekyb3d8bbwe";

    /// <summary>Regra, evidência (instalado, processo ou pacote), caminho liberado, caminho vizinho que segue protegido.</summary>
    public static TheoryData<string, string, string, string> Cases => new()
    {
        { "chrome", "Google Chrome", L + @"\Google\Chrome\User Data\Profile 1\Cache\Cache_Data\f_1", L + @"\Google\Chrome\User Data\Profile 1\History" },
        { "edge", "Microsoft Edge", L + @"\Microsoft\Edge\User Data\Default\Code Cache\js\a_0", L + @"\Microsoft\Edge\User Data\Default\Network\Cookies" },
        { "firefox", "Mozilla Firefox (x64 pt-BR)", L + @"\Mozilla\Firefox\Profiles\x.default\cache2\entries\AB", R + @"\Mozilla\Firefox\Profiles\x.default\places.bin" },
        { "discord", "Discord", R + @"\discord\Cache\Cache_Data\f_1", R + @"\discord\Local Storage\leveldb\1.log" },
        { "spotify", "Spotify", L + @"\Spotify\Data\0a\x.file", L + @"\Spotify\Storage\0a\x.file" },
        { "teams", "package:MSTeams_8wekyb3d8bbwe", Teams + @"\LocalCache\Microsoft\MSTeams\EBWebView\Default\Cache\f_1", Teams + @"\LocalState\x" },
        { "vscode", "Microsoft Visual Studio Code (User)", R + @"\Code\CachedExtensionVSIXs\pub.ext-1.0", R + @"\Code\User\snippets\a.txt" },
        { "npm", "Node.js", L + @"\npm-cache\_cacache\content-v2\sha512\aa\bb", L + @"\npm-cache\_logs\a.log" },
        { "opera-gx", "Opera GX Stable 142.0", R + @"\Opera Software\Opera GX Stable\Default\Code Cache\js\a_0", R + @"\Opera Software\Opera GX Stable\Default\Network\Cookies" },
        { "steam", "Steam", L + @"\Steam\htmlcache\Default\Cache\f_1", L + @"\Steam\htmlcache\Default\Network\Cookies" },
        { "battlenet", "Battle.net", L + @"\Battle.net\BrowserCaches\common\Cache\f_1", L + @"\Battle.net\BrowserCaches\common\Network\Cookies" },
        { "ea-app", "EA app", L + @"\Electronic Arts\EA Desktop\CEF\BrowserCache\EADesktop\Code Cache\a", L + @"\Electronic Arts\EA Desktop\CEF\BrowserCache\EADesktop\Cookies" },
        { "epic-games", "Epic Games Launcher", L + @"\Epic Games\EOSOverlay\BrowserCache\19\Default\Cache\f_1", L + @"\Epic Games\EOSOverlay\BrowserCache\19\Default\Cookies" },
        { "riot-client", "Riot Client", R + @"\riot-client-ux\Cache\Cache_Data\f_1", R + @"\riot-client-ux\Network\Cookies" },
        { "mobalytics", "Mobalytics", R + @"\Mobalytics\Code Cache\a", R + @"\Mobalytics\logs\a.log" },
        { "fluxer", "Fluxer", R + @"\fluxer\Code Cache\a", R + @"\fluxer\Local Storage\a" },
        { "overwolf", "Overwolf", L + @"\Overwolf\CefBrowserCache\Default\Code Cache\a", L + @"\Overwolf\CefBrowserCache\Default\Cookies" },
        { "stremio", "Stremio", L + @"\Smart Code ltd\Stremio\cache\QtWebEngine\Default\Cache\f_1", L + @"\Smart Code ltd\Stremio\QtWebEngine\Default\Cookies" },
        { "outlook-novo", "package:Microsoft.OutlookForWindows_8wekyb3d8bbwe", L + @"\Microsoft\Olk\EBWebView\Default\Cache\f_1", L + @"\Microsoft\Olk\Attachments\a.pdf" },
        { "xbox", "package:Microsoft.GamingApp_8wekyb3d8bbwe", L + @"\Packages\Microsoft.GamingApp_8wekyb3d8bbwe\LocalState\EBWebView\Default\Cache\f_1", L + @"\Packages\Microsoft.GamingApp_8wekyb3d8bbwe\LocalState\a" },
        { "spotify-loja", "package:SpotifyAB.SpotifyMusic_zpdnekdrzrea0", L + @"\Packages\SpotifyAB.SpotifyMusic_zpdnekdrzrea0\LocalCache\Spotify\Default\Cache\f_1", L + @"\Packages\SpotifyAB.SpotifyMusic_zpdnekdrzrea0\LocalCache\Spotify\Storage\a" },
        { "amd-shaders", "AMD Software", L + @"\AMD\DxcCache\a.parc", L + @"\AMD\CN\a.txt" },
        { "nvidia-shaders", "NVIDIA Graphics Driver 600.1", L + @"\NVIDIA\DXCache\a.bin", L + @"\NVIDIA\outro\a.bin" },
        { "electron", "Node.js", L + @"\electron\Cache\0a\electron.zip", L + @"\electron\outro\a.zip" },
        { "overwolf-falhas", "Overwolf", L + @"\Overwolf\CrashDumps\a.dmp", L + @"\Overwolf\Log\a.log" },
        { "vscode-navegador", "Microsoft Visual Studio Code (User)", R + @"\Code\Partitions\vscode-browser\Cache\f_1", R + @"\Code\Partitions\vscode-browser\Network\Cookies" },
        { "vscode-falhas", "Microsoft Visual Studio Code (User)", R + @"\Code\Crashpad\reports\a.dmp", R + @"\Code\Crashpad\settings.dat" },
        { "pip", "Python 3.13.1 (64-bit)", L + @"\pip\Cache\http-v2\a\b\c", L + @"\pip\outro\a" },
        { "nuget", "Microsoft .NET SDK 10.0.405 (x64)", L + @"\NuGet\v3-cache\x\a.nupkg", L + @"\NuGet\outro\a.nupkg" },
        { "windows-temp", "", SyntheticSystem.Temp + @"\x\a.tmp", L + @"\Temporario\a.tmp" },
    };

    /// <summary>
    /// O Yarn 1 guarda pacotes extraídos e considera íntegro qualquer um que ainda tenha o package.json, que é um tipo
    /// protegido: tirar o resto deixaria pacotes quebrados em uso. O mesmo vale para o _npx.
    /// </summary>
    [Theory]
    [InlineData(L + @"\Yarn\Cache\v6\npm-pacote\node_modules\pacote\index.js")]
    [InlineData(L + @"\npm-cache\_npx\0a\node_modules\pacote\index.js")]
    [InlineData(L + @"\uv\cache\archive-v0\a\pacote\a.py")]
    public void Caches_that_break_when_partly_removed_stay_protected(string path) =>
        Assert.True(new ProtectionPolicy(With("Node.js"), new JsonAppRuleSource().Load()).Evaluate(path, FileAttributes.Normal).IsProtected);

    [Fact]
    public void Rules_added_after_the_first_version_start_with_review()
    {
        string[] first = ["chrome", "discord", "edge", "firefox", "npm", "nuget", "pip", "spotify", "teams", "vscode", "windows-temp"];
        Assert.All(new JsonAppRuleSource().Load().Rules, r => Assert.Equal(!first.Contains(r.Id), r.ReviewFirst));
    }

    [Fact]
    public void Npm_is_running_only_when_the_process_is_npm()
    {
        var npm = new JsonAppRuleSource().Load().Rules.Single(r => r.Id == "npm");
        bool Running(RunningProcess p) => npm.IsRunning(SyntheticSystem.Create() with { Processes = [p] });

        Assert.False(Running(new RunningProcess("node", null) { ArgumentsRead = true, Scripts = ["servidor.js"] }));
        Assert.False(Running(new RunningProcess("node", null) { ArgumentsRead = true }));
        Assert.True(Running(new RunningProcess("node", null) { ArgumentsRead = true, Scripts = ["npm-cli.js"] }));
        // Sem ler os argumentos, não dá para dizer que não é o npm.
        Assert.True(Running(new RunningProcess("node", null)));
    }

    private static SystemSnapshot With(string evidence)
    {
        var system = SyntheticSystem.Create();
        return evidence.Split(':') switch
        {
            [""] => system,
            ["package", var p] => system with { Packages = [new AppPackage(p, null)] },
            ["process", var p] => system with { Processes = [new RunningProcess(p, null)] },
            _ => system with { InstalledApps = [new InstalledApp(evidence, null, null)] },
        };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Rule_releases_only_its_cache(string id, string evidence, string released, string kept)
    {
        var catalog = new JsonAppRuleSource().Load();
        var policy = new ProtectionPolicy(With(evidence), catalog);

        Assert.Contains(policy.RecognizedRules, r => r.Id == id);
        var v = policy.Evaluate(released, FileAttributes.Normal);
        Assert.False(v.IsProtected, $"{released}: {v}");
        Assert.Equal(catalog.Rules.Single(r => r.Id == id).Name, v.OwnerApp);
        Assert.True(policy.Evaluate(kept, FileAttributes.Normal).IsProtected, kept);
        if (evidence.Length > 0)
            Assert.True(new ProtectionPolicy(SyntheticSystem.Create(), catalog).Evaluate(released, FileAttributes.Normal).IsProtected);
    }

    [Fact]
    public void Shipped_catalog_is_valid_and_fully_covered()
    {
        var catalog = new JsonAppRuleSource().Load();
        Assert.True(catalog.Rejected.Count == 0, string.Join('\n', catalog.Rejected.Select(r => $"{r.Source}: {string.Join("; ", r.Errors)}")));
        Assert.Equal(Cases.Select(c => (string)c[0]).Order(), catalog.Rules.Select(r => r.Id).Order());
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"id":"a","name":"A","version":1,"match":{"installed":["A"]},"caches":["%APPDATA%\\A\\Cache"]}""")]
    [InlineData("""{"id":"a","name":"A","version":1,"match":{"installed":["A"]},"caches":["%APPDATA%\\A\\Cache"],"neverTouch":[],"neverTuch":["x"]}""")]
    [InlineData("""{"id":"a","name":"A","version":1,"match":{"installed":["A"]},"caches":["%APPDATA%"],"neverTouch":[]}""")]
    [InlineData("""{"id":"a","name":"A","version":1,"match":{"installed":["A"]},"caches":[null],"neverTouch":[]}""")]
    [InlineData("""{"id":"a","name":"A","version":1,"match":{"installed":[null]},"caches":["%APPDATA%\\A\\Cache"],"neverTouch":[]}""")]
    public void Bad_files_are_rejected_without_affecting_others(string json)
    {
        using var s = new SandboxBuilder();
        File.WriteAllText(s.PathOf("ruim.json"), json);
        File.WriteAllText(s.PathOf("boa.json"), """{"id":"b","name":"B","version":1,"match":{"installed":["B"]},"caches":["%APPDATA%\\B\\Cache"],"neverTouch":[]}""");

        var catalog = new JsonAppRuleSource(s.Root).Load();

        Assert.Equal("b", Assert.Single(catalog.Rules).Id);
        Assert.Equal("ruim.json", Assert.Single(catalog.Rejected).Source);
    }

    [Fact]
    public void Missing_catalog_releases_nothing()
    {
        using var s = new SandboxBuilder();
        var catalog = new JsonAppRuleSource(s.PathOf("nao-existe")).Load();
        Assert.Empty(catalog.Rules);
        Assert.Single(catalog.Rejected);
    }
}
