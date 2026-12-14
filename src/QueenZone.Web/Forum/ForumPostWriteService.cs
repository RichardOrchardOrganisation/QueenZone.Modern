using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using QueenZone.Data;
using QueenZone.Storage;
using QueenZone.Web.Search;

namespace QueenZone.Web;

public enum ForumWriteStatus
{
    Success,
    CategoryNotFound,
    TopicNotFound,
    TopicLocked,
    ValidationFailed,
    RateLimited,
    AttachmentFailed,
    MemberSuspended,
    Duplicate,
}

public sealed record NewForumTopicRequest(
    Guid MemberId,
    string? IdentityName,
    int CategoryId,
    string? Subject,
    string? Body,
    IReadOnlyList<IFormFile>? Attachments,
    NewForumPoll? Poll)
{
    public ForumClientContext Client { get; init; } = ForumClientContext.Unknown;

    public bool TrustedSystemAuthor { get; init; }
}

public sealed record ForumWriteFieldError(string Field, string Message);

public sealed class ForumWriteOutcome
{
    public bool Succeeded => Status == ForumWriteStatus.Success;

    public ForumWriteStatus Status { get; init; }

    public int TopicId { get; init; }

    public int PostId { get; init; }

    public string Title { get; init; } = string.Empty;

    public string SanitizedBody { get; init; } = string.Empty;

    public IReadOnlyList<ForumWriteFieldError> FieldErrors { get; init; } = [];

    public int RetryAfterSeconds { get; init; }

    public bool Held { get; init; }

    public static ForumWriteOutcome Fail(
        ForumWriteStatus status, string sanitizedBody = "", int retryAfterSeconds = 0) =>
        new() { Status = status, SanitizedBody = sanitizedBody, RetryAfterSeconds = retryAfterSeconds };

    public static ForumWriteOutcome Validation(
        string sanitizedBody,
        IReadOnlyList<ForumWriteFieldError> errors) =>
        new()
        {
            Status = ForumWriteStatus.ValidationFailed,
            SanitizedBody = sanitizedBody,
            FieldErrors = errors,
        };

    public static ForumWriteOutcome AttachmentFailed(string sanitizedBody, string message) =>
        new()
        {
            Status = ForumWriteStatus.AttachmentFailed,
            SanitizedBody = sanitizedBody,
            FieldErrors = [new ForumWriteFieldError("Attachments", message)],
        };

    public static ForumWriteOutcome Created(
        int topicId,
        int postId,
        string sanitizedBody,
        string title,
        bool held = false) =>
        new()
        {
            Status = ForumWriteStatus.Success,
            TopicId = topicId,
            PostId = postId,
            SanitizedBody = sanitizedBody,
            Title = title,
            Held = held,
        };
}

public sealed record ForumPostModerationServices(
    ForumPostModerationService ModerationService,
    ForumHoldEvaluator HoldEvaluator,
    ForumDuplicateDetector DuplicateDetector);

/// <summary>
/// Shared create-topic and reply pipeline used by Razor Pages and
/// <c>/api/v1/forum</c> writes so mobile posts hit the same sanitization,
/// attachment rules, and <see cref="ForumPostRateLimiter"/> as the website.
/// </summary>
public sealed class ForumPostWriteService(
    IForumRepository forumRepository,
    IForumWriteRepository forumWriteRepository,
    ForumPostRateLimiter rateLimiter,
    ForumPostContentService contentService,
    ForumPostWriteEffects writeEffects,
    ForumPostModerationServices moderation,
    TimeProvider timeProvider)
{
    public const int SubjectMinLength = 5;

    public const int SubjectMaxLength = 200;

    public const string BodyRequiredMessage = "Body is required.";

    public const string SubjectLengthMessage = "Title must be between 5 and 200 characters.";

    public const string TopicLockedMessage = "This topic is locked.";

    public const string RateLimitedMessage =
        "You're posting too quickly. Please wait a bit and try again.";

    public const string DuplicateMessage = "You've already posted this.";

    public const string SuspendedMessage = "This account cannot post.";

    public const string HeldMessageKey = "ForumHoldMessage";

    public const string HeldForReviewMessage =
        "Thanks! Your post is awaiting a quick moderator check and will appear once approved.";

    public const string NewMemberEditAddsLinkMessage =
        "New members can't add links yet. Post a new reply and a moderator will review it.";

    /// <summary>
    /// Admin-panel identity recorded on auto-suspensions from <see cref="FlagIfLikelySpamAsync"/>,
    /// so they're distinguishable from a human moderator's action in the audit trail.
    /// </summary>
    public const string AutoModeratorEmail = "automod@queenzone.internal";

    /// <summary>
    /// A post containing a link, made this soon after account creation, is treated as an
    /// automation signature (observed spam accounts post within ~2s of registering) rather
    /// than something a human could plausibly type. Both conditions must hold — link alone,
    /// or speed alone, is too noisy and would catch genuine members. A registration email
    /// matching <see cref="AutoGeneratedFreemailPattern"/> is treated as an equally strong
    /// signal on its own (see <see cref="FlagIfLikelySpamAsync"/>), since that shape is not
    /// something a human picks for their own address.
    /// </summary>
    internal static readonly TimeSpan SpamCandidateWindow = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Matches bulk-signup-generator addresses shaped like
    /// <c>outlook_D2B04D13FE864466@outlook.com</c> — a short word, an underscore, a long hex
    /// run, on a Microsoft freemail domain. Deliberately narrow (this exact shape only) to
    /// keep false positives on genuine, merely-unusual addresses at zero.
    /// </summary>
    internal static readonly Regex AutoGeneratedFreemailPattern = new(
        @"^[a-z]+_[0-9a-f]{12,20}@(outlook|hotmail|live|msn)\.com$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled,
        RegexDefaults.MatchTimeout);

    public async Task<ForumWriteOutcome> CreateTopicAsync(
        NewForumTopicRequest request,
        CancellationToken cancellationToken = default)
    {
        var memberId = request.MemberId;
        var identityName = request.IdentityName;
        var categoryId = request.CategoryId;
        var subject = request.Subject;
        var body = request.Body;
        var attachments = request.Attachments;
        var poll = request.Poll;
        var trustedSystemAuthor = request.TrustedSystemAuthor;

        var category = await forumRepository.GetCategoryByIdAsync(categoryId, cancellationToken);
        if (category is null)
        {
            return ForumWriteOutcome.Fail(ForumWriteStatus.CategoryNotFound);
        }

        var author = await moderation.ModerationService.ResolveAuthorAsync(memberId, identityName, cancellationToken);
        if (author.Status != ForumWriteStatus.Success)
        {
            return ForumWriteOutcome.Fail(author.Status);
        }

        var trimmedSubject = subject?.Trim() ?? string.Empty;
        var fieldErrors = new List<ForumWriteFieldError>();
        ValidateSubject(trimmedSubject, fieldErrors);

        var sanitizedBody = contentService.NormalizeForStorage(body);
        if (string.IsNullOrWhiteSpace(sanitizedBody))
        {
            fieldErrors.Add(new ForumWriteFieldError("Body", BodyRequiredMessage));
        }

        var attachmentValidation = contentService.ValidateAttachments(attachments);
        foreach (var error in attachmentValidation.Errors)
        {
            fieldErrors.Add(new ForumWriteFieldError("Attachments", error));
        }

        if (fieldErrors.Count > 0)
        {
            return ForumWriteOutcome.Validation(sanitizedBody, fieldErrors);
        }

        if (!trustedSystemAuthor)
        {
            var decision = await rateLimiter.EvaluateAsync(
                memberId, author.AccountCreatedAt, request.Client, author.ForumTrustedAt, cancellationToken);
            if (!decision.Allowed)
            {
                return ForumWriteOutcome.Fail(ForumWriteStatus.RateLimited, sanitizedBody, decision.RetryAfterSeconds);
            }
        }

        try
        {
            var createdAt = timeProvider.GetUtcNow();
            var createDecision = await EvaluateCreateDecisionAsync(
                new ForumMemberContext(memberId, author.AccountCreatedAt, author.ForumTrustedAt), sanitizedBody,
                trustedSystemAuthor, createdAt, request.Client, cancellationToken);
            if (createDecision.Reject is ForumWriteStatus reject)
            {
                return ForumWriteOutcome.Fail(reject, sanitizedBody);
            }

            var created = await forumWriteRepository.CreateThreadAsync(
                new NewForumThread(
                    category.Id,
                    memberId,
                    author.DisplayName,
                    trimmedSubject,
                    sanitizedBody,
                    createdAt,
                    poll,
                    createDecision.Hold),
                cancellationToken);
            if (!createDecision.Hold)
            {
                await writeEffects.UpsertThreadAsync(
                    created.TopicId,
                    trimmedSubject,
                    createdAt,
                    cancellationToken);
                writeEffects.InvalidateForumStatsCache();
            }

            await contentService.UploadAttachmentsAsync(
                created.StarterPostId,
                memberId,
                attachmentValidation.AcceptedFiles,
                cancellationToken);
            if (!trustedSystemAuthor)
            {
                await FlagIfLikelySpamAsync(
                    new ForumMemberContext(memberId, author.AccountCreatedAt, author.ForumTrustedAt),
                    author.Email, createdAt, sanitizedBody, request.Client, cancellationToken);
            }

            return ForumWriteOutcome.Created(
                created.TopicId,
                created.StarterPostId,
                sanitizedBody,
                trimmedSubject,
                createDecision.Hold);
        }
        catch (NotSupportedException ex)
        {
            return ForumWriteOutcome.AttachmentFailed(sanitizedBody, ex.Message);
        }
        catch (BlobUploadException ex)
        {
            return ForumWriteOutcome.AttachmentFailed(sanitizedBody, ex.Message);
        }
        catch (InvalidOperationException)
        {
            return ForumWriteOutcome.Fail(ForumWriteStatus.CategoryNotFound, sanitizedBody);
        }
    }

    private static void ValidateSubject(string subject, List<ForumWriteFieldError> fieldErrors)
    {
        if (subject.Length < SubjectMinLength || subject.Length > SubjectMaxLength)
        {
            fieldErrors.Add(new ForumWriteFieldError("Subject", SubjectLengthMessage));
        }
    }

    public async Task<ForumWriteOutcome> CreateReplyAsync(
        Guid memberId,
        string? identityName,
        int topicId,
        string? body,
        IReadOnlyList<IFormFile>? attachments,
        ForumClientContext? client = null,
        CancellationToken cancellationToken = default)
    {
        var publicTopic = await forumRepository.GetTopicPostsPageAsync(topicId, 1, 1, cancellationToken);
        if (publicTopic is null)
        {
            return ForumWriteOutcome.Fail(ForumWriteStatus.TopicNotFound);
        }

        var thread = await forumWriteRepository.GetThreadAsync(topicId, cancellationToken);
        if (thread is null)
        {
            return ForumWriteOutcome.Fail(ForumWriteStatus.TopicNotFound);
        }

        if (thread.IsLocked)
        {
            return ForumWriteOutcome.Fail(ForumWriteStatus.TopicLocked);
        }

        var author = await moderation.ModerationService.ResolveAuthorAsync(memberId, identityName, cancellationToken);
        if (author.Status != ForumWriteStatus.Success)
        {
            return ForumWriteOutcome.Fail(author.Status);
        }

        var fieldErrors = new List<ForumWriteFieldError>();
        var sanitizedBody = contentService.NormalizeForStorage(body);
        if (string.IsNullOrWhiteSpace(sanitizedBody))
        {
            fieldErrors.Add(new ForumWriteFieldError("Body", BodyRequiredMessage));
        }

        var attachmentValidation = contentService.ValidateAttachments(attachments);
        foreach (var error in attachmentValidation.Errors)
        {
            fieldErrors.Add(new ForumWriteFieldError("Attachments", error));
        }

        if (fieldErrors.Count > 0)
        {
            return ForumWriteOutcome.Validation(sanitizedBody, fieldErrors);
        }

        var decision = await rateLimiter.EvaluateAsync(
            memberId, author.AccountCreatedAt, client ?? ForumClientContext.Unknown, author.ForumTrustedAt, cancellationToken);
        if (!decision.Allowed)
        {
            return ForumWriteOutcome.Fail(ForumWriteStatus.RateLimited, sanitizedBody, decision.RetryAfterSeconds);
        }

        var title = publicTopic.Header.Title;
        try
        {
            var createdAt = timeProvider.GetUtcNow();
            var createDecision = await EvaluateCreateDecisionAsync(
                new ForumMemberContext(memberId, author.AccountCreatedAt, author.ForumTrustedAt), sanitizedBody,
                trustedSystemAuthor: false, createdAt, client ?? ForumClientContext.Unknown, cancellationToken);
            if (createDecision.Reject is ForumWriteStatus reject)
            {
                return ForumWriteOutcome.Fail(reject, sanitizedBody);
            }

            var postId = await forumWriteRepository.CreatePostAsync(
                new NewForumPost(
                    topicId,
                    memberId,
                    author.DisplayName,
                    sanitizedBody,
                    createdAt,
                    createDecision.Hold),
                cancellationToken);
            if (!createDecision.Hold)
            {
                await writeEffects.UpsertThreadAsync(topicId, title, createdAt, cancellationToken);
                writeEffects.InvalidateForumStatsCache();
            }

            await contentService.UploadAttachmentsAsync(
                postId,
                memberId,
                attachmentValidation.AcceptedFiles,
                cancellationToken);
            await FlagIfLikelySpamAsync(
                new ForumMemberContext(memberId, author.AccountCreatedAt, author.ForumTrustedAt),
                author.Email, createdAt, sanitizedBody, client ?? ForumClientContext.Unknown, cancellationToken);
            var created = ForumWriteOutcome.Created(topicId, postId, sanitizedBody, title, createDecision.Hold);
            if (!createDecision.Hold)
            {
                await writeEffects.NotifyReplyAsync(topicId, postId, memberId, title, cancellationToken);
            }

            return created;
        }
        catch (NotSupportedException ex)
        {
            return ForumWriteOutcome.AttachmentFailed(sanitizedBody, ex.Message);
        }
        catch (BlobUploadException ex)
        {
            return ForumWriteOutcome.AttachmentFailed(sanitizedBody, ex.Message);
        }
        catch (InvalidOperationException)
        {
            return ForumWriteOutcome.Fail(ForumWriteStatus.TopicNotFound, sanitizedBody);
        }
    }

    private readonly record struct ForumCreateDecision(bool Hold, ForumWriteStatus? Reject);

    private async Task<ForumCreateDecision> EvaluateCreateDecisionAsync(
        ForumMemberContext member,
        string sanitizedBody,
        bool trustedSystemAuthor,
        DateTimeOffset createdAt,
        ForumClientContext client,
        CancellationToken cancellationToken)
    {
        var (memberId, accountCreatedAt, forumTrustedAt) = member;
        var hold = await moderation.HoldEvaluator.EvaluateCreateAsync(
            memberId, accountCreatedAt, forumTrustedAt, sanitizedBody,
            trustedSystemAuthor, createdAt, cancellationToken);
        if (trustedSystemAuthor)
        {
            return new ForumCreateDecision(false, null);
        }

        var duplicate = await moderation.DuplicateDetector.EvaluateCreateAsync(
            memberId, sanitizedBody, hold.IsNew, createdAt, cancellationToken);
        if (duplicate.Kind == ForumDuplicateKind.Exact)
        {
            ForumAntiSpamTelemetry.Denied("duplicate", client.Route, hold.IsNew);
            return new ForumCreateDecision(false, ForumWriteStatus.Duplicate);
        }

        var shouldHold = hold.Hold || duplicate.ShouldHold;
        if (shouldHold)
        {
            ForumAntiSpamTelemetry.Denied(
                hold.Hold ? "held_link" : "held_dup", client.Route, hold.IsNew);
        }

        return new ForumCreateDecision(shouldHold, null);
    }

    /// <summary>
    /// Auto-suspends and hides content matching the bulk-signup-bot signature: within
    /// <see cref="SpamCandidateWindow"/> of account creation, either a link is posted or the
    /// registration email itself matches <see cref="AutoGeneratedFreemailPattern"/> — the
    /// email shape alone is enough, since a genuine member never registers with one. Runs
    /// after a successful write so a false positive still leaves the post recoverable via
    /// admin reinstatement, the same recovery path as a manual suspension.
    /// </summary>
    private Task FlagIfLikelySpamAsync(
        ForumMemberContext member, string? email, DateTimeOffset postedAt,
        string sanitizedBody, ForumClientContext client,
        CancellationToken cancellationToken) =>
        moderation.ModerationService.FlagIfLikelySpamAsync(
            member, email, postedAt, sanitizedBody, cancellationToken, client.Route);
}
