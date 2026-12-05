using Microsoft.Extensions.Options;

namespace QueenZone.Web;

public sealed class StartupWarmupOptionsValidator : IValidateOptions<StartupWarmupOptions>
{
    public const int MaximumPrimingBudgetSeconds = 120;

    public ValidateOptionsResult Validate(string? name, StartupWarmupOptions options)
    {
        var failures = new List<string>();
        OptionsValidation.RequirePositiveAtMost(
            failures,
            $"{StartupWarmupOptions.SectionName}:{nameof(StartupWarmupOptions.PrimingBudgetSeconds)}",
            options.PrimingBudgetSeconds,
            MaximumPrimingBudgetSeconds);
        return OptionsValidation.Result(failures);
    }
}
