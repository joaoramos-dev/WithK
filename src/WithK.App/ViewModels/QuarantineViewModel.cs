using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WithK.App.Design;
using WithK.App.Services;
using WithK.Application.Abstractions;
using WithK.Application.Cleanup;
using WithK.Domain.Cleanup;

namespace WithK.App.ViewModels;

/// <summary>Um item guardado. Nasce sempre desmarcado.</summary>
public sealed partial class QuarantineItemViewModel(QuarantinedItem item, DateTimeOffset now) : ObservableObject
{
    [ObservableProperty]
    private bool _isMarked;

    /// <summary>Por que a última tentativa de devolver não deu certo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private string _problem = "";

    public event EventHandler? MarkChanged;

    public QuarantinedItem Item { get; } = item;

    public string Path => Item.Path;

    public string Name { get; } = System.IO.Path.GetFileName(item.Path) is { Length: > 0 } name ? name : item.Path;

    public string Origin { get; } = (System.IO.Path.GetDirectoryName(item.Path) ?? item.Path)
        + (item.IsFolder ? "  ·  " + Formatting.Count(item.Entries.Count, "arquivo", "arquivos") : "");

    public bool IsFolder => Item.IsFolder;

    public string SizeText { get; } = Formatting.Size(item.Bytes);

    public string StoredText { get; } = Formatting.Ago(item.MovedUtc, now);

    public string MarkName => "Marcar " + Name;

    public string AccessibleName => string.Join(", ", new[] { Name, SizeText, "guardado " + StoredText, Origin, Problem }.Where(t => t.Length > 0));

    partial void OnIsMarkedChanged(bool value) => MarkChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>O que está na quarentena agora, de qualquer operação: devolver itens escolhidos ou levá-los à revisão de exclusão.</summary>
public sealed partial class QuarantineViewModel : ObservableObject, IDisposable
{
    private readonly QuarantineCatalog _catalog;
    private readonly OperationRecovery _recovery;
    private readonly PurgeViewModel _purge;
    private readonly AnalysisSession _session;
    private readonly IClock _clock;
    private readonly ILogger<QuarantineViewModel> _logger;
    private List<QuarantineItemViewModel> _all = [];
    private Dictionary<(string, string), string> _problems = [];
    private SessionActivity _previous;
    private CancellationTokenSource? _cancellation;
    private Task _running = Task.CompletedTask;
    private int _loads;
    private bool _changingMany;

    [ObservableProperty]
    private QuarantineContents _contents = QuarantineContents.Empty;

    [ObservableProperty]
    private IReadOnlyList<QuarantineItemViewModel> _items = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _isLoaded;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand), nameof(RestoreRenamedCommand), nameof(ReviewPurgeCommand), nameof(CancelCommand))]
    private bool _isRestoring;

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private string _progressText = "";

    /// <summary>Algum item não voltou porque o nome está ocupado.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreRenamedCommand))]
    private bool _hasNameConflict;

    public QuarantineViewModel(QuarantineCatalog catalog, OperationRecovery recovery, PurgeViewModel purge, AnalysisSession session, IClock clock, ILogger<QuarantineViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(session);
        (_catalog, _recovery, _purge, _session, _clock, _logger) = (catalog, recovery, purge, session, clock, logger);
        session.ActivityChanged += (_, _) =>
        {
            foreach (var command in new[] { RestoreCommand, RestoreRenamedCommand })
                command.NotifyCanExecuteChanged();
            ReviewPurgeCommand.NotifyCanExecuteChanged();
            // Toda operação pode ter mudado a quarentena.
            if (_previous == SessionActivity.Removal && session.Activity == SessionActivity.None)
                _ = LoadAsync();
            _previous = session.Activity;
        };
    }

    /// <summary>A revisão de exclusão foi pedida.</summary>
    public event EventHandler? PurgeRequested;

    public IReadOnlyList<QuarantineItemViewModel> Marked => [.. _all.Where(i => i.IsMarked)];

    public bool HasMarks => _all.Any(i => i.IsMarked);

    public bool HasItems => _all.Count > 0;

    public bool IsEmpty => IsLoaded && _all.Count == 0;

    public bool IsFilteredEmpty => HasItems && Items.Count == 0;

    public bool HasMessage => Message.Length > 0;

    public string TotalText
    {
        get
        {
            var drives = Contents.Items.GroupBy(i => Path.GetPathRoot(i.Path)!, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => $"{Formatting.Size(g.Sum(i => i.Bytes))} em {g.Key.TrimEnd('\\')}").ToList();
            return !IsLoaded ? "Conferindo a quarentena…"
                : drives.Count == 0 ? ""
                : $"{Formatting.Count(Contents.Items.Count, "item", "itens")}  ·  {string.Join("  ·  ", drives)}  ·  o espaço só é liberado ao excluir para sempre";
        }
    }

    /// <summary>O que não bate entre o registro e o disco.</summary>
    public string WarningText => string.Join(" ", new[]
    {
        Contents.UnknownFiles > 0 ? $"{Formatting.Count(Contents.UnknownFiles, "arquivo sem registro ocupa", "arquivos sem registro ocupam")} {Formatting.Size(Contents.UnknownBytes)}; o WithK não mexe no que não reconhece." : "",
        Contents.MissingFiles > 0 ? $"{Formatting.Count(Contents.MissingFiles, "arquivo guardado não está", "arquivos guardados não estão")} mais na quarentena: algo fora do WithK os tirou de lá." : "",
        Contents.Unavailable.Count > 0 ? $"A quarentena de {string.Join(" e ", Contents.Unavailable.Select(u => u.TrimEnd('\\')))} não pôde ser conferida agora." : "",
    }.Where(t => t.Length > 0));

    public string MarkedText
    {
        get
        {
            var marked = Marked;
            var hidden = marked.Count(i => !Matches(i));
            return $"{Formatting.Count(marked.Count, "item marcado", "itens marcados")}, {Formatting.Size(marked.Sum(i => i.Item.Bytes))}"
                + (hidden > 0 ? $"  ·  {Formatting.Count(hidden, "oculto pela busca", "ocultos pela busca")}" : "");
        }
    }

    public string MarkAllText => $"Marcar {Formatting.Count(Items.Count, "item listado", "itens listados")}";

    /// <summary>Só lê. Uma leitura mais nova vale sobre outra que ainda não terminou.</summary>
    public async Task LoadAsync()
    {
        var load = ++_loads;
        try
        {
            var now = _clock.UtcNow;
            var (contents, items) = await Task.Run(async () =>
            {
                var found = await _catalog.LoadAsync();
                return (found, found.Items.Select(i => new QuarantineItemViewModel(i, now)).ToList());
            });
            if (load != _loads)
                return;
            // Quem marcou itens e trocou de tela não perde o que marcou.
            var marked = Marked.Select(KeyOf).ToHashSet();
            foreach (var item in items)
            {
                item.IsMarked = marked.Contains(KeyOf(item));
                item.Problem = _problems.GetValueOrDefault(KeyOf(item), "");
                item.MarkChanged += (_, _) =>
                {
                    if (!_changingMany)
                        NotifyMarks();
                };
            }
            _all = items;
            Contents = contents;
            IsLoaded = true;
            Apply();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.OperationFailed(_logger, ex);
            Message = "Não foi possível conferir a quarentena: " + ex.Message;
        }
    }

    public Task StopAsync()
    {
        Cancel();
        return _running;
    }

    public void Dispose() => _cancellation?.Dispose();

    private static (string, string) KeyOf(QuarantineItemViewModel item) => (item.Item.OperationId, item.Path.ToUpperInvariant());

    private bool CanAct() => HasMarks && !IsRestoring && _session.Activity == SessionActivity.None;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task RestoreAsync() => StartRestore(Marked, rename: false);

    private bool CanRestoreRenamed() => HasNameConflict && CanAct();

    [RelayCommand(CanExecute = nameof(CanRestoreRenamed))]
    private Task RestoreRenamedAsync() => StartRestore(Marked, rename: true);

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task ReviewPurgeAsync()
    {
        if (!CanAct())
            return;
        var review = _purge.ReviewAsync([.. Marked.Select(i => i.Item)]);
        PurgeRequested?.Invoke(this, EventArgs.Empty);
        await review;
    }

    private bool CanCancel() => IsRestoring;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _cancellation?.Cancel();

    [RelayCommand]
    private void MarkListed() => MarkMany(Items, true);

    [RelayCommand]
    private void ClearMarks() => MarkMany(_all, false);

    private void MarkMany(IReadOnlyList<QuarantineItemViewModel> items, bool marked)
    {
        _changingMany = true;
        foreach (var item in items)
            item.IsMarked = marked;
        _changingMany = false;
        NotifyMarks();
    }

    private Task StartRestore(IReadOnlyList<QuarantineItemViewModel> items, bool rename) =>
        CanAct() && _session.TryBegin(SessionActivity.Removal) ? _running = RunRestoreAsync([.. items.Select(i => i.Item)], rename) : Task.CompletedTask;

    private async Task RunRestoreAsync(IReadOnlyList<QuarantinedItem> items, bool rename)
    {
        (Message, ProgressText, Progress, HasNameConflict, IsRestoring) = ("", "", 0, false, true);
        try
        {
            using var cancellation = _cancellation = new CancellationTokenSource();
            var result = await _recovery.RestoreItemsAsync(items, rename, new ThrottledProgress<OperationProgress>(p =>
            {
                Progress = p.TotalBytes > 0 ? (double)p.Bytes / p.TotalBytes : p.Total > 0 ? (double)p.Done / p.Total : 0;
                ProgressText = $"Devolvendo {Formatting.Count(p.Done)} de {Formatting.Count(p.Total, "arquivo", "arquivos")}";
            }), cancellation.Token);
            var back = result.Count(e => e.State == EntryState.Restored);
            var renamed = result.Where(e => e.RestoredTo is not null && e.State == EntryState.Restored).ToList();
            var stayed = result.Where(e => e.State != EntryState.Restored).ToList();
            AppLog.ItemsRestored(_logger, back, result.Count);
            HasNameConflict = stayed.Any(e => e.Reason == RemovalRefusal.DestinationExists);
            // Por item, para aparecer na linha dele. Um item não mistura operações, mas dois podem ter o mesmo caminho.
            _problems = (from item in items
                         let reasons = stayed.Where(e => item.Entries.Any(i => i.Quarantine == e.Quarantine)).ToList()
                         where reasons.Count > 0
                         select ((item.OperationId, item.Path.ToUpperInvariant()), Describe(reasons))).ToDictionary(p => p.Item1, p => p.Item2);
            Message = string.Join(" ", new[]
            {
                back > 0 ? $"{Formatting.Count(back, "arquivo voltou", "arquivos voltaram")} ao local de origem." : "Nenhum arquivo voltou.",
                renamed.Count > 0 ? $"Com outro nome: {Path.GetFileName(renamed[0].RestoredTo)}{(renamed.Count > 1 ? " e mais " + Formatting.Count(renamed.Count - 1) : "")}." : "",
                stayed.Count > 0 ? $"{Formatting.Count(stayed.Count, "arquivo continua guardado", "arquivos continuam guardados")}; o motivo está em cada item." : "",
            }.Where(t => t.Length > 0));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.OperationFailed(_logger, ex);
            Message = "Não foi possível devolver agora: " + ex.Message;
        }
        finally
        {
            _cancellation = null;
            IsRestoring = false;
            _session.End();
        }
    }

    private static string Describe(List<OperationEntry> stayed)
    {
        var reason = Formatting.Explain(stayed[0].Reason ?? RemovalRefusal.NotReached);
        return stayed.Count == 1 ? "Não voltou. " + reason : $"{Formatting.Count(stayed.Count)} arquivos não voltaram. O primeiro: {char.ToLower(reason[0], Formatting.Culture)}{reason[1..]}";
    }

    partial void OnSearchChanged(string value) => Apply();

    private bool Matches(QuarantineItemViewModel item) => Search.Trim() is not { Length: > 0 } text || Formatting.Culture.CompareInfo.IndexOf(item.Path, text, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    private void Apply()
    {
        Items = [.. _all.Where(Matches)];
        foreach (var name in new[] { nameof(HasItems), nameof(IsEmpty), nameof(IsFilteredEmpty), nameof(TotalText), nameof(WarningText), nameof(MarkAllText) })
            OnPropertyChanged(name);
        NotifyMarks();
    }

    private void NotifyMarks()
    {
        OnPropertyChanged(nameof(HasMarks));
        OnPropertyChanged(nameof(MarkedText));
        RestoreCommand.NotifyCanExecuteChanged();
        RestoreRenamedCommand.NotifyCanExecuteChanged();
        ReviewPurgeCommand.NotifyCanExecuteChanged();
    }
}
