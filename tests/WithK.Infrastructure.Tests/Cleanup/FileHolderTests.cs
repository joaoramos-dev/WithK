using Microsoft.Win32.SafeHandles;
using WithK.Application.Abstractions;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.Infrastructure.Cleanup;
using WithK.Infrastructure.Windows;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Cleanup;

/// <summary>O que não pode ser conferido não é preso, e o que não é preso não é movido nem excluído.</summary>
public sealed class FileHolderTests
{
    [Theory]
    [InlineData(HoldMode.Move)]
    [InlineData(HoldMode.Keep)]
    public void Cloud_only_file_is_refused_and_released(HoldMode mode)
    {
        using var s = new SandboxBuilder();
        var path = s.File("nuvem.bin", 1000);
        File.SetAttributes(path, FileAttributes.Offline); // a mesma marca de um arquivo que está só na nuvem

        var result = new FileHolder().Hold(path, mode);

        Assert.Equal((RemovalRefusal.CloudOnly, true), (result.Refusal, result.File is null));
        File.SetAttributes(path, FileAttributes.Normal);
        using var free = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); // nada ficou preso
    }

    [Fact]
    public void Path_that_windows_does_not_accept_is_refused()
    {
        using var s = new SandboxBuilder();
        var result = new FileHolder().Hold(s.PathOf("nome?invalido.txt"), HoldMode.Move);
        Assert.Equal((RemovalRefusal.ReadError, true), (result.Refusal, result.File is null));
    }

    [Fact]
    public void Handle_that_stopped_answering_is_never_taken_as_good()
    {
        using var dead = new SafeFileHandle(-1, ownsHandle: false);
        Assert.Null(NativeFile.FinalPath(dead));
        Assert.Null(NativeFile.ReadIdentity(dead));
        Assert.Null(NativeFile.ReadStamp(dead));
        Assert.Equal(SkipReason.IoError, NativeFile.CheckReadable(dead));
    }

    [Fact]
    public void Folder_that_vanished_has_no_tag()
    {
        using var s = new SandboxBuilder();
        Assert.Null(NativeFile.ReadDirectoryReparseTag(s.PathOf("sumiu")));
    }
}

/// <summary>Recusas do registro das operações.</summary>
public sealed class OperationJournalTests : IDisposable
{
    private readonly RemovalRig _rig = new();

    [Fact]
    public void Operation_is_never_written_over_another()
    {
        const string Id = "20261222-100000-abc";
        _rig.Journal.Create(Id, _rig.Clock.UtcNow).Dispose();
        Assert.Throws<IOException>(() => _rig.Journal.Create(Id, _rig.Clock.UtcNow));
        Assert.NotNull(_rig.Journal.Load(Id));
    }

    [Theory]
    [InlineData(@"..\fora")]
    [InlineData("C:")]
    [InlineData("a/b")]
    public void Identifier_cannot_leave_the_folder(string id) =>
        Assert.Throws<ArgumentException>(() => _rig.Journal.Create(id, _rig.Clock.UtcNow));

    public void Dispose() => _rig.Dispose();
}
