namespace WithK.Domain;

/// <summary>
/// Marcador da camada de domínio: entidades e regras puras (proteção, classificação,
/// risco, recomendação), sem I/O e sem dependência de Windows. Preenchida a partir da Fase 03.
/// </summary>
public static class DomainAssembly
{
    public static System.Reflection.Assembly Reference => typeof(DomainAssembly).Assembly;
}
