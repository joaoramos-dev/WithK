using WithK.App.Design;
using WithK.Domain.Recommendations;

namespace WithK.App.ViewModels;

/// <summary>Um motivo passageiro e o que ele segura. Só informa: não há o que marcar aqui.</summary>
public sealed class AlmostFreeViewModel(AlmostFreeGroup group)
{
    public string Title { get; } = group.Reason switch
    {
        HeldBy.OpenApp => $"Feche {group.App} e analise de novo",
        HeldBy.RecentProfile => "Espere os perfis recentes ficarem parados",
        _ => "Espere os temporários recentes ficarem parados",
    };

    public string Description { get; } = group.Reason switch
    {
        HeldBy.OpenApp => "O programa estava aberto na análise e pode estar usando estes arquivos.",
        HeldBy.RecentProfile => "Perfis descartáveis de navegador só são sugeridos depois de 1 dia sem mudanças.",
        _ => "Temporários só são sugeridos depois de 7 dias sem mudanças.",
    };

    public string TotalText { get; } = $"{Formatting.Count(group.Items.Count, "item", "itens")}, {Formatting.Size(group.Bytes)}";

    public string AccessibleName => $"{Title}: {TotalText}";
}
