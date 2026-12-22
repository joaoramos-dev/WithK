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

public enum PurgeStage
{
    None,
    Checking,
    Review,
    Deleting,
    Result,
}

/// <summary>
/// Revisão, confirmação e resultado de uma exclusão definitiva. É o único lugar que pode transformar um plano em
/// autorização, e só pelo comando do botão de confirmar.
/// </summary>
public sealed partial class PurgeViewModel : PageViewModel, IDisposable
{
    /// <summary>Abaixo disso, avisa que o item é recente: talvez a falta dele ainda não tenha sido notada.</summary>
    internal static readonly TimeSpan Recent = TimeSpan.FromDays(7);

    private readonly QuarantinePurger _purger;
    private readonly AnalysisSession _session;
    private readonly IClock _clock;
    private readonly ILogger<PurgeViewModel> _logger;
    private CancellationTokenSource? _cancellation;
    private Task _running = Task.CompletedTask;
    private IReadOnlyList<QuarantinedItem> _items = [];
    private PurgePlan? _plan;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsReview), nameof(IsDeleting), nameof(Heading), nameof(CanGoBack), nameof(NeedsConfirmation), nameof(NeedsLastCopies), nameof(ConfirmText))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(CancelCommand))]
    private PurgeStage _stage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CancelText))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private bool _isCancelling;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _isPermanentAccepted;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _isLastCopiesAccepted;

    [ObservableProperty]
    private IReadOnlyList<RemovalRowViewModel> _rows = [];

    [ObservableProperty]
    private string _summary = "";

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
    [NotifyPropertyChangedFor(nameof(Heading))]
    private PurgeResult? _result;

    public PurgeViewModel(QuarantinePurger purger, AnalysisSession session, IClock clock, ILogger<PurgeViewModel> logger)
        : base(PageKey.Purge, "Exclusão definitiva")
    {
        ArgumentNullException.ThrowIfNull(session);
        (_purger, _session, _clock, _logger) = (purger, session, clock, logger);
        session.ActivityChanged += (_, _) => ConfirmCommand.NotifyCanExecuteChanged();
    }

    public bool IsRunning => Stage is PurgeStage.Checking or PurgeStage.Deleting;

    public bool IsReview => Stage == PurgeStage.Review;

    public bool IsDeleting => Stage == PurgeStage.Deleting;

    public bool CanGoBack => !IsRunning;

    public bool HasMessage => Message.Length > 0;

    public bool NeedsConfirmation => IsReview && _plan is { Items.Count: > 0 };

    public bool NeedsLastCopies => IsReview && _plan?.HasLastCopies == true;

    public string Heading => Stage switch
    {
        PurgeStage.Checking => "Conferindo os itens",
        PurgeStage.Review => _plan?.Items.Count > 0 ? "Excluir para sempre?" : "Nada pode ser excluído agora",
        PurgeStage.Deleting => "Excluindo para sempre",
        PurgeStage.Result => Result is not { } r || r.Entries.All(e => e.State != EntryState.Deleted) ? "Nenhum arquivo foi excluído"
            : r.Entries.All(e => e.State == EntryState.Deleted) ? "Exclusão concluída" : "Exclusão concluída em parte",
        _ => "Nenhuma exclusão em andamento",
    };

    public string ConfirmText => $"Excluir {Formatting.Count(_plan?.Items.Count ?? 0, "item", "itens")} para sempre";

    public string CancelText => IsCancelling ? "Cancelando…" : "Cancelar";

    /// <summary>Confere os itens e procura as cópias que ficaram. Não altera nada.</summary>
    public Task ReviewAsync(IReadOnlyList<QuarantinedItem> items) =>
        IsRunning || items.Count == 0 || !_session.TryBegin(SessionActivity.Removal) ? Task.CompletedTask : _running = CheckAsync(items);

    public Task StopAsync()
    {
        Cancel();
        return _running;
    }

    public void Dispose() => _cancellation?.Dispose();

    private bool CanConfirm() => NeedsConfirmation && IsPermanentAccepted && (IsLastCopiesAccepted || !NeedsLastCopies) && _session.Activity == SessionActivity.None;

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task ConfirmAsync()
    {
        if (!CanConfirm() || _plan is not { } plan)
            return;
        if (PurgeApproval.Grant(plan, IsPermanentAccepted, IsLastCopiesAccepted, _clock.UtcNow) is not { } approval)
        {
            await ReviewAsync(_items);
            Message = "A revisão tinha mais de 10 minutos, então os itens foram conferidos de novo. Confira a lista antes de confirmar.";
            return;
        }
        if (_session.TryBegin(SessionActivity.Removal))
            await (_running = DeleteAsync(approval));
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

    [RelayCommand]
    private void Back()
    {
        if (IsRunning)
            return;
        // Sair da revisão a descarta: voltar mais tarde exige conferir e confirmar de novo.
        Clear();
        NavigateTo(PageKey.History);
    }

    private async Task CheckAsync(IReadOnlyList<QuarantinedItem> items)
    {
        Clear();
        _items = items;
        Stage = PurgeStage.Checking;
        try
        {
            using var cancellation = _cancellation = new CancellationTokenSource();
            var progress = new ThrottledProgress<int>(n =>
            {
                if (Stage == PurgeStage.Checking)
                    ProgressText = Formatting.Count(n, "arquivo conferido", "arquivos conferidos");
            });
            var plan = await _purger.PlanAsync(items, progress, cancellation.Token);
            var now = _clock.UtcNow;
            Rows = await Task.Run(() => RemovalRowViewModel.Of(plan, now));
            _plan = plan;
            Summary = plan.Items.Count == 0
                ? "Nenhum dos itens marcados passou na conferência. Veja o motivo de cada um."
                : $"{Formatting.Count(plan.Items.Count, "item", "itens")}, {Formatting.Count(plan.FileCount, "arquivo", "arquivos")}, {Formatting.Size(plan.Bytes)}. Eles saem do disco sem passar pela Lixeira, e o WithK não consegue recuperá-los.";
            var recent = plan.Items.Count(i => now - i.Item.MovedUtc < Recent);
            Notice = recent == 0 ? ""
                : $"{Formatting.Count(recent, "item está guardado", "itens estão guardados")} há menos de 7 dias. Esperar alguns dias dá tempo de notar se algum programa sente falta.";
            Stage = PurgeStage.Review;
        }
        catch (OperationCanceledException)
        {
            Clear();
            NavigateTo(PageKey.History);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            AppLog.OperationFailed(_logger, ex);
            Stage = PurgeStage.Review;
            Message = "Não foi possível conferir os itens: " + ex.Message;
        }
        finally
        {
            Finish();
        }
    }

    private async Task DeleteAsync(PurgeApproval approval)
    {
        (Message, ProgressText, CurrentPath, Progress) = ("", "", "", 0);
        Stage = PurgeStage.Deleting;
        AppLog.PurgeStarted(_logger, approval.Plan.Items.Count, approval.Plan.FileCount, approval.Plan.Bytes);
        try
        {
            using var cancellation = _cancellation = new CancellationTokenSource();
            var result = await _purger.ExecuteAsync(approval, new ThrottledProgress<OperationProgress>(ShowProgress), cancellation.Token);
            var deleted = result.Entries.Where(e => e.State == EntryState.Deleted).ToList();
            AppLog.PurgeFinished(_logger, deleted.Count, result.Entries.Count);
            _plan = null;
            Rows = await Task.Run(() => RemovalRowViewModel.Of(result));
            var kept = result.Entries.Count - deleted.Count;
            Summary = $"{Formatting.Count(deleted.Count, "arquivo excluído", "arquivos excluídos")}"
                + (kept > 0 ? $"  ·  {Formatting.Count(kept, "arquivo não foi excluído", "arquivos não foram excluídos")}" : "") + ".";
            // O que o Windows informa, e não a soma dos tamanhos: outros programas também gastam e liberam espaço.
            Notice = deleted.Count == 0 ? "" : string.Join(" ", from before in result.Before
                                                               join after in result.After on before.Root equals after.Root
                                                               select $"Espaço livre em {before.Root.TrimEnd('\\')} {Formatting.Size(before.FreeBytes)} antes, {Formatting.Size(after.FreeBytes)} agora.");
            Result = result;
            Stage = PurgeStage.Result;
            if (result.Stopped)
                Message = "A exclusão parou porque o registro não pôde ser gravado. Sem ele, nada é excluído.";
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            AppLog.OperationFailed(_logger, ex);
            Clear();
            Message = "A exclusão não pôde continuar: " + ex.Message + " O que ainda está guardado aparece em Histórico.";
        }
        finally
        {
            Finish();
        }
    }

    private void ShowProgress(OperationProgress p)
    {
        if (!IsDeleting)
            return;
        Progress = p.Total > 0 ? (double)p.Done / p.Total : 0;
        ProgressText = $"{Formatting.Count(p.Done)} de {Formatting.Count(p.Total, "arquivo", "arquivos")}";
        CurrentPath = p.CurrentPath ?? CurrentPath;
    }

    private void Finish()
    {
        if (IsRunning)
            Stage = PurgeStage.None;
        _cancellation = null;
        IsCancelling = false;
        _session.End();
    }

    private void Clear()
    {
        _plan = null;
        Result = null;
        Rows = [];
        (Summary, Notice, Message, ProgressText, CurrentPath) = ("", "", "", "", "");
        (IsPermanentAccepted, IsLastCopiesAccepted) = (false, false);
        Stage = PurgeStage.None;
    }

    private static bool IsExpected(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException;
}
