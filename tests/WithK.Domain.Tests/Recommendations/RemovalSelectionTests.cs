using WithK.Domain.Classification;
using WithK.Domain.Recommendations;
using WithK.Domain.Risk;

namespace WithK.Domain.Tests.Recommendations;

public class RemovalSelectionTests
{
    private static ClassifiedItem Copy(string group, int n, bool isProtected = false, bool catalog = false) =>
        Items.Make(ItemCategory.Duplicate, Confidence.Low, path: $@"C:\{group}\{n}.bin", group: group, isProtected: isProtected, catalog: catalog);

    [Fact]
    public void Starts_empty_and_refuses_blocked_informational_and_foreign_items()
    {
        var blocked = Items.Make(ItemCategory.Cache, isProtected: true);
        var inUse = Items.Make(ItemCategory.Temporary, risks: [Items.Risk(RiskCodes.InUse, RiskLevel.Blocked)]);
        var folder = Items.Make(ItemCategory.AbandonedFolder, Confidence.Low, ItemKind.Folder);
        var good = Items.Make(ItemCategory.Temporary);
        var selection = new RemovalSelection([blocked, inUse, folder, good]);
        Assert.Equal((0, 0L), (selection.Count, selection.Bytes));

        Assert.All([blocked, inUse, folder], i => Assert.NotNull(selection.Add(i)));
        // Igual por valor, mas não é o objeto desta análise.
        Assert.NotNull(selection.Add(good with { }));
        Assert.Equal(0, selection.Count);

        Assert.Null(selection.Add(good));
        Assert.Null(selection.Add(good));
        Assert.Equal((1, 1000L), (selection.Count, selection.Bytes));
        Assert.True(selection.Remove(good));
        Assert.False(selection.Remove(good));
        Assert.Equal((0, 0L), (selection.Count, selection.Bytes));
    }

    [Fact]
    public void Space_is_split_by_confidence()
    {
        var high = Items.Make(ItemCategory.Temporary);
        var low = Items.Make(ItemCategory.Old, Confidence.Low, bytes: 70);
        var selection = new RemovalSelection([high, low]);
        selection.Add(high);
        selection.Add(low);
        Assert.Equal((1000L, 0L, 70L), (selection.BytesOf(Confidence.High), selection.BytesOf(Confidence.Moderate), selection.BytesOf(Confidence.Low)));
        selection.Clear();
        Assert.Equal((0, 0L), (selection.Count, selection.Bytes));
    }

    [Fact]
    public void Any_copy_can_be_kept_but_not_none_and_the_space_is_the_same()
    {
        ClassifiedItem[] copies = [Copy("g", 1) with { RecoverableBytes = 0 }, Copy("g", 2), Copy("g", 3)];
        foreach (var kept in copies)
        {
            var selection = new RemovalSelection(copies);
            Assert.All(copies.Where(c => !ReferenceEquals(c, kept)), c => Assert.Null(selection.Add(c)));
            Assert.Equal(2000, selection.Bytes);
            Assert.Contains("uma cópia precisa ficar", selection.Add(kept), StringComparison.Ordinal);
            // Troca: desmarca uma e marca a que ficava.
            selection.Remove(copies.First(c => !ReferenceEquals(c, kept)));
            Assert.Null(selection.Add(kept));
            Assert.Equal(2000, selection.Bytes);
        }
    }

    [Fact]
    public void Protected_copy_stays_but_a_cached_one_does_not_count()
    {
        ClassifiedItem free = Copy("g", 1), safe = Copy("g", 2, isProtected: true);
        Assert.Null(new RemovalSelection([free, safe]).Add(free));

        ClassifiedItem other = Copy("h", 1), cached = Copy("h", 2, catalog: true);
        Assert.NotNull(new RemovalSelection([other, cached]).Add(other));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void No_sequence_of_choices_loses_the_last_copy(int seed)
    {
        var random = new Random(seed);
        var items = Enumerable.Range(0, 30)
            .SelectMany(g => Enumerable.Range(0, random.Next(1, 5)).Select(n => Copy("g" + g, n, isProtected: random.Next(6) == 0, catalog: random.Next(6) == 0)))
            .ToList();
        var selection = new RemovalSelection(items);
        for (var step = 0; step < 5000; step++)
        {
            var item = items[random.Next(items.Count)];
            if (random.Next(3) == 0)
                selection.Remove(item);
            else
                selection.Add(item);
            Assert.All(selection.Items.Select(i => i.DuplicateGroup).Distinct(), g =>
                Assert.Contains(items, i => i.DuplicateGroup == g && !selection.Contains(i) && !i.Facts.IsFromCatalog));
            Assert.Equal(selection.Items.Sum(i => i.OwnBytes), selection.Bytes);
        }
        Assert.DoesNotContain(selection.Items, i => i.Confidence is null);
    }
}
