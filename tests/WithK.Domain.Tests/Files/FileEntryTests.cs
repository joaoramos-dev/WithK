using WithK.Domain.Files;

namespace WithK.Domain.Tests.Files;

public class FileEntryTests
{
    private static FileEntry Entry(FileAttributes attributes, string dir = @"C:\dados", string name = "a.txt") =>
        new(dir, name, 10, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, attributes);

    [Theory]
    [InlineData(FileAttributes.Offline)]
    [InlineData(CloudPlaceholderPolicy.RecallOnOpen)]
    [InlineData(CloudPlaceholderPolicy.RecallOnDataAccess)]
    [InlineData(CloudPlaceholderPolicy.RecallOnDataAccess | FileAttributes.ReparsePoint | CloudPlaceholderPolicy.Unpinned)]
    public void Cloud_markers_identify_placeholders(FileAttributes attributes)
    {
        Assert.True(CloudPlaceholderPolicy.IsPlaceholder(attributes));
        Assert.True(Entry(attributes).IsCloudPlaceholder);
        Assert.True(Entry(attributes).Traits.HasFlag(EntryTraits.CloudPlaceholder));
    }

    [Theory]
    [InlineData(FileAttributes.Normal)]
    [InlineData(FileAttributes.Archive | FileAttributes.Hidden)]
    [InlineData(FileAttributes.ReparsePoint)]
    [InlineData(CloudPlaceholderPolicy.Pinned | FileAttributes.ReparsePoint)]
    public void Without_recall_or_offline_it_is_not_a_placeholder(FileAttributes attributes)
    {
        Assert.False(CloudPlaceholderPolicy.IsPlaceholder(attributes));
    }

    [Fact]
    public void Traits_map_each_attribute()
    {
        var all = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Temporary
                  | FileAttributes.SparseFile | FileAttributes.Compressed | FileAttributes.Encrypted | FileAttributes.ReparsePoint;
        var traits = EntryTraitsMapper.FromAttributes(all);
        Assert.Equal(
            EntryTraits.ReadOnly | EntryTraits.Hidden | EntryTraits.System | EntryTraits.Temporary
            | EntryTraits.Sparse | EntryTraits.Compressed | EntryTraits.Encrypted | EntryTraits.ReparsePoint,
            traits);
        Assert.Equal(EntryTraits.None, EntryTraitsMapper.FromAttributes(FileAttributes.Normal));
    }

    [Theory]
    [InlineData(@"C:\dados", "a.txt", @"C:\dados\a.txt")]
    [InlineData(@"C:\", "a.txt", @"C:\a.txt")]
    public void FullPath_joins_directory_and_name(string dir, string name, string expected)
    {
        Assert.Equal(expected, Entry(FileAttributes.Normal, dir, name).FullPath);
    }
}
