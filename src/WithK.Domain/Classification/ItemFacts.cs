using WithK.Domain.Files;
using WithK.Domain.Protection;

namespace WithK.Domain.Classification;

public enum ItemKind
{
    File,

    /// <summary>Pasta de cache reconhecida, medida arquivo a arquivo.</summary>
    CacheFolder,

    /// <summary>Pasta de primeiro nível em %TEMP%.</summary>
    TemporaryFolder,

    /// <summary>Pasta parada. Só informativa: nunca é selecionável.</summary>
    Folder,
}

/// <summary>O arquivo está aberto por algum processo?</summary>
public enum FileUsage
{
    /// <summary>Não consultado (item composto, sem relevância ou tempo esgotado).</summary>
    NotChecked,

    Free,
    InUse,

    /// <summary>A consulta falhou. Nunca é tratado como livre.</summary>
    Unknown,
}

/// <summary>Fatos observados sobre um item, sem julgamento. Entrada única da classificação e do risco.</summary>
public sealed record ItemFacts
{
    public required string Path { get; init; }

    public required ItemKind Kind { get; init; }

    public required ProtectionVerdict Verdict { get; init; }

    public long SizeBytes { get; init; }

    /// <summary>Tamanho e datas vistos na análise. Null em pastas: cada arquivo delas é conferido à parte.</summary>
    public FileStamp? Stamp { get; init; }

    /// <summary>Atividade mais recente. Data inválida ou futura conta como recente.</summary>
    public required DateTimeOffset ActivityUtc { get; init; }

    /// <summary>
    /// Quando a pasta de primeiro nível em %TEMP% foi criada. Null nos outros itens ou se desconhecida. Só informa há
    /// quanto tempo ela existe; não entra na classificação nem no risco.
    /// </summary>
    public DateTimeOffset? CreatedUtc { get; init; }

    /// <summary>Último acesso, só quando o volume o registra. Serve apenas para aumentar o risco.</summary>
    public DateTimeOffset? LastAccessUtc { get; init; }

    /// <summary>Atividade mais recente da pasta, só quando ela tem outros arquivos além deste.</summary>
    public DateTimeOffset? FolderActivityUtc { get; init; }

    public FileKind FileKind { get; init; }

    /// <summary>Regra do próprio Windows para %TEMP%, e não cache de aplicação.</summary>
    public bool IsTemporaryArea { get; init; }

    /// <summary>Perfil descartável de navegador em %TEMP%, com o uso por processos abertos conferido.</summary>
    public bool IsThrowawayProfile { get; init; }

    /// <summary>Despejos de falhas de uma aplicação, por regra do catálogo.</summary>
    public bool IsDiagnostics { get; init; }

    /// <summary>A regra limita a confiança a moderada.</summary>
    public bool IsReviewFirst { get; init; }

    /// <summary>A aplicação dona está aberta, ou um programa aberto declara usar a pasta.</summary>
    public bool OwnerRunning { get; init; }

    /// <summary>Um programa aberto declara usar a pasta.</summary>
    public bool FolderInUse { get; init; }

    /// <summary>
    /// Programa que abriu o navegador que usa esta pasta, só quando o Windows permitiu confirmar. Serve para informar;
    /// não entra na classificação nem no risco.
    /// </summary>
    public string? OpenedBy { get; init; }

    /// <summary>A regra diz quais são os processos da aplicação. Sem isso, <see cref="OwnerRunning"/> falso não prova que ela está fechada.</summary>
    public bool OwnerProcessesKnown { get; init; }

    public bool InProject { get; init; }

    public bool InDownloads { get; init; }

    /// <summary>Conteúdo idêntico (SHA-256) a outro arquivo que ocupa espaço próprio.</summary>
    public bool IsDuplicate { get; init; }

    /// <summary>A cópia tomada como referência do grupo: não é tratada como excedente.</summary>
    public bool IsReferenceCopy { get; init; }

    public FileUsage Usage { get; init; }

    public bool IsFromCatalog => Verdict.CatalogRuleId is not null;

    public bool IsOrphanCache => Verdict.RuleId == ProtectionRules.OrphanCache;
}
