namespace WithK.Domain.Files;

public enum ScanIssueKind
{
    /// <summary>Sem permissão para listar a pasta.</summary>
    AccessDenied,

    /// <summary>O item sumiu durante a varredura ou a raiz não existe.</summary>
    NotFound,

    PathTooLong,

    /// <summary>Outro erro de E/S, ou raiz que não é uma pasta.</summary>
    IoError,

    /// <summary>Junction, link simbólico ou ponto de montagem: registrado e nunca seguido.</summary>
    LinkNotFollowed,

    /// <summary>Pasta de sincronização em nuvem: não é aberta para não disparar download.</summary>
    CloudDirectoryNotEntered,
}

/// <summary>Problema encontrado na varredura. Problemas nunca interrompem a análise das demais pastas.</summary>
public sealed record ScanIssue(string Path, ScanIssueKind Kind, string Message);
