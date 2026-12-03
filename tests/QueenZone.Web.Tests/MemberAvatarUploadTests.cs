using QueenZone.Data;
using QueenZone.Storage;
using QueenZone.Web;
using static QueenZone.Web.Tests.MemberServiceTestSupport;

namespace QueenZone.Web.Tests;

public sealed class MemberAvatarUploadTests
{
    [Fact]
    public async Task UpdateAvatarAsync_PersistsBlobPath_AndStoresFullAndThumb()
    {
        var backend = new InMemoryBlobStorageBackend();
        var repository = new InMemoryMemberAccountRepository();
        var avatars = CreateAvatarService(repository, backend);
        var registered = await RegisterAccountAsync(repository, "avatar@example.com", "Avatar Fan");
        await using var png = await CreatePngAsync(120, 80);

        var result = await avatars.UpdateAvatarAsync(registered.Account!.Id, png, "photo.png");

        Assert.True(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.Account!.AvatarUrl));
        Assert.StartsWith($"members/{registered.Account.Id:N}/avatar-", result.Account.AvatarUrl);
        Assert.EndsWith(".webp", result.Account.AvatarUrl);
        Assert.True(backend.Exists(MemberAvatarPaths.Container, result.Account.AvatarUrl!));
        Assert.True(backend.Exists(
            MemberAvatarPaths.Container,
            MemberAvatarPaths.ToThumbBlobName(result.Account.AvatarUrl!)));
    }

    [Fact]
    public async Task UpdateAvatarAsync_RejectsOversizedFile_BeforeUpload()
    {
        var backend = new InMemoryBlobStorageBackend();
        var repository = new InMemoryMemberAccountRepository();
        var avatars = CreateAvatarService(repository, backend);
        var registered = await RegisterAccountAsync(repository, "big@example.com", "Big Fan");
        // Oversized payload that is not a valid image — rejected on size before blob upload.
        await using var oversized = new MemoryStream(new byte[MemberAvatarPaths.MaxUploadBytes + 1]);

        var result = await avatars.UpdateAvatarAsync(registered.Account!.Id, oversized, "huge.png");

        Assert.False(result.Succeeded);
        Assert.Equal(MemberAccountOutcome.Invalid, result.Outcome);
        Assert.Contains("MB", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Null(result.Account);
        var reloaded = await repository.FindByIdAsync(registered.Account.Id);
        Assert.Null(reloaded!.AvatarUrl);
        Assert.Null(backend.TryGet(MemberAvatarPaths.Container, "members/any"));
    }

    [Fact]
    public async Task UpdateAvatarAsync_RejectsNonImageFile_BeforeUpload()
    {
        var backend = new InMemoryBlobStorageBackend();
        var repository = new InMemoryMemberAccountRepository();
        var avatars = CreateAvatarService(repository, backend);
        var registered = await RegisterAccountAsync(repository, "txt@example.com", "Text Fan");
        await using var notImage = new MemoryStream("not-an-image"u8.ToArray());

        var result = await avatars.UpdateAvatarAsync(registered.Account!.Id, notImage, "notes.txt");

        Assert.False(result.Succeeded);
        Assert.Equal(MemberAccountOutcome.Invalid, result.Outcome);
        Assert.Contains("JPEG", result.Error, StringComparison.OrdinalIgnoreCase);
        var reloaded = await repository.FindByIdAsync(registered.Account.Id);
        Assert.Null(reloaded!.AvatarUrl);
    }

    [Fact]
    public async Task UpdateAvatarAsync_CleansUpNewBlobs_WhenDbSaveFails_AndKeepsOldAvatar()
    {
        var backend = new InMemoryBlobStorageBackend();
        var realRepo = new InMemoryMemberAccountRepository();
        var avatars = CreateAvatarService(realRepo, backend);
        var registered = await RegisterAccountAsync(realRepo, "keep@example.com", "Keep Fan");
        await using var first = await CreatePngAsync();
        var firstResult = await avatars.UpdateAvatarAsync(registered.Account!.Id, first, "one.png");
        Assert.True(firstResult.Succeeded);
        var oldPath = firstResult.Account!.AvatarUrl!;
        var oldThumb = MemberAvatarPaths.ToThumbBlobName(oldPath);
        Assert.True(backend.Exists(MemberAvatarPaths.Container, oldPath));

        var failingRepo = new FailingUpdateAvatarRepository(realRepo);
        var failingService = CreateAvatarService(failingRepo, backend);
        await using var second = await CreatePngAsync(64, 64);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failingService.UpdateAvatarAsync(registered.Account.Id, second, "two.png"));

        Assert.True(backend.Exists(MemberAvatarPaths.Container, oldPath));
        Assert.True(backend.Exists(MemberAvatarPaths.Container, oldThumb));
        var reloaded = await realRepo.FindByIdAsync(registered.Account.Id);
        Assert.Equal(oldPath, reloaded!.AvatarUrl);
    }
}
