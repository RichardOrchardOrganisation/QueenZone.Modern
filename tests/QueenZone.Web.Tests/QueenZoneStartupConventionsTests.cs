using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace QueenZone.Web.Tests;

public sealed class QueenZoneStartupConventionsTests
{
    // Independent snapshot of HEAD Program.cs, including folder/page registration order.
    private static readonly (string Path, string Policy, bool IsFolder)[] ExpectedRateLimits =
    [
        ("/Submit", "qz-authenticated-write", true),
        ("/Account/ExternalLogin", "qz-auth", false),
        ("/Account/Login", "qz-auth", false),
        ("/Account/LinkExternalLogin", "qz-auth", false),
        ("/Account/Logout", "qz-auth", false),
        ("/Account/Settings", "qz-authenticated-write", false),
        ("/Search", "qz-search", false),
        ("/Index", "qz-authenticated-write", false),
        ("/Account/Delete", "qz-authenticated-write", false),
        ("/Account/MySubmissions", "qz-authenticated-write", false),
        ("/Forum/Block", "qz-authenticated-write", false),
        ("/Forum/EditPost", "qz-authenticated-write", false),
        ("/Forum/HideAuthor", "qz-authenticated-write", false),
        ("/Forum/NewThread", "qz-authenticated-write", false),
        ("/Forum/Report", "qz-authenticated-write", false),
        ("/Forum/Topic", "qz-authenticated-write", false),
        ("/Forum/TopicPage", "qz-authenticated-write", false),
        ("/Members/Profile", "qz-authenticated-write", false),
        ("/Quizzes/Play", "qz-authenticated-write", false),
        ("/Messages", "qz-authenticated-write", true),
        ("/Help/Index", "qz-anonymous-write", false),
        ("/Quizzes/Sprint", "qz-anonymous-write", false),
    ];

    [Fact]
    public void Conventions_preserve_complete_rate_limit_table_and_registration_order()
    {
        var options = new RazorPagesOptions();
        QueenZoneRazorPagesConventions.ConfigureRazorPages(options);
        var conventions = options.Conventions.OfType<IPageApplicationModelConvention>().ToArray();
        Assert.Equal(ExpectedRateLimits.Length + 1, options.Conventions.Count);
        Assert.Equal(options.Conventions.Count, conventions.Length);

        for (var index = 0; index < ExpectedRateLimits.Length; index++)
        {
            var (path, policy, isFolder) = ExpectedRateLimits[index];
            var pagePath = isFolder ? path + "/Index" : path;
            var model = CreateModel(pagePath);
            foreach (var convention in conventions)
                convention.Apply(model);
            Assert.Equal(policy, Assert.Single(model.EndpointMetadata.OfType<EnableRateLimitingAttribute>()).PolicyName);

            var orderedModel = CreateModel(pagePath);
            conventions[index + 1].Apply(orderedModel);
            Assert.Equal(policy, Assert.Single(orderedModel.EndpointMetadata.OfType<EnableRateLimitingAttribute>()).PolicyName);

            var descendant = CreateModel(path + "/Nested/Page");
            conventions[index + 1].Apply(descendant);
            Assert.Equal(isFolder ? 1 : 0, descendant.EndpointMetadata.Count);
            var sibling = CreateModel(path + "Other/Index");
            conventions[index + 1].Apply(sibling);
            Assert.Empty(sibling.EndpointMetadata);
        }
    }

    [Theory]
    [InlineData("/Admin/Index", true)]
    [InlineData("/Admin/News/Edit", true)]
    [InlineData("/AdminOther/Index", false)]
    [InlineData("/News/Index", false)]
    public void Admin_authorization_is_first_and_only_applies_to_admin_folder(string path, bool authorized)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRazorPages(QueenZoneRazorPagesConventions.ConfigureRazorPages);
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<RazorPagesOptions>>().Value;
        var model = CreateModel(path);
        Assert.IsAssignableFrom<IPageApplicationModelConvention>(options.Conventions[0]).Apply(model);
        var policies = model.EndpointMetadata.OfType<IAuthorizeData>().Select(data => data.Policy);
        Assert.Equal(authorized ? [AdminAuthenticationSchemes.Policy] : Array.Empty<string>(), policies);
        Assert.Empty(model.Filters);
    }

    private static PageApplicationModel CreateModel(string path) => new(
        new PageActionDescriptor { ViewEnginePath = path, RelativePath = "/Pages" + path + ".cshtml" },
        typeof(QueenZoneStartupConventionsTests).GetTypeInfo(),
        []);
}
