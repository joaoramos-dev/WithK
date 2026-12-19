using System.Diagnostics;

namespace WithK.TestKit;

/// <summary>
/// Árvore de arquivos artificial e isolada para testes (spec §11: nunca depender de arquivos reais do Windows).
/// Fica sob a pasta de saída dos testes, fora de AppData, e é removida no Dispose.
/// Só apaga a própria raiz que criou; a exclusão recursiva do .NET remove junctions sem seguir o destino.
/// </summary>
public sealed class SandboxBuilder : IDisposable
{
    public SandboxBuilder(DateTimeOffset? now = null)
    {
        Now = now ?? FakeClock.DefaultStart;
        Root = Path.Combine(AppContext.BaseDirectory, "sandbox", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    /// <summary>Instante de referência para as idades dos arquivos.</summary>
    public DateTimeOffset Now { get; }

    public string PathOf(string relative) => System.IO.Path.Combine(Root, relative);

    public string Dir(string relative) => Directory.CreateDirectory(PathOf(relative)).FullName;

    /// <summary>Cria um arquivo com tamanho, idade (dias antes de <see cref="Now"/>) e conteúdo de preenchimento.</summary>
    public string File(string relative, int sizeBytes = 16, int ageDays = 400, byte fill = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeBytes);
        var path = PathOf(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var data = new byte[sizeBytes];
        Array.Fill(data, fill);
        System.IO.File.WriteAllBytes(path, data);
        var t = Now.UtcDateTime.AddDays(-ageDays);
        System.IO.File.SetCreationTimeUtc(path, t);
        System.IO.File.SetLastWriteTimeUtc(path, t);
        System.IO.File.SetLastAccessTimeUtc(path, t);
        return path;
    }

    /// <summary>Cria uma junction (não exige administrador). Retorna o caminho do link.</summary>
    public string Junction(string relative, string target)
    {
        var link = PathOf(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(link)!);
        var psi = new ProcessStartInfo("cmd.exe")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("mklink");
        psi.ArgumentList.Add("/J");
        psi.ArgumentList.Add(link);
        psi.ArgumentList.Add(target);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Não foi possível iniciar o cmd.exe.");
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException("mklink /J falhou: " + p.StandardError.ReadToEnd());
        return link;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Arquivo ainda aberto por um teste: a pasta fica para a próxima limpeza da saída de build.
        }
        catch (UnauthorizedAccessException)
        {
            // Idem.
        }
    }
}
