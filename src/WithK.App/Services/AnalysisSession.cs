using WithK.App.ViewModels;
using WithK.Application.Analysis;

namespace WithK.App.Services;

/// <summary>O que está em andamento. Análise e remoção nunca rodam juntas.</summary>
public enum SessionActivity
{
    None,
    Analysis,
    Removal,
}

/// <summary>
/// Última análise conhecida, compartilhada pelas páginas. Depois de reabrir o aplicativo só existe o resumo:
/// a lista de itens não é gravada. Usado apenas no thread da interface.
/// </summary>
public sealed class AnalysisSession
{
    public AnalysisSummary? Summary { get; private set; }

    public AnalysisReport? Report { get; private set; }

    /// <summary>Itens do relatório, prontos para exibir. Vazio quando só há o resumo.</summary>
    public IReadOnlyList<ResultItemViewModel> Items => Prepared.All;

    /// <summary>Grupos que podem ser marcados em conjunto.</summary>
    public IReadOnlyList<SafeGroupViewModel> Groups => Prepared.Groups;

    public PreparedItems Prepared { get; private set; } = PreparedItems.Empty;

    public SessionActivity Activity { get; private set; }

    public event EventHandler? Changed;

    public event EventHandler? ActivityChanged;

    /// <summary>Falso se já há algo em andamento.</summary>
    public bool TryBegin(SessionActivity activity)
    {
        if (Activity != SessionActivity.None)
            return false;
        Activity = activity;
        ActivityChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void End()
    {
        Activity = SessionActivity.None;
        ActivityChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Restore(AnalysisSummary summary)
    {
        if (Report is not null)
            return;
        Summary = summary;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Os itens chegam prontos: montá-los aqui travaria a interface com dezenas de milhares deles.</summary>
    public void Publish(AnalysisReport report, PreparedItems items)
    {
        ArgumentNullException.ThrowIfNull(report);
        Report = report;
        Prepared = items ?? throw new ArgumentNullException(nameof(items));
        Summary = report.Summary;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
