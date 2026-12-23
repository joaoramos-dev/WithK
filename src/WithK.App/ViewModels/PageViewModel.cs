using CommunityToolkit.Mvvm.ComponentModel;

namespace WithK.App.ViewModels;

public enum PageKey
{
    Overview,
    Analysis,
    Results,
    History,
    Assistant,

    /// <summary>Não aparece no menu: só se chega a ela pela lista, pelo histórico ou depois de uma interrupção.</summary>
    Removal,

    /// <summary>Não aparece no menu: só se chega a ela pelos itens marcados na quarentena.</summary>
    Purge,
}

/// <summary>Página navegável do shell.</summary>
public abstract partial class PageViewModel(PageKey key, string title) : ObservableObject
{
    [ObservableProperty]
    private bool _isCurrent;

    public PageKey Key { get; } = key;

    public string Title { get; } = title;

    /// <summary>Pedido para trocar de página; o shell atende.</summary>
    public event EventHandler<PageKey>? NavigationRequested;

    /// <summary>A página ficou visível.</summary>
    public virtual void OnActivated()
    {
    }

    protected void NavigateTo(PageKey key) => NavigationRequested?.Invoke(this, key);
}
