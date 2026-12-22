using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WithK.App.Design;
using WithK.Domain.Cleanup;

namespace WithK.App.ViewModels;

/// <summary>Por enquanto, só o caminho de volta da última operação. A lista completa vem na Fase 10.</summary>
public sealed partial class HistoryViewModel : PageViewModel
{
    private readonly RemovalViewModel _removal;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLast), nameof(LastText))]
    private OperationRecord? _last;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLast), nameof(LastTitle), nameof(LastText), nameof(OpenText))]
    private bool _isRunning;

    public HistoryViewModel(RemovalViewModel removal)
        : base(PageKey.History, "Histórico")
    {
        ArgumentNullException.ThrowIfNull(removal);
        _removal = removal;
        removal.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RemovalViewModel.Stage) && IsCurrent)
                _ = LoadAsync();
        };
    }

    public bool HasLast => IsRunning || Last is not null;

    public string LastTitle => IsRunning ? "Operação em andamento" : "Última operação que pode ser desfeita";

    public string LastText => IsRunning ? "Abra para acompanhar ou cancelar."
        : Last is { } r && r.Entries.Where(e => e.CanRestore).ToList() is var inside
            ? $"{Formatting.DateAndTime(r.StartedUtc)}  ·  {Formatting.Count(inside.Count, "arquivo", "arquivos")} na quarentena, {Formatting.Size(inside.Sum(e => e.Stamp.Length))}"
            : "";

    public string OpenText => IsRunning ? "Acompanhar" : "Ver e desfazer";

    public override void OnActivated() => _ = LoadAsync();

    public async Task LoadAsync()
    {
        IsRunning = _removal.IsRunning;
        Last = IsRunning ? null : await _removal.FindLatestAsync();
    }

    [RelayCommand]
    private void Open()
    {
        if (!_removal.IsRunning && Last is { } record)
            _removal.Show(record);
        NavigateTo(PageKey.Removal);
    }
}
