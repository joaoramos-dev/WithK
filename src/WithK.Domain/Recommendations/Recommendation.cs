namespace WithK.Domain.Recommendations;

/// <summary>O que o WithK sugere fazer. Uma sugestão nunca autoriza uma remoção.</summary>
public enum RecommendedAction
{
    /// <summary>Protegido ou em uso.</summary>
    DoNotTouch,

    /// <summary>Pasta parada: só informa, e nunca pode ser marcada.</summary>
    Informational,

    /// <summary>Faltam evidências, há um risco alto ou a saída não libera espaço.</summary>
    Keep,

    /// <summary>Há indícios, mas é preciso conferir.</summary>
    Review,

    /// <summary>Evidências fortes e nenhum risco conhecido.</summary>
    CanGo,
}

/// <summary>Sugestão explicada. Nenhum texto fica vazio.</summary>
/// <param name="Why">Por que esta é a sugestão.</param>
/// <param name="Effect">O que acontece se o item sair.</param>
/// <param name="Check">O que conferir antes de decidir.</param>
public sealed record Recommendation(RecommendedAction Action, string Why, string Effect, string Check);
