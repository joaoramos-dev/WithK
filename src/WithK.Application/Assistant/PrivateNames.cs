using System.Text.RegularExpressions;

namespace WithK.Application.Assistant;

/// <summary>Troca, em qualquer texto, o que identifica a pessoa ou a máquina.</summary>
public sealed partial class PrivateNames
{
    public const string User = "[usuário]";
    public const string Computer = "[computador]";

    private readonly List<(Regex Pattern, string Replacement)> _names;

    /// <param name="users">Nome de login e nome da pasta de perfil, que podem ser diferentes.</param>
    public PrivateNames(IEnumerable<string> users, string computer)
    {
        ArgumentNullException.ThrowIfNull(users);
        _names =
        [
            .. users.Where(u => !string.IsNullOrWhiteSpace(u)).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(u => u.Length).Select(u => (Exact(u), User)),
            .. string.IsNullOrWhiteSpace(computer) ? Array.Empty<(Regex, string)>() : [(Exact(computer), Computer)],
        ];
    }

    public static PrivateNames Current { get; } = new(
        [Environment.UserName, Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))], Environment.MachineName);

    public string Hide(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        // Primeiro a pasta de perfil: vale também para outras contas e para o nome curto (JOAOSI~1).
        text = Profile().Replace(text, "$1" + User);
        text = Email().Replace(text, "[e-mail]");
        text = Sid().Replace(text, "[conta]");
        foreach (var (pattern, replacement) in _names)
            text = pattern.Replace(text, replacement);
        return text;
    }

    /// <summary>
    /// Um nome de quatro letras ou mais é trocado até no meio de outra palavra. Um menor, só inteiro: trocar "ana" em
    /// "banana" deixaria o texto sem sentido.
    /// </summary>
    private static Regex Exact(string name) => new(
        name.Length >= 4 ? Regex.Escape(name) : $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [GeneratedRegex(@"([\\/](?:Users|Usuários|Documents and Settings)[\\/])(?!(?:Public|Default|All Users|Default User)(?:[\\/]|$))[^\\/]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Profile();

    [GeneratedRegex(@"[\p{L}\p{N}._%+-]+@[\p{L}\p{N}-]+(?:\.[\p{L}\p{N}-]+)*\.\p{L}{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"S-1-5-21(?:-\d+)+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Sid();
}
