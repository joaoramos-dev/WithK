using WithK.App.ViewModels;
using WithK.Application.Analysis;

namespace WithK.App.Services;

/// <summary>
/// Última análise conhecida, compartilhada pelas páginas. Depois de reabrir o aplicativo só existe o resumo:
/// a lista de itens não é gravada. Usado apenas no thread da interface.
/// </summary>
public sealed class AnalysisSession
{
    public AnalysisSummary? Summary { get; private set; }

    public AnalysisReport? Report { get; private set; }

    /// <summary>Itens do relatório, prontos para exibir. Vazio quando só há o resumo.</summary>
    public IReadOnlyList<ResultItemViewModel> Items { get; private set; } = [];

    public event EventHandler? Changed;

    public void Restore(AnalysisSummary summary)
    {
        if (Report is not null)
            return;
        Summary = summary;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Publish(AnalysisReport report, IReadOnlyList<ResultItemViewModel> items)
    {
        ArgumentNullException.ThrowIfNull(report);
        Report = report;
        Items = items;
        Summary = report.Summary;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
