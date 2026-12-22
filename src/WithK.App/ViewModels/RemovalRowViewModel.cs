using System.IO;
using WithK.App.Design;
using WithK.Domain.Cleanup;
using WithK.Domain.Risk;

namespace WithK.App.ViewModels;

/// <summary>Uma linha da revisão ou do resultado: título de seção, item que sai ou arquivo que fica com o motivo.</summary>
public sealed record RemovalRowViewModel(string Title, string Detail = "", string Path = "", string SizeText = "", bool IsHeader = false, bool IsProblem = false)
{
    public string AccessibleName => string.Join(", ", new[] { Title, SizeText, Detail, Path }.Where(t => t.Length > 0));

    /// <summary>Primeiro o que exige atenção: confiança baixa e o que não vai sair.</summary>
    public static IReadOnlyList<RemovalRowViewModel> Of(RemovalPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var rows = new List<RemovalRowViewModel>();
        Section(rows, "Não vão sair", plan.Refused.Select(r => Row(r.Item.Path, Formatting.Explain(r.Reason), "", problem: true) with { Title = ResultItemViewModel.DisplayName(r.Item) }));
        Section(rows, "Vão sair com confiança baixa", plan.Items.Where(IsLow).Select(Row));
        Section(rows, "Vão sair", plan.Items.Where(i => !IsLow(i)).Select(Row));
        return rows;
    }

    /// <summary>O que falhou vem primeiro, arquivo por arquivo; o que deu certo é somado por item.</summary>
    public static IReadOnlyList<RemovalRowViewModel> Of(OperationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var rows = new List<RemovalRowViewModel>();
        Section(rows, "Sem confirmação de onde estão", record.Entries.Where(e => e.State == EntryState.Unconfirmed)
            .Select(e => Row(e.Source, $"Procure no local de origem e em {e.Quarantine}.", Formatting.Size(e.Stamp.Length), problem: true)));
        Section(rows, "Não voltaram", record.Entries.Where(e => e.State == EntryState.Moved && e.Reason is not null)
            .Select(e => Row(e.Source, Formatting.Explain(e.Reason!.Value) + " Continua guardado na quarentena.", Formatting.Size(e.Stamp.Length), problem: true)));
        Section(rows, "Não saíram", record.Entries.Where(e => e.State == EntryState.NotMoved)
            .Select(e => Row(e.Source, Formatting.Explain(e.Reason ?? RemovalRefusal.NotReached), Formatting.Size(e.Stamp.Length), problem: true)));
        Section(rows, "Na quarentena", ByItem(record.Entries.Where(e => e.State == EntryState.Moved && e.Reason is null)));
        Section(rows, "De volta ao local de origem", ByItem(record.Entries.Where(e => e.State == EntryState.Restored)));
        return rows;
    }

    private static bool IsLow(PlannedItem item) => item.Item.Confidence is null or Confidence.Low;

    private static IEnumerable<RemovalRowViewModel> ByItem(IEnumerable<OperationEntry> entries) =>
        entries.GroupBy(e => e.Item).Select(g => Row(g.Key, Formatting.Count(g.Count(), "arquivo", "arquivos"), Formatting.Size(g.Sum(e => e.Stamp.Length))));

    private static RemovalRowViewModel Row(PlannedItem item)
    {
        var details = new List<string> { Formatting.Name(item.Item.Category) };
        if (item.IsFolder)
            details.Add("a pasta fica, saem " + Formatting.Count(item.Files.Count, "arquivo", "arquivos"));
        else if (item.Files.Count > 1)
            details.Add($"{Formatting.Count(item.Files.Count)} caminhos do mesmo arquivo");
        if (item.Kept.Count > 0)
            details.Add(Formatting.Count(item.Kept.Count, "arquivo protegido, novo ou alterado também fica", "arquivos protegidos, novos ou alterados também ficam"));
        if (item.Copies.Count > 0)
            details.Add("fica a cópia " + item.Copies[0].Path);
        return Row(item.Item.Path, string.Join("  ·  ", details), Formatting.Size(item.Bytes)) with { Title = ResultItemViewModel.DisplayName(item.Item) };
    }

    private static RemovalRowViewModel Row(string path, string detail, string size, bool problem = false) =>
        new(System.IO.Path.GetFileName(path) is { Length: > 0 } name ? name : path, detail, path, size, IsProblem: problem);

    private static void Section(List<RemovalRowViewModel> rows, string title, IEnumerable<RemovalRowViewModel> content)
    {
        var items = content.ToList();
        if (items.Count == 0)
            return;
        rows.Add(new RemovalRowViewModel($"{title} ({Formatting.Count(items.Count)})", IsHeader: true));
        rows.AddRange(items);
    }
}
