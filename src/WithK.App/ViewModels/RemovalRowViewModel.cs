using System.IO;
using WithK.App.Design;
using WithK.Application.Cleanup;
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
        Section(rows, "De volta com outro nome", record.Entries.Where(e => e is { State: EntryState.Restored, RestoredTo: not null }).Select(e => Row(e.RestoredTo!, "O nome original já estava em uso.", Formatting.Size(e.Stamp.Length))));
        Section(rows, "De volta ao local de origem", ByItem(record.Entries.Where(e => e is { State: EntryState.Restored, RestoredTo: null })));
        Section(rows, "Excluídos para sempre", ByItem(record.Entries.Where(e => e.State == EntryState.Deleted)));
        return rows;
    }

    /// <summary>Primeiro o que pode ser a última cópia: é o que merece mais atenção.</summary>
    public static IReadOnlyList<RemovalRowViewModel> Of(PurgePlan plan, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var rows = new List<RemovalRowViewModel>();
        Section(rows, "Podem ser a última cópia", plan.Items.Where(i => i.MayBeLast).Select(i => Row(i, now)));
        Section(rows, "Não podem ser excluídos agora", Kept(plan.Refused.Concat(plan.Items.SelectMany(i => i.Kept)), RemovalRefusal.NotFound));
        Section(rows, "Serão excluídos para sempre", plan.Items.Where(i => !i.MayBeLast).Select(i => Row(i, now)));
        return rows;
    }

    public static IReadOnlyList<RemovalRowViewModel> Of(PurgeResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var rows = new List<RemovalRowViewModel>();
        Section(rows, "Não foram excluídos", Kept(result.Entries.Where(e => e.State != EntryState.Deleted), RemovalRefusal.NotReached));
        Section(rows, "Excluídos para sempre", ByItem(result.Entries.Where(e => e.State == EntryState.Deleted)));
        return rows;
    }

    private static IEnumerable<RemovalRowViewModel> Kept(IEnumerable<OperationEntry> entries, RemovalRefusal otherwise) =>
        entries.Select(e => Row(e.Source, Formatting.Explain(e.Reason ?? otherwise), Formatting.Size(e.Stamp.Length), problem: true));

    private static RemovalRowViewModel Row(PurgeItem item, DateTimeOffset now)
    {
        var details = new List<string> { "Guardado " + Formatting.Ago(item.Item.MovedUtc, now) };
        if (item.Files.Count > 1)
            details.Add(Formatting.Count(item.Files.Count, "arquivo", "arquivos"));
        if (item.HasOtherLinks)
            details.Add("os mesmos dados têm outro nome fora da quarentena, então o espaço não é liberado");
        details.AddRange(item.Copy switch
        {
            CopyCheck.Confirmed => ["fica a cópia " + item.Keeper!.Path],
            CopyCheck.Missing => ["saiu como duplicado, mas nenhuma cópia igual foi encontrada agora"],
            CopyCheck.Unknown => ["o registro desta operação é de uma versão anterior e não diz se há outra cópia"],
            _ => Array.Empty<string>(),
        });
        return Row(item.Item.Path, string.Join("  ·  ", details), Formatting.Size(item.Bytes), item.MayBeLast);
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
