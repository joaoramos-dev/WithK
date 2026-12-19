using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WithK.App.ViewModels;

public sealed partial class ShellViewModel : ObservableObject
{
    public ShellViewModel()
    {
        Pages =
        [
            new PageViewModel("dashboard", "Visão geral", "Espaço da unidade, última análise e recomendações prioritárias. Disponível na Fase 07."),
            new PageViewModel("analysis", "Análise", "Escolha de locais e progresso da varredura, sem percentual artificial. Disponível nas Fases 03 e 07."),
            new PageViewModel("results", "Resultados", "Recomendações explicáveis por categoria e confiança. Disponível na Fase 08."),
            new PageViewModel("history", "Histórico", "Operações registradas e restauração da quarentena. Disponível na Fase 10."),
        ];
        _current = Pages[0];
    }

    public IReadOnlyList<PageViewModel> Pages { get; }

    [ObservableProperty]
    private PageViewModel _current;

    public string Version { get; } = "v" + (typeof(ShellViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");

    [RelayCommand]
    private void Navigate(PageViewModel? page)
    {
        if (page != null)
            Current = page;
    }
}
