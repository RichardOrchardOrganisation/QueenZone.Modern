using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Storage;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

internal static class ForumEditServiceTestFactory
{
    public static ForumPostEditService Create(
        IForumWriteRepository repository,
        ForumPostWriteEffects effects,
        IOptions<ForumOptions> forumOptions,
        UgcHtml? ugcHtml = null,
        IMemberAccountRepository? members = null,
        IForumHoldRepository? holds = null)
    {
        var antiSpam = Options.Create(new ForumAntiSpamOptions());
        return new ForumPostEditService(
            repository,
            ugcHtml ?? new UgcHtml(Options.Create(new BlobUploadOptions())),
            effects,
            forumOptions,
            members ?? new InMemoryMemberAccountRepository(),
            new ForumEditHoldServices(
                holds ?? new InMemoryForumHoldRepository(new InMemoryForumWriteRepository()),
                new ForumHoldEvaluator(repository, antiSpam, new ForumLinkExtractor(antiSpam))),
            TimeProvider.System);
    }
}
