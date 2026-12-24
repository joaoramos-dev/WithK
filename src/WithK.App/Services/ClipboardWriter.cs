using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace WithK.App.Services;

public interface IClipboardWriter
{
    /// <summary>Falso se outro programa estava usando a área de transferência.</summary>
    bool TryCopy(string text);
}

/// <summary>
/// Copia um texto e pede ao Windows que não o guarde no histórico da área de transferência nem o envie a outros
/// aparelhos. O pedido vale para o Windows; outros gerenciadores de área de transferência podem ignorá-lo.
/// </summary>
public sealed class ClipboardWriter : IClipboardWriter
{
    // Formatos documentados pela Microsoft em "Clipboard Formats".
    public const string History = "CanIncludeInClipboardHistory";
    public const string Cloud = "CanUploadToCloudClipboard";
    public const string Monitors = "ExcludeClipboardContentFromMonitorProcessing";

    public bool TryCopy(string text)
    {
        try
        {
            // Mantém a cópia mesmo depois de fechar o programa.
            Clipboard.SetDataObject(CreateData(text), copy: true);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    public static DataObject CreateData(string text)
    {
        var data = new DataObject();
        data.SetText(text.ReplaceLineEndings(), TextDataFormat.UnicodeText);
        // Cada um é um DWORD; zero é "não".
        foreach (var format in new[] { History, Cloud, Monitors })
            data.SetData(format, new MemoryStream(new byte[4]));
        return data;
    }
}
