using WithK.Application.Assistant;

namespace WithK.App.ViewModels;

/// <summary>Textos da IA opcional: nomes, destino do que é enviado e o que fazer em cada falha.</summary>
public static class AssistantTexts
{
    public static string Name(AssistantService service) => service switch
    {
        AssistantService.Ollama => "Ollama",
        AssistantService.LmStudio => "LM Studio",
        AssistantService.Claude => "Claude",
        _ => "Outro serviço",
    };

    /// <summary>Quem recebe o texto, com o endereço.</summary>
    public static string Destination(AssistantSettings settings) => settings.Service switch
    {
        AssistantService.Claude => "Anthropic (api.anthropic.com)",
        AssistantService.Compatible => settings.Endpoint?.Host ?? "",
        var local => $"{Name(local)} ({settings.Endpoint?.Authority})",
    };

    public static string Source(AssistantSettings settings) =>
        (settings.Service == AssistantService.Compatible ? settings.Endpoint?.Host : Name(settings.Service)) + ", modelo " + settings.Model;

    /// <summary>Aviso que acompanha a prévia. Só aparece quando o texto pode sair da máquina.</summary>
    public static string Leaving(AssistantSettings settings, ModelLocation location) => location switch
    {
        ModelLocation.Unconfirmed => $"O {Name(settings.Service)} não confirma onde este modelo roda. O texto abaixo pode sair desta máquina.",
        _ when settings.IsLocalService => $"Este modelo roda na nuvem do {Name(settings.Service)}. O texto abaixo sai desta máquina.",
        _ => $"O texto abaixo sai desta máquina e vai para {Destination(settings)}.",
    };

    public static string Failure(AssistantFailure failure, AssistantSettings settings) => failure switch
    {
        AssistantFailure.BadAddress when settings.IsLocalService => "O endereço não vale. Um serviço local precisa estar nesta máquina, como em " + AssistantSettings.DefaultAddress(settings.Service) + ".",
        AssistantFailure.BadAddress => "O endereço não vale. Ele precisa começar com https://.",
        AssistantFailure.MissingKey => "Falta a chave deste serviço. Guarde uma na página IA.",
        AssistantFailure.InvalidKey => "O serviço recusou a chave. Confira se ela foi copiada inteira e se ainda vale.",
        AssistantFailure.NoCredit => "A conta do serviço está sem crédito.",
        AssistantFailure.RateLimited => "O serviço atingiu o limite de uso. Espere um pouco e tente de novo.",
        AssistantFailure.ServiceOff => $"O {Name(settings.Service)} não respondeu. Abra-o nesta máquina e tente de novo.",
        AssistantFailure.Offline => "Não foi possível falar com o serviço. Confira a internet e o endereço.",
        AssistantFailure.ServiceError => "O serviço respondeu com um erro ou não é o esperado neste endereço. Tente de novo mais tarde.",
        AssistantFailure.Rejected => "O serviço não aceitou a pergunta. Este modelo pode não servir para isso: escolha outro.",
        AssistantFailure.ModelNotFound => "O modelo não foi encontrado. Escolha um na página IA.",
        AssistantFailure.Refused => "O modelo não quis responder sobre este item.",
        AssistantFailure.CutOff => "A resposta veio cortada e foi descartada. Tente de novo ou use outro modelo.",
        AssistantFailure.BadFormat => "A resposta veio fora do formato e foi descartada. Tente de novo ou use outro modelo.",
        AssistantFailure.TimedOut => "O serviço demorou demais. Tente de novo ou use um modelo menor.",
        AssistantFailure.TooLarge => "O serviço enviou uma resposta grande demais, e ela foi descartada.",
        AssistantFailure.NoLongerLocal => "O modelo deixou de rodar nesta máquina, e nada foi enviado. Pergunte de novo para ver o que sairia.",
        _ => "Não foi possível consultar a IA.",
    };
}
