using WithK.TestKit;

namespace WithK.Infrastructure.Tests.FileSystem;

/// <summary>Teste de desempenho pesado (1 milhão de arquivos): só roda com WITHK_PERF=1.</summary>
public sealed class PerfFactAttribute : FactAttribute
{
    public PerfFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WITHK_PERF") != "1")
            Skip = "Teste de desempenho: defina WITHK_PERF=1 para rodar (cria ~1 GB de metadados em disco).";
    }
}

/// <summary>Só roda se o processo puder criar links simbólicos (modo desenvolvedor ou administrador).</summary>
public sealed class SymlinkFactAttribute : FactAttribute
{
    internal const string Reason = "Sem privilégio para criar links simbólicos (ative o modo desenvolvedor). Junctions cobrem o caso principal.";

    public SymlinkFactAttribute()
    {
        if (!SandboxBuilder.CanCreateSymlinks)
            Skip = Reason;
    }
}

/// <inheritdoc cref="SymlinkFactAttribute"/>
public sealed class SymlinkTheoryAttribute : TheoryAttribute
{
    public SymlinkTheoryAttribute()
    {
        if (!SandboxBuilder.CanCreateSymlinks)
            Skip = SymlinkFactAttribute.Reason;
    }
}
