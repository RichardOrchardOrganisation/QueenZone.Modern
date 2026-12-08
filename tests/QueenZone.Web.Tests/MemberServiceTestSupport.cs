using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Data.Entities;
using QueenZone.Storage;
using QueenZone.Web;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace QueenZone.Web.Tests;

internal static class MemberServiceTestSupport
{
    internal static MemberAuthenticationService CreateAuthenticationService(
        IMemberAccountRepository? memberAccountRepository = null,
        ILegacyMemberLookupRepository? legacyMemberLookupRepository = null,
        TimeProvider? timeProvider = null,
        PasswordSignInLockoutOptions? passwordLockout = null,
        ForumSignupIpCounter? signupIpCounter = null,
        ForumAntiSpamOptions? antiSpam = null)
    {
        var repository = memberAccountRepository ?? new InMemoryMemberAccountRepository();
        var clock = timeProvider ?? TimeProvider.System;
        return new MemberAuthenticationService(
            repository,
            new LegacyAccountLinkService(
                repository,
                legacyMemberLookupRepository ?? new InMemoryLegacyMemberLookupRepository(
                    new Dictionary<string, LegacyMemberMatch>()),
                new MemberProfileService(repository)),
            clock,
            Options.Create(passwordLockout ?? new PasswordSignInLockoutOptions()),
            signupIpCounter,
            signupIpCounter is null ? null : Options.Create(antiSpam ?? new ForumAntiSpamOptions()));
    }

    internal static Task<MemberAccountResult> RegisterAccountAsync(
        IMemberAccountRepository repository, string email, string displayName) =>
        CreateAuthenticationService(repository).RegisterAsync(email, "S3curePass!", displayName);

    internal static MemberAccountDeletionService CreateDeletionService(
        IMemberAccountRepository repository,
        IBlobUploadService? blobUploadService = null,
        IEmailSender? emailSender = null,
        TimeSpan? blobDeleteTimeout = null) =>
        new(
            repository,
            blobUploadService ?? new AzureBlobUploadService(new InMemoryBlobStorageBackend(), Options.Create(new BlobUploadOptions())),
            TimeProvider.System,
            appleTokens: null,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MemberAccountDeletionService>.Instance,
            emailSender)
        {
            BlobDeleteTimeout = blobDeleteTimeout ?? MemberAccountDeletionService.DefaultBlobDeleteTimeout,
        };

    internal static MemberAvatarService CreateAvatarService(
        IMemberAccountRepository memberAccountRepository,
        InMemoryBlobStorageBackend blobBackend) =>
        new(
            memberAccountRepository,
            new AzureBlobUploadService(blobBackend, Options.Create(new BlobUploadOptions())),
            CreateDisabledUploadQuota());

    internal sealed class LockoutClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan delta) => now += delta;
    }

    internal static async Task<MemoryStream> CreatePngAsync(int width = 32, int height = 32)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(40, 120, 200));
        var stream = new MemoryStream();
        await image.SaveAsPngAsync(stream);
        stream.Position = 0;
        return stream;
    }

    internal static async Task<MemberAccount> SignedInExternalAsync(
        MemberAuthenticationService service,
        string provider,
        string providerKey,
        string email,
        string displayName,
        bool emailVerified = true)
    {
        var result = await service.FindOrCreateFromExternalLoginAsync(
            provider,
            providerKey,
            email,
            displayName,
            emailVerified);
        Assert.Equal(ExternalLoginStatus.SignedIn, result.Status);
        Assert.NotNull(result.Account);
        return result.Account;
    }

    internal sealed class RecordingEmailSender : IEmailSender
    {
        public string? To { get; private set; }

        public Task SendAsync(OutboundEmail email, CancellationToken cancellationToken = default)
        {
            To = email.ToAddress;
            return Task.CompletedTask;
        }
    }

    internal sealed class HangForeverBlobUploadService : IBlobUploadService
    {
        public int DeleteCalls;

        public Task<BlobUploadResult> UploadAsync(
            Stream content,
            string originalFileName,
            string containerName,
            BlobUploadContext? context = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAsync(
            string containerName,
            string blobName,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref DeleteCalls);
            return new TaskCompletionSource().Task;
        }

        public Task<BlobContent?> OpenReadAsync(
            string containerName,
            string blobName,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<BlobContent?>(null);
    }

    private static MemberUploadQuotaService CreateDisabledUploadQuota() =>
        new(
            new Microsoft.Extensions.Caching.Memory.MemoryCache(
                new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
            TimeProvider.System,
            Options.Create(new UploadQuotaOptions { Enabled = false }));
}
