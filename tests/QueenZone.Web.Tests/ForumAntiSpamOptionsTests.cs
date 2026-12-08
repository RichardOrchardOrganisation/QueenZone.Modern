using Microsoft.Extensions.Configuration;

namespace QueenZone.Web.Tests;

public sealed class ForumAntiSpamOptionsTests
{
    [Fact]
    public void Defaults_are_valid()
    {
        Assert.True(new ForumAntiSpamOptionsValidator().Validate(null, new ForumAntiSpamOptions()).Succeeded);
    }

    [Theory]
    [InlineData("NewMember", "MaxPostsPerMinute", 0)]
    [InlineData("NewMember", "MaxPostsPer10Minutes", 0)]
    [InlineData("NewMember", "MaxPostsPerHour", 0)]
    [InlineData("NewMember", "MaxPostsPerIp10Minutes", 0)]
    [InlineData("Established", "MaxPostsPerMinute", 0)]
    [InlineData("Established", "MaxPostsPer10Minutes", 0)]
    [InlineData("Established", "MaxPostsPerHour", 0)]
    [InlineData("Established", "MaxPostsPerIp10Minutes", 0)]
    [InlineData("NewMember", "MaxPostsPerMinute", 10001)]
    [InlineData("NewMember", "MaxPostsPer10Minutes", 10001)]
    [InlineData("NewMember", "MaxPostsPerHour", 10001)]
    [InlineData("NewMember", "MaxPostsPerIp10Minutes", 10001)]
    [InlineData("Established", "MaxPostsPerMinute", 10001)]
    [InlineData("Established", "MaxPostsPer10Minutes", 10001)]
    [InlineData("Established", "MaxPostsPerHour", 10001)]
    [InlineData("Established", "MaxPostsPerIp10Minutes", 10001)]
    [InlineData("NewMember", "AccountAgeDays", 0)]
    [InlineData("NewMember", "AccountAgeDays", 366)]
    [InlineData("NewMember", "MinApprovedPosts", -1)]
    [InlineData("NewMember", "MinApprovedPosts", 1001)]
    [InlineData("NewMember", "HoldMode", 99)]
    [InlineData("NewMember", "MaxLinksPerPost", -1)]
    [InlineData("NewMember", "MaxLinksPerPost", 101)]
    [InlineData("NewMember", "RuleALinkPosts", 0)]
    [InlineData("NewMember", "RuleALinkPosts", 101)]
    [InlineData("NewMember", "RuleAWindowMinutes", 0)]
    [InlineData("NewMember", "RuleAWindowMinutes", 1441)]
    [InlineData("Established", "MaxLinksPerPost", 0)]
    [InlineData("Established", "MaxLinksPerPost", 101)]
    public void Invalid_values_are_rejected_with_config_path(string tier, string property, int value)
    {
        var key = $"{ForumAntiSpamOptions.SectionName}:{tier}:{property}";
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { [key] = value.ToString(System.Globalization.CultureInfo.InvariantCulture) }).Build();
        var options = config.GetSection(ForumAntiSpamOptions.SectionName).Get<ForumAntiSpamOptions>()!;
        var result = new ForumAntiSpamOptionsValidator().Validate(null, options);
        Assert.True(result.Failed);
        Assert.Contains(key, string.Join(" ", result.Failures));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Descending_windows_are_rejected(bool newMember, bool minute)
    {
        var options = new ForumAntiSpamOptions();
        ForumMemberLimits limits = newMember ? options.NewMember : options.Established;
        if (minute)
        {
            limits.MaxPostsPerMinute = limits.MaxPostsPer10Minutes + 1;
        }
        else
        {
            limits.MaxPostsPer10Minutes = limits.MaxPostsPerHour + 1;
        }

        Assert.True(new ForumAntiSpamOptionsValidator().Validate(null, options).Failed);
    }

    [Theory]
    [InlineData("Links", ForumHoldMode.Links)]
    [InlineData("All", ForumHoldMode.All)]
    [InlineData("Off", ForumHoldMode.Off)]
    public void Hold_mode_binds_strings(string value, ForumHoldMode expected)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Forum:AntiSpam:NewMember:HoldMode"] = value }).Build();
        var options = config.GetSection(ForumAntiSpamOptions.SectionName).Get<ForumAntiSpamOptions>()!;
        Assert.Equal(expected, options.NewMember.HoldMode);
        Assert.True(new ForumAntiSpamOptionsValidator().Validate(null, options).Succeeded);
    }

    [Fact]
    public void Invalid_hold_string_fails_binding()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Forum:AntiSpam:NewMember:HoldMode"] = "Invalid" }).Build();
        Assert.Throws<InvalidOperationException>(() =>
            config.GetSection(ForumAntiSpamOptions.SectionName).Get<ForumAntiSpamOptions>());
    }

    [Fact]
    public void Appsettings_binds_exact_defaults()
    {
        var config = new ConfigurationBuilder()
            .AddJsonFile(RepoPaths.Combine("src", "QueenZone.Web", "appsettings.json"))
            .Build();
        var options = config.GetSection(ForumAntiSpamOptions.SectionName).Get<ForumAntiSpamOptions>()!;
        Assert.Equal(7, options.NewMember.AccountAgeDays);
        Assert.Equal(3, options.NewMember.MinApprovedPosts);
        Assert.Equal(2, options.NewMember.MaxPostsPerMinute);
        Assert.Equal(4, options.NewMember.MaxPostsPer10Minutes);
        Assert.Equal(10, options.NewMember.MaxPostsPerHour);
        Assert.Equal(10, options.NewMember.MaxPostsPerIp10Minutes);
        Assert.Equal(ForumHoldMode.Links, options.NewMember.HoldMode);
        Assert.Equal(0, options.NewMember.MaxLinksPerPost);
        Assert.Equal(3, options.NewMember.RuleALinkPosts);
        Assert.Equal(30, options.NewMember.RuleAWindowMinutes);
        Assert.Equal(10, options.Established.MaxLinksPerPost);
        Assert.Contains("queenzone.org", options.LinkHostAllowlist);
        Assert.Contains("youtube.com", options.LinkHostAllowlist);
        Assert.Contains("com", options.LinkTlds);
        Assert.Equal(5, options.Established.MaxPostsPerMinute);
        Assert.Equal(30, options.Established.MaxPostsPer10Minutes);
        Assert.Equal(120, options.Established.MaxPostsPerHour);
        Assert.Equal(30, options.Established.MaxPostsPerIp10Minutes);
        Assert.Equal(3, options.Signup.MaxAccountsPerIpPerHour);
        Assert.Equal(8, options.Signup.MaxAccountsPerIpPerDay);
        Assert.True(new ForumAntiSpamOptionsValidator().Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("MaxAccountsPerIpPerHour", 0)]
    [InlineData("MaxAccountsPerIpPerHour", 10001)]
    [InlineData("MaxAccountsPerIpPerDay", 0)]
    [InlineData("MaxAccountsPerIpPerDay", 10001)]
    public void Invalid_signup_values_are_rejected_with_config_path(string property, int value)
    {
        var key = $"{ForumAntiSpamOptions.SectionName}:Signup:{property}";
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { [key] = value.ToString(System.Globalization.CultureInfo.InvariantCulture) }).Build();
        var options = config.GetSection(ForumAntiSpamOptions.SectionName).Get<ForumAntiSpamOptions>()!;
        var result = new ForumAntiSpamOptionsValidator().Validate(null, options);
        Assert.True(result.Failed);
        Assert.Contains(key, string.Join(" ", result.Failures));
    }

    [Fact]
    public void Signup_hour_cap_may_not_exceed_day_cap()
    {
        var options = new ForumAntiSpamOptions();
        options.Signup.MaxAccountsPerIpPerHour = options.Signup.MaxAccountsPerIpPerDay + 1;
        var result = new ForumAntiSpamOptionsValidator().Validate(null, options);
        Assert.True(result.Failed);
        Assert.Contains("Forum:AntiSpam:Signup:MaxAccountsPerIpPerHour", string.Join(" ", result.Failures), StringComparison.Ordinal);
    }

    [Fact]
    public void Matching_signup_hour_and_day_caps_are_valid()
    {
        var options = new ForumAntiSpamOptions();
        options.Signup.MaxAccountsPerIpPerHour = 8;
        options.Signup.MaxAccountsPerIpPerDay = 8;
        Assert.True(new ForumAntiSpamOptionsValidator().Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(365, 1000)]
    public void Age_and_history_boundaries_are_valid(int age, int history)
    {
        var options = new ForumAntiSpamOptions();
        options.NewMember.AccountAgeDays = age;
        options.NewMember.MinApprovedPosts = history;
        Assert.True(new ForumAntiSpamOptionsValidator().Validate(null, options).Succeeded);
    }

    [Fact]
    public void New_member_minute_limit_may_not_exceed_established()
    {
        var options = new ForumAntiSpamOptions();
        options.NewMember.MaxPostsPerMinute = options.Established.MaxPostsPerMinute + 1;
        options.NewMember.MaxPostsPer10Minutes = options.NewMember.MaxPostsPerMinute;
        options.NewMember.MaxPostsPerHour = options.NewMember.MaxPostsPer10Minutes;
        AssertNewMemberExceedsEstablished(options);
    }

    [Fact]
    public void New_member_ten_minute_limit_may_not_exceed_established()
    {
        var options = new ForumAntiSpamOptions();
        options.NewMember.MaxPostsPer10Minutes = options.Established.MaxPostsPer10Minutes + 1;
        options.NewMember.MaxPostsPerHour = options.NewMember.MaxPostsPer10Minutes;
        AssertNewMemberExceedsEstablished(options);
    }

    [Fact]
    public void New_member_hour_limit_may_not_exceed_established()
    {
        var options = new ForumAntiSpamOptions();
        options.NewMember.MaxPostsPerHour = options.Established.MaxPostsPerHour + 1;
        AssertNewMemberExceedsEstablished(options);
    }

    [Fact]
    public void New_member_ip_limit_may_not_exceed_established()
    {
        var options = new ForumAntiSpamOptions();
        options.NewMember.MaxPostsPerIp10Minutes = options.Established.MaxPostsPerIp10Minutes + 1;
        AssertNewMemberExceedsEstablished(options);
    }

    private static void AssertNewMemberExceedsEstablished(ForumAntiSpamOptions options)
    {
        var result = new ForumAntiSpamOptionsValidator().Validate(null, options);
        Assert.True(result.Failed);
        Assert.Contains("less than or equal to", string.Join(" ", result.Failures), StringComparison.Ordinal);
    }

    [Fact]
    public void Matching_cross_tier_limits_are_valid()
    {
        var options = new ForumAntiSpamOptions();
        options.NewMember.MaxPostsPerMinute = options.Established.MaxPostsPerMinute;
        options.NewMember.MaxPostsPer10Minutes = options.Established.MaxPostsPer10Minutes;
        options.NewMember.MaxPostsPerHour = options.Established.MaxPostsPerHour;
        options.NewMember.MaxPostsPerIp10Minutes = options.Established.MaxPostsPerIp10Minutes;
        Assert.True(new ForumAntiSpamOptionsValidator().Validate(null, options).Succeeded);
    }
}
