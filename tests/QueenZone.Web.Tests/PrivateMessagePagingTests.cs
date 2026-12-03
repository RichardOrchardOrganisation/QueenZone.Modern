using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class PrivateMessagePagingTests
{
    [Theory]
    [InlineData(-1, 0, 0, 1, 1)]
    [InlineData(99, 2, 0, 1, 2)]
    [InlineData(0, 2, 5, 1, 2)]
    [InlineData(2, 2, 5, 2, 2)]
    [InlineData(99, 2, 5, 3, 2)]
    [InlineData(99, 2, 4, 2, 2)]
    [InlineData(1, int.MaxValue, 1, 1, PrivateMessageLimits.MaxInboxPageSize)]
    public void Inbox_BoundsPageAndSize(int page, int pageSize, int count, int expectedPage, int expectedSize)
    {
        var result = PrivateMessagePaging.NormalizeInbox(page, pageSize, count);

        Assert.Equal(expectedPage, result.Page);
        Assert.Equal(expectedSize, result.PageSize);
    }

    [Theory]
    [InlineData(null, 0, 1, true)]
    [InlineData(99, 0, 1, true)]
    [InlineData(null, 5, 3, true)]
    [InlineData(-1, 5, 3, true)]
    [InlineData(0, 5, 3, true)]
    [InlineData(1, 5, 1, false)]
    [InlineData(2, 5, 2, false)]
    [InlineData(3, 5, 3, true)]
    [InlineData(99, 5, 3, true)]
    [InlineData(2, 4, 2, true)]
    public void Conversation_SelectsLatestWindowOrOffset(int? page, int count, int expectedPage, bool expectedLatest)
    {
        var result = PrivateMessagePaging.NormalizeConversation(page, 2, count);

        Assert.Equal(expectedPage, result.Page);
        Assert.Equal(expectedLatest, result.UseLatestWindow);
    }
}
