using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WithK.App.Design;
using WithK.App.Services;
using WithK.Domain.Recommendations;
using WithK.Domain.Risk;

namespace WithK.App.ViewModels;

/// <summary>Um grupo seguro, com a relação completa do que será marcado.</summary>
public sealed partial class SafeGroupViewModel(string title, string description, IReadOnlyList<ResultItemViewModel> items, IReadOnlyList<string> notes) : ObservableObject
{
    public string Title { get; } = title;

    public string Description { get; } = description;

    public IReadOnlyList<ResultItemViewModel> Items { get; } = items;

    /// <summary>O que se sabe sobre a origem dos itens. Vazio na maioria dos grupos.</summary>
    public IReadOnlyList<string> Notes { get; } = notes;

    public bool HasItems => Items.Count > 0;

    public bool CanMark => Items.Any(i => !i.IsMarked);

    public string TotalText => HasItems
        ? $"{Formatting.Count(Items.Count, "item", "itens")}, {Formatting.Size(Items.Sum(i => i.Item.OwnBytes))}"
        : "Nenhum item nesta análise.";

    public string ActionText => CanMark ? $"Marcar {Formatting.Count(Items.Count, "item", "itens")}" : "Já marcados";

    /// <summary>Pode rodar fora do thread da interface.</summary>
    public static IReadOnlyList<SafeGroupViewModel> CreateAll(IReadOnlyList<ResultItemViewModel> items, ProfileGrowth growth)
    {
        var groups = SafeGroups.Of(items.Select(i => i.Item));
        var wanted = groups.SelectMany(g => g.Items).ToHashSet(ReferenceEqualityComparer.Instance);
        var byItem = items.Where(i => wanted.Contains(i.Item)).ToDictionary(i => (object)i.Item, ReferenceEqualityComparer.Instance);
        return [.. groups.Select(g => new SafeGroupViewModel(TitleOf(g.Kind), DescriptionOf(g.Kind), [.. g.Items.Select(i => byItem[i])],
            g.Kind == SafeGroupKind.ThrowawayProfiles ? NotesOf(growth) : []))];
    }

    internal static IReadOnlyList<string> NotesOf(ProfileGrowth growth)
    {
        if (growth.Total == 0)
            return [];
        var notes = new List<string>
        {
            $"Ao todo há {Formatting.Count(growth.Total, "perfil", "perfis")} na pasta temporária, com {Formatting.Size(growth.Bytes)}, contando os recentes e os abertos.",
        };
        if (growth.LastWeek > 0)
        {
            notes.Add((growth.LastDay > 0
                    ? $"{Formatting.Count(growth.LastDay, "surgiu", "surgiram")} nas últimas 24 horas e {Formatting.Count(growth.LastWeek)} nos últimos 7 dias"
                    : $"{Formatting.Count(growth.LastWeek, "surgiu", "surgiram")} nos últimos 7 dias")
                + $". Cada um ocupa cerca de {Formatting.Size(growth.AverageBytes)}.");
        }
        if (growth.Open > 0)
        {
            notes.Add(growth.Openers.Count == 0
                ? $"{Formatting.Count(growth.Open, "está aberto", "estão abertos")} agora. Não foi possível identificar o programa que abriu."
                : $"{Formatting.Count(growth.Open, "está aberto", "estão abertos")} agora. Quem abriu: {string.Join(", ", growth.Openers)}"
                    + (growth.Unidentified > 0 ? $", e {Formatting.Count(growth.Unidentified, "não identificado", "não identificados")}." : "."));
        }
        return notes;
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(CanMark));
        OnPropertyChanged(nameof(ActionText));
    }

    private static string TitleOf(SafeGroupKind kind) => kind switch
    {
        SafeGroupKind.HighConfidence => "Confiança alta",
        SafeGroupKind.ThrowawayProfiles => "Perfis descartáveis de navegador",
        _ => "Caches de aplicações fechadas",
    };

    private static string DescriptionOf(SafeGroupKind kind) => kind switch
    {
        SafeGroupKind.HighConfidence => "Temporários parados e caches sem uso recente, em locais cobertos por regras verificadas.",
        SafeGroupKind.ThrowawayProfiles => "Confiança moderada. Ferramentas de automação criaram estes perfis na pasta temporária e não os apagaram. Estão parados há mais de 1 dia, e nenhum navegador aberto os usa. A revisão confere se há arquivos abertos.",
        _ => "Confiança moderada. A aplicação foi reconhecida, estava fechada na hora da análise e recria o conteúdo. O único cuidado é o uso recente.",
    };
}

/// <summary>
/// O que o usuário marcou. Existe só em memória e recomeça vazia a cada análise. As regras são de
/// <see cref="RemovalSelection"/>; aqui só se apresenta o resultado.
/// </summary>
public sealed partial class SelectionViewModel : ObservableObject
{
    private readonly AnalysisSession _session;
    private readonly HashSet<ResultItemViewModel> _marked = [];
    private RemovalSelection? _selection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage), nameof(IsBarVisible))]
    private string _message = "";

    public SelectionViewModel(AnalysisSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        session.Changed += (_, _) => Reset();
        Reset();
    }

    /// <summary>Algo foi marcado ou desmarcado.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<SafeGroupViewModel> Groups => _session.Groups;

    public IReadOnlyCollection<ResultItemViewModel> Marked => _marked;

    public int Count => _marked.Count;

    public bool HasMarks => Count > 0;

    public bool HasMessage => Message.Length > 0;

    public bool IsBarVisible => HasMarks || HasMessage;

    public string CountText => $"{Formatting.Count(Count, "item marcado", "itens marcados")}, {Formatting.Size(_selection?.Bytes ?? 0)}";

    public string BytesText
    {
        get
        {
            var parts = new[] { Confidence.High, Confidence.Moderate, Confidence.Low }
                .Where(c => _marked.Any(i => i.Confidence == c))
                .Select(c => $"{Formatting.Name(c)} {Formatting.Size(_selection!.BytesOf(c))}" + (c == Confidence.Low ? " (faltam evidências)" : ""));
            return string.Join("  ·  ", parts);
        }
    }

    // Criada no primeiro uso: a maioria das análises é só consultada.
    private RemovalSelection Selection => _selection ??= new RemovalSelection(_session.Items.Select(i => i.Item));

    [RelayCommand]
    private void Toggle(ResultItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsMarked)
        {
            Selection.Remove(item.Item);
            SetMark(item, false);
            Message = "";
        }
        else
        {
            Message = Mark(item) ?? "";
        }
        // Também na recusa: a caixa clicada precisa voltar ao estado real.
        item.RefreshMark();
        Notify();
    }

    [RelayCommand]
    private void MarkGroup(SafeGroupViewModel group)
    {
        ArgumentNullException.ThrowIfNull(group);
        Message = group.Items.Select(Mark).OfType<string>().FirstOrDefault() ?? "";
        Notify();
    }

    [RelayCommand]
    private void Clear()
    {
        _selection?.Clear();
        foreach (var item in _marked.ToList())
            SetMark(item, false);
        Message = "";
        Notify();
    }

    private string? Mark(ResultItemViewModel item)
    {
        var refusal = Selection.Add(item.Item);
        if (refusal is null)
            SetMark(item, true);
        return refusal;
    }

    private void SetMark(ResultItemViewModel item, bool marked)
    {
        item.IsMarked = marked;
        if (marked)
            _marked.Add(item);
        else
            _marked.Remove(item);
    }

    private void Reset()
    {
        _selection = null;
        _marked.Clear();
        Message = "";
        _session.Prepared.Marks.Handler = Toggle;
        OnPropertyChanged(nameof(Groups));
        Notify();
    }

    private void Notify()
    {
        foreach (var group in Groups)
            group.Refresh();
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(HasMarks));
        OnPropertyChanged(nameof(IsBarVisible));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(BytesText));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
