using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WithK.Application.Assistant;

namespace WithK.App.ViewModels;

public enum QuestionStage
{
    /// <summary>IA desligada ou nenhum item aberto: o bloco não aparece.</summary>
    Hidden,
    Ready,

    /// <summary>Conferindo onde o modelo roda. O item ainda não foi enviado.</summary>
    Checking,

    /// <summary>Mostrando o texto, à espera da autorização.</summary>
    Preview,
    Waiting,
    Answered,
    Failed,
}

/// <summary>
/// Bloco "Opinião da IA" do item aberto. Só escreve nas próprias propriedades: não conhece a seleção, e o item não tem
/// como ser mudado por aqui. As respostas ficam na memória e somem ao fechar o programa.
/// </summary>
public sealed partial class QuestionViewModel : ObservableObject
{
    private readonly AssistantViewModel _assistant;
    private readonly IExplanationProvider _provider;
    private readonly PrivateNames _names;
    private readonly Dictionary<string, Answer> _answers = new(StringComparer.OrdinalIgnoreCase);
    private ResultItemViewModel? _item;
    private Pending? _pending;
    private CancellationTokenSource? _running;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible), nameof(IsReady), nameof(IsBusy), nameof(IsPreview), nameof(IsAnswered), nameof(IsFailed), nameof(BusyText))]
    private QuestionStage _stage;

    [ObservableProperty]
    private string _previewNotice = "";

    [ObservableProperty]
    private string _previewText = "";

    [ObservableProperty]
    private string _failureText = "";

    [ObservableProperty]
    private Answer? _current;

    public QuestionViewModel(AssistantViewModel assistant, IExplanationProvider provider, PrivateNames names)
    {
        ArgumentNullException.ThrowIfNull(assistant);
        _assistant = assistant;
        _provider = provider;
        _names = names;
        assistant.SettingsChanged += (_, _) =>
        {
            // Respostas de outro modelo não são mostradas como se fossem do atual.
            _answers.Clear();
            Reset(_item);
        };
    }

    public bool IsVisible => Stage != QuestionStage.Hidden;

    public bool IsReady => Stage == QuestionStage.Ready;

    public bool IsBusy => Stage is QuestionStage.Checking or QuestionStage.Waiting;

    public bool IsPreview => Stage == QuestionStage.Preview;

    public bool IsAnswered => Stage == QuestionStage.Answered;

    public bool IsFailed => Stage == QuestionStage.Failed;

    public string BusyText => Stage == QuestionStage.Checking ? "Conferindo onde o modelo roda…" : "Esperando a resposta…";

    /// <summary>Troca o item. Uma pergunta em andamento é cancelada: a resposta dela não apareceria em lugar nenhum.</summary>
    public void Show(ResultItemViewModel? item)
    {
        if (!ReferenceEquals(item, _item))
            Reset(item);
    }

    private void Reset(ResultItemViewModel? item)
    {
        Stop();
        _item = item;
        FailureText = "";
        Current = item is not null && _answers.TryGetValue(item.Path, out var answer) ? answer : null;
        Stage = item is null || !_assistant.Settings.Enabled ? QuestionStage.Hidden
            : Current is not null ? QuestionStage.Answered : QuestionStage.Ready;
    }

    /// <summary>Nova análise: os itens são outros.</summary>
    public void Clear()
    {
        _answers.Clear();
        Reset(null);
    }

    [RelayCommand]
    private async Task AskAsync()
    {
        if (_item is not { } item || !_assistant.Settings.Enabled || IsBusy)
            return;
        var settings = _assistant.Settings;
        var question = AssistantQuestion.For(item.Item, item.SizeText, item.ActivityText, item.CategoryText, _names);
        Stage = QuestionStage.Checking;
        await RunAsync(settings, async token =>
        {
            var location = await _provider.LocateAsync(settings, token);
            token.ThrowIfCancellationRequested();
            var pending = new Pending(item.Path, settings, question, location);
            if (location == ModelLocation.ThisMachine)
            {
                await SendAsync(pending, token);
                return;
            }
            _pending = pending;
            PreviewNotice = AssistantTexts.Leaving(settings, location);
            PreviewText = question.Data + "\n\nInstruções fixas do WithK, enviadas junto:\n" + AssistantQuestion.Instructions;
            Stage = QuestionStage.Preview;
        });
    }

    /// <summary>Autoriza este texto, para este destino, uma vez.</summary>
    [RelayCommand]
    private async Task SendAsync()
    {
        if (Stage != QuestionStage.Preview || _pending is not { } pending)
            return;
        _pending = null;
        await RunAsync(pending.Settings, token => SendAsync(pending, token));
    }

    [RelayCommand]
    private void Cancel() => Reset(_item);

    private async Task SendAsync(Pending pending, CancellationToken token)
    {
        Stage = QuestionStage.Waiting;
        var opinion = AssistantOpinion.Parse(await _provider.AskAsync(pending.Settings, pending.Question, pending.Location, token));
        token.ThrowIfCancellationRequested();
        Current = _answers[pending.Path] = new Answer(opinion, AssistantTexts.Source(pending.Settings));
        Stage = QuestionStage.Answered;
    }

    private async Task RunAsync(AssistantSettings settings, Func<CancellationToken, Task> work)
    {
        using var cancel = new CancellationTokenSource();
        _running = cancel;
        try
        {
            await work(cancel.Token);
        }
        catch (AssistantException ex) when (!cancel.IsCancellationRequested)
        {
            FailureText = AssistantTexts.Failure(ex.Failure, settings);
            Stage = QuestionStage.Failed;
        }
        catch (Exception ex) when (ex is OperationCanceledException or AssistantException)
        {
            // Quem cancelou já mostrou outro item ou outra etapa.
        }
        finally
        {
            if (ReferenceEquals(_running, cancel))
                _running = null;
        }
    }

    private void Stop()
    {
        _pending = null;
        PreviewNotice = PreviewText = "";
        _running?.Cancel();
        _running = null;
    }

    private sealed record Pending(string Path, AssistantSettings Settings, AssistantQuestion Question, ModelLocation Location);

    /// <summary>Resposta pronta para a tela.</summary>
    public sealed record Answer(AssistantOpinion Opinion, string Source)
    {
        public string CertaintyText => "Certeza que a própria IA declarou: " + Opinion.Certainty switch
        {
            AssistantCertainty.High => "alta",
            AssistantCertainty.Medium => "média",
            _ => "baixa",
        };

        public string SourceText => "Resposta de " + Source + ". Pode estar errada: ela só viu os dados do item, não o conteúdo.";
    }
}
