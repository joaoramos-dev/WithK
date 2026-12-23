using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WithK.App.Design;
using WithK.App.Services;
using WithK.Application.Abstractions;
using WithK.Application.Analysis;
using WithK.Domain.Classification;

namespace WithK.App.ViewModels;

public sealed record DriveViewModel(string Name, double Used, double Total, string UsedText, string FreeText, string TotalText);

public sealed record CategoryViewModel(ItemCategory Category, string Name, double Recoverable, double Review, double Maximum, string RecoverableText, string ReviewText)
{
    public string AccessibleName => $"{Name}: {RecoverableText}{(ReviewText.Length > 0 ? ", " + ReviewText : "")}. Ver itens.";
}

/// <summary>Local grande e protegido, só para informar.</summary>
public sealed record HeldSpaceViewModel(string Name, string Path, string SizeText, string Reason, string Advice)
{
    public string AccessibleName => $"{Name}, {SizeText}. {Reason} {Advice}";
}

/// <summary>Visão geral: unidades, espaço potencialmente recuperável e recomendações prioritárias da última análise.</summary>
public sealed partial class DashboardViewModel : PageViewModel
{
    private readonly AnalysisSession _session;
    private readonly ResultsViewModel _results;
    private readonly QuarantineViewModel _quarantine;
    private readonly IDriveSpaceProvider _drives;
    private readonly IClock _clock;

    [ObservableProperty]
    private IReadOnlyList<DriveViewModel> _driveList = [];

    public DashboardViewModel(AnalysisSession session, ResultsViewModel results, QuarantineViewModel quarantine, IDriveSpaceProvider drives, IClock clock)
        : base(PageKey.Overview, "Visão geral")
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _results = results;
        _quarantine = quarantine;
        _drives = drives;
        _clock = clock;
        session.Changed += (_, _) => Load();
        ArgumentNullException.ThrowIfNull(quarantine);
        quarantine.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(QuarantineViewModel.Contents))
                return;
            OnPropertyChanged(nameof(HasQuarantine));
            OnPropertyChanged(nameof(QuarantineText));
            _ = LoadDrivesAsync();
        };
        Load();
    }

    private AnalysisSummary? Summary => _session.Summary;

    public IReadOnlyList<CategoryViewModel> Categories { get; private set; } = [];

    public IReadOnlyList<ResultItemViewModel> Priorities => _session.Prepared.Priorities;

    public bool HasQuarantine => _quarantine.Contents.Bytes > 0;

    public string QuarantineText => $"{Formatting.Size(_quarantine.Contents.Bytes)} na quarentena, em {Formatting.Count(_quarantine.Contents.Items.Count, "item", "itens")}. Esse espaço ainda não foi liberado.";

    public bool HasSummary => Summary is not null;

    public bool HasPriorities => Priorities.Count > 0;

    public IReadOnlyList<HeldSpaceViewModel> Held { get; private set; } = [];

    public bool HasHeld => Held.Count > 0;

    public bool HasCategories => Categories.Count > 0;

    public string RecoverableText => Formatting.Size(Summary?.RecoverableBytes ?? 0);

    public string HighText => Formatting.Size(Summary?.HighBytes ?? 0);

    public string ModerateText => Formatting.Size(Summary?.ModerateBytes ?? 0);

    public string LowText => Formatting.Size(Summary?.LowBytes ?? 0);

    public string FilesText => Formatting.Count(Summary?.FileCount ?? 0);

    public string BytesText => Formatting.Size(Summary?.TotalBytes ?? 0) + " analisados";

    public string LastText => Summary is { } s ? Formatting.Ago(s.CompletedUtc, _clock.UtcNow) : "";

    public string LastDetail => Summary is { } s ? $"{Formatting.DateAndTime(s.CompletedUtc)}, em {Formatting.Elapsed(s.Elapsed)}" : "";

    public string RootsText => Summary is { } s ? string.Join("; ", s.Roots) : "";

    public string PrioritiesMessage => _session.Report is null
        ? "A lista de itens não fica gravada. Faça uma nova análise para vê-los."
        : "Nenhuma recomendação: nada teve evidência suficiente.";

    public override void OnActivated()
    {
        OnPropertyChanged(nameof(LastText));
        _ = LoadDrivesAsync();
        _ = _quarantine.LoadAsync();
    }

    /// <summary>Uma unidade lenta para responder não pode travar a interface.</summary>
    public async Task LoadDrivesAsync()
    {
        var drives = await Task.Run(_drives.FixedDrives);
        DriveList = [.. drives.Select(d => new DriveViewModel(
            d.Label is null ? d.Root.TrimEnd('\\') : $"{d.Label} ({d.Root.TrimEnd('\\')})",
            d.UsedBytes, d.TotalBytes,
            Formatting.Size(d.UsedBytes) + " usados",
            Formatting.Size(d.FreeBytes) + " livres",
            Formatting.Size(d.TotalBytes) + " no total"))];
    }

    [RelayCommand]
    private void NewAnalysis() => NavigateTo(PageKey.Analysis);

    [RelayCommand]
    private void OpenQuarantine() => NavigateTo(PageKey.History);

    [RelayCommand]
    private void OpenCategory(CategoryViewModel category)
    {
        _results.ShowCategory(category.Category);
        NavigateTo(PageKey.Results);
    }

    [RelayCommand]
    private void OpenItem(ResultItemViewModel item)
    {
        _results.ShowItem(item);
        NavigateTo(PageKey.Results);
    }

    private void Load()
    {
        var used = (Summary?.Categories ?? []).Where(c => c.RecoverableBytes + c.ReviewBytes > 0).ToList();
        var maximum = used.Count == 0 ? 0 : used.Max(c => c.RecoverableBytes + c.ReviewBytes);
        Categories = [.. used.Select(c => new CategoryViewModel(
            c.Category, Formatting.Name(c.Category), c.RecoverableBytes, c.ReviewBytes, maximum,
            Formatting.Size(c.RecoverableBytes),
            c.ReviewBytes > 0 ? $"+ {Formatting.Size(c.ReviewBytes)} em baixa" : ""))];
        Held = [.. (_session.Report?.Held ?? []).Select(h => new HeldSpaceViewModel(h.Name, h.Path, Formatting.Size(h.Bytes), h.Reason, h.Advice))];
        OnPropertyChanged(string.Empty); // tudo depende do resumo
    }
}
