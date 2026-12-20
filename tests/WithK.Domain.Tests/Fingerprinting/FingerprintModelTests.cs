using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;

namespace WithK.Domain.Tests.Fingerprinting;

public class FingerprintModelTests
{
    private static readonly DateTimeOffset T = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static FileIdentity Id(ulong fileId, long length = 100, uint links = 1, ulong volume = 7) =>
        new(volume, fileId, links, length, T);

    private static FileEntry Entry(string name) =>
        new(@"C:\d", name, 100, T, T, T, FileAttributes.Normal);

    [Fact]
    public void ContentHash_normalizes_and_validates()
    {
        var hex = new string('A', 64);
        Assert.Equal(new string('a', 64), new ContentHash(hex).Hex);
        Assert.Equal(new ContentHash(hex), new ContentHash(hex.ToLowerInvariant()));
        Assert.Throws<ArgumentException>(() => new ContentHash("abc"));
        Assert.Throws<ArgumentException>(() => new ContentHash(new string('g', 64)));
        Assert.Throws<ArgumentException>(() => ContentHash.FromBytes(new byte[31]));
        Assert.Equal(new string('0', 64), ContentHash.FromBytes(new byte[32]).Hex);
    }

    [Fact]
    public void Recoverable_bytes_count_physical_copies_not_paths()
    {
        var hash = new ContentHash(new string('1', 64));
        var hardlinked = new PhysicalCopy(Id(1, links: 2), [Entry("a"), Entry("a-link")]);
        var other = new PhysicalCopy(Id(2), [Entry("b")]);

        Assert.Equal(100, new DuplicateGroup(100, hash, [hardlinked, other]).RecoverableBytes);
        Assert.Equal(0, new DuplicateGroup(100, hash, [hardlinked]).RecoverableBytes);
        Assert.Equal(300, new DuplicateGroup(100, hash, [hardlinked, other, new PhysicalCopy(Id(3), [Entry("c")]), new PhysicalCopy(Id(4), [Entry("d")])]).RecoverableBytes);
    }

    [Fact]
    public void Physical_key_includes_the_volume()
    {
        Assert.NotEqual(Id(1, volume: 1).PhysicalKey, Id(1, volume: 2).PhysicalKey);
        Assert.Equal(Id(1, links: 1).PhysicalKey, Id(1, links: 3).PhysicalKey);
    }

    [Fact]
    public void Content_stamp_detects_size_date_or_identity_change()
    {
        var a = Id(1);
        Assert.True(a.SameContentStamp(a with { LinkCount = 5 }));
        Assert.False(a.SameContentStamp(a with { Length = 101 }));
        Assert.False(a.SameContentStamp(a with { LastWriteUtc = T.AddTicks(1) }));
        Assert.False(a.SameContentStamp(a with { FileId = 2 }));
    }
}
