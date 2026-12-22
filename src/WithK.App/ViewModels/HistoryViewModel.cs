using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WithK.App.Design;
using WithK.Domain.Cleanup;

namespace WithK.App.ViewModels;

/// <summary>Uma operação na lista do histórico.</summary>
public sealed record OperationRowViewModel(OperationRecord Record, string Title, string Detail, string StatusText)
{
    public string AccessibleName => $"{Title}, {StatusText}, {Detail}. Ver detalhes.";

    public static OperationRowViewModel Of(OperationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var parts = new List<string>();
        Add(EntryState.Moved, "na quarentena", "na quarentena");
        Add(EntryState.Restored, "devolvido", "devolvidos");
        Add(EntryState.Deleted, "excluído para sempre", "excluídos para sempre");
        Add(EntryState.NotMoved, "não saiu", "não saíram");
        Add(EntryState.Unconfirmed, "sem confirmação", "sem confirmação");
        return new OperationRowViewModel(record, Formatting.DateAndTime(record.StartedUtc),
            $"{Formatting.Count(record.Entries.Count, "arquivo", "arquivos")}, {Formatting.Size(record.Entries.Sum(e => e.Stamp.Length))}" + (parts.Count > 0 ? "  ·  " + string.Join(", ", parts) : ""),
            record.NeedsReconciliation ? "Em aberto" : Formatting.Name(record.Status));

        void Add(EntryState state, string one, string many)
        {
            if (record.Entries.Count(e => e.State == state) is > 0 and var n)
                parts.Add(Formatting.Count(n, one, many));
        }
    }
}

/// <summary>O que está guardado na quarentena e o que cada operação fez.</summary>
public sealed partial class HistoryViewModel : PageViewModel
{
    private readonly RemovalViewModel _removal;
    private readonly PurgeViewModel _purge;

    [ObservableProperty]
    private IReadOnlyList<OperationRowViewModel> _operations = [];

    /// <summary>Mostra as operações no lugar dos itens guardados.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowItems))]
    private bool _showOperations;

    public HistoryViewModel(RemovalViewModel removal, PurgeViewModel purge, QuarantineViewModel quarantine)
        : base(PageKey.History, "Histórico")
    {
        ArgumentNullException.ThrowIfNull(removal);
        ArgumentNullException.ThrowIfNull(purge);
        ArgumentNullException.ThrowIfNull(quarantine);
        (_removal, _purge, Quarantine) = (removal, purge, quarantine);
        quarantine.PurgeRequested += (_, _) => NavigateTo(PageKey.Purge);
        quarantine.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(QuarantineViewModel.Contents))
                Operations = [.. quarantine.Contents.Operations.Select(OperationRowViewModel.Of)];
            if (e.PropertyName is nameof(QuarantineViewModel.Contents) or nameof(QuarantineViewModel.IsLoaded))
                OnPropertyChanged(nameof(HasNoOperations));
        };
        removal.PropertyChanged += (_, e) => OnStage(e.PropertyName, nameof(RemovalViewModel.Stage));
        purge.PropertyChanged += (_, e) => OnStage(e.PropertyName, nameof(PurgeViewModel.Stage));
    }

    public QuarantineViewModel Quarantine { get; }

    public bool ShowItems
    {
        get => !ShowOperations;
        set => ShowOperations = !value;
    }

    public bool HasNoOperations => Quarantine.IsLoaded && Operations.Count == 0;

    /// <summary>Há uma operação em outra página.</summary>
    public bool IsRunning => _removal.IsRunning || _purge.IsRunning;

    public override void OnActivated() => _ = LoadAsync();

    public Task LoadAsync() => Quarantine.LoadAsync();

    [RelayCommand]
    private void Follow() => NavigateTo(_purge.IsRunning ? PageKey.Purge : PageKey.Removal);

    [RelayCommand]
    private void Open(OperationRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        // Com outra operação em andamento, a página dela mostra o andamento, e não esta.
        if (_removal.Show(row.Record))
            NavigateTo(PageKey.Removal);
    }

    private void OnStage(string? changed, string stage)
    {
        if (changed == stage)
            OnPropertyChanged(nameof(IsRunning));
    }
}
