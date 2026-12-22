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

/// <summary>Trocas entre a revisão, a validação e o movimento.</summary>
public sealed class RemovalRaceTests : RemovalTestBase
{
    [Fact]
    public async Task Junction_swapped_into_the_path_is_never_followed()
    {
        _rig.File(@"pasta\velho.log", 60_000);
        var victim = _rig.Box.File(@"fora\velho.log", 60_000);
        await _rig.AnalyzeAsync();
        var plan = await _rig.PlanAsync(@"pasta\velho.log");
        Directory.Move(_rig.PathOf("pasta"), _rig.PathOf("original"));
        _rig.Box.Junction(@"disco\pasta", Path.GetDirectoryName(victim)!);

        Assert.Equal(RemovalRefusal.Link, ReasonOf(await _rig.PlanAsync(@"pasta\velho.log")));
        Assert.Equal(RemovalRefusal.Link, Only(await _rig.ExecuteAsync(plan)).Reason);
        Assert.True(File.Exists(victim));
        Assert.True(File.Exists(_rig.PathOf(@"original\velho.log")));
    }

    [Fact]
    public async Task File_swapped_after_the_review_is_not_moved()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log);
        var path = _rig.PathOf(Log);
        var stamp = new FileInfo(path);
        var (created, written) = (stamp.CreationTimeUtc, stamp.LastWriteTimeUtc);
        // Mesmo nome, tamanho e datas: só a identidade do arquivo denuncia a troca.
        File.Move(path, path + ".verdadeiro");
        await File.WriteAllBytesAsync(path, new byte[60_000]);
        File.SetCreationTimeUtc(path, created);
        File.SetLastWriteTimeUtc(path, written);
        Assert.Equal((EntryState.NotMoved, RemovalRefusal.Changed), Outcome(Only(await _rig.ExecuteAsync(plan))));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Validated_file_and_its_folder_cannot_be_swapped_before_the_move()
    {
        _rig.File(@"pasta\" + Log, 60_000);
        await _rig.AnalyzeAsync();
        var path = _rig.PathOf(@"pasta\" + Log);
        var plan = await _rig.PlanAsync(@"pasta\" + Log);
        var attempts = 0;
        _rig.OnMove = _ =>
        {
            // Entre a validação e o movimento, ninguém consegue abrir, trocar nem apagar o arquivo.
            Assert.Throws<IOException>(() => File.WriteAllText(path, "x"));
            Assert.Throws<IOException>(() => File.Move(path, _rig.PathOf("x")));
            Assert.Throws<IOException>(() => File.Delete(path));
            Assert.ThrowsAny<Exception>(() => Directory.Move(_rig.PathOf("pasta"), _rig.PathOf("outra")));
            attempts++;
        };
        Assert.Equal(EntryState.Moved, Only(await _rig.ExecuteAsync(plan)).State);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task Duplicates_stay_when_no_other_copy_is_confirmed()
    {
        await Ready();
        var plan = await _rig.PlanAsync(CopyB);
        var contents = _rig.Contents();

        // Mesmo tamanho e mesmas datas, conteúdo diferente: só o SHA-256 percebe.
        var kept = _rig.PathOf(CopyA);
        var written = File.GetLastWriteTimeUtc(kept);
        using (var stream = File.OpenWrite(kept))
            stream.WriteByte(9);
        File.SetLastWriteTimeUtc(kept, written);
        Assert.Equal((EntryState.NotMoved, RemovalRefusal.NoCopyLeft), Outcome(Only(await _rig.ExecuteAsync(plan))));

        File.Move(kept, kept + ".x");
        Assert.Equal(RemovalRefusal.NoCopyLeft, ReasonOf(await _rig.PlanAsync(CopyB)));
        Assert.True(File.Exists(_rig.PathOf(CopyB)));
        Assert.Equal(contents.Count, _rig.Contents().Count);
    }

    /// <summary>Contar a cópia da quarentena permitiria tirar a última: ao esvaziá-la, o conteúdo sumiria.</summary>
    [Fact]
    public async Task Quarantined_copy_never_counts_as_the_one_that_stays()
    {
        await Ready();
        var record = await _rig.RemoveAsync(CopyB);
        // Item adulterado: a análise não entra na quarentena.
        var stays = _rig.Item(CopyA);
        var quarantined = _rig.Item(CopyB) with { Facts = _rig.Item(CopyB).Facts with { Path = Only(record).Quarantine! } };
        var report = _rig.Report with { Items = [stays, quarantined], Scope = new([_rig.Box.Root], [], []) };
        Assert.Equal(RemovalRefusal.NoCopyLeft, ReasonOf(await _rig.PlanAsync(report, stays)));
        Assert.NotEqual(default, ReasonOf(await _rig.PlanAsync(report, quarantined)));
    }

    [Fact]
    public async Task Kept_copy_cannot_disappear_while_the_others_leave()
    {
        await Ready();
        var plan = await _rig.PlanAsync(CopyB);
        var checkedCopy = false;
        _rig.OnMove = _ =>
        {
            Assert.Throws<IOException>(() => File.Delete(_rig.PathOf(CopyA)));
            Assert.Throws<IOException>(() => File.WriteAllText(_rig.PathOf(CopyA), "x"));
            checkedCopy = true;
        };
        Assert.Equal(EntryState.Moved, Only(await _rig.ExecuteAsync(plan)).State);
        Assert.True(checkedCopy);
        File.Delete(_rig.PathOf(CopyA)); // depois da operação, a cópia volta a ser livre
    }

    [Fact]
    public async Task Existing_name_is_never_replaced()
    {
        await Ready();
        _rig.OnMove = destination => File.WriteAllText(destination, "já estava aqui");
        var record = await _rig.RemoveAsync(Log);
        Assert.Equal((EntryState.NotMoved, RemovalRefusal.DestinationExists), Outcome(Only(record)));
        Assert.True(File.Exists(_rig.PathOf(Log)));

        _rig.OnMove = null;
        await _rig.AnalyzeAsync();
        record = await _rig.RemoveAsync(CopyB);
        await File.WriteAllTextAsync(_rig.PathOf(CopyB), "arquivo novo do usuário");
        record = await _rig.Recovery.RestoreAsync(record.Id);
        Assert.Equal((EntryState.Moved, RemovalRefusal.DestinationExists), Outcome(Only(record)));
        Assert.Equal("arquivo novo do usuário", await File.ReadAllTextAsync(_rig.PathOf(CopyB)));
        // Continua guardado e pode voltar quando o nome estiver livre.
        File.Delete(_rig.PathOf(CopyB));
        Assert.Equal(EntryState.Restored, Only(await _rig.Recovery.RestoreAsync(record.Id)).State);
    }

    [Fact]
    public async Task Return_never_goes_through_a_link()
    {
        _rig.File(@"pasta\velho.log", 60_000);
        await _rig.AnalyzeAsync();
        var record = await _rig.RemoveAsync(@"pasta\velho.log");
        Directory.Delete(_rig.PathOf("pasta"));
        var elsewhere = _rig.Box.Dir("fora");
        _rig.Box.Junction(@"disco\pasta", elsewhere);
        Assert.Equal(EntryState.Moved, Only(await _rig.Recovery.RestoreAsync(record.Id)).State);
        Assert.Empty(Directory.EnumerateFiles(elsewhere));
    }

    [Fact]
    public async Task Altered_quarantine_file_is_not_restored()
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log);
        await File.AppendAllTextAsync(Only(record).Quarantine!, "x");
        Assert.Equal((EntryState.Moved, RemovalRefusal.Changed), Outcome(Only(await _rig.Recovery.RestoreAsync(record.Id))));
    }
}
