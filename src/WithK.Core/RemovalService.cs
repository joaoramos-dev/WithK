using System.Text.Json;

namespace WithK.Core;

public enum RemovalStatus { Recycled, SkippedProtected, SkippedChanged, SkippedMissing, SkippedLocked, SkippedUnsupportedDrive, Failed }

public sealed record RemovalOutcome(string Path, long Size, RemovalStatus Status, string Message);

/// <summary>
/// Executa somente remoções explicitamente selecionadas pelo usuário (spec §2: controle absoluto).
/// Nunca exclui permanentemente: move para a Lixeira, recuperável pelo Windows.
/// Revalida cada item imediatamente antes de agir e registra tudo em log de auditoria.
/// </summary>
public sealed class RemovalService
{
    private readonly ProtectionService _protection;
    private readonly string _logPath;
    private readonly Func<string, (bool ok, int code, bool aborted)> _recycle;

    public RemovalService(ProtectionService protection, string? logPath = null,
        Func<string, (bool ok, int code, bool aborted)>? recycle = null)
    {
        _protection = protection;
        _logPath = logPath ?? DefaultLogPath;
        _recycle = recycle ?? Native.MoveToRecycleBin;
    }

    public static string DefaultLogPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WithK", "removal-log.jsonl");

    public string LogPath => _logPath;

    public async Task<IReadOnlyList<RemovalOutcome>> RecycleAsync(IReadOnlyList<Finding> selected,
        IProgress<(int done, int total, string path)>? progress, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var outcomes = new List<RemovalOutcome>();
            int i = 0;
            foreach (var f in selected)
            {
                if (ct.IsCancellationRequested)
                    break; // nunca interrompe no meio de um item
                progress?.Report((i++, selected.Count, f.FullPath));
                var outcome = RecycleOne(f);
                outcomes.Add(outcome);
                AppendLog(outcome);
            }
            progress?.Report((selected.Count, selected.Count, string.Empty));
            return (IReadOnlyList<RemovalOutcome>)outcomes;
        }, CancellationToken.None);
    }

    internal RemovalOutcome RecycleOne(Finding f)
    {
        var path = f.FullPath;
        RemovalOutcome R(RemovalStatus s, string m) => new(path, f.Size, s, m);

        if (f.Confidence == Confidence.Protected)
            return R(RemovalStatus.SkippedProtected, "Item protegido");

        // 1. Revalida proteção agora (processos/serviços podem ter mudado desde a análise).
        var reason = _protection.GetProtectionReason(path);
        if (reason != null)
            return R(RemovalStatus.SkippedProtected, reason);

        // 2. Ainda existe e não mudou desde a análise?
        if (f.Entry.IsDirectory)
        {
            if (!Directory.Exists(path))
                return R(RemovalStatus.SkippedMissing, "Pasta não existe mais");
            var di = new DirectoryInfo(path);
            if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                return R(RemovalStatus.SkippedProtected, "Pasta virou link/junction desde a análise");
            if (ProtectionService.LooksLikeAppDirectory(path) && f.Category == Category.AbandonedFolder)
                return R(RemovalStatus.SkippedProtected, "Pasta contém executáveis");
            if (HasRecentActivity(path, f.Entry.ModifiedUtc))
                return R(RemovalStatus.SkippedChanged, "Pasta teve atividade desde a análise");
        }
        else
        {
            var fi = new FileInfo(path);
            if (!fi.Exists)
                return R(RemovalStatus.SkippedMissing, "Arquivo não existe mais");
            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                return R(RemovalStatus.SkippedProtected, "Arquivo virou link desde a análise");
            if (fi.Length != f.Entry.Size || fi.LastWriteTimeUtc != f.Entry.ModifiedUtc)
                return R(RemovalStatus.SkippedChanged, "Arquivo foi modificado desde a análise");
            if (ProtectionService.IsLocked(path))
                return R(RemovalStatus.SkippedLocked, "Arquivo em uso");
        }

        // 3. Só unidades fixas locais: outras podem não ter Lixeira (exclusão seria permanente).
        if (!IsFixedLocalDrive(path))
            return R(RemovalStatus.SkippedUnsupportedDrive, "Unidade sem Lixeira garantida (rede/removível)");

        // 4. Lixeira.
        try
        {
            var (ok, code, aborted) = _recycle(path);
            if (ok)
                return R(RemovalStatus.Recycled, "Movido para a Lixeira");
            return R(RemovalStatus.Failed, aborted ? "Operação cancelada" : $"Falha do shell (código 0x{code:X})");
        }
        catch (Exception ex)
        {
            return R(RemovalStatus.Failed, ex.Message);
        }
    }

    /// <summary>True se algum arquivo da pasta foi modificado depois do instante analisado.</summary>
    private static bool HasRecentActivity(string dir, DateTime analyzedNewestUtc)
    {
        try
        {
            var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", opts))
                if (f.LastWriteTimeUtc > analyzedNewestUtc.AddSeconds(2))
                    return true;
            return false;
        }
        catch
        {
            return true; // não foi possível verificar: preservar
        }
    }

    internal static bool IsFixedLocalDrive(string path)
    {
        try
        {
            var root = System.IO.Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
                return false;
            return new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch
        {
            return false;
        }
    }

    private void AppendLog(RemovalOutcome o)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_logPath)!);
            var line = JsonSerializer.Serialize(new
            {
                timestampUtc = DateTime.UtcNow.ToString("O"),
                path = o.Path,
                size = o.Size,
                status = o.Status.ToString(),
                message = o.Message,
            });
            File.AppendAllText(_logPath, line + Environment.NewLine);
        }
        catch { /* log é melhor esforço; não impede a operação */ }
    }
}
