using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Storage;
using QueenZone.Web;
using static QueenZone.Web.Tests.MemberServiceTestSupport;

namespace QueenZone.Web.Tests;

public sealed class MemberAccountDeletionServiceTests
{
    [Fact]
    public async Task RequestDeletionAsync_AnonymisesImmediately_AndCancellationRestoresIdentity()
    {
        var backend = new InMemoryBlobStorageBackend();
        var repository = new InMemoryMemberAccountRepository();
        var service = CreateAuthenticationService(memberAccountRepository: repository);
        var deletions = CreateDeletionService(repository, blobUploadService: new AzureBlobUploadService(backend, Options.Create(new BlobUploadOptions())));
        var avatars = CreateAvatarService(repository, backend);
        var registered = await service.RegisterAsync(
            "delete-service@example.com",
            "S3curePass!",
            "Delete Service");
        await using var png = await CreatePngAsync();
        var uploaded = await avatars.UpdateAvatarAsync(registered.Account!.Id, png, "avatar.png");
        var avatarPath = uploaded.Account!.AvatarUrl!;
        var thumbPath = MemberAvatarPaths.ToThumbBlobName(avatarPath);

        var result = await deletions.RequestDeletionAsync(registered.Account.Id);
        var signIn = await service.SignInAsync("delete-service@example.com", "S3curePass!");
        var rename = await new MemberProfileService(repository).UpdateDisplayNameAsync(registered.Account.Id, "Visible Again");

        Assert.True(result.Succeeded);
        Assert.Equal(MemberAccountDeletionPolicy.DeletedDisplayName, result.Account!.DisplayName);
        Assert.Equal("Delete Service", result.Account.DeletionRecoveryDisplayName);
        Assert.Equal(avatarPath, result.Account.DeletionRecoveryAvatarUrl);
        Assert.Null(result.Account.AvatarUrl);
        Assert.NotNull(result.Account.DeletionRequestedAt);
        Assert.False(result.Account.IsSuspended);
        Assert.True(backend.Exists(MemberAvatarPaths.Container, avatarPath));
        Assert.True(backend.Exists(MemberAvatarPaths.Container, thumbPath));
        Assert.True(signIn.Succeeded);
        Assert.False(rename.Succeeded);
        Assert.Equal(MemberProfileService.PendingDeletionEditError, rename.Error);

        var cancelled = await deletions.CancelDeletionAsync(registered.Account.Id);

        Assert.True(cancelled.Succeeded);
        Assert.Null(cancelled.Account!.DeletionRequestedAt);
        Assert.Equal("Delete Service", cancelled.Account.DisplayName);
        Assert.Equal(avatarPath, cancelled.Account.AvatarUrl);
        Assert.Null(cancelled.Account.DeletionRecoveryDisplayName);
        Assert.Null(cancelled.Account.DeletionRecoveryAvatarUrl);
    }

    [Fact]
    public async Task PendingDeletion_ExistingExternalSignInRemainsAvailable_WithoutAddingProvider()
    {
        var repository = new InMemoryMemberAccountRepository();
        var service = CreateAuthenticationService(memberAccountRepository: repository);
        var deletions = CreateDeletionService(repository);
        var account = await SignedInExternalAsync(
            service,
            "Google",
            "deleted-google-subject",
            "deleted-external@example.com",
            "External Delete");
        await deletions.RequestDeletionAsync(account.Id);

        var returned = await service.FindOrCreateFromExternalLoginAsync(
            "Google",
            "deleted-google-subject",
            "deleted-external@example.com",
            "External Delete",
            emailVerified: false);
        var newProvider = await service.FindOrCreateFromExternalLoginAsync(
            "GitHub",
            "deleted-github-subject",
            "deleted-external@example.com",
            "External Delete",
            emailVerified: true);

        Assert.Equal(ExternalLoginStatus.SignedIn, returned.Status);
        Assert.Equal(account.Id, returned.Account!.Id);
        Assert.Equal(MemberAccountDeletionPolicy.DeletedDisplayName, returned.Account.DisplayName);
        Assert.NotNull(returned.Account.LastLoginAt);
        Assert.Equal(ExternalLoginStatus.LinkConfirmationRequired, newProvider.Status);
        Assert.Equal(["Google"], await service.ListExternalProvidersAsync(account.Id));

        var blocked = await service.LinkExternalLoginAsync(
            account.Id,
            "GitHub",
            "deleted-github-subject",
            "deleted-external@example.com");
        Assert.False(blocked.Succeeded);
        Assert.Equal(MemberProfileService.PendingDeletionEditError, blocked.Error);
        Assert.Equal(["Google"], await service.ListExternalProvidersAsync(account.Id));
    }

    [Fact]
    public async Task DeleteImmediatelyAsync_ReturnsSuccess_WhenPurgeCompletes()
    {
        var repository = new InMemoryMemberAccountRepository();
        var deletions = CreateDeletionService(repository);
        var registered = await RegisterAccountAsync(repository, "immediate-ok@example.com", "Immediate Ok");

        var result = await deletions.DeleteImmediatelyAsync(registered.Account!.Id);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Account!.PersonalDataPurgedAt);
        Assert.NotNull((await repository.FindByIdAsync(registered.Account.Id))!.PersonalDataPurgedAt);
    }

    [Fact]
    public async Task DeleteImmediatelyAsync_EmailsOriginalAddressAfterPurge()
    {
        var repository = new InMemoryMemberAccountRepository();
        var sender = new RecordingEmailSender();
        var deletions = CreateDeletionService(repository, emailSender: sender);
        var registered = await RegisterAccountAsync(repository, "delete-mail@example.com", "Delete Mail");

        var result = await deletions.DeleteImmediatelyAsync(registered.Account!.Id);

        Assert.True(result.Succeeded);
        Assert.Equal("delete-mail@example.com", sender.To);
    }

    [Fact]
    public async Task DeleteImmediatelyAsync_ReturnsFailure_WhenPurgeDoesNotTombstone()
    {
        var inner = new InMemoryMemberAccountRepository();
        var (repository, _) = ThrowingPurgeMemberAccountRepository.Create(inner);
        var deletions = CreateDeletionService(repository);
        var registered = await RegisterAccountAsync(repository, "immediate-fail@example.com", "Immediate Fail");

        var result = await deletions.DeleteImmediatelyAsync(registered.Account!.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(MemberAccountDeletionService.ImmediatePurgeIncompleteError, result.Error);
        Assert.Null((await inner.FindByIdAsync(registered.Account.Id))!.PersonalDataPurgedAt);
    }

    [Fact]
    public async Task DeleteImmediatelyAsync_ReturnsSuccess_WhenBlobDeleteThrowsAfterPurge()
    {
        var repository = new InMemoryMemberAccountRepository();
        var hanging = new HangForeverBlobUploadService();
        var deletions = CreateDeletionService(repository, blobUploadService: hanging, blobDeleteTimeout: TimeSpan.FromMilliseconds(50));
        var registered = await RegisterAccountAsync(repository, "immediate-blob@example.com", "Immediate Blob");
        await repository.UpdateAvatarUrlAsync(registered.Account!.Id, "members/hang/avatar.webp");

        var result = await deletions.DeleteImmediatelyAsync(registered.Account.Id);

        Assert.True(result.Succeeded);
        Assert.NotNull((await repository.FindByIdAsync(registered.Account.Id))!.PersonalDataPurgedAt);
        Assert.False((await repository.GetDeletionProgressAsync(registered.Account.Id))!.IsComplete);
        Assert.True(hanging.DeleteCalls >= 1);
    }

    [Fact]
    public async Task PurgeDueDeletionsAsync_DeletesAvatarBlobs_WhenRetentionHasElapsed()
    {
        var backend = new InMemoryBlobStorageBackend();
        var repository = new InMemoryMemberAccountRepository();
        var deletions = CreateDeletionService(repository, blobUploadService: new AzureBlobUploadService(backend, Options.Create(new BlobUploadOptions())));
        var avatars = CreateAvatarService(repository, backend);
        var registered = await RegisterAccountAsync(repository, "purge-ok@example.com", "Purge Fan");
        await using var png = await CreatePngAsync();
        var uploaded = await avatars.UpdateAvatarAsync(registered.Account!.Id, png, "avatar.png");
        var avatarPath = uploaded.Account!.AvatarUrl!;
        var thumbPath = MemberAvatarPaths.ToThumbBlobName(avatarPath);
        await deletions.RequestDeletionAsync(registered.Account.Id);

        var purged = await deletions.PurgeDueDeletionsAsync(
            DateTime.UtcNow.AddDays(MemberAccountDeletionPolicy.RetentionDays + 1));

        Assert.Equal(1, purged);
        Assert.False(backend.Exists(MemberAvatarPaths.Container, avatarPath));
        Assert.False(backend.Exists(MemberAvatarPaths.Container, thumbPath));
        var reloaded = await repository.FindByIdAsync(registered.Account.Id);
        Assert.NotNull(reloaded!.PersonalDataPurgedAt);
    }

    [Fact]
    public async Task PurgeDueDeletionsAsync_Completes_WhenBlobDeleteIgnoresCancellation()
    {
        var repository = new InMemoryMemberAccountRepository();
        var hanging = new HangForeverBlobUploadService();
        var deletions = CreateDeletionService(repository, blobUploadService: hanging, blobDeleteTimeout: TimeSpan.FromMilliseconds(50));
        var registered = await RegisterAccountAsync(repository, "purge-hang@example.com", "Hang Fan");
        await repository.UpdateAvatarUrlAsync(registered.Account!.Id, "members/hang/avatar.webp");
        await repository.RequestDeletionAsync(
            registered.Account.Id,
            DateTime.UtcNow.AddDays(-MemberAccountDeletionPolicy.RetentionDays - 1));

        var started = DateTime.UtcNow;
        var purged = await deletions.PurgeDueDeletionsAsync(DateTime.UtcNow);
        var elapsed = DateTime.UtcNow - started;

        Assert.Equal(1, purged);
        Assert.True(hanging.DeleteCalls >= 1);
        Assert.True(elapsed < TimeSpan.FromSeconds(2), $"Purge waited {elapsed} for a hung blob delete.");
    }
}
