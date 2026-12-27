using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WithK.Application.Abstractions;
using WithK.Application.Assistant;
using WithK.Application.Cleanup;
using WithK.Application.Pipeline.Context;
using WithK.Assistant;
using WithK.Domain.Cleanup;
using WithK.Infrastructure;

// Uso: WithK.StoreProbe <move|restore|system|secret> <resposta.json> [lista de caminhos.txt]
// Usa a quarentena e os registros de verdade. Só trabalha em uma máquina descartável, marcada por tools\test-store.ps1.
const string Marker = @"C:\withk-store-test\maquina-descartavel";
const string Secret = "WithK/prova";
if (args.Length is < 2 or > 3 || !File.Exists(Marker))
{
    Console.Error.WriteLine("Este programa só trabalha em uma máquina descartável de teste.");
    return 2;
}

var paths = args.Length == 3 ? await File.ReadAllLinesAsync(args[2]) : [];
var answer = new Dictionary<string, object?> { ["package"] = Package.FullName() };
try
{
    var services = new ServiceCollection();
    services.AddWithKInfrastructure();
    services.AddWithKAssistant();
    services.AddSingleton<ContextStage>().AddSingleton<QuarantineCatalog>().AddSingleton<OperationRecovery>();
    await using var provider = services.BuildServiceProvider();
    switch (args[0])
    {
        case "move":
            answer["states"] = Move(provider, paths);
            break;
        case "restore":
            var contents = await provider.GetRequiredService<QuarantineCatalog>().LoadAsync();
            answer["records"] = provider.GetRequiredService<IOperationJournal>().List().Count;
            answer["items"] = contents.Items.Count;
            var wanted = contents.Items.Where(i => i.Entries.Any(e => paths.Contains(e.Source, StringComparer.OrdinalIgnoreCase))).ToList();
            var restored = await provider.GetRequiredService<OperationRecovery>().RestoreItemsAsync(wanted);
            answer["states"] = restored.ToDictionary(e => e.Source, e => $"{e.State} {e.Reason}".Trim());
            break;
        case "system":
            // Um arquivo novo mostra, a quem olha de fora, se o Windows desvia o que este processo grava.
            foreach (var folder in new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData })
            {
                var directory = Directory.CreateDirectory(Path.Join(Environment.GetFolderPath(folder), "WithKStoreProbe"));
                await File.WriteAllTextAsync(Path.Join(directory.FullName, "novo.txt"), "novo");
            }
            var system = provider.GetRequiredService<ISystemContextProvider>().Capture();
            answer["apps"] = system.InstalledApps.Count;
            answer["appsComplete"] = system.InstalledAppsComplete;
            provider.GetRequiredService<ISecretStore>().Save(Secret, "valor-ficticio");
            break;
        case "secret":
            var secrets = provider.GetRequiredService<ISecretStore>();
            answer["secret"] = secrets.Read(Secret) == "valor-ficticio";
            secrets.Remove(Secret);
            break;
        default:
            return 2;
    }
}
#pragma warning disable CA1031 // qualquer falha vai para a resposta, que o script confere
catch (Exception ex)
#pragma warning restore CA1031
{
    answer["error"] = ex.ToString();
}
await File.WriteAllTextAsync(args[1], JsonSerializer.Serialize(answer, Json.Readable));
return 0;

// A mesma ordem do RemovalExecutor: manifesto, registro e só então o arquivo.
static Dictionary<string, string> Move(ServiceProvider provider, string[] paths)
{
    var states = new Dictionary<string, string>();
    var id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8];
    var journal = provider.GetRequiredService<IOperationJournal>();
    using var gate = journal.TryLock() ?? throw new InvalidOperationException("Há outra operação em andamento.");
    using var log = journal.Create(id, DateTimeOffset.UtcNow);
    var number = 0;
    foreach (var volume in paths.GroupBy(p => Path.GetPathRoot(p)!, StringComparer.OrdinalIgnoreCase))
    {
        using var folder = provider.GetRequiredService<IQuarantineStore>().Create(volume.Key, id);
        foreach (var path in volume)
        {
            var held = provider.GetRequiredService<IFileHolder>().Hold(path, HoldMode.Move);
            if (held.File is not { } file)
            {
                states[path] = $"não aberto: {held.Refusal}";
                continue;
            }
            using (file)
            {
                number++;
                var entry = new OperationEntry(number, path, path, folder.PathFor(number), file.ComputeHash().Hex, file.Stamp, EntryState.Moving, Copies: []);
                folder.Record(entry);
                log.Write(entry);
                var refusal = file.MoveTo(entry.Quarantine!);
                entry = entry with { State = refusal is null ? EntryState.Moved : EntryState.NotMoved, Reason = refusal };
                log.Write(entry);
                states[path] = $"{entry.State} {entry.Reason}".Trim();
            }
        }
    }
    log.Write(OperationStatus.Completed);
    return states;
}

internal static class Json
{
    public static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}

internal static partial class Package
{
    private const int NoPackage = 15700;

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int GetCurrentPackageFullName(ref int length, char* name);

    /// <summary>Null fora de um pacote.</summary>
    public static unsafe string? FullName()
    {
        var length = 0;
        if (GetCurrentPackageFullName(ref length, null) == NoPackage)
            return null;
        var name = new char[length];
        fixed (char* buffer = name)
            return GetCurrentPackageFullName(ref length, buffer) == 0 ? new string(buffer, 0, length - 1) : throw new InvalidOperationException("O Windows não informou o pacote.");
    }
}
