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
        { "yarn", "process:node", L + @"\Yarn\Cache\v6\pacote\a.tgz", L + @"\Yarn\Data\global\a.txt" },
        { "pip", "Python 3.13.1 (64-bit)", L + @"\pip\Cache\http-v2\a\b\c", L + @"\pip\outro\a" },
        { "nuget", "Microsoft .NET SDK 10.0.405 (x64)", L + @"\NuGet\v3-cache\x\a.nupkg", L + @"\NuGet\outro\a.nupkg" },
        { "windows-temp", "", SyntheticSystem.Temp + @"\x\a.tmp", L + @"\Temporario\a.tmp" },
    };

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
