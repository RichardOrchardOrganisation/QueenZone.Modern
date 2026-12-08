namespace QueenZone.Web;

/// <summary>
/// In-process ASP.NET Core output-cache size caps. Defaults are below the framework
/// 100 MB store / 64 MB body limits so a crawler burst cannot fill the B1 worker.
/// </summary>
public sealed class PublicOutputCacheOptions
{
    public const string SectionName = "PublicOutputCache";

    public const long DefaultSizeLimit = 32L * 1024 * 1024;

    public const long DefaultMaximumBodySize = 1024 * 1024;

    /// <summary>Total bytes the output-cache store may hold (default 32 MB).</summary>
    public long SizeLimit { get; init; } = DefaultSizeLimit;

    /// <summary>
    /// Largest response body that may be stored. Larger bodies are still served;
    /// they are not cached (default 1 MB).
    /// </summary>
    public long MaximumBodySize { get; init; } = DefaultMaximumBodySize;
}
