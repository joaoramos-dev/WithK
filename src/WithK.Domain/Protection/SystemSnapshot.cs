namespace WithK.Domain.Protection;

/// <summary>Pastas conhecidas do Windows e do usuário, resolvidas pelo sistema (nunca escritas à mão). Null quando indisponível.</summary>
public sealed record KnownFolders
{
    public string? UserProfile { get; init; }

    public string? LocalAppData { get; init; }

    public string? RoamingAppData { get; init; }

    public string? LocalLow { get; init; }

    public string? Temp { get; init; }

    public string? Windows { get; init; }

    public string? ProgramData { get; init; }

    public IReadOnlyList<string> ProgramFiles { get; init; } = [];

    public string? Documents { get; init; }

    public string? Pictures { get; init; }

    public string? Desktop { get; init; }

    public string? Videos { get; init; }

    public string? Music { get; init; }

    public string? Downloads { get; init; }

    /// <summary>Raízes de AppData (Local, Roaming, LocalLow), na ordem do mais específico para o mais geral.</summary>
    public IEnumerable<string> AppDataRoots() => new[] { LocalLow, LocalAppData, RoamingAppData }.OfType<string>();

    /// <summary>Pastas de dados pessoais: nunca protegidas aqui, mas marcadas como dados do usuário.</summary>
    public IEnumerable<string> UserDataFolders() => new[] { Documents, Pictures, Desktop, Videos, Music, Downloads }.OfType<string>();
}

/// <summary>Área do sistema que nunca é tocada, com o motivo mostrado ao usuário.</summary>
public sealed record ProtectedArea(string Path, string Reason);

/// <summary>Aplicação registrada em "Programas e Recursos". <see cref="Directory"/> vem de InstallLocation ou é deduzida do ícone/desinstalador.</summary>
public sealed record InstalledApp(string DisplayName, string? Publisher, string? Directory);

/// <summary>Pacote AppX/MSIX do usuário, identificado pelo nome da família (pasta em %LOCALAPPDATA%\Packages).</summary>
public sealed record AppPackage(string FamilyName, string? DataDirectory);

/// <summary>Processo em execução. O caminho do executável é null quando o Windows não permite lê-lo.</summary>
public sealed record RunningProcess(string Name, string? ExecutablePath)
{
    /// <summary>
    /// Verdadeiro se os argumentos puderam ser lidos. Só o que está abaixo é guardado: a linha de comando inteira pode
    /// ter senhas e não sai da leitura.
    /// </summary>
    public bool ArgumentsRead { get; init; }

    /// <summary>Nomes (sem pasta) dos scripts JavaScript nos argumentos, como <c>npm-cli.js</c>.</summary>
    public IReadOnlyList<string> Scripts { get; init; } = [];

    /// <summary>Pasta de perfil informada a um navegador ou aplicação baseada nele.</summary>
    public string? DataDirectory { get; init; }

    /// <summary>
    /// Programa que abriu este navegador, e que ainda está aberto: o pacote Node.js do script dele ou o nome do
    /// processo. Null se não há pasta de perfil ou se não foi possível confirmar.
    /// </summary>
    public string? OpenedBy { get; init; }
}

/// <summary>Pasta sincronizada por um provedor de nuvem (OneDrive, Dropbox…).</summary>
public sealed record SyncRoot(string Provider, string Path);

/// <summary>
/// Foto imutável do sistema, capturada uma vez por análise e só por leitura.
/// <see cref="Gaps"/> lista o que não pôde ser lido: o que é desconhecido nunca é tratado como ausente.
/// </summary>
public sealed record SystemSnapshot
{
    public KnownFolders Folders { get; init; } = new();

    public IReadOnlyList<ProtectedArea> ProtectedAreas { get; init; } = [];

    public IReadOnlyList<InstalledApp> InstalledApps { get; init; } = [];

    /// <summary>
    /// Verdadeiro só se a lista de aplicações e pacotes foi lida sem falhas. Sem isso, uma aplicação que não aparece
    /// não pode ser considerada desinstalada.
    /// </summary>
    public bool InstalledAppsComplete { get; init; }

    public IReadOnlyList<AppPackage> Packages { get; init; } = [];

    public IReadOnlyList<RunningProcess> Processes { get; init; } = [];

    /// <summary>Executáveis de serviços do Windows (ImagePath já expandido).</summary>
    public IReadOnlyList<string> ServiceExecutables { get; init; } = [];

    public IReadOnlyList<SyncRoot> SyncRoots { get; init; } = [];

    public IReadOnlyList<string> Gaps { get; init; } = [];

    public DateTimeOffset CapturedUtc { get; init; }
}
