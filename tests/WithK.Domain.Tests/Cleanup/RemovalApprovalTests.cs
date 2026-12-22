using WithK.Domain.Classification;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.Domain.Risk;
using WithK.Domain.Tests.Recommendations;

namespace WithK.Domain.Tests.Cleanup;

public class RemovalApprovalTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static RemovalPlan Plan(params Confidence[] confidences) => new(
        "op", AnalysisScope.None,
        confidences.Select((c, n) => new PlannedItem(
            Items.Make(ItemCategory.Temporary, c), [new PlannedFile($@"C:\{n}", new FileStamp(10, Now, Now), new FileIdentity(1, (ulong)n, 1, 10, Now))], [], [])),
        [], Now);

    [Fact]
    public void Approval_works_once()
    {
        var approval = RemovalApproval.Grant(Plan(Confidence.High), false, Now)!;
        Assert.True(approval.TryUse(Now));
        Assert.False(approval.TryUse(Now));
    }

    [Fact]
    public void Approval_expires_with_the_plan()
    {
        var plan = Plan(Confidence.High);
        var late = Now + RemovalPlan.Validity;
        Assert.Null(RemovalApproval.Grant(plan, true, late));
        // Relógio atrasado também não vale.
        Assert.Null(RemovalApproval.Grant(plan, true, Now.AddSeconds(-1)));
        Assert.False(RemovalApproval.Grant(plan, true, Now)!.TryUse(late));
    }

    [Fact]
    public void Low_confidence_and_empty_plans_are_not_approved_by_default()
    {
        Assert.Null(RemovalApproval.Grant(Plan(Confidence.High, Confidence.Low), false, Now));
        Assert.NotNull(RemovalApproval.Grant(Plan(Confidence.High, Confidence.Low), true, Now));
        Assert.NotNull(RemovalApproval.Grant(Plan(Confidence.Moderate), false, Now));
        Assert.Null(RemovalApproval.Grant(Plan(), true, Now));
    }

    [Fact]
    public void Latest_entry_of_each_file_wins()
    {
        var moving = new OperationEntry(1, "a", "a", "q1", "h", default, EntryState.Moving);
        var other = moving with { Number = 2, State = EntryState.NotMoved, Quarantine = null };
        var record = new OperationRecord("op", Now, OperationStatus.Completed, OperationRecord.Latest([moving, other, moving with { State = EntryState.Moved }]));
        Assert.Equal([EntryState.Moved, EntryState.NotMoved], record.Entries.Select(e => e.State));
        Assert.True(record.CanRestore);
        Assert.False(record.NeedsReconciliation);
        Assert.True((record with { Entries = [moving] }).NeedsReconciliation);
    }

    [Theory]
    [InlineData(@"C:\.withk\quarantine", true)]
    [InlineData(@"E:\.WITHK\Quarantine\S-1\op\1.withk", true)]
    [InlineData(@"C:\.withk\outra\a", false)]
    [InlineData(@"C:\withk\quarantine\a", false)]
    public void Quarantine_is_recognized_on_any_drive(string path, bool expected) => Assert.Equal(expected, QuarantineArea.Contains(path));

    [Theory]
    [InlineData(@"C:\dados\a.txt", true)]
    [InlineData(@"C:\dados", true)]
    [InlineData(@"C:\dados2\a.txt", false)]
    [InlineData(@"C:\dados\ignorada\a.txt", false)]
    [InlineData(@"C:\outra\a.txt", false)]
    public void Scope_covers_only_the_analyzed_places(string path, bool expected) =>
        Assert.Equal(expected, new AnalysisScope([@"C:\dados"], [@"C:\dados\ignorada"], []).Contains(path));
}
