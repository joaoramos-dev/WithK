using WithK.Domain.Protection;

namespace WithK.TestKit;

/// <summary>Foto de um Windows fictício (usuário "u"), para testar proteção sem depender da máquina.</summary>
public static class SyntheticSystem
{
    public const string Profile = @"C:\Users\u";
    public const string Local = @"C:\Users\u\AppData\Local";
    public const string Roaming = @"C:\Users\u\AppData\Roaming";
    public const string Temp = @"C:\Users\u\AppData\Local\Temp";

    public static SystemSnapshot Create() => new()
    {
        Folders = new KnownFolders
        {
            UserProfile = Profile,
            LocalAppData = Local,
            RoamingAppData = Roaming,
            LocalLow = @"C:\Users\u\AppData\LocalLow",
            Temp = Temp,
            Windows = @"C:\Windows",
            ProgramData = @"C:\ProgramData",
            ProgramFiles = [@"C:\Program Files", @"C:\Program Files (x86)"],
            Documents = @"C:\Users\u\Documents",
            Pictures = @"C:\Users\u\Pictures",
            Desktop = @"C:\Users\u\Desktop",
            Videos = @"C:\Users\u\Videos",
            Music = @"C:\Users\u\Music",
            Downloads = @"C:\Users\u\Downloads",
        },
        ProtectedAreas =
        [
            new ProtectedArea(@"C:\pagefile.sys", "Arquivo de paginação."),
            new ProtectedArea(@"C:\$Recycle.Bin", "Lixeira."),
            new ProtectedArea(@"C:\Users\outro", "Perfil de outro usuário."),
        ],
    };
}
