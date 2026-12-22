using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;

namespace WithK.Domain.Tests.Cleanup;

public class PurgeApprovalTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static PurgePlan Plan(params CopyCheck[] copies) => new(copies.Select((c, i) => Item(i + 1, c)), [], Now);

    private static PurgeItem Item(int number, CopyCheck copy, uint links = 1)
    {
        var entry = new OperationEntry(number, $@"C:\a\{number}", $@"C:\a\{number}", $@"C:\.withk\quarantine\S\op\{number:D6}.withk", "00", new FileStamp(100, Now, Now), EntryState.Moved);
        return new PurgeItem(new QuarantinedItem("op", Now, entry.Item, [entry]), [new PurgeFile(entry, new FileIdentity(1, (UInt128)number, links, 100, Now))], [], copy, null);
    }

    [Fact]
    public void Deleting_for_good_needs_every_confirmation()
    {
        var plan = Plan(CopyCheck.NotDuplicate, CopyCheck.Confirmed);
        Assert.Null(PurgeApproval.Grant(plan, permanentAccepted: false, lastCopiesAccepted: true, Now));
        Assert.NotNull(PurgeApproval.Grant(plan, permanentAccepted: true, lastCopiesAccepted: false, Now));
        Assert.Null(PurgeApproval.Grant(Plan(), permanentAccepted: true, lastCopiesAccepted: true, Now));
    }

    [Theory]
    [InlineData(CopyCheck.Missing)]
    [InlineData(CopyCheck.Unknown)]
    public void Possible_last_copy_needs_its_own_confirmation(CopyCheck copy)
    {
        var plan = Plan(CopyCheck.Confirmed, copy);
        Assert.True(plan.HasLastCopies);
        Assert.Null(PurgeApproval.Grant(plan, permanentAccepted: true, lastCopiesAccepted: false, Now));
        Assert.NotNull(PurgeApproval.Grant(plan, permanentAccepted: true, lastCopiesAccepted: true, Now));
    }

    [Fact]
    public void Approval_works_once_and_expires()
    {
        var plan = Plan(CopyCheck.NotDuplicate);
        var approval = PurgeApproval.Grant(plan, true, false, Now)!;
        Assert.True(approval.TryUse(Now));
        Assert.False(approval.TryUse(Now));
        Assert.False(PurgeApproval.Grant(plan, true, false, Now)!.TryUse(Now + RemovalPlan.Validity));
        Assert.Null(PurgeApproval.Grant(plan, true, false, Now + RemovalPlan.Validity));
        Assert.Null(PurgeApproval.Grant(plan, true, false, Now.AddSeconds(-1)));
    }

    [Fact]
    public void Only_links_outside_the_quarantine_keep_the_space()
    {
        Assert.False(Item(1, CopyCheck.NotDuplicate).HasOtherLinks);
        Assert.True(Item(1, CopyCheck.NotDuplicate, links: 2).HasOtherLinks);
    }
}
