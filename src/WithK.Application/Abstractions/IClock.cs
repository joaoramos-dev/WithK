namespace WithK.Application.Abstractions;

/// <summary>Fonte de tempo injetável. Toda regra baseada em idade usa esta porta, nunca <see cref="DateTime.UtcNow"/> direto.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
