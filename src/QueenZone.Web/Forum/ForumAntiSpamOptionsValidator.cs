using Microsoft.Extensions.Options;

namespace QueenZone.Web;

public sealed class ForumAntiSpamOptionsValidator : IValidateOptions<ForumAntiSpamOptions>
{
    public ValidateOptionsResult Validate(string? name, ForumAntiSpamOptions options)
    {
        var failures = new List<string>();
        ValidateTier(failures, "NewMember", options.NewMember, options.NewMember.MaxPostsPerIp10Minutes);
        ValidateTier(failures, "Established", options.Established, options.Established.MaxPostsPerIp10Minutes);
        OptionsValidation.RequirePositiveAtMost(failures, "Forum:AntiSpam:NewMember:AccountAgeDays", options.NewMember.AccountAgeDays, 365);
        if (options.NewMember.MinApprovedPosts is < 0 or > 1000)
        {
            failures.Add("Forum:AntiSpam:NewMember:MinApprovedPosts must be between 0 and 1000.");
        }

        if (!Enum.IsDefined(options.NewMember.HoldMode))
        {
            failures.Add("Forum:AntiSpam:NewMember:HoldMode must be Off, Links or All.");
        }

        if (options.NewMember.MaxLinksPerPost is < 0 or > 100)
        {
            failures.Add("Forum:AntiSpam:NewMember:MaxLinksPerPost must be between 0 and 100.");
        }

        OptionsValidation.RequirePositiveAtMost(
            failures, "Forum:AntiSpam:NewMember:RuleALinkPosts", options.NewMember.RuleALinkPosts, 100);
        OptionsValidation.RequirePositiveAtMost(
            failures, "Forum:AntiSpam:NewMember:RuleAWindowMinutes", options.NewMember.RuleAWindowMinutes, 24 * 60);

        if (options.Established.MaxLinksPerPost is < 1 or > 100)
        {
            failures.Add("Forum:AntiSpam:Established:MaxLinksPerPost must be between 1 and 100.");
        }

        if (options.NewMember.MaxLinksPerPost > options.Established.MaxLinksPerPost)
        {
            failures.Add("Forum:AntiSpam:NewMember:MaxLinksPerPost must be less than or equal to Established:MaxLinksPerPost.");
        }

        OptionsValidation.RequireNonBlankEntries(
            failures, "Forum:AntiSpam:LinkHostAllowlist", options.LinkHostAllowlist, requireAtLeastOne: true);
        OptionsValidation.RequireNonBlankEntries(
            failures, "Forum:AntiSpam:LinkTlds", options.LinkTlds, requireAtLeastOne: true);

        if (options.NewMember.MaxPostsPerMinute > options.Established.MaxPostsPerMinute
            || options.NewMember.MaxPostsPer10Minutes > options.Established.MaxPostsPer10Minutes
            || options.NewMember.MaxPostsPerHour > options.Established.MaxPostsPerHour)
        {
            failures.Add("Forum:AntiSpam new-member post limits must be less than or equal to established limits.");
        }

        if (options.NewMember.MaxPostsPerIp10Minutes > options.Established.MaxPostsPerIp10Minutes)
        {
            failures.Add("Forum:AntiSpam:NewMember:MaxPostsPerIp10Minutes must be less than or equal to Established:MaxPostsPerIp10Minutes.");
        }

        OptionsValidation.RequirePositiveAtMost(
            failures,
            "Forum:AntiSpam:Signup:MaxAccountsPerIpPerHour",
            options.Signup.MaxAccountsPerIpPerHour,
            10_000);
        OptionsValidation.RequirePositiveAtMost(
            failures,
            "Forum:AntiSpam:Signup:MaxAccountsPerIpPerDay",
            options.Signup.MaxAccountsPerIpPerDay,
            10_000);
        if (options.Signup.MaxAccountsPerIpPerHour > options.Signup.MaxAccountsPerIpPerDay)
        {
            failures.Add("Forum:AntiSpam:Signup:MaxAccountsPerIpPerHour must be less than or equal to Signup:MaxAccountsPerIpPerDay.");
        }

        return OptionsValidation.Result(failures);
    }

    private static void ValidateTier(List<string> failures, string tier, ForumMemberLimits limits, int ipLimit)
    {
        var path = $"{ForumAntiSpamOptions.SectionName}:{tier}";
        OptionsValidation.RequirePositiveAtMost(failures, $"{path}:MaxPostsPerMinute", limits.MaxPostsPerMinute, 10_000);
        OptionsValidation.RequirePositiveAtMost(failures, $"{path}:MaxPostsPer10Minutes", limits.MaxPostsPer10Minutes, 10_000);
        OptionsValidation.RequirePositiveAtMost(failures, $"{path}:MaxPostsPerHour", limits.MaxPostsPerHour, 10_000);
        OptionsValidation.RequirePositiveAtMost(failures, $"{path}:MaxPostsPerIp10Minutes", ipLimit, 10_000);
        if (limits.MaxPostsPerMinute > limits.MaxPostsPer10Minutes || limits.MaxPostsPer10Minutes > limits.MaxPostsPerHour)
        {
            failures.Add($"{path} limits must satisfy MaxPostsPerMinute <= MaxPostsPer10Minutes <= MaxPostsPerHour.");
        }
    }
}
