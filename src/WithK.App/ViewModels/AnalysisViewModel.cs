using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WithK.App.Design;
using WithK.App.Services;
using WithK.Application.Abstractions;
using WithK.Application.Analysis;
using WithK.Domain.Files;

namespace WithK.App.ViewModels;

/// <summary>Escolha dos locais e acompanhamento da análise, com contagens reais e sem percentual.</summary>
public sealed partial class AnalysisViewModel : PageViewModel, IDisposable
{
    private readonly AnalysisRunner _runner;
    private readonly AnalysisSession _session;
    private readonly ILastAnalysisStore _store;
    private readonly IFolderPicker _picker;
    private readonly ILogger<AnalysisViewModel> _logger;
    private CancellationTokenSource? _cancellation;
    private Task _running = Task.CompletedTask;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(ShowCompleted))]
    private bool _isRunning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(CancelText))]
    private bool _isCancelling;

    [ObservableProperty]
    private string _stepTitle = "";

    [ObservableProperty]
    private string _currentPath = "";

    [ObservableProperty]
    private string _filesText = "0";

    [ObservableProperty]
    private string _bytesText = Formatting.Size(0);

    [ObservableProperty]
    private string _elapsedText = Formatting.Elapsed(TimeSpan.Zero);

    /// <summary>Aviso ou erro para o usuário. Vazio quando não há.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCompleted))]
    private CompletedAnalysisViewModel? _completed;

    public AnalysisViewModel(
        AnalysisRunner runner, AnalysisSession session, ILastAnalysisStore store, IFolderPicker picker, AnalysisDefaults defaults, ILogger<AnalysisViewModel> logger)
        : base(PageKey.Analysis, "Análise")
    {
        ArgumentNullException.ThrowIfNull(defaults);
        _runner = runner;
        _session = session;
        _store = store;
        _picker = picker;
        _logger = logger;
        Roots = [defaults.Root];
        session.ActivityChanged += (_, _) => StartCommand.NotifyCanExecuteChanged();
        Roots.CollectionChanged += (_, _) => StartCommand.NotifyCanExecuteChanged();
    }

    public ObservableCollection<string> Roots { get; }

    public ObservableCollection<string> Exclusions { get; } = [];

    public IReadOnlyList<AnalysisStepViewModel> Steps { get; } =
    [
        new(AnalysisStep.SystemContext, "Reconhecer aplicações e áreas protegidas"),
        new(AnalysisStep.Scan, "Examinar arquivos"),
        new(AnalysisStep.Duplicates, "Comparar possíveis duplicados"),
        new(AnalysisStep.Protection, "Aplicar regras de proteção"),
        new(AnalysisStep.Caches, "Medir caches e temporários"),
        new(AnalysisStep.Classification, "Classificar e avaliar riscos"),
    ];

    public bool HasMessage => Message.Length > 0;

    public bool ShowCompleted => Completed is not null && !IsRunning;

    public string CancelText => IsCancelling ? "Cancelando…" : "Cancelar";

    /// <summary>Cancela, se houver análise, e espera as leituras terminarem. Usado ao fechar a janela.</summary>
    public Task StopAsync()
    {
        Cancel();
        return _running;
    }

    public void Dispose() => _cancellation?.Dispose();

    [RelayCommand]
    private void AddRoot()
    {
        if (_picker.Pick("Escolha uma pasta ou unidade para analisar") is { } path)
            Add(Roots, path);
    }

    [RelayCommand]
    private void AddExclusion()
    {
        if (_picker.Pick("Escolha uma pasta para ignorar") is not { } path)
            return;
        if (Roots.FirstOrDefault(r => PathScope.IsSameOrUnder(r, path)) is { } root)
        {
            Message = $"Ignorar esta pasta deixaria de fora todo o local {root}. Remova o local, em vez disso.";
            return;
        }
        Add(Exclusions, path);
    }

    [RelayCommand]
    private void RemoveRoot(string path) => Roots.Remove(path);

    [RelayCommand]
    private void RemoveExclusion(string path) => Exclusions.Remove(path);

    [RelayCommand]
    private void ShowResults() => NavigateTo(PageKey.Results);

    private bool CanStart() => !IsRunning && Roots.Count > 0 && _session.Activity == SessionActivity.None;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task StartAsync() => _session.TryBegin(SessionActivity.Analysis) ? _running = RunAsync() : Task.CompletedTask;

    private bool CanCancel() => IsRunning && !IsCancelling;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        if (!CanCancel())
            return;
        IsCancelling = true;
        _cancellation?.Cancel();
    }

    private async Task RunAsync()
    {
        using var cancellation = _cancellation = new CancellationTokenSource();
        using var stopClock = new CancellationTokenSource();
        Reset();
        IsRunning = true;
        var clock = TickAsync(stopClock.Token);
        // Entrega no thread da interface; avisos atrasados de uma análise já encerrada são ignorados.
        var progress = new Progress<AnalysisProgress>(p =>
        {
            if (IsRunning && ReferenceEquals(_cancellation, cancellation))
                Show(p);
        });
        try
        {
            var report = await _runner.RunAsync(new ScanRequest([.. Roots], exclusions: [.. Exclusions]), progress, cancellation.Token);
            // Montar dezenas de milhares de itens no thread da interface a travaria.
            var (items, groups) = await Task.Run(() =>
            {
                var all = ResultItemViewModel.CreateAll(report.Items);
                return (all, SafeGroupViewModel.CreateAll(all));
            });
            _session.Publish(report, items, groups);
            Completed = new CompletedAnalysisViewModel(report);
            await SaveAsync(report.Summary);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Message = _session.Summary is null
                ? "Análise cancelada. Nenhum resultado parcial foi guardado."
                : "Análise cancelada. Os resultados anteriores foram mantidos.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            AppLog.AnalysisFailed(_logger, ex);
            Message = "A análise foi interrompida por um erro: " + ex.Message;
        }
        finally
        {
            _cancellation = null;
            IsRunning = false;
            IsCancelling = false;
            _session.End();
            await stopClock.CancelAsync();
            await clock;
        }
    }

    /// <summary>Não conseguir gravar o resumo não invalida a análise: ela continua disponível até fechar.</summary>
    private async Task SaveAsync(AnalysisSummary summary)
    {
        try
        {
            await Task.Run(() => _store.Save(summary));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.SummaryNotSaved(_logger, ex);
        }
    }

    private void Reset()
    {
        Message = "";
        Completed = null;
        CurrentPath = "";
        FilesText = "0";
        BytesText = Formatting.Size(0);
        ElapsedText = Formatting.Elapsed(TimeSpan.Zero);
        foreach (var step in Steps)
        {
            step.State = StepState.Pending;
            step.Detail = "";
        }
    }

    private void Show(AnalysisProgress p)
    {
        FilesText = Formatting.Count(p.Files);
        BytesText = Formatting.Size(p.Bytes);
        CurrentPath = p.CurrentPath ?? "";
        foreach (var step in Steps)
        {
            step.State = step.Step < p.Step ? StepState.Done : step.Step == p.Step ? StepState.Active : StepState.Pending;
            if (step.State != StepState.Active)
                continue;
            StepTitle = step.Title;
            step.Detail = Detail(p);
        }
    }

    private static string Detail(AnalysisProgress p) => (p.Step, p.Total) switch
    {
        (AnalysisStep.Duplicates, > 0) => $"{Formatting.Count(p.Done)} de {Formatting.Count(p.Total.Value, "grupo", "grupos")}",
        (AnalysisStep.Classification, > 0) => $"uso verificado em {Formatting.Count(p.Done)} de {Formatting.Count(p.Total.Value, "arquivo", "arquivos")}",
        (AnalysisStep.Caches, _) when p.Done > 0 => Formatting.Count(p.Done, "arquivo", "arquivos"),
        _ => "",
    };

    /// <summary>O tempo anda mesmo quando um arquivo grande passa segundos sem gerar progresso.</summary>
    private async Task TickAsync(CancellationToken stop)
    {
        var watch = Stopwatch.StartNew();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
                ElapsedText = Formatting.Elapsed(watch.Elapsed);
        }
        catch (OperationCanceledException)
        {
            // Fim da análise.
        }
    }

    private static void Add(ObservableCollection<string> list, string path)
    {
        if (!list.Contains(path, StringComparer.OrdinalIgnoreCase))
            list.Add(path);
    }
}
