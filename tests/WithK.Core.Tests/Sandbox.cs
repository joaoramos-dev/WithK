using System.Diagnostics;
using WithK.Core;

namespace WithK.Core.Tests;

/// <summary>Árvore de arquivos descartável fora de AppData, com contexto de sistema falso.</summary>
public sealed class Sandbox : IDisposable
{
    public static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    public string Root { get; }
    public string Temp { get; }
    public string Protected { get; }
    public string Data { get; }

    public Sandbox()
    {
        Root = Path.Combine(AppContext.BaseDirectory, "sandbox-" + Guid.NewGuid().ToString("N")[..8]);
        Temp = Directory.CreateDirectory(Path.Combine(Root, "Temp")).FullName;
        Protected = Directory.CreateDirectory(Path.Combine(Root, "FakeWindows")).FullName;
        Data = Directory.CreateDirectory(Path.Combine(Root, "Data")).FullName;
    }

    public SystemContext Context(params string[] extraProtected) => new()
    {
        ProtectedRoots = new[] { Protected }.Concat(extraProtected).ToList(),
        UserTempDirs = new[] { PathUtil.Normalize(Temp) },
        LastAccessReliable = false,
    };

    public string File(string relative, int sizeBytes = 16, int ageDays = 400, byte fill = 1)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var data = new byte[sizeBytes];
        Array.Fill(data, fill);
        System.IO.File.WriteAllBytes(path, data);
        var t = Now.AddDays(-ageDays);
        System.IO.File.SetLastWriteTimeUtc(path, t);
        System.IO.File.SetCreationTimeUtc(path, t);
        return path;
    }

    /// <summary>Cria uma junction (não requer privilégio de administrador).</summary>
    public string Junction(string relative, string target)
    {
        var link = Path.Combine(Root, relative);
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException("mklink falhou: " + p.StandardError.ReadToEnd());
        return link;
    }

    public void Dispose()
    {
        // Exclusão recursiva do .NET remove junctions sem seguir o destino.
        try { Directory.Delete(Root, true); } catch { }
    }
}
