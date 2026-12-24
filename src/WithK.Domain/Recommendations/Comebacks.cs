using WithK.Domain.Classification;

namespace WithK.Domain.Recommendations;

/// <summary>O espaço liberado por um item volta a ser ocupado?</summary>
public enum Comeback
{
    /// <summary>Sobra: nada recria este conteúdo.</summary>
    No,

    /// <summary>A aplicação recria o conteúdo ao ser usada.</summary>
    WithUse,

    /// <summary>Só volta se quem o criou ainda for usado, o que a análise não confirma.</summary>
    WhileToolIsUsed,
}

/// <summary>Diz se compensa tirar um item. Vem só do tipo dele e não muda a recomendação.</summary>
public static class Comebacks
{
    /// <summary>Null se o item não é recomendado: não há o que comparar.</summary>
    public static Comeback? Of(ClassifiedItem item) =>
        RecommendationEngine.ActionFor(item) is not (RecommendedAction.CanGo or RecommendedAction.Review) ? null
        : item switch
        {
            { DuplicateGroup: not null } => Comeback.No,
            { Category: ItemCategory.Cache } => Comeback.WithUse,
            { Category: ItemCategory.Orphan } or { Facts.IsThrowawayProfile: true } => Comeback.WhileToolIsUsed,
            _ => Comeback.No,
        };
}
