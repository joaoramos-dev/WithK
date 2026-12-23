using WithK.Application.Pipeline.Context;
using WithK.Application.Pipeline.Discovery;
using WithK.Domain.Classification;
using WithK.Domain.Files;
using WithK.Domain.Protection;
using WithK.Domain.Risk;

namespace WithK.Application.Analysis;

/// <summary>
/// Local grande e protegido, com o motivo e o caminho oficial para liberar espaço. Só informativo: o WithK não
/// oferece nenhuma ação sobre ele. Fica só em memória, como os itens.
/// </summary>
public sealed record HeldSpace(string Path, string Name, long Bytes, string Reason, string Advice);

/// <summary>Procura, no que a varredura já mediu, os maiores locais que a proteção manteve fora das sugestões.</summary>
public static class HeldSpaceFinder
{
    public const long MinimumBytes = 500L * 1024 * 1024;
    public const int Maximum = 10;

    private const string Uninstall = "Se você não usa mais, desinstale em Configurações > Aplicativos. Apagar a pasta à mão pode quebrar o programa.";

    /// <summary>Pastas que só agrupam as de cada aplicação.</summary>
    private static readonly string[] Containers = ["Temp", "Programs", "Packages", "Microsoft", "Common Files", "WindowsApps"];

    public static IReadOnlyList<HeldSpace> Find(DiscoverySnapshot discovery, ContextResult context, IReadOnlyList<ClassifiedItem> items)
    {
        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(items);
        var policy = context.Policy;
        var suggested = items.Where(i => i.Confidence is Confidence.High or Confidence.Moderate && i.RecoverableBytes > 0).ToList();

        var known = Known(policy.Folders)
            .Select(k => k with { Bytes = Size(k.Path) })
            .Where(k => k.Bytes > 0 && IsHeld(k.Path))
            .ToList();
        var others = discovery.Directories.Keys
            .Where(d => IsApplicationFolder(d, policy.Folders) && !known.Any(k => PathScope.IsSameOrUnder(d, k.Path)) && IsHeld(d))
            .Select(d => Describe(d, discovery.Directories[d].Bytes - known.Where(k => PathScope.IsSameOrUnder(k.Path, d)).Sum(k => k.Bytes)));

        return [.. known.Concat(others)
            .Select(h => h with { Bytes = h.Bytes - suggested.Where(i => PathScope.IsSameOrUnder(i.Path, h.Path)).Sum(i => i.RecoverableBytes) })
            .Where(h => h.Bytes >= MinimumBytes)
            .OrderByDescending(h => h.Bytes)
            .ThenBy(h => h.Path, StringComparer.OrdinalIgnoreCase)
            .Take(Maximum)];

        long Size(string path) => discovery.Directories.TryGetValue(path, out var total) ? total.Bytes
            : context.Files.TryGetValue(path, out var file) ? file.Entry.Length : 0;

        bool IsHeld(string path) => context.Files.ContainsKey(path)
            ? policy.Evaluate(path, FileAttributes.Normal).IsProtected
            : policy.Evaluate(Path.Join(path, "x"), FileAttributes.Normal).IsProtected;

        HeldSpace Describe(string path, long bytes)
        {
            var verdict = policy.Evaluate(Path.Join(path, "x"), FileAttributes.Normal);
            var data = policy.Folders.AppDataRoots().Any(r => PathScope.IsSameOrUnder(path, r));
            return new HeldSpace(path, Path.GetFileName(path), bytes, verdict.Reason, verdict.RuleId is ProtectionRules.InstalledApp || !data
                ? Uninstall
                : "Pode ter projetos, saves e configurações. Procure a opção de limpeza no próprio programa ou, se não o usa mais, desinstale-o.");
        }
    }

    /// <summary>Pasta de uma aplicação: a de primeiro nível dentro de AppData, Program Files ou ProgramData.</summary>
    private static bool IsApplicationFolder(string directory, KnownFolders folders)
    {
        if (Path.GetDirectoryName(directory) is not { } parent)
            return false;
        var roots = folders.AppDataRoots().Concat(folders.ProgramFiles).Append(folders.ProgramData).OfType<string>()
            .SelectMany(r => new[] { r }.Concat(Containers.Select(c => Path.Join(r, c))));
        // TEMP e as pastas que só agrupam não são aplicações, e o conteúdo de TEMP já está na lista de itens.
        return !Containers.Contains(Path.GetFileName(directory), StringComparer.OrdinalIgnoreCase)
            && !(folders.Temp is { } temp && PathScope.IsSameOrUnder(directory, temp))
            && roots.Any(r => string.Equals(r, parent, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<HeldSpace> Known(KnownFolders folders)
    {
        if (folders.Windows is { } windows)
        {
            if (Path.GetPathRoot(windows) is { Length: > 0 } root)
            {
                yield return Entry(Path.Join(root, "hiberfil.sys"), "Hibernação", "Arquivo do Windows para hibernar e iniciar mais rápido.",
                    "Se não usa a hibernação, execute \"powercfg /h off\" em um Terminal aberto como administrador. Isso também desliga a Inicialização Rápida.");
                yield return Entry(Path.Join(root, "pagefile.sys"), "Memória virtual", "Arquivo de paginação do Windows.",
                    "Deixe o Windows cuidar do tamanho. Sem ele, programas podem fechar por falta de memória.");
                yield return Entry(Path.Join(root, "Windows.old"), "Instalação anterior do Windows", "Cópia guardada para voltar à versão anterior.",
                    "Use Configurações > Sistema > Armazenamento > Arquivos temporários. Depois disso, não dá para voltar à versão anterior.");
            }
            yield return Entry(Path.Join(windows, "WinSxS"), "Componentes do Windows", "Necessários para atualizar e reparar o Windows. O tamanho real costuma ser menor, porque parte dos arquivos é compartilhada.",
                "Use Configurações > Sistema > Armazenamento > Arquivos temporários e marque a limpeza do Windows Update. Nunca apague a pasta.");
            yield return Entry(Path.Join(windows, "Installer"), "Instaladores guardados pelo Windows", "Usados para reparar, atualizar e desinstalar programas.",
                "Não há limpeza segura à mão. Desinstalar programas que você não usa reduz esta pasta.");
        }
        foreach (var programs in folders.ProgramFiles)
        {
            yield return Entry(Path.Join(programs, "Steam"), "Steam e jogos instalados", "Pasta de programas instalados.",
                "Na Steam, desinstale os jogos que você não joga ou mova-os para outra unidade.");
        }
        if (folders.LocalAppData is { } local)
        {
            yield return Entry(Path.Join(local, "Docker"), "Docker", "Disco virtual com imagens, contêineres e volumes.",
                "No Docker Desktop, remova o que não usa. Os volumes podem ter bancos de dados. O disco virtual só encolhe depois de compactado.");
            yield return Entry(Path.Join(local, "ms-playwright"), "Navegadores do Playwright", "Usados por testes e ferramentas de automação.",
                "Execute \"npx playwright uninstall --all\" se nenhum projeto seu usa o Playwright. Os navegadores são baixados de novo quando preciso.");
            yield return Entry(Path.Join(local, "npm-cache", "_npx"), "Ferramentas do npx", "Programas inteiros, que o npx reutiliza. Remover só parte deles os quebraria.",
                "Feche as ferramentas abertas pelo npx e execute \"npm cache npx rm\". Elas são baixadas de novo quando preciso.");
        }
    }

    private static HeldSpace Entry(string path, string name, string reason, string advice) => new(path, name, 0, reason, advice);
}
