using QueenZone.Data;
using QueenZone.Data.Entities;
using QueenZone.Web;
using static QueenZone.Web.Tests.MemberServiceTestSupport;

namespace QueenZone.Web.Tests;

public sealed class MemberProfileAndPreferencesTests
{
    [Fact]
    public async Task UpdateDisplayNameAsync_PersistsNewName()
    {
        var repository = new InMemoryMemberAccountRepository();
        var registered = await RegisterAccountAsync(repository, "fan@queenzone.org", "Original Name");

        var result = await new MemberProfileService(repository).UpdateDisplayNameAsync(registered.Account!.Id, "  New Name  ");

        Assert.True(result.Succeeded);
        Assert.Equal("New Name", result.Account!.DisplayName);

        var reloaded = await repository.FindByIdAsync(registered.Account.Id);
        Assert.Equal("New Name", reloaded!.DisplayName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UpdateDisplayNameAsync_RejectsEmptyOrWhitespace(string? displayName)
    {
        var repository = new InMemoryMemberAccountRepository();
        var registered = await RegisterAccountAsync(repository, "fan@queenzone.org", "Original Name");

        var result = await new MemberProfileService(repository).UpdateDisplayNameAsync(registered.Account!.Id, displayName!);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
        Assert.Null(result.Account);

        var reloaded = await repository.FindByIdAsync(registered.Account.Id);
        Assert.Equal("Original Name", reloaded!.DisplayName);
    }

    [Fact]
    public async Task UpdateDisplayNameAsync_RejectsTooShortName()
    {
        var repository = new InMemoryMemberAccountRepository();
        var registered = await RegisterAccountAsync(repository, "fan@queenzone.org", "Original Name");

        var result = await new MemberProfileService(repository).UpdateDisplayNameAsync(registered.Account!.Id, "A");

        Assert.False(result.Succeeded);
        Assert.Contains("at least", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UpdateDisplayNameAsync_RejectsTooLongName()
    {
        var repository = new InMemoryMemberAccountRepository();
        var registered = await RegisterAccountAsync(repository, "fan@queenzone.org", "Original Name");
        var tooLong = new string('x', MemberProfileService.MaxDisplayNameLength + 1);

        var result = await new MemberProfileService(repository).UpdateDisplayNameAsync(registered.Account!.Id, tooLong);

        Assert.False(result.Succeeded);
        Assert.Contains("at most", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UpdateDisplayNameAsync_AllowsDuplicateDisplayNames()
    {
        var repository = new InMemoryMemberAccountRepository();
        await RegisterAccountAsync(repository, "fan1@queenzone.org", "Shared Name");
        var second = await RegisterAccountAsync(repository, "fan2@queenzone.org", "Other Name");

        var result = await new MemberProfileService(repository).UpdateDisplayNameAsync(second.Account!.Id, "Shared Name");

        Assert.True(result.Succeeded);
        Assert.Equal("Shared Name", result.Account!.DisplayName);
    }

    [Fact]
    public async Task UpdateDisplayNameAsync_Fails_WhenAccountDoesNotExist()
    {
        var repository = new InMemoryMemberAccountRepository();

        var result = await new MemberProfileService(repository).UpdateDisplayNameAsync(Guid.NewGuid(), "Nobody");

        Assert.False(result.Succeeded);
        Assert.Equal("Account not found.", result.Error);
        Assert.Null(result.Account);
    }

    [Fact]
    public async Task UpdateMessagePrivacyAsync_PersistsValidSetting()
    {
        var repository = new InMemoryMemberAccountRepository();
        var registered = await RegisterAccountAsync(repository, "privacy@queenzone.org", "Privacy Fan");

        var result = await new MemberProfileService(repository).UpdateMessagePrivacyAsync(
            registered.Account!.Id,
            MemberMessagePrivacy.Followed);

        Assert.True(result.Succeeded);
        Assert.Equal(MemberMessagePrivacy.Followed, result.Account!.MessagePrivacy);
        var reloaded = await repository.FindByIdAsync(registered.Account.Id);
        Assert.Equal(MemberMessagePrivacy.Followed, reloaded!.MessagePrivacy);
    }

    [Fact]
    public async Task UpdateThemePreferenceAsync_DefaultsToSystemAndPersistsChoice()
    {
        var repository = new InMemoryMemberAccountRepository();
        var registered = await RegisterAccountAsync(repository, "theme@queenzone.org", "Theme Fan");
        Assert.Equal(MemberThemePreference.System, registered.Account!.ThemePreference);

        var result = await new MemberProfileService(repository).UpdateThemePreferenceAsync(registered.Account.Id, MemberThemePreference.Dark);

        Assert.True(result.Succeeded);
        var reloaded = await repository.FindByIdAsync(registered.Account.Id);
        Assert.Equal(MemberThemePreference.Dark, reloaded!.ThemePreference);
    }

    [Fact]
    public async Task UpdateThemePreferenceAsync_RejectsUndefinedValue()
    {
        var repository = new InMemoryMemberAccountRepository();
        var registered = await RegisterAccountAsync(repository, "theme-bad@queenzone.org", "Theme Fan");

        var result = await new MemberProfileService(repository).UpdateThemePreferenceAsync(registered.Account!.Id, (MemberThemePreference)99);

        Assert.False(result.Succeeded);
        Assert.Contains("valid", result.Error, StringComparison.OrdinalIgnoreCase);
        var reloaded = await repository.FindByIdAsync(registered.Account.Id);
        Assert.Equal(MemberThemePreference.System, reloaded!.ThemePreference);
    }

    [Fact]
    public async Task UpdateMessagePrivacyAsync_RejectsUndefinedValue()
    {
        var repository = new InMemoryMemberAccountRepository();
        var registered = await RegisterAccountAsync(repository, "privacy-bad@queenzone.org", "Privacy Fan");

        var result = await new MemberProfileService(repository).UpdateMessagePrivacyAsync(
            registered.Account!.Id,
            (MemberMessagePrivacy)99);

        Assert.False(result.Succeeded);
        Assert.Contains("valid", result.Error, StringComparison.OrdinalIgnoreCase);
        var reloaded = await repository.FindByIdAsync(registered.Account.Id);
        Assert.Equal(MemberMessagePrivacy.Members, reloaded!.MessagePrivacy);
    }

    [Fact]
    public async Task UpdateMessagePrivacyAsync_RejectsPendingDeletion()
    {
        var repository = new InMemoryMemberAccountRepository();
        var deletions = CreateDeletionService(repository);
        var registered = await RegisterAccountAsync(repository, "privacy-delete@queenzone.org", "Privacy Fan");
        await deletions.RequestDeletionAsync(registered.Account!.Id);

        var result = await new MemberProfileService(repository).UpdateMessagePrivacyAsync(
            registered.Account.Id,
            MemberMessagePrivacy.Nobody);

        Assert.False(result.Succeeded);
        Assert.Equal(MemberProfileService.PendingDeletionEditError, result.Error);
    }

    [Fact]
    public async Task UpdateSocialLinksAsync_FieldError_DoesNotPersistAnyChannel()
    {
        var repository = new InMemoryMemberAccountRepository();
        var registered = await RegisterAccountAsync(repository, "social-service@example.com", "Social Service");

        var saved = await new MemberProfileService(repository).UpdateSocialLinksAsync(
            registered.Account!.Id,
            new Dictionary<MemberSocialChannel, string?>
            {
                [MemberSocialChannel.X] = "@queen",
                [MemberSocialChannel.Instagram] = "queenofficial",
            });
        Assert.True(saved.Succeeded);

        var rejected = await new MemberProfileService(repository).UpdateSocialLinksAsync(
            registered.Account.Id,
            new Dictionary<MemberSocialChannel, string?>
            {
                [MemberSocialChannel.X] = "@queen",
                [MemberSocialChannel.Instagram] = "queenofficial",
                [MemberSocialChannel.YouTube] = "javascript:alert(1)",
            });

        Assert.False(rejected.Succeeded);
        Assert.Equal(
            [new MemberSocialLinkFieldError(MemberSocialChannel.YouTube, MemberSocialLinkUrl.InvalidValueMessage)],
            rejected.FieldErrors);
        Assert.Equal(
            [
                new MemberSocialLink(MemberSocialChannel.X, "https://x.com/queen"),
                new MemberSocialLink(MemberSocialChannel.Instagram, "https://www.instagram.com/queenofficial"),
            ],
            await repository.ListSocialLinksAsync(registered.Account.Id));
    }

    [Fact]
    public async Task UpdateSocialLinksAsync_PendingDeletion_RejectsAndKeepsRowsUntilAnonymise()
    {
        var repository = new InMemoryMemberAccountRepository();
        var deletions = CreateDeletionService(repository);
        var registered = await RegisterAccountAsync(repository, "social-delete@example.com", "Social Delete");
        await new MemberProfileService(repository).UpdateSocialLinksAsync(
            registered.Account!.Id,
            new Dictionary<MemberSocialChannel, string?>
            {
                [MemberSocialChannel.X] = "queen",
            });

        var deleted = await deletions.RequestDeletionAsync(registered.Account.Id);
        var update = await new MemberProfileService(repository).UpdateSocialLinksAsync(
            registered.Account.Id,
            new Dictionary<MemberSocialChannel, string?>
            {
                [MemberSocialChannel.X] = "stillhere",
            });

        Assert.True(deleted.Succeeded);
        Assert.False(update.Succeeded);
        Assert.Equal(MemberProfileService.PendingDeletionEditError, update.Error);
        Assert.Empty(await repository.ListSocialLinksAsync(registered.Account.Id));
    }
}
