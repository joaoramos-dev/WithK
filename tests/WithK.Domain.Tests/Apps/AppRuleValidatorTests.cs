using WithK.Domain.Apps;

namespace WithK.Domain.Tests.Apps;

public class AppRuleValidatorTests
{
    private static readonly AppMatch Os = new() { Os = true };

    private static AppRuleDefinition Rule(string[] caches, string[]? neverTouch = null, AppMatch? match = null) =>
        new("id", "Nome", 1, match ?? new AppMatch { Installed = ["Nome"] }, caches, neverTouch ?? [], "id.json");

    [Fact]
    public void Script_needs_a_process_and_a_name()
    {
        string[] caches = [@"%LOCALAPPDATA%\A\Cache"];
        Assert.NotNull(AppRuleValidator.Validate(Rule(caches, match: new AppMatch { Processes = ["node"], Scripts = ["a.js"] })).Rule);
        Assert.Null(AppRuleValidator.Validate(Rule(caches, match: new AppMatch { Installed = ["A"], Scripts = ["a.js"] })).Rule);
        Assert.Null(AppRuleValidator.Validate(Rule(caches, match: new AppMatch { Processes = ["node"], Scripts = [" "] })).Rule);
    }

    [Fact]
    public void Precise_rule_is_accepted()
    {
        var (rule, errors) = AppRuleValidator.Validate(Rule([@"%LOCALAPPDATA%\A\User Data\*\Cache"], [@"%LOCALAPPDATA%\A\User Data\*\Extensions"]));
        Assert.Empty(errors);
        Assert.NotNull(rule);
    }

    [Theory]
    [InlineData("%LOCALAPPDATA%")]
    [InlineData(@"%LOCALAPPDATA%\App")]
    [InlineData(@"%LOCALAPPDATA%\*\Cache")]
    [InlineData(@"%LOCALAPPDATA%\App\*")]
    [InlineData(@"%LOCALAPPDATA%\App\**\Cache")]
    [InlineData(@"%LOCALAPPDATA%\App\Ca*")]
    [InlineData(@"%LOCALAPPDATA%\App\..\Cache")]
    [InlineData(@"%LOCALAPPDATA%\App\Cache:x")]
    [InlineData(@"%LOCALAPPDATA%\App\%TEMP%")]
    [InlineData(@"%USERPROFILE%\Documents\Cache")]
    [InlineData(@"%WINDIR%\Temp")]
    [InlineData(@"C:\Users\u\AppData\Local\App\Cache")]
    [InlineData(@"%APPDATA%\App\Local Storage")]
    [InlineData(@"%APPDATA%\App\extensions\Cache")]
    [InlineData("%TEMP%")]
    [InlineData("")]
    public void Dangerous_cache_patterns_are_rejected(string pattern)
    {
        var (rule, errors) = AppRuleValidator.Validate(Rule([pattern]));
        Assert.Null(rule);
        Assert.NotEmpty(errors);
    }

    [Theory]
    [InlineData(@"%APPDATA%\App\Cache", @"%APPDATA%\App\Cache\Fixos")]
    [InlineData(@"%APPDATA%\App\Dados\Cache", @"%APPDATA%\App\Dados")]
    [InlineData(@"%APPDATA%\App\*\Cache", @"%APPDATA%\App\Perfil")]
    public void Cache_overlapping_never_touch_is_rejected(string cache, string neverTouch) =>
        Assert.Null(AppRuleValidator.Validate(Rule([cache], [neverTouch])).Rule);

    [Fact]
    public void Match_must_identify_an_application()
    {
        string[] caches = [@"%APPDATA%\App\Cache"];
        Assert.Null(AppRuleValidator.Validate(Rule(caches, match: new AppMatch())).Rule);
        Assert.Null(AppRuleValidator.Validate(Rule(caches, match: new AppMatch { Installed = [""] })).Rule);
        Assert.Null(AppRuleValidator.Validate(Rule(caches, match: new AppMatch { Processes = ["ok", " "] })).Rule);
    }

    [Fact]
    public void System_rule_only_covers_temp()
    {
        Assert.NotNull(AppRuleValidator.Validate(Rule(["%TEMP%"], match: Os)).Rule);
        Assert.Null(AppRuleValidator.Validate(Rule([@"%APPDATA%\App\Cache"], match: Os)).Rule);
    }

    [Fact]
    public void Catalog_keeps_valid_rules_and_reports_the_rest()
    {
        var ok = Rule([@"%APPDATA%\App\Cache"]);
        var catalog = AppRuleCatalog.FromDefinitions([ok, ok, Rule(["%APPDATA%"]) with { Id = "ruim" }]);
        Assert.Single(catalog.Rules);
        Assert.Equal(["id", "ruim"], catalog.Rejected.Select(r => r.Id));
        Assert.All(catalog.Rejected, r => Assert.NotEmpty(r.Errors));
    }
}
