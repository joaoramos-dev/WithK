namespace WithK.Domain.Classification;

/// <summary>Categorias da especificação (§3.2).</summary>
public enum ItemCategory
{
    Temporary,
    Cache,
    Orphan,
    Residue,
    Duplicate,
    Old,
    Large,
    AbandonedFolder,
    Other,
}

/// <summary>
/// Natureza da evidência. Duas evidências da mesma família medem o mesmo sinal e contam como uma só
/// (ex.: nome e extensão). Toda categoria, fora <see cref="ItemCategory.Other"/>, exige famílias diferentes.
/// </summary>
public enum EvidenceFamily
{
    /// <summary>Caminho coberto por uma regra do catálogo.</summary>
    Rule,

    Content,
    PhysicalIdentity,
    Name,
    Location,

    /// <summary>Datas do próprio item.</summary>
    Activity,

    /// <summary>Datas dos outros arquivos da mesma pasta.</summary>
    Surroundings,

    Size,

    /// <summary>Relação com aplicações ou projetos.</summary>
    Association,
}

/// <summary>Fato observado, com código estável (logs, testes, histórico) e texto para o usuário.</summary>
public sealed record Evidence(string Code, EvidenceFamily Family, string Text);

public static class EvidenceCodes
{
    public const string CatalogRule = "rule.catalog";
    public const string AppRecognized = "app.recognized";
    public const string AppNotFound = "app.not-found";
    public const string Throwaway = "temporary.throwaway-profile";
    public const string Idle = "activity.idle";
    public const string Old = "activity.old";
    public const string FolderOld = "folder.old";
    public const string Kind = "name.kind";
    public const string CopyName = "name.copy";
    public const string Downloads = "location.downloads";
    public const string Large = "size.large";
    public const string SameContent = "content.identical";
    public const string OwnSpace = "physical.separate";
    public const string NoOwner = "folder.no-owner";
}
