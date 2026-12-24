using System.Globalization;
using WithK.Domain.Classification;
using WithK.Domain.Cleanup;
using WithK.Domain.Recommendations;
using WithK.Domain.Risk;

namespace WithK.App.Design;

/// <summary>Textos em português para números, datas e nomes de categorias. Independe do idioma do Windows.</summary>
public static class Formatting
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    /// <summary>Mesma base do Explorer: 1 KB = 1.024 bytes.</summary>
    public static string Size(long bytes)
    {
        double value = Math.Max(0, bytes);
        var unit = 0;
        // Passa de unidade antes de arredondar para 1.000 ou mais.
        while (value >= 999.5 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return value.ToString(unit == 0 || value >= 99.95 ? "0" : "0.#", Culture) + "\u00A0" + Units[unit];
    }

    public static string Count(long value) => value.ToString("N0", Culture);

    public static string Count(long value, string singular, string plural) => $"{Count(value)} {(value == 1 ? singular : plural)}";

    public static string Elapsed(TimeSpan time) => time.TotalMinutes < 1
        ? $"{Math.Max(0, (int)time.TotalSeconds)} s"
        : time.TotalHours < 1 ? $"{(int)time.TotalMinutes} min {time.Seconds:00} s" : $"{(int)time.TotalHours} h {time.Minutes:00} min";

    public static string Ago(DateTimeOffset when, DateTimeOffset now)
    {
        var age = now - when;
        if (age.TotalMinutes < 1)
            return "agora há pouco";
        if (age.TotalHours < 1)
            return "há " + Count((long)age.TotalMinutes, "minuto", "minutos");
        if (age.TotalDays < 1)
            return "há " + Count((long)age.TotalHours, "hora", "horas");
        return age.TotalDays < 31 ? "há " + Count((long)age.TotalDays, "dia", "dias") : "em " + Date(when);
    }

    public static string Date(DateTimeOffset when) => when.ToLocalTime().ToString("d 'de' MMM 'de' yyyy", Culture);

    public static string DateAndTime(DateTimeOffset when) => when.ToLocalTime().ToString("d 'de' MMM 'de' yyyy, HH:mm", Culture);

    public static string Name(ItemCategory category) => category switch
    {
        ItemCategory.Temporary => "Temporários",
        ItemCategory.Cache => "Cache",
        ItemCategory.Orphan => "Órfãos",
        ItemCategory.Residue => "Resíduos",
        ItemCategory.Duplicate => "Duplicados",
        ItemCategory.Old => "Antigos",
        ItemCategory.Large => "Volumosos",
        ItemCategory.AbandonedFolder => "Pastas abandonadas",
        _ => "Outros",
    };

    public static string Name(RecommendedAction action) => action switch
    {
        RecommendedAction.CanGo => "Pode sair",
        RecommendedAction.Review => "Revise antes",
        RecommendedAction.Keep => "Melhor manter",
        RecommendedAction.Informational => "Só informativo",
        _ => "Não mexer",
    };

    public static string Name(Comeback comeback) => comeback switch
    {
        Comeback.No => "Não volta",
        Comeback.WithUse => "Volta com o uso",
        _ => "Volta se a ferramenta continuar em uso",
    };

    public static string Name(OperationStatus status) => status switch
    {
        OperationStatus.Completed => "Concluída",
        OperationStatus.Cancelled => "Cancelada",
        OperationStatus.Stopped => "Parou antes do fim",
        OperationStatus.Interrupted => "Interrompida",
        _ => "Em aberto",
    };

    /// <summary>Por que um arquivo ficou, em uma frase.</summary>
    public static string Explain(RemovalRefusal refusal) => refusal switch
    {
        RemovalRefusal.NotFound => "Não está mais neste local.",
        RemovalRefusal.Changed => "Mudou desde a última conferência.",
        RemovalRefusal.InUse => "Está aberto em outro programa.",
        RemovalRefusal.OwnerRunning => "A aplicação dona está aberta. Feche-a e revise de novo.",
        RemovalRefusal.Protected => "Está protegido.",
        RemovalRefusal.RuleChanged => "A regra que permitia a saída não vale mais.",
        RemovalRefusal.OutOfScope => "Está fora dos locais analisados.",
        RemovalRefusal.Link => "O caminho passa por um link para outro lugar.",
        RemovalRefusal.CloudOnly => "O conteúdo está só na nuvem.",
        RemovalRefusal.OtherLinks => "Os mesmos dados aparecem em um caminho que a análise não viu.",
        RemovalRefusal.AccessDenied => "O Windows negou o acesso.",
        RemovalRefusal.VolumeNotSupported => "Esta unidade não permite mover com segurança.",
        RemovalRefusal.QuarantineUnsafe => "A pasta de quarentena desta unidade não é segura.",
        RemovalRefusal.NoCopyLeft => "Nenhuma outra cópia idêntica pôde ser confirmada.",
        RemovalRefusal.NothingToMove => "Nada neste item pode sair agora.",
        RemovalRefusal.NotSelectable => "As regras não permitem que este item saia.",
        RemovalRefusal.DestinationExists => "Já existe um arquivo com o mesmo nome no destino.",
        RemovalRefusal.ReadError => "Não foi possível ler o arquivo.",
        RemovalRefusal.NotReached => "A operação parou antes de chegar a ele.",
        RemovalRefusal.JournalFailed => "O registro não pôde ser gravado, e sem ele nada é movido nem apagado.",
        RemovalRefusal.UnexpectedLocation => "O Windows não confirmou onde o arquivo ficou.",
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, null),
    };

    public static string Name(Confidence confidence) => confidence switch
    {
        Confidence.High => "Alta",
        Confidence.Moderate => "Moderada",
        _ => "Baixa",
    };
}
