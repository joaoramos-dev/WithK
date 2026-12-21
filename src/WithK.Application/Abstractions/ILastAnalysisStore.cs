using WithK.Application.Analysis;

namespace WithK.Application.Abstractions;

/// <summary>Guarda só o resumo da última análise, na pasta do WithK.</summary>
public interface ILastAnalysisStore
{
    /// <summary>Null se não há resumo, ou se ele está ilegível ou é de outra versão.</summary>
    AnalysisSummary? Load();

    void Save(AnalysisSummary summary);
}
