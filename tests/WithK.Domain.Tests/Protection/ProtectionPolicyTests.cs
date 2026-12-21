using WithK.Domain.Apps;
using WithK.Domain.Files;
using WithK.Domain.Protection;
using WithK.TestKit;
using static WithK.TestKit.SyntheticSystem;

namespace WithK.Domain.Tests.Protection;

public class ProtectionPolicyTests
{
    private static readonly AppRuleCatalog Catalog = AppRuleCatalog.FromDefinitions(
    [
        new AppRuleDefinition("app", "App", 1, new AppMatch { Installed = ["App"], Processes = ["app"] },
            [@"%APPDATA%\App\Cache", @"%LOCALAPPDATA%\App\*\Cache"], [@"%APPDATA%\App\Dados"], "app.json"),
        new AppRuleDefinition("temp", "Temporários", 1, new AppMatch { Os = true }, ["%TEMP%"], [], "temp.json"),
    ]);

    private static readonly InstalledApp App = new("App 2.0", "Fabricante", null);

    private static ProtectionVerdict Evaluate(string path, SystemSnapshot? system = null, FileAttributes attributes = FileAttributes.Normal) =>
        new ProtectionPolicy(system ?? Create() with { InstalledApps = [App] }, Catalog).Evaluate(path, attributes);

    private static void AssertProtected(string rule, ProtectionVerdict v)
    {
        Assert.True(v.IsProtected, $"Deveria estar protegido: {v}");
        Assert.Equal(rule, v.RuleId);
        Assert.NotEmpty(v.Reason);
    }

    [Theory]
    [InlineData(@"C:\Windows\Temp\a.tmp")]
    [InlineData(@"c:\windows\a.log")]
    [InlineData(@"C:\Program Files\X\a.txt")]
    [InlineData(@"C:\Program Files (x86)\X\a.txt")]
    [InlineData(@"C:\ProgramData\X\a.txt")]
    [InlineData(@"C:\pagefile.sys")]
    [InlineData(@"C:\$Recycle.Bin\x\a.txt")]
    [InlineData(@"C:\Users\outro\Documents\a.txt")]
    public void System_areas_are_protected(string path) => AssertProtected(ProtectionRules.SystemArea, Evaluate(path));

    [Fact]
    public void Similar_names_are_not_system_areas() => Assert.False(Evaluate(@"C:\Windows2\a.txt").IsProtected);

    [Fact]
    public void System_attribute_is_protected() =>
        AssertProtected(ProtectionRules.SystemFile, Evaluate(@"D:\a.txt", attributes: FileAttributes.System | FileAttributes.Hidden));

    [Fact]
    public void Placeholders_and_sync_folders_are_protected()
    {
        AssertProtected(ProtectionRules.SyncFolder, Evaluate(@"D:\a.txt", attributes: FileAttributes.Offline));
        AssertProtected(ProtectionRules.SyncFolder, Evaluate(@"D:\a.txt", attributes: (FileAttributes)0x400000));
        var system = Create() with { SyncRoots = [new SyncRoot("OneDrive", @"C:\Users\u\OneDrive")] };
        AssertProtected(ProtectionRules.SyncFolder, Evaluate(@"C:\Users\u\OneDrive\foto.jpg", system));
    }

    [Fact]
    public void Installed_app_folder_is_protected_with_owner()
    {
        var system = Create() with { InstalledApps = [new InstalledApp("Jogo", null, @"D:\Jogos\Jogo\")] };
        var v = Evaluate(@"D:\Jogos\Jogo\dados\mapa.pak", system);
        AssertProtected(ProtectionRules.InstalledApp, v);
        Assert.Equal("Jogo", v.OwnerApp);
        Assert.False(Evaluate(@"D:\Jogos\Jogo2\mapa.pak", system).IsProtected);
    }

    [Theory]
    [InlineData(@"D:\")]
    [InlineData(Profile)]
    [InlineData(@"C:\Users")]
    [InlineData(Local)]
    [InlineData(Local + @"\Programs")]
    [InlineData(@"C:\Users\u\Downloads")]
    [InlineData(@"..\relativo")]
    public void Broad_or_invalid_install_location_is_ignored(string location)
    {
        var system = Create() with { InstalledApps = [new InstalledApp("Malformado", null, location)] };
        Assert.False(Evaluate(@"C:\Users\u\Downloads\a.zip", system).IsProtected);
        Assert.False(Evaluate(@"D:\a.zip", system).IsProtected);
    }

    [Fact]
    public void Folder_of_running_process_and_service_is_protected()
    {
        var system = Create() with
        {
            Processes = [new RunningProcess("ferramenta", @"D:\Ferramentas\f\ferramenta.exe"), new RunningProcess("oculto", null)],
            ServiceExecutables = [@"D:\Servico\bin\s.exe"],
        };
        AssertProtected(ProtectionRules.RunningApp, Evaluate(@"D:\Ferramentas\f\recursos\a.bin", system));
        AssertProtected(ProtectionRules.RunningApp, Evaluate(@"D:\Servico\bin\a.bin", system));
        Assert.False(Evaluate(@"D:\Ferramentas\outra\a.bin", system).IsProtected);
    }

    [Fact]
    public void Process_running_from_a_personal_folder_protects_only_itself()
    {
        var system = Create() with { Processes = [new RunningProcess("setup", @"C:\Users\u\Downloads\setup.exe")] };
        AssertProtected(ProtectionRules.RunningApp, Evaluate(@"C:\Users\u\Downloads\setup.exe", system));
        Assert.False(Evaluate(@"C:\Users\u\Downloads\filme.mkv", system).IsProtected);
    }

    [Theory]
    [InlineData("a.dll")]
    [InlineData("a.EXE")]
    [InlineData("a.sqlite")]
    [InlineData("a.pst")]
    [InlineData("a.kdbx")]
    [InlineData("a.pem")]
    [InlineData("a.json")]
    [InlineData("a.ini")]
    public void Sensitive_types_are_protected_anywhere(string name)
    {
        AssertProtected(ProtectionRules.SensitiveType, Evaluate($@"C:\Users\u\Downloads\{name}"));
        AssertProtected(ProtectionRules.SensitiveType, Evaluate($@"{Roaming}\App\Cache\{name}"));
        AssertProtected(ProtectionRules.SensitiveType, Evaluate($@"{Temp}\{name}"));
    }

    [Theory]
    [InlineData(@"\App\Cache\Login Data")]
    [InlineData(@"\App\Cache\Local Storage\x")]
    [InlineData(@"\App\Cache\cookies")]
    [InlineData(@"\Outro\Extensions\x\a.png")]
    public void Persistent_names_beat_a_verified_cache(string relative) =>
        AssertProtected(ProtectionRules.PersistentAppData, Evaluate(Roaming + relative));

    [Fact]
    public void Never_touch_applies_even_if_the_app_is_not_recognized()
    {
        AssertProtected(ProtectionRules.AppNeverTouch, Evaluate(Roaming + @"\App\Dados\a.bin"));
        AssertProtected(ProtectionRules.AppNeverTouch, Evaluate(Roaming + @"\App\Dados\a.bin", Create()));
    }

    [Fact]
    public void Verified_cache_is_eligible_with_owner()
    {
        var v = Evaluate(Roaming + @"\App\Cache\f_0001");
        Assert.False(v.IsProtected);
        Assert.Equal((ProtectionRules.VerifiedCache, "App"), (v.RuleId, v.OwnerApp));
        Assert.False(Evaluate(Local + @"\App\perfil1\Cache\f_0001").IsProtected);
    }

    [Theory]
    [InlineData(Roaming + @"\App\Cache")]
    [InlineData(Roaming + @"\App")]
    [InlineData(Roaming + @"\App\Cache2\f")]
    [InlineData(Local + @"\App\Cache\f")]
    [InlineData(Local + @"\App\a\b\Cache\f")]
    [InlineData(Local + @"\Desconhecido\Cache\f")]
    [InlineData(@"C:\Users\u\AppData\LocalLow\X\f")]
    public void Without_a_verified_rule_appdata_stays_protected(string path) =>
        AssertProtected(ProtectionRules.AppDataDefault, Evaluate(path));

    [Fact]
    public void Unrecognized_app_releases_nothing()
    {
        AssertProtected(ProtectionRules.AppDataDefault, Evaluate(Roaming + @"\App\Cache\f_0001", Create()));
        // Em execução também conta como reconhecida.
        Assert.False(Evaluate(Roaming + @"\App\Cache\f_0001", Create() with { Processes = [new RunningProcess("app", null)] }).IsProtected);
    }

    [Theory]
    [InlineData(Local)]
    [InlineData(Profile)]
    [InlineData(@"D:\")]
    [InlineData(@"C:\Users\u\Documents")]
    public void Temp_pointing_to_an_ordinary_folder_releases_nothing(string temp)
    {
        var system = Create() with { Folders = Create().Folders with { Temp = temp } };
        AssertProtected(ProtectionRules.AppDataDefault, Evaluate(Local + @"\Desconhecido\f", system));
        Assert.NotEqual(ProtectionRules.VerifiedCache, Evaluate(@"C:\Users\u\Documents\f.txt", system).RuleId);
        Assert.NotEqual(ProtectionRules.VerifiedCache, Evaluate(@"D:\f.txt", system).RuleId);
    }

    [Fact]
    public void Personal_folders_are_marked_as_user_data()
    {
        var v = Evaluate(@"C:\Users\u\Pictures\f.jpg");
        Assert.False(v.IsProtected);
        Assert.True(v.IsUserData);
        Assert.False(Evaluate(@"D:\f.jpg").IsUserData);
    }

    [Theory]
    [InlineData(Roaming + @"\App\Cache\..\Dados\a")]
    [InlineData(Roaming + @"\App\Cache\a:fluxo")]
    [InlineData(Roaming + @"\App\Cache\NUL")]
    [InlineData(@"\\.\C:\a.txt")]
    public void Unsafe_paths_are_protected(string path) => AssertProtected(ProtectionRules.PathSafety, Evaluate(path));

    /// <summary>
    /// Propriedade: se um único sinal de proteção existe, o resultado é protegido, qualquer que seja a pasta,
    /// inclusive dentro de um cache verificado.
    /// </summary>
    [Fact]
    public void Any_protection_signal_wins_over_any_location()
    {
        var policy = new ProtectionPolicy(Create() with { InstalledApps = [App] }, Catalog);
        var random = new Random(20261221);
        string[] bases = [Roaming + @"\App\Cache", Local + @"\App\p\Cache", Temp, @"C:\Users\u\Downloads", @"D:\dados", Local + @"\Outro"];
        string[] plain = ["a", "sub", "f_0001", "Cache", "dados novos"];
        string[] unsafeSegments = ["..", "NUL", "x:y", "fim."];
        var extensions = SensitiveNames.BinaryExtensions.Concat(SensitiveNames.DataExtensions)
            .Concat(SensitiveNames.CredentialExtensions).Concat(SensitiveNames.ConfigExtensions).ToArray();
        var persistent = SensitiveNames.PersistentNames.ToArray();
        T Pick<T>(IReadOnlyList<T> items) => items[random.Next(items.Count)];

        for (var i = 0; i < 20_000; i++)
        {
            var root = Pick(bases);
            var segments = Enumerable.Range(0, random.Next(1, 5)).Select(_ => Pick(plain)).ToList();
            var attributes = FileAttributes.Normal;
            var inAppData = root.StartsWith(@"C:\Users\u\AppData", StringComparison.Ordinal);
            switch (random.Next(inAppData ? 5 : 4))
            {
                case 0:
                    segments[^1] += Pick(extensions);
                    break;
                case 1:
                    segments.Insert(random.Next(segments.Count), Pick(unsafeSegments));
                    break;
                case 2:
                    attributes = FileAttributes.System;
                    break;
                case 3:
                    attributes = FileAttributes.Offline;
                    break;
                default:
                    segments.Insert(random.Next(segments.Count + 1), Pick(persistent));
                    break;
            }
            var path = root + @"\" + string.Join('\\', segments);
            var v = policy.Evaluate(path, attributes);
            Assert.True(v.IsProtected, $"{path} ({attributes}): {v}");
        }
    }

    [Fact]
    public void Cache_of_a_missing_app_is_released_only_when_the_app_list_is_complete()
    {
        var complete = Create() with { InstalledAppsComplete = true };
        var v = Evaluate(Roaming + @"\App\Cache\f", complete);
        Assert.False(v.IsProtected);
        Assert.Equal((ProtectionRules.OrphanCache, "app"), (v.RuleId, v.CatalogRuleId));
        AssertProtected(ProtectionRules.AppDataDefault, Evaluate(Roaming + @"\App\Cache\f", Create()));
        // As demais proteções continuam vencendo.
        AssertProtected(ProtectionRules.PersistentAppData, Evaluate(Roaming + @"\App\Cache\Login Data", complete));
        AssertProtected(ProtectionRules.SensitiveType, Evaluate(Roaming + @"\App\Cache\a.db", complete));
        AssertProtected(ProtectionRules.AppNeverTouch, Evaluate(Roaming + @"\App\Dados\f", complete));
        AssertProtected(ProtectionRules.AppDataDefault, Evaluate(Roaming + @"\Desconhecido\Cache\f", complete));
    }
}
