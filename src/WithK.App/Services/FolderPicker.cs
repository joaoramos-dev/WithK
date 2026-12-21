using Microsoft.Win32;

namespace WithK.App.Services;

public interface IFolderPicker
{
    /// <summary>Null se o usuário cancelar.</summary>
    string? Pick(string title);
}

public sealed class FolderPicker : IFolderPicker
{
    public string? Pick(string title)
    {
        var dialog = new OpenFolderDialog { Title = title, Multiselect = false };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}

/// <summary>Local analisado quando o usuário ainda não escolheu nenhum.</summary>
public sealed record AnalysisDefaults(string Root);
