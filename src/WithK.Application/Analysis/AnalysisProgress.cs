namespace WithK.Application.Analysis;

/// <summary>Etapas da análise, na ordem em que são executadas.</summary>
public enum AnalysisStep
{
    /// <summary>Aplicações instaladas, processos e pastas protegidas. Vem antes da varredura para que ela já descarte protegidos.</summary>
    SystemContext,

    Scan,
    Duplicates,
    Protection,
    Caches,
    Classification,
}

/// <summary>
/// Progresso real, sem percentual: a varredura não sabe quantos arquivos existem. <see cref="Files"/> e
/// <see cref="Bytes"/> são os da varredura e continuam visíveis nas etapas seguintes. <see cref="Total"/> só
/// existe nas etapas que conhecem o próprio total. Nenhum contador diminui dentro de uma etapa.
/// </summary>
public sealed record AnalysisProgress(
    AnalysisStep Step,
    long Files,
    long Bytes,
    string? CurrentPath,
    long Done,
    long? Total);
