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

public enum RemovalStage
{
    /// <summary>Nada para mostrar.</summary>
    None,

    Checking,
    Review,
    Moving,
    Result,
    Restoring,
}

/// <summary>
/// Revisão, confirmação e resultado de uma remoção. É o único lugar que pode transformar um plano em autorização, e só
/// pelo comando do botão de confirmar.
/// </summary>
public sealed partial class RemovalViewModel : PageViewModel, IDisposable
{
    private readonly RemovalPlanner _planner;
    private readonly RemovalExecutor _executor;
    private readonly OperationRecovery _recovery;
    private readonly QuarantineCatalog _catalog;
    private readonly PurgeViewModel _purge;
    private readonly AnalysisSession _session;
    private readonly SelectionViewModel _selection;
    private readonly ILastAnalysisStore _store;
    private readonly IClock _clock;
    private readonly ILogger<RemovalViewModel> _logger;
    private CancellationTokenSource? _cancellation;
    private Task _running = Task.CompletedTask;
    private RemovalPlan? _plan;
    private PageKey _origin = PageKey.Results;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsReview), nameof(IsResult), nameof(HasUndo), nameof(IsMoving), nameof(HasTotal), nameof(Heading), nameof(CanGoBack), nameof(NeedsLowConfidence), nameof(ConfirmText))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(CancelCommand), nameof(UndoCommand), nameof(ReviewPurgeCommand))]
    private RemovalStage _stage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CancelText))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private bool _isCancelling;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _isLowConfidenceAccepted;

    [ObservableProperty]
    private IReadOnlyList<RemovalRowViewModel> _rows = [];

    [ObservableProperty]
    private string _summary = "";

    /// <summary>O que o usuário precisa saber antes de seguir.</summary>
    [ObservableProperty]
    private string _notice = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private string _progressText = "";

    [ObservableProperty]
    private string _currentPath = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading), nameof(HasUndo))]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand), nameof(ReviewPurgeCommand))]
    private OperationRecord? _record;

    public RemovalViewModel(
        RemovalPlanner planner, RemovalExecutor executor, OperationRecovery recovery, QuarantineCatalog catalog, PurgeViewModel purge, AnalysisSession session, SelectionViewModel selection,
        ILastAnalysisStore store, IClock clock, ILogger<RemovalViewModel> logger)
        : base(PageKey.Removal, "Remoção")
    {
        ArgumentNullException.ThrowIfNull(session);
        (_planner, _executor, _recovery, _catalog, _purge, _session, _selection, _store, _clock, _logger) = (planner, executor, recovery, catalog, purge, session, selection, store, clock, logger);
        // Uma análise nova invalida a revisão da anterior.
        session.Changed += (_, _) =>
        {
            if (Stage == RemovalStage.Review)
                Clear();
        };
        session.ActivityChanged += (_, _) =>
        {
            ConfirmCommand.NotifyCanExecuteChanged();
            UndoCommand.NotifyCanExecuteChanged();
            ReviewPurgeCommand.NotifyCanExecuteChanged();
        };
    }

    /// <summary>De onde se chegou aqui, e para onde "Voltar" leva.</summary>
    private PageKey Origin
    {
        get => _origin;
        set
        {
            _origin = value;
            OnPropertyChanged(nameof(BackText));
        }
    }

    public string BackText => Origin == PageKey.History ? "Voltar ao histórico" : "Voltar aos resultados";

    public bool IsRunning => Stage is RemovalStage.Checking or RemovalStage.Moving or RemovalStage.Restoring;

    public bool IsReview => Stage == RemovalStage.Review;

    public bool IsResult => Stage == RemovalStage.Result;

    public bool IsMoving => Stage is RemovalStage.Moving or RemovalStage.Restoring;

    /// <summary>Durante a conferência não se sabe quantos arquivos há.</summary>
    public bool HasTotal => IsMoving;

    public bool CanGoBack => !IsRunning;

    public bool HasUndo => IsResult && Record is { CanRestore: true };

    public bool HasMessage => Message.Length > 0;

    public bool NeedsLowConfidence => IsReview && _plan?.HasLowConfidence == true;

    public string Heading => Stage switch
    {
        RemovalStage.Checking => "Conferindo os itens marcados",
        RemovalStage.Review => _plan?.Items.Count > 0 ? "Revise antes de mover" : "Nada pode sair agora",
        RemovalStage.Moving => "Movendo para a quarentena",
        RemovalStage.Restoring => "Devolvendo os arquivos",
        RemovalStage.Result => Record switch
        {
            { Status: OperationStatus.Interrupted } => "A operação foi interrompida",
            { Status: OperationStatus.Stopped } => "A operação parou antes do fim",
            { } r when r.Entries.Any(e => e.State == EntryState.Deleted) && !r.CanRestore => r.Entries.Any(e => e.State == EntryState.Restored) ? "Operação encerrada" : "Arquivos excluídos para sempre",
            { } r when r.Entries.Any(e => e.State == EntryState.Restored) && !r.CanRestore => "Operação desfeita",
            { } r when r.Entries.Any(e => e.State == EntryState.Restored) => "Operação desfeita em parte",
            { Status: OperationStatus.Cancelled } => "Operação cancelada",
            { } r when r.Entries.Any(e => e.State == EntryState.NotMoved) => r.CanRestore ? "Operação concluída em parte" : "Nenhum arquivo foi movido",
            _ => "Operação concluída",
        },
        _ => "Nenhuma operação",
    };

    public string ConfirmText => $"Mover {Formatting.Count(_plan?.Items.Count ?? 0, "item", "itens")} para a quarentena";

    public string CancelText => IsCancelling ? "Cancelando…" : "Cancelar";

    /// <summary>Confere de novo tudo o que está marcado. Não altera nada.</summary>
    public Task ReviewAsync() => IsRunning || !_session.TryBegin(SessionActivity.Removal) ? Task.CompletedTask : _running = CheckAsync();

    /// <summary>Cancela o que estiver em andamento e espera o arquivo atual terminar. Usado ao fechar a janela.</summary>
    public Task StopAsync()
    {
        Cancel();
        return _running;
    }

    /// <summary>Ao abrir o WithK: confere operações interrompidas e mostra a mais recente.</summary>
    public async Task RecoverAsync()
    {
        if (!_session.TryBegin(SessionActivity.Removal))
            return;
        try
        {
            var found = await _recovery.ReconcileAsync();
            if (found.Count == 0)
                return;
            AppLog.OperationsRecovered(_logger, found.Count);
            Show(found[0]);
            Message = "O WithK foi fechado no meio desta operação. Conferimos onde cada arquivo está; nada foi movido agora.";
            NavigateTo(PageKey.Removal);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            AppLog.OperationFailed(_logger, ex);
        }
        finally
        {
            _session.End();
        }
    }

    /// <summary>Mostra uma operação do histórico. Falso se há outra em andamento.</summary>
    public bool Show(OperationRecord record)
    {
        if (IsRunning)
            return false;
        Clear();
        Origin = PageKey.History;
        ShowResult(record);
        return true;
    }

    public void Dispose() => _cancellation?.Dispose();

    private bool CanConfirm() => IsReview && _plan is { Items.Count: > 0 } plan && (IsLowConfidenceAccepted || !plan.HasLowConfidence) && _session.Activity == SessionActivity.None;

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task ConfirmAsync()
    {
        if (!CanConfirm() || _plan is not { } plan)
            return;
        if (RemovalApproval.Grant(plan, IsLowConfidenceAccepted, _clock.UtcNow) is not { } approval)
        {
            Clear();
            await ReviewAsync();
            Message = "A revisão tinha mais de 10 minutos, então os itens foram conferidos de novo. Confira a lista antes de confirmar.";
            return;
        }
        if (_session.TryBegin(SessionActivity.Removal))
            await (_running = MoveAsync(approval));
    }

    private bool CanCancel() => IsRunning && !IsCancelling;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        if (!CanCancel())
            return;
        IsCancelling = true;
        _cancellation?.Cancel();
    }

    private bool CanUndo() => HasUndo && _session.Activity == SessionActivity.None;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        if (CanUndo() && Record is { } record && _session.TryBegin(SessionActivity.Removal))
            await (_running = RestoreAsync(record));
    }

    /// <summary>
    /// Abre a revisão da exclusão definitiva só com o que esta operação ainda guarda. Nada é excluído aqui: a confirmação
    /// é a de lá, a mesma de quem chega pelo Histórico.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task ReviewPurgeAsync()
    {
        if (!CanUndo() || Record is not { } record)
            return;
        Message = "";
        try
        {
            var contents = await Task.Run(() => _catalog.LoadAsync());
            // Enquanto a quarentena era conferida, o usuário pode ter desfeito a operação ou saído daqui.
            if (!CanUndo() || Record != record || !IsCurrent)
                return;
            var items = contents.Items.Where(i => string.Equals(i.OperationId, record.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            if (items.Count == 0)
            {
                Message = "Os arquivos desta operação não foram encontrados na quarentena. Veja o Histórico.";
                return;
            }
            var review = _purge.ReviewAsync(items);
            NavigateTo(PageKey.Purge);
            await review;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            AppLog.OperationFailed(_logger, ex);
            Message = "Não foi possível conferir a quarentena: " + ex.Message;
        }
    }

    [RelayCommand]
    private void Back() => NavigateTo(Origin);

    private async Task CheckAsync()
    {
        Clear();
        Origin = PageKey.Results;
        Stage = RemovalStage.Checking;
        var report = _session.Report;
        try
        {
            using var cancellation = _cancellation = new CancellationTokenSource();
            var progress = new ThrottledProgress<int>(n =>
            {
                if (Stage == RemovalStage.Checking)
                    ProgressText = Formatting.Count(n, "arquivo conferido", "arquivos conferidos");
            });
            var plan = report is null ? null : await _planner.PlanAsync(report, [.. _selection.Marked.Select(i => i.Item)], progress, cancellation.Token);
            if (plan is null)
            {
                Stage = RemovalStage.None;
                return;
            }
            var rows = await Task.Run(() => RemovalRowViewModel.Of(plan));
            _plan = plan;
            Rows = rows;
            Summary = plan.Items.Count == 0
                ? "Nenhum dos itens marcados passou na última conferência. Veja o motivo de cada um."
                : $"{Formatting.Count(plan.Items.Count, "item", "itens")}, {Formatting.Count(plan.FileCount, "arquivo", "arquivos")}, {Formatting.Size(plan.Bytes)}.";
            Notice = plan.Items.Count == 0 ? "" : QuarantineNotice(plan.Items.Select(i => i.Item.Path), "em Histórico");
            Stage = RemovalStage.Review;
        }
        catch (OperationCanceledException)
        {
            Clear();
            NavigateTo(PageKey.Results);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            AppLog.OperationFailed(_logger, ex);
            Stage = RemovalStage.Review;
            Message = "Não foi possível conferir os itens: " + ex.Message;
        }
        finally
        {
            Finish();
        }
    }

    private async Task MoveAsync(RemovalApproval approval)
    {
        Message = "";
        Begin(RemovalStage.Moving);
        AppLog.RemovalStarted(_logger, approval.Plan.OperationId, approval.Plan.FileCount, approval.Plan.Bytes);
        try
        {
            using var cancellation = _cancellation = new CancellationTokenSource();
            var record = await _executor.ExecuteAsync(approval, new ThrottledProgress<OperationProgress>(ShowProgress), cancellation.Token);
            var moved = record.Entries.Count(e => e.State == EntryState.Moved);
            AppLog.RemovalFinished(_logger, record.Id, record.Status, moved, record.Entries.Count);
            await UpdateReportAsync(record);
            ShowResult(record);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            AppLog.OperationFailed(_logger, ex);
            _plan = null;
            Rows = [];
            (Summary, Notice) = ("", "");
            Stage = RemovalStage.None;
            Message = "A operação não pôde continuar: " + ex.Message + " Se algum arquivo saiu do lugar, ele aparece em Histórico.";
        }
        finally
        {
            Finish();
        }
    }

    private async Task RestoreAsync(OperationRecord record)
    {
        Message = "";
        Begin(RemovalStage.Restoring);
        try
        {
            using var cancellation = _cancellation = new CancellationTokenSource();
            var result = await _recovery.RestoreAsync(record.Id, new ThrottledProgress<OperationProgress>(ShowProgress), cancellation.Token);
            var restored = result.Entries.Count(e => e.State == EntryState.Restored);
            AppLog.RestoreFinished(_logger, result.Id, restored, result.Entries.Count);
            ShowResult(result);
            if (restored > 0)
                Message = "Para ver esses itens de novo na lista, faça uma nova análise.";
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            AppLog.OperationFailed(_logger, ex);
            ShowResult(record);
            Message = "Não foi possível desfazer agora: " + ex.Message;
        }
        finally
        {
            Finish();
        }
    }

    /// <summary>Tira da lista os itens que saíram, inteiros ou em parte, e refaz os totais.</summary>
    private async Task UpdateReportAsync(OperationRecord record)
    {
        var touched = record.Entries.Where(e => e.State is EntryState.Moved or EntryState.Unconfirmed).Select(e => e.Item).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (touched.Count == 0 || _session.Report is not { } report)
            return;
        var (updated, items) = await Task.Run(() =>
        {
            var left = report.Without(touched);
            return (left, PreparedItems.Create(left.Items));
        });
        _session.Publish(updated, items);
        try
        {
            await Task.Run(() => _store.Save(updated.Summary));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.SummaryNotSaved(_logger, ex);
        }
    }

    private void ShowResult(OperationRecord record)
    {
        _plan = null;
        Record = record;
        Rows = RemovalRowViewModel.Of(record);
        var inside = record.Entries.Where(e => e.State == EntryState.Moved).ToList();
        var restored = record.Entries.Count(e => e.State == EntryState.Restored);
        var parts = new List<string>();
        if (inside.Count > 0)
            parts.Add($"{Formatting.Count(inside.Count, "arquivo", "arquivos")} na quarentena, {Formatting.Size(inside.Sum(e => e.Stamp.Length))}");
        if (restored > 0)
            parts.Add(Formatting.Count(restored, "arquivo de volta ao local de origem", "arquivos de volta ao local de origem"));
        if (record.Entries.Count(e => e.State == EntryState.Deleted) is > 0 and var deleted)
            parts.Add(Formatting.Count(deleted, "arquivo excluído para sempre", "arquivos excluídos para sempre"));
        if (record.Entries.Count(e => e.State == EntryState.NotMoved) is > 0 and var kept)
            parts.Add(Formatting.Count(kept, "arquivo não saiu do lugar", "arquivos não saíram do lugar"));
        Summary = (parts.Count == 0 ? "Nenhum arquivo foi movido" : string.Join("  ·  ", parts)) + $". Operação de {Formatting.DateAndTime(record.StartedUtc)}.";
        Notice = inside.Count > 0 ? QuarantineNotice(inside.Select(e => e.Source), "aqui ou em Histórico") : "";
        Stage = RemovalStage.Result;
    }

    private static string QuarantineNotice(IEnumerable<string> paths, string where)
    {
        var folders = paths.Select(p => Path.GetPathRoot(p)!).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).Select(r => r + ".withk");
        return $"A quarentena não libera espaço: os arquivos ficam guardados em {string.Join(" e ", folders)}, no mesmo disco, e podem voltar ao local de origem. Para liberar o espaço, exclua-os para sempre {where}, quando tiver certeza de que não fazem falta.";
    }

    private void Begin(RemovalStage stage)
    {
        Progress = 0;
        ProgressText = "";
        CurrentPath = "";
        Stage = stage;
    }

    private void ShowProgress(OperationProgress p)
    {
        if (!IsMoving)
            return;
        // Por bytes: um arquivo de vários GB avança enquanto é lido. Sem bytes, por arquivos.
        Progress = p.TotalBytes > 0 ? (double)p.Bytes / p.TotalBytes : p.Total > 0 ? (double)p.Done / p.Total : 0;
        ProgressText = $"{Formatting.Count(p.Done)} de {Formatting.Count(p.Total, "arquivo", "arquivos")}  ·  {Formatting.Size(p.Bytes)} de {Formatting.Size(p.TotalBytes)} conferidos";
        CurrentPath = p.CurrentPath ?? CurrentPath;
    }

    private void Finish()
    {
        // Um erro inesperado não pode deixar a tela presa em um andamento que já acabou.
        if (IsRunning)
            Stage = RemovalStage.None;
        _cancellation = null;
        IsCancelling = false;
        _session.End();
    }

    private void Clear()
    {
        _plan = null;
        Record = null;
        Rows = [];
        (Summary, Notice, Message, ProgressText, CurrentPath) = ("", "", "", "", "");
        IsLowConfidenceAccepted = false;
        Stage = RemovalStage.None;
    }

    private static bool IsExpected(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException;
}
