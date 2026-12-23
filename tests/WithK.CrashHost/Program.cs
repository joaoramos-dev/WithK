using WithK.Application.Cleanup;
using WithK.Infrastructure.Tests.Cleanup;
using WithK.TestKit;

// Uso: WithK.CrashHost <pasta de teste> <minutos do relógio> <remove|restore|purge>
// Só aceita uma pasta de teste criada ao lado deste programa; qualquer outra é recusada por SandboxBuilder.Attach.
if (args.Length != 3 || SandboxBuilder.Attach(args[0]) is not { } box)
{
    Console.Error.WriteLine("Pasta recusada: este programa só trabalha em pastas criadas pelos testes.");
    return 2;
}

// A pasta pertence ao teste, que a confere depois: este processo nunca a apaga.
var rig = new RemovalRig(box);
rig.Clock.Advance(TimeSpan.FromMinutes(int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture)));
switch (args[2])
{
    case "remove":
        await rig.AnalyzeAsync();
        var plan = await rig.PlanAsync(rig.Report, [.. rig.Report.Items.Where(i => i.Confidence is not null && !i.Facts.IsReferenceCopy)]);
        Console.WriteLine("pronto");
        await rig.ExecuteAsync(plan, new Started());
        break;
    case "restore":
        var items = (await rig.Catalog.LoadAsync()).Items;
        Console.WriteLine("pronto");
        await rig.Recovery.RestoreItemsAsync(items, progress: new Started());
        break;
    case "purge":
        var purge = await rig.PurgePlanAsync();
        Console.WriteLine("pronto");
        await rig.PurgeAsync(purge, new Started());
        break;
    default:
        return 2;
}
Console.WriteLine("fim");
return 0;

/// <summary>Avisa uma vez, no primeiro arquivo da operação.</summary>
internal sealed class Started : IProgress<OperationProgress>
{
    private bool _said;

    public void Report(OperationProgress value)
    {
        if (_said)
            return;
        _said = true;
        Console.WriteLine("andando");
    }
}
