using CommunityToolkit.Mvvm.ComponentModel;

namespace WithK.App.ViewModels;

/// <summary>Página navegável do shell. Nesta fase todas são placeholders.</summary>
public partial class PageViewModel(string key, string title, string description) : ObservableObject
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    public string Description { get; } = description;
}
