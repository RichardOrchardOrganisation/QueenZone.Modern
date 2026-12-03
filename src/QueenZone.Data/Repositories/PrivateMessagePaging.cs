namespace QueenZone.Data;

/// <summary>Page selection for inbox offsets and conversation latest-message windows.</summary>
internal static class PrivateMessagePaging
{
    /// <summary>Bounds inbox requests to a nonempty page range, including an empty inbox.</summary>
    internal static (int Page, int PageSize) NormalizeInbox(int page, int pageSize, int totalCount)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, PrivateMessageLimits.MaxInboxPageSize);
        var totalPages = totalCount <= 0 ? 1 : (totalCount + pageSize - 1) / pageSize;
        return (Math.Min(page, totalPages), pageSize);
    }

    /// <summary>Selects an offset page or the latest window using an already bounded page size.</summary>
    internal static (int Page, bool UseLatestWindow) NormalizeConversation(int? page, int pageSize, int totalCount)
    {
        var totalPages = Math.Max(1, (totalCount + pageSize - 1) / pageSize);
        var effectivePage = page is null or < 1 ? totalPages : Math.Min(page.Value, totalPages);

        // Default and explicit last page use the newest pageSize messages to avoid count/offset
        // races. A short final offset page is deliberately replaced by a full, overlapping window.
        var useLatestWindow = page is null or < 1 || effectivePage >= totalPages;
        return (effectivePage, useLatestWindow);
    }
}
