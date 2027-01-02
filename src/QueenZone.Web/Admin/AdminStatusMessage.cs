using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace QueenZone.Web;

internal sealed class AdminStatusMessage(string messageKey, string kindKey)
{
    public static readonly AdminStatusMessage Article = new("ArticleMessage", "ArticleMessageKind");
    public static readonly AdminStatusMessage Discovery = new("DiscoveryMessage", "DiscoveryMessageKind");
    public static readonly AdminStatusMessage NewsSuggestion = new("NewsSuggestionMessage", "NewsSuggestionMessageKind");
    public static readonly AdminStatusMessage PhotoSubmission = new("PhotoSubmissionMessage", "PhotoSubmissionMessageKind");

    public void Set(ITempDataDictionary tempData, string? message, string kind)
    {
        tempData[messageKey] = message;
        tempData[kindKey] = kind;
    }

    public string? ReadMessage(ITempDataDictionary tempData) => tempData[messageKey] as string;

    public string? ReadKind(ITempDataDictionary tempData) => tempData[kindKey] as string;
}

internal static class AdminMessageKind
{
    public const string Success = "success";
    public const string Error = "error";
    public const string Info = "info";
}
