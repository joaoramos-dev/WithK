using System.Text.Json;
using System.Text.RegularExpressions;

namespace WithK.Application.Assistant;

public enum AssistantCertainty
{
    Low,
    Medium,
    High,
}

/// <summary>Resposta da IA, só para leitura. Nenhuma regra do WithK a recebe.</summary>
public sealed partial record AssistantOpinion(string What, string Program, IReadOnlyList<string> Checks, AssistantCertainty Certainty)
{
    private const int MaxText = 800;
    private const int MaxChecks = 5;

    /// <summary>Lê o formato pedido. Qualquer outra coisa é descartada (<see cref="AssistantFailure.BadFormat"/>).</summary>
    public static AssistantOpinion Parse(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        try
        {
            using var document = JsonDocument.Parse(Fence().Match(answer) is { Success: true } m ? m.Groups[1].Value : answer);
            var root = document.RootElement;
            var what = Text(root.GetProperty("o_que_e"));
            var program = Text(root.GetProperty("programa"));
            var checks = root.GetProperty("conferir").EnumerateArray().Select(Text).Where(c => c.Length > 0).Take(MaxChecks).ToList();
            AssistantCertainty? certainty = root.GetProperty("certeza").GetString() switch
            {
                "alta" => AssistantCertainty.High,
                "media" or "média" => AssistantCertainty.Medium,
                "baixa" => AssistantCertainty.Low,
                _ => null,
            };
            if (what.Length > 0 && certainty is { } c)
                return new AssistantOpinion(what, program.Length > 0 ? program : "Não identificado", checks, c);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Fora do formato: cai na falha abaixo.
        }
        throw new AssistantException(AssistantFailure.BadFormat);
    }

    private static string Text(JsonElement value)
    {
        var text = Invisible().Replace(value.GetString() ?? "", " ").Trim();
        return text.Length <= MaxText ? text : string.Concat(text.AsSpan(0, MaxText), "…");
    }

    /// <summary>Alguns modelos embrulham o JSON em um bloco de código.</summary>
    [GeneratedRegex(@"^\s*```(?:json)?\s*(\{.*\})\s*```\s*$", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Fence();

    [GeneratedRegex(@"[\p{C}\p{Zl}\p{Zp}]+")]
    private static partial Regex Invisible();
}
