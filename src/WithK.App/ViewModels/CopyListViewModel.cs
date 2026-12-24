using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WithK.App.Design;
using WithK.App.Services;
using WithK.Application.Assistant;
using WithK.Domain.Classification;

namespace WithK.App.ViewModels;

/// <summary>
/// Prévia do texto para colar em uma IA. Copia só depois do clique, exatamente o que mostra. Não usa a rede, não
/// depende da IA configurada no programa e não conhece a seleção.
/// </summary>
public sealed partial class CopyListViewModel(IClipboardWriter clipboard, PrivateNames names) : ObservableObject
{
    private static readonly ListingLabels Labels = new(Formatting.Size, Formatting.Date, Formatting.Name, Formatting.Name, Formatting.Name);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItems), nameof(SummaryText))]
    [NotifyCanExecuteChangedFor(nameof(CopyCommand))]
    private ItemListing? _listing;

    /// <summary>Resultado do último clique em copiar.</summary>
    [ObservableProperty]
    private string _status = "";

    public bool HasItems => Listing is { Items: > 0 };

    public string SummaryText => Listing is not { Items: > 0 } l ? "Nenhum item recomendado nesta análise."
        : Formatting.Count(l.Items, "item recomendado", "itens recomendados") + "."
            + (l.LeftOut > 0 ? $" {Formatting.Count(l.LeftOut, "menor não coube", "menores não couberam")}." : "");

    internal void Show(IEnumerable<ClassifiedItem> items)
    {
        Status = "";
        Listing = ItemListing.For(items, Labels, names);
    }

    internal void Clear()
    {
        Status = "";
        Listing = null;
    }

    [RelayCommand(CanExecute = nameof(HasItems))]
    private void Copy()
    {
        Status = ""; // copiar de novo também é anunciado
        Status = clipboard.TryCopy(Listing!.Text) ? "Copiado. Cole na IA que você usa." : "Outro programa está usando a área de transferência. Tente de novo.";
    }
}
