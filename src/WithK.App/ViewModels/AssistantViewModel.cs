using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WithK.Application.Assistant;

namespace WithK.App.ViewModels;

/// <summary>Página da IA opcional: ligar, escolher o serviço e o modelo, guardar a chave e testar.</summary>
public sealed partial class AssistantViewModel : PageViewModel
{
    private readonly IExplanationProvider _provider;
    private readonly ISecretStore _secrets;
    private readonly IAssistantSettingsStore _store;

    /// <summary>Endereço e modelo de cada serviço nesta sessão: olhar outro serviço não apaga o que foi escrito.</summary>
    private readonly Dictionary<AssistantService, (string Model, string Address)> _typed = [];
    private CancellationTokenSource? _running;
    private bool _switching;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private string _model;

    [ObservableProperty]
    private string _address;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModels))]
    private IReadOnlyList<string> _models = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsKeyEntry))]
    private bool _hasKey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestCommand), nameof(FindModelsCommand))]
    private bool _isRunning;

    public AssistantViewModel(IExplanationProvider provider, ISecretStore secrets, IAssistantSettingsStore store)
        : base(PageKey.Assistant, "IA (opcional)")
    {
        ArgumentNullException.ThrowIfNull(store);
        _provider = provider;
        _secrets = secrets;
        _store = store;
        Settings = store.Load();
        _isEnabled = Settings.Enabled;
        _model = Settings.Model;
        _address = Settings.Address;
        Services = [.. Enum.GetValues<AssistantService>().Select(s => new FilterOption<AssistantService>(s, AssistantTexts.Name(s), Choose, isSelected: s == Settings.Service))];
        RefreshKey();
    }

    /// <summary>Escolhas em vigor.</summary>
    public AssistantSettings Settings { get; private set; }

    public event EventHandler? SettingsChanged;

    public IReadOnlyList<FilterOption<AssistantService>> Services { get; }

    public bool NeedsAddress => Settings.Service != AssistantService.Claude;

    public bool NeedsKey => Settings.NeedsKey;

    public bool NeedsKeyEntry => NeedsKey && !HasKey;

    public bool HasModels => Models.Count > 0;

    public bool HasMessage => Message.Length > 0;

    public string ServiceText => Settings.Service switch
    {
        AssistantService.Ollama => "Roda nesta máquina, e o texto não sai dela. O Ollama também oferece modelos na nuvem: com eles, o WithK mostra o que vai ser enviado e pergunta antes.",
        AssistantService.LmStudio => "Roda nesta máquina. Ele não informa ao WithK onde o modelo está, por isso o texto é mostrado antes de cada envio.",
        AssistantService.Claude => "O texto vai para a Anthropic, depois que você o vê e autoriza, item por item. É preciso uma chave de API, criada no Claude Console, e o uso é cobrado lá.",
        _ => "Serve para serviços com endereço compatível com o da OpenAI, como https://api.openai.com/v1. O texto sai desta máquina depois que você o vê e autoriza, item por item. O uso é cobrado na sua conta do serviço.",
    };

    public override void OnActivated() => RefreshKey();

    /// <summary>Recebe a chave da tela e a entrega ao Windows. Ela não fica em nenhuma propriedade.</summary>
    public bool SaveKey(string key)
    {
        if (Settings.SecretName is not { } name)
        {
            Message = AssistantTexts.Failure(AssistantFailure.BadAddress, Settings);
            return false;
        }
        try
        {
            _secrets.Save(name, key.Trim());
            Message = "Chave guardada no Gerenciador de Credenciais do Windows.";
        }
        catch (AssistantException)
        {
            Message = "Isto não parece uma chave. Copie-a de novo, sem espaços.";
            return false;
        }
        catch (Win32Exception)
        {
            Message = "O Windows não guardou a chave.";
            return false;
        }
        RefreshKey();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    [RelayCommand]
    private void RemoveKey()
    {
        if (Settings.SecretName is not { } name)
            return;
        try
        {
            _secrets.Remove(name);
            Message = "Chave removida desta máquina. Para que ela deixe de valer, cancele-a também no serviço.";
        }
        catch (Win32Exception)
        {
            Message = "O Windows não removeu a chave.";
        }
        RefreshKey();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool CanCall() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanCall))]
    private Task FindModelsAsync() => RunAsync("Buscando modelos…", async (settings, token) =>
    {
        var found = await _provider.ModelsAsync(settings, token);
        Models = found;
        return found.Count > 0 ? "" : settings.IsLocalService
            ? $"O {AssistantTexts.Name(settings.Service)} está ativo, mas não tem nenhum modelo. Baixe um por ele e busque de novo."
            : "O serviço não informou nenhum modelo.";
    });

    [RelayCommand(CanExecute = nameof(CanCall))]
    private Task TestAsync() => RunAsync("Testando. Um modelo local pode levar alguns minutos…", async (settings, token) =>
    {
        // Um item inventado: nada do usuário é enviado, então não há o que autorizar.
        AssistantOpinion.Parse(await _provider.AskAsync(settings, AssistantQuestion.Test, ModelLocation.Cloud, token));
        return "Funcionou. O modelo respondeu no formato esperado.";
    });

    [RelayCommand]
    private void Cancel() => _running?.Cancel();

    [RelayCommand]
    private void PickModel(string model) => Model = model;

    private async Task RunAsync(string progress, Func<AssistantSettings, CancellationToken, Task<string>> work)
    {
        var settings = Settings;
        using var cancel = new CancellationTokenSource();
        _running = cancel;
        IsRunning = true;
        Message = progress;
        try
        {
            var result = await work(settings, cancel.Token);
            Message = Settings == settings ? result : "";
        }
        catch (AssistantException ex)
        {
            Message = AssistantTexts.Failure(ex.Failure, settings);
        }
        catch (OperationCanceledException)
        {
            Message = "Cancelado.";
        }
        finally
        {
            _running = null;
            IsRunning = false;
        }
    }

    private void Choose(FilterOption<AssistantService> option)
    {
        foreach (var s in Services)
            s.IsSelected = ReferenceEquals(s, option);
        if (option.Value is not { } service || service == Settings.Service)
            return;
        _typed[Settings.Service] = (Model, Address);
        var (model, address) = _typed.TryGetValue(service, out var typed) ? typed
            : (service == AssistantService.Claude ? "claude-opus-5-6" : "", AssistantSettings.DefaultAddress(service));
        _running?.Cancel();
        _switching = true;
        Model = model;
        Address = address;
        _switching = false;
        Models = [];
        Apply(new AssistantSettings(IsEnabled, service, model, address));
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (!value)
            _running?.Cancel();
        Apply(Settings with { Enabled = value });
    }

    partial void OnModelChanged(string value) => Apply(Settings with { Model = value.Trim() });

    partial void OnAddressChanged(string value) => Apply(Settings with { Address = value.Trim() });

    private void Apply(AssistantSettings settings)
    {
        if (_switching || settings == Settings)
            return;
        Settings = settings;
        Message = "";
        try
        {
            _store.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = "Não foi possível gravar esta escolha. Ela vale só até fechar o WithK.";
        }
        OnPropertyChanged(nameof(ServiceText));
        OnPropertyChanged(nameof(NeedsAddress));
        OnPropertyChanged(nameof(NeedsKey));
        RefreshKey();
        OnPropertyChanged(nameof(NeedsKeyEntry));
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshKey()
    {
        try
        {
            HasKey = Settings.SecretName is { } name && _secrets.Has(name);
        }
        catch (Exception ex) when (ex is Win32Exception or ArgumentException)
        {
            HasKey = false;
        }
    }
}
