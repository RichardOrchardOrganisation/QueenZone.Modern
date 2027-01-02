using Microsoft.AspNetCore.Mvc;
using QueenZone.Data;

namespace QueenZone.Web.Pages.Admin.NewsSuggestions;

public sealed class ActionModel(
    INewsSuggestionRepository newsSuggestionRepository,
    INewsDiscoveryRepository newsDiscoveryRepository,
    IAdminNewsRepository adminNewsRepository,
    NewsSuggestionService newsSuggestionService) : AdminNewsSuggestionsPageModel
{
    [BindProperty]
    public string? ReviewNotes { get; set; }

    [BindProperty]
    public int? DuplicateCandidateId { get; set; }

    public async Task<IActionResult> OnPostRejectAsync(Guid id, CancellationToken cancellationToken)
    {
        return await ApplyStatusAsync(
            id,
            NewsSuggestionStatus.Rejected,
            successMessage: "Suggestion rejected.",
            cancellationToken);
    }

    public async Task<IActionResult> OnPostUnderReviewAsync(Guid id, CancellationToken cancellationToken)
    {
        return await ApplyStatusAsync(
            id,
            NewsSuggestionStatus.UnderReview,
            successMessage: "Marked under review.",
            cancellationToken);
    }

    public async Task<IActionResult> OnPostMarkDuplicateAsync(Guid id, CancellationToken cancellationToken)
    {
        var suggestion = await newsSuggestionRepository.GetByIdAsync(id, cancellationToken);
        if (suggestion is null)
        {
            return NotFound();
        }

        if (!NewsSuggestionStatus.IsActive(suggestion.Status))
        {
            return RedirectWithMessage(id, "Only pending suggestions can be marked as duplicates.", AdminMessageKind.Error);
        }

        if (DuplicateCandidateId is not int candidateId || candidateId <= 0)
        {
            return RedirectWithMessage(id, "A valid discovery candidate ID is required.", AdminMessageKind.Error);
        }

        var candidate = await newsDiscoveryRepository.GetCandidateByIdAsync(candidateId, cancellationToken);
        if (candidate is null)
        {
            return RedirectWithMessage(id, "Discovery candidate was not found.", AdminMessageKind.Error);
        }

        var updated = await newsSuggestionRepository.MarkDuplicateAsync(
            id,
            candidateId,
            EditorEmail,
            ReviewNotes,
            cancellationToken);
        if (updated is null)
        {
            return NotFound();
        }

        AdminStatusMessage.NewsSuggestion.Set(TempData, "Suggestion marked as duplicate.", AdminMessageKind.Success);
        return Redirect($"/admin/news-suggestions/{id}");
    }

    public async Task<IActionResult> OnPostPromoteAsync(Guid id, CancellationToken cancellationToken)
    {
        var suggestion = await newsSuggestionRepository.GetByIdAsync(id, cancellationToken);
        if (suggestion is null)
        {
            return NotFound();
        }

        if (!NewsSuggestionStatus.IsActive(suggestion.Status))
        {
            return RedirectWithMessage(id, "Only pending suggestions can be promoted.", AdminMessageKind.Error);
        }

        var adminDraft = NewsSuggestionPromoteDraft.Build(suggestion);
        var slugInUse = await adminNewsRepository.IsSlugInUseAsync(
            NewsSlug.Resolve(adminDraft.Title, adminDraft.Slug),
            cancellationToken: cancellationToken);
        var validationErrors = NewsValidation.ValidateDraft(adminDraft, slugInUse);
        if (validationErrors.Count > 0)
        {
            return RedirectWithMessage(id, string.Join(" ", validationErrors), AdminMessageKind.Error);
        }

        int newsId;
        try
        {
            newsId = await newsSuggestionService.PromoteToAdminDraftAsync(
                suggestion,
                adminDraft,
                EditorEmail,
                ReviewNotes,
                cancellationToken);
        }
        catch (AdminNewsPromotionException ex)
        {
            return RedirectWithMessage(id, ex.Message, AdminMessageKind.Error);
        }
        catch (OptimisticConcurrencyException)
        {
            return RedirectWithMessage(id, OptimisticConcurrencyException.UserMessage, AdminMessageKind.Error);
        }

        return Redirect($"/admin/news/{newsId}/edit");
    }

    private async Task<IActionResult> ApplyStatusAsync(
        Guid id,
        string status,
        string successMessage,
        CancellationToken cancellationToken)
    {
        try
        {
            var updated = await newsSuggestionRepository.UpdateStatusAsync(
                id,
                status,
                EditorEmail,
                ReviewNotes,
                cancellationToken);
            if (updated is null)
            {
                return NotFound();
            }

            AdminStatusMessage.NewsSuggestion.Set(TempData, successMessage, AdminMessageKind.Success);
        }
        catch (ArgumentException ex)
        {
            AdminStatusMessage.NewsSuggestion.Set(TempData, ex.Message, AdminMessageKind.Error);
        }

        return Redirect($"/admin/news-suggestions/{id}");
    }

    private IActionResult RedirectWithMessage(Guid id, string message, string kind)
    {
        AdminStatusMessage.NewsSuggestion.Set(TempData, message, kind);
        return Redirect($"/admin/news-suggestions/{id}");
    }
}
