namespace QueenZone.Web;

public sealed record ExternalLoginIdentity(
    string Provider,
    string ProviderKey,
    string? Email,
    string? DisplayName,
    bool EmailVerified);
