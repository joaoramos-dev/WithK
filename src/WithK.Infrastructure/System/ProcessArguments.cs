using WithK.Domain.Files;

namespace WithK.Infrastructure.SystemContext;

/// <summary>
/// Tira dos argumentos de um processo só o que a análise precisa. O resto é descartado aqui: linhas de comando podem
/// ter senhas e nomes de documentos.
/// </summary>
internal static class ProcessArguments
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

    private static string? Folder(string? text)
    {
        var path = text?.Trim().Trim('"').Replace('/', '\\');
        return path is { Length: > 0 } && Path.IsPathFullyQualified(path) && PathSafety.Problem(Path.TrimEndingDirectorySeparator(path)) is null
            ? Path.TrimEndingDirectorySeparator(path) : null;
    }
}
