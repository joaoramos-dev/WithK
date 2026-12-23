using System.Diagnostics;
using System.Security.Principal;

namespace WithK.TestKit;

/// <summary>
/// Árvore de arquivos artificial e isolada para testes (spec §11: nunca depender de arquivos reais do Windows).
/// Fica sob a pasta de saída dos testes, fora de AppData, e é removida no Dispose.
/// Só apaga a própria raiz que criou; a exclusão recursiva do .NET remove junctions sem seguir o destino.
/// </summary>
public sealed class SandboxBuilder : IDisposable
{
    private static readonly Lazy<bool> SymlinkSupport = new(ProbeSymlinkSupport);
    private readonly List<string> _deniedDirectories = [];

    public SandboxBuilder(DateTimeOffset? now = null)
    {
        Now = now ?? FakeClock.DefaultStart;
        Root = Path.Combine(AppContext.BaseDirectory, "sandbox", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Root);
    }

    private SandboxBuilder(string root)
    {
        Now = FakeClock.DefaultStart;
        Root = root;
    }

    /// <summary>
    /// Usa uma pasta de teste que outro processo criou. Null para qualquer pasta que não seja uma delas: precisa existir,
    /// ficar em <c>sandbox</c> ao lado do programa, ter o nome gerado aqui e não ser um link.
    /// </summary>
    public static SandboxBuilder? Attach(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var full = Path.GetFullPath(root);
        var name = Path.GetFileName(full);
        return string.Equals(Path.GetDirectoryName(full), Path.Combine(AppContext.BaseDirectory, "sandbox"), StringComparison.OrdinalIgnoreCase)
            && name.Length == 10 && name.All(char.IsAsciiHexDigitLower)
            && Directory.Exists(full) && (System.IO.File.GetAttributes(full) & FileAttributes.ReparsePoint) == 0
            ? new SandboxBuilder(full) : null;
    }

    /// <summary>Verdadeiro se o processo pode criar links simbólicos (modo desenvolvedor ou administrador).</summary>
    public static bool CanCreateSymlinks => SymlinkSupport.Value;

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

    /// <summary>Cria <paramref name="count"/> arquivos vazios em subpastas de <paramref name="perDirectory"/> itens.</summary>
    public string Bulk(string relative, int count, int perDirectory = 1000)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfLessThan(perDirectory, 1);
        var root = Dir(relative);
        string? dir = null;
        for (var i = 0; i < count; i++)
        {
            if (i % perDirectory == 0)
                dir = Directory.CreateDirectory(System.IO.Path.Combine(root, $"d{i / perDirectory:D5}")).FullName;
            using var _ = new FileStream(System.IO.Path.Combine(dir!, $"f{i:D7}.dat"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1);
        }
        return root;
    }

    /// <summary>Cria uma junction (não exige administrador). Retorna o caminho do link.</summary>
    public string Junction(string relative, string target)
    {
        var link = PathOf(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(link)!);
        RunTool("cmd.exe", "/c", "mklink", "/J", link, target);
        return link;
    }

    /// <summary>Cria um hardlink para um arquivo existente (não exige administrador). Retorna o caminho do link.</summary>
    public string Hardlink(string relative, string target)
    {
        var link = PathOf(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(link)!);
        RunTool("cmd.exe", "/c", "mklink", "/H", link, target);
        return link;
    }

    /// <summary>Cria um arquivo com o conteúdo exato informado e a idade (dias antes de <see cref="Now"/>).</summary>
    public string FileWithBytes(string relative, byte[] content, int ageDays = 400)
    {
        ArgumentNullException.ThrowIfNull(content);
        var path = PathOf(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, content);
        var t = Now.UtcDateTime.AddDays(-ageDays);
        System.IO.File.SetCreationTimeUtc(path, t);
        System.IO.File.SetLastWriteTimeUtc(path, t);
        System.IO.File.SetLastAccessTimeUtc(path, t);
        return path;
    }

    /// <summary>Cria um link simbólico de pasta; devolve null se o processo não tiver o privilégio necessário.</summary>
    public string? TrySymlinkDirectory(string relative, string target)
    {
        var link = PathOf(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(link)!);
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return link;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Nega ao usuário atual a listagem da pasta (ACL). A negação é removida no Dispose.</summary>
    public string DenyListing(string relative)
    {
        var dir = Dir(relative);
        RunTool("icacls.exe", dir, "/deny", $"*{CurrentUserSid()}:(RD)");
        _deniedDirectories.Add(dir);
        return dir;
    }

    /// <summary>Foto do estado da árvore: caminho, tamanho, datas de criação, escrita e último acesso (arquivos), atributos. Não segue links.</summary>
    public IReadOnlyList<string> Snapshot()
    {
        var lines = new List<string>();
        var pending = new Stack<string>();
        pending.Push(Root);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            foreach (var info in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                var length = info is FileInfo f ? f.Length : -1;
                var access = info is FileInfo ? info.LastAccessTimeUtc.Ticks : 0; // pastas: a própria listagem pode atualizar
                lines.Add($"{info.FullName}|{length}|{info.CreationTimeUtc.Ticks}|{info.LastWriteTimeUtc.Ticks}|{access}|{(int)info.Attributes}");
                if (info is DirectoryInfo && (info.Attributes & FileAttributes.ReparsePoint) == 0 && !_deniedDirectories.Contains(info.FullName))
                    pending.Push(info.FullName);
            }
        }
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    /// <summary>
    /// O NTFS atualiza a data de escrita das pastas com atraso depois que os arquivos recém-criados são fechados.
    /// Espera a árvore parar de mudar para a foto inicial não confundir isso com escrita do código testado.
    /// </summary>
    public async Task<IReadOnlyList<string>> StableSnapshotAsync()
    {
        var previous = Snapshot();
        for (var i = 0; i < 25; i++)
        {
            await Task.Delay(200);
            var current = Snapshot();
            if (previous.SequenceEqual(current))
                return current;
            previous = current;
        }
        throw new InvalidOperationException("A sandbox não estabilizou em 5 s.");
    }

    public void Dispose()
    {
        foreach (var dir in _deniedDirectories)
        {
            try
            {
                RunTool("icacls.exe", dir, "/remove:d", $"*{CurrentUserSid()}");
            }
            catch (InvalidOperationException)
            {
                // Sem a remoção, o Delete abaixo falha e a pasta fica para limpeza manual.
            }
        }

        // Indexador e antivírus seguram handles por instantes depois que os arquivos são criados;
        // a exclusão pode falhar de forma transitória com "pasta não vazia" ou "em uso".
        for (var attempt = 1; attempt <= 5 && Directory.Exists(Root); attempt++)
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(100 * attempt);
            }
            catch (UnauthorizedAccessException) when (attempt < 5)
            {
                Thread.Sleep(100 * attempt);
            }
            catch (IOException)
            {
                // Persistiu: a pasta fica para a próxima limpeza da saída de build.
            }
            catch (UnauthorizedAccessException)
            {
                // Idem.
            }
        }
    }

    private static string CurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("SID do usuário atual indisponível.");
    }

    private static void RunTool(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Não foi possível iniciar {exe}.");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"{exe} falhou ({p.ExitCode}): {stderr}{stdout.Result}");
    }

    private static bool ProbeSymlinkSupport()
    {
        var probe = Path.Combine(AppContext.BaseDirectory, "sandbox", "probe-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(probe)!);
            Directory.CreateSymbolicLink(probe, AppContext.BaseDirectory);
            Directory.Delete(probe);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
