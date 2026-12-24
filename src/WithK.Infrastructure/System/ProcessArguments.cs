using System.Text.RegularExpressions;
using WithK.Domain.Files;

namespace WithK.Infrastructure.SystemContext;

/// <summary>
/// Tira dos argumentos de um processo só o que a análise precisa. O resto é descartado aqui: linhas de comando podem
/// ter senhas e nomes de documentos.
/// </summary>
internal static partial class ProcessArguments
{
    private static readonly string[] ScriptExtensions = [".js", ".cjs", ".mjs"];
    private static readonly string[] DataOptions = ["--user-data-dir", "-user-data-dir", "--profile", "-profile"];

    public static (IReadOnlyList<string> Scripts, string? DataDirectory) Parse(IReadOnlyList<string> arguments)
    {
        var scripts = new List<string>();
        string? data = null;
        for (var i = 1; i < arguments.Count; i++) // o primeiro é o próprio programa
        {
            var argument = arguments[i];
            var split = argument.IndexOf('=', StringComparison.Ordinal);
            var name = split < 0 ? argument : argument[..split];
            if (DataOptions.Contains(name, StringComparer.OrdinalIgnoreCase))
                data ??= Folder(split < 0 ? arguments.ElementAtOrDefault(i + 1) : argument[(split + 1)..]);
            else if (!argument.StartsWith('-') && ScriptExtensions.Contains(Path.GetExtension(argument), StringComparer.OrdinalIgnoreCase))
                scripts.Add(Path.GetFileName(argument));
        }
        return (scripts, data);
    }

    /// <summary>
    /// Pacote Node.js do primeiro script, como <c>ferramenta</c> em <c>…\node_modules\ferramenta\dist\index.js</c>. Só o nome
    /// do pacote sai daqui. Null se o script não está em um pacote.
    /// </summary>
    public static string? Package(IReadOnlyList<string> arguments)
    {
        var script = arguments.Skip(1).FirstOrDefault(a => !a.StartsWith('-'));
        if (script is null || !ScriptExtensions.Contains(Path.GetExtension(script), StringComparer.OrdinalIgnoreCase))
            return null;
        // O npx abre "node_modules\.bin\..\ferramenta\…": resolve só o texto, sem consultar o disco.
        var parts = (Path.IsPathFullyQualified(script) ? Path.GetFullPath(script) : script).Split('\\', '/');
        var root = Array.FindLastIndex(parts, p => string.Equals(p, "node_modules", StringComparison.OrdinalIgnoreCase));
        if (root < 0 || root + 2 >= parts.Length)
            return null;
        var name = parts[root + 1];
        if (name.StartsWith('@') && root + 3 < parts.Length)
            name += "/" + parts[root + 2];
        return PackageName().IsMatch(name) ? name : null;
    }

    /// <summary>Formato que o npm aceita. Um nome fora dele não é mostrado.</summary>
    [GeneratedRegex(@"^(@[A-Za-z0-9_~-][A-Za-z0-9._~-]*/)?[A-Za-z0-9_~-][A-Za-z0-9._~-]{0,213}$", RegexOptions.CultureInvariant)]
    private static partial Regex PackageName();

    private static string? Folder(string? text)
    {
        var path = text?.Trim().Trim('"').Replace('/', '\\');
        return path is { Length: > 0 } && Path.IsPathFullyQualified(path) && PathSafety.Problem(Path.TrimEndingDirectorySeparator(path)) is null
            ? Path.TrimEndingDirectorySeparator(path) : null;
    }
}
