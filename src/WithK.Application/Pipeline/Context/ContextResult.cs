using WithK.Application.Pipeline.Discovery;
using WithK.Domain.Apps;
using WithK.Domain.Files;
using WithK.Domain.Protection;

namespace WithK.Application.Pipeline.Context;

/// <summary>Arquivo candidato com a decisão de proteção.</summary>
public sealed record AnnotatedFile(FileEntry Entry, ProtectionVerdict Verdict);

/// <summary>
/// Pasta de cache reconhecida por uma regra do catálogo. <see cref="Total"/> é o conteúdo inteiro da pasta e pode
/// incluir arquivos protegidos individualmente: é um limite superior, não o espaço recuperável.
/// </summary>
public sealed record CacheArea(string RuleId, string AppName, string Directory, DirectoryTotal Total);

/// <summary>
/// Sistema, catálogo e política capturados antes da varredura, para que ela já descarte candidatos protegidos.
/// A etapa de contexto refaz a decisão com as pastas de nuvem encontradas.
/// </summary>
public sealed record PreparedContext(SystemSnapshot System, AppRuleCatalog Catalog, ProtectionPolicy Policy)
{
    public bool IsCandidate(FileEntry entry) => !Policy.Evaluate(entry).IsProtected;
}

/// <summary>Resultado da etapa Context Analysis. <see cref="Policy"/> avalia qualquer outro caminho sob a mesma foto do sistema.</summary>
public sealed record ContextResult(
    SystemSnapshot System,
    AppRuleCatalog Catalog,
    ProtectionPolicy Policy,
    IReadOnlyDictionary<string, AnnotatedFile> Files,
    IReadOnlyList<CacheArea> CacheAreas,
    TimeSpan Elapsed)
{
    public int ProtectedCount => Files.Values.Count(f => f.Verdict.IsProtected);

    public int EligibleCount => Files.Count - ProtectedCount;
}
