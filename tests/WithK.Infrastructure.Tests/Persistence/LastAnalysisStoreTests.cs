using WithK.Application.Abstractions;
using WithK.Application.Analysis;
using WithK.Domain.Classification;
using WithK.Infrastructure.Persistence;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Persistence;

public sealed class LastAnalysisStoreTests : IDisposable
{
    private static readonly AnalysisSummary Summary = new(
        FakeClock.DefaultStart, TimeSpan.FromSeconds(42), [@"C:\Usuários\d'água, final"], 10, 1000, 300, 200, 100, 3,
        [new CategorySummary(ItemCategory.Cache, 2, 500, 100)]);

    private readonly SandboxBuilder _sandbox = new();
    private readonly LastAnalysisStore _store;

    public LastAnalysisStoreTests() => _store = new LastAnalysisStore(new Paths(_sandbox.Root));

    private string FilePath => _sandbox.PathOf("last-analysis.json");

    public void Dispose() => _sandbox.Dispose();

    [Fact]
    public void Saved_summary_comes_back_and_leaves_no_temporary_file()
    {
        _store.Save(Summary with { FileCount = 1 });
        _store.Save(Summary);

        var loaded = _store.Load();

        Assert.NotNull(loaded);
        Assert.Equal(Summary.Roots, loaded.Roots);
        Assert.Equal(Summary.Categories, loaded.Categories);
        Assert.Equal(Summary with { Roots = loaded.Roots, Categories = loaded.Categories }, loaded);
        Assert.Equal([FilePath], Directory.GetFiles(_sandbox.Root));
    }

    [Fact]
    public void Missing_file_is_no_summary() => Assert.Null(_store.Load());

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Version\":1}")]
    [InlineData("{\"Version\":1,\"Summary\":null}")]
    [InlineData("{\"Version\":1,\"Summary\":{\"FileCount\":5}}")]
    public void Corrupted_file_is_no_summary(string content)
    {
        File.WriteAllText(FilePath, content);
        Assert.Null(_store.Load());
    }

    [Fact]
    public void Other_versions_and_unknown_categories_are_no_summary()
    {
        _store.Save(Summary);
        var text = File.ReadAllText(FilePath);

        File.WriteAllText(FilePath, text.Replace("\"Version\": 1", "\"Version\": 2", StringComparison.Ordinal));
        Assert.Null(_store.Load());
        File.WriteAllText(FilePath, text.Replace("\"Cache\"", "\"Nova\"", StringComparison.Ordinal));
        Assert.Null(_store.Load());
    }

    private sealed record Paths(string Data) : IAppDataPaths
    {
        public string Root => Data;

        public string Logs => Data;

        public void EnsureCreated()
        {
        }
    }
}
