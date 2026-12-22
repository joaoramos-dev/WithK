using System.Security.AccessControl;
using System.Security.Principal;
using WithK.Application.Abstractions;
using WithK.Application.Cleanup;
using WithK.Domain.Classification;
using WithK.Domain.Cleanup;
using WithK.Domain.Protection;
using WithK.Infrastructure.Cleanup;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Cleanup;

/// <summary>Remoção de verdade, com arquivos fictícios em uma pasta de teste. Em nenhum caso um conteúdo pode se perder.</summary>
public abstract class RemovalTestBase : IDisposable
{
    protected const string Cache = @"Roaming\App\Cache", Log = "velho.log", CopyA = @"cópias\a.log", CopyB = @"cópias\b.log";

    private protected readonly RemovalRig _rig = new();

    public void Dispose()
    {
        _rig.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static RemovalRefusal ReasonOf(RemovalPlan plan)
    {
        Assert.Empty(plan.Items);
        return Assert.Single(plan.Refused).Reason;
    }

    protected static OperationEntry Only(OperationRecord record) => Assert.Single(record.Entries);

    protected async Task Ready(params string[] exclusions)
    {
        _rig.File(Log, 60_000);
        _rig.File(Cache + @"\um", 3000, 60);
        _rig.File(Cache + @"\sub\dois", 2000, 50);
        _rig.File(Cache + @"\estado.db", 1000, 50);
        _rig.File(CopyA, 1_500_000, 500, fill: 7);
        _rig.File(CopyB, 1_500_000, 400, fill: 7);
        await _rig.AnalyzeAsync(exclusions);
    }

    protected static (EntryState, RemovalRefusal?) Outcome(OperationEntry e) => (e.State, e.Reason);
}
