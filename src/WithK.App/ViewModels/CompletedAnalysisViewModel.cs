using WithK.App.Design;
using WithK.Application.Analysis;
using WithK.Application.Pipeline.Discovery;

namespace WithK.App.ViewModels;

/// <summary>Resumo mostrado ao fim da análise, com tudo o que ficou de fora.</summary>
public sealed class CompletedAnalysisViewModel
{
    private const int ShownSamples = 12;

    public CompletedAnalysisViewModel(AnalysisReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var s = report.Summary;
        Headline = $"{Formatting.Count(s.FileCount, "arquivo examinado", "arquivos examinados")} em {Formatting.Elapsed(s.Elapsed)}";
        Outcome = s.RecoverableBytes > 0
            ? $"{Formatting.Size(s.RecoverableBytes)} potencialmente recuperáveis, com confiança alta ou moderada."
            : "Nenhum espaço recuperável com confiança alta ou moderada.";
        Gaps = [.. Describe(report.Gaps)];
        var samples = report.Gaps.Samples;
        SamplesText = string.Join(Environment.NewLine, samples.Take(ShownSamples).Select(i => i.Path))
            + (samples.Count > ShownSamples ? Environment.NewLine + "…" : "");
    }

    public string Headline { get; }

    public string Outcome { get; }

    public IReadOnlyList<string> Gaps { get; }

    public bool HasGaps => Gaps.Count > 0;

    /// <summary>Alguns dos locais não lidos, um por linha.</summary>
    public string SamplesText { get; }

    public bool HasSamples => SamplesText.Length > 0;

    private static IEnumerable<string> Describe(AnalysisGaps g)
    {
        if (g.Unread > 0)
            yield return Formatting.Count(g.Unread, "local não pôde ser lido", "locais não puderam ser lidos") + ", por falta de permissão ou erro.";
        if (g.CloudFiles > 0)
            yield return Formatting.Count(g.CloudFiles, "arquivo só existe na nuvem", "arquivos só existem na nuvem") + ": não foram baixados nem lidos.";
        if (g.LinksNotFollowed > 0)
            yield return Formatting.Count(g.LinksNotFollowed, "link não foi seguido", "links não foram seguidos") + ", para não sair dos locais escolhidos.";
        if (g.UnverifiedGroups > 0)
            yield return Formatting.Count(g.UnverifiedGroups, "grupo de mesmo tamanho não foi comparado", "grupos de mesmo tamanho não foram comparados") + ", por estar em rede ou unidade removível.";
        if (g.UnreadableFiles > 0)
            yield return Formatting.Count(g.UnreadableFiles, "arquivo não pôde ser comparado", "arquivos não puderam ser comparados") + ", por uso, alteração ou falta de permissão.";
        if (g.UsageUnverified > 0)
            yield return Formatting.Count(g.UsageUnverified, "arquivo ficou sem verificação de uso", "arquivos ficaram sem verificação de uso") + " por limite de tempo; a confiança não passa de moderada.";
        foreach (var cut in g.Cuts)
            yield return $"{Name(cut.Kind)}: só os {Formatting.Count(cut.Kept)} maiores entraram na lista.";
    }

    private static string Name(CandidateKind kind) => kind switch
    {
        CandidateKind.Installer => "Instaladores",
        CandidateKind.Log => "Logs",
        CandidateKind.Dump => "Despejos de memória",
        CandidateKind.Partial => "Arquivos parciais",
        _ => "Arquivos antigos",
    };
}
