namespace WithK.Domain.Files;

/// <summary>Locais que o usuário escolheu analisar. Nada fora deles pode ser movido. Vazio não autoriza nada.</summary>
/// <param name="CloudDirectories">Pastas de nuvem vistas na varredura: continuam protegidas na remoção.</param>
public sealed record AnalysisScope(IReadOnlyList<string> Roots, IReadOnlyList<string> Exclusions, IReadOnlyList<string> CloudDirectories)
{
    public static AnalysisScope None { get; } = new([], [], []);

    public bool Contains(string path) =>
        Roots.Any(r => PathScope.IsSameOrUnder(path, r)) && !Exclusions.Any(e => PathScope.IsSameOrUnder(path, e));
}
