using WithK.Domain.Apps;
using WithK.Domain.Protection;

namespace WithK.Application.Abstractions;

/// <summary>Captura a foto do sistema (apps, processos, serviços, pastas). Somente leitura e sem elevação.</summary>
public interface ISystemContextProvider
{
    SystemSnapshot Capture(CancellationToken cancellationToken = default);
}

/// <summary>Carrega e valida o catálogo de aplicações. Regras inválidas voltam em <see cref="AppRuleCatalog.Rejected"/>.</summary>
public interface IAppRuleSource
{
    AppRuleCatalog Load();
}
