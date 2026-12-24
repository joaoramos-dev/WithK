using WithK.Domain.Classification;

namespace WithK.Domain.Recommendations;

/// <summary>
/// Ritmo em que perfis descartáveis surgem em %TEMP%, pelas datas deles. Conta também os recentes e os abertos, que
/// ainda não podem sair: são eles que mostram se o problema continua.
/// </summary>
/// <param name="Open">Em uso por um navegador aberto.</param>
/// <param name="Openers">Programas confirmados como os que abriram os navegadores em uso, do mais frequente para o menos.</param>
/// <param name="Unidentified">Em uso, sem confirmação de quem abriu.</param>
public sealed record ProfileGrowth(int Total, long Bytes, int LastDay, int LastWeek, int Open, IReadOnlyList<string> Openers, int Unidentified)
{
    public long AverageBytes => Total == 0 ? 0 : Bytes / Total;

    public static ProfileGrowth Of(IEnumerable<ClassifiedItem> items, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(items);
        var profiles = items.Select(i => i.Facts).Where(f => f.IsThrowawayProfile).ToList();
        var open = profiles.Where(f => f.FolderInUse).ToList();
        return new ProfileGrowth(
            profiles.Count, profiles.Sum(f => f.SizeBytes), Since(TimeSpan.FromDays(1)), Since(TimeSpan.FromDays(7)), open.Count,
            [.. open.Select(f => f.OpenedBy).OfType<string>().GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.Key)],
            open.Count(f => f.OpenedBy is null));

        int Since(TimeSpan age) => profiles.Count(f => f.CreatedUtc is { } created && now - created < age);
    }
}
