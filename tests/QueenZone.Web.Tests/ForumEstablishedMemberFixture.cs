using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using QueenZone.Data.Entities;

namespace QueenZone.Web.Tests;

internal static class ForumEstablishedMemberFixture
{
    public static async Task SeedAsync(IServiceProvider services, Guid memberId)
    {
        await services.GetRequiredService<IMemberAccountRepository>().CreateAsync(new MemberAccount
        {
            Id = memberId,
            Email = $"{memberId:N}@example.test",
            DisplayName = "Established Member",
            CreatedAt = DateTime.UtcNow.AddDays(-30),
        });
        await SeedPostsAsync(services, memberId);
    }

    public static async Task SeedPostsAsync(IServiceProvider services, Guid memberId)
    {
        var repository = services.GetRequiredService<IForumWriteRepository>();
        for (var i = 0; i < 3; i++)
        {
            await repository.CreatePostAsync(new NewForumPost(1002, memberId, "Established Member", "Earlier post", DateTimeOffset.UtcNow.AddDays(-2)));
        }
    }
}
