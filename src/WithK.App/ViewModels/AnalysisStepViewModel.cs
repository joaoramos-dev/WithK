using CommunityToolkit.Mvvm.ComponentModel;
using WithK.Application.Analysis;

namespace WithK.App.ViewModels;

public enum StepState
{
    Pending,
    Active,
    Done,
}

public sealed partial class AnalysisStepViewModel(AnalysisStep step, string title) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private StepState _state;

    /// <summary>Contagem da própria etapa, quando existe.</summary>
    [ObservableProperty]
    private string _detail = "";

    public AnalysisStep Step { get; } = step;

    public string Title { get; } = title;

    public string AccessibleName => Title + State switch
    {
        StepState.Active => ", em andamento",
        StepState.Done => ", concluída",
        _ => ", pendente",
    };
}
