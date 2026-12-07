using MailKit;
using MailKit.Search;
using Mothership.Collector.Imap;

namespace Mothership.Collector.Tests.Imap;

public class ImapServiceTests
{
    [Fact]
    public void Keeps_only_uids_after_the_checkpoint()
    {
        UniqueId[] found = [new(7, 5), new(7, 6), new(7, 9)];

        Assert.Equal([new UniqueId(7, 6), new UniqueId(7, 9)], ImapService.After(found, 5));
    }

    [Fact]
    public void Drops_the_highest_uid_that_a_star_range_returns_when_nothing_is_new()
    {
        // "6:*" with highest UID 5 matches UID 5.
        UniqueId[] found = [new(7, 5)];

        Assert.Empty(ImapService.After(found, 5));
    }

    [Fact]
    public void Leaves_the_search_unchanged_without_a_since_date() =>
        Assert.Same(SearchQuery.NotSeen, ImapService.Since(SearchQuery.NotSeen, null));

    [Fact]
    public void Adds_the_since_date_to_the_search()
    {
        var query = Assert.IsType<BinarySearchQuery>(ImapService.Since(SearchQuery.NotSeen, new DateOnly(2026, 12, 1)));

        var date = Assert.IsType<DateSearchQuery>(query.Right);
        Assert.Equal(SearchTerm.DeliveredAfter, date.Term);
        Assert.Equal(new DateTime(2026, 12, 1), date.Date);
    }
}
