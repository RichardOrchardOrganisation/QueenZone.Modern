using Microsoft.Extensions.Options;

namespace QueenZone.Web;

public sealed class PublicOutputCacheOptionsValidator : IValidateOptions<PublicOutputCacheOptions>
{
    /// <summary>ASP.NET Core's default <c>OutputCacheOptions.SizeLimit</c>.</summary>
    public const long MaximumSizeLimit = 100L * 1024 * 1024;

    /// <summary>ASP.NET Core's default <c>OutputCacheOptions.MaximumBodySize</c>.</summary>
    public const long MaximumBodySizeCeiling = 64L * 1024 * 1024;

    public ValidateOptionsResult Validate(string? name, PublicOutputCacheOptions options)
    {
        var failures = new List<string>();
        OptionsValidation.RequirePositiveAtMost(
            failures,
            $"{PublicOutputCacheOptions.SectionName}:{nameof(PublicOutputCacheOptions.SizeLimit)}",
            options.SizeLimit,
            MaximumSizeLimit);
        OptionsValidation.RequirePositiveAtMost(
            failures,
            $"{PublicOutputCacheOptions.SectionName}:{nameof(PublicOutputCacheOptions.MaximumBodySize)}",
            options.MaximumBodySize,
            MaximumBodySizeCeiling);
        return OptionsValidation.Result(failures);
    }
}
