using QueenZone.Data.Entities;

namespace QueenZone.Data;

public interface IMobileAuthGrantRepository
{
    Task StoreAuthorizationCodeAsync(
        MobileAuthAuthorizationCodeEntity code,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically consumes a still-valid authorization code. Returns null when the hash is
    /// unknown, already redeemed, or expired.
    /// </summary>
    Task<MobileAuthAuthorizationCodeEntity?> RedeemAuthorizationCodeAsync(
        string codeHash,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task StoreRefreshTokenAsync(
        MobileAuthRefreshTokenEntity token,
        CancellationToken cancellationToken = default);

    Task<MobileAuthRefreshTokenEntity?> FindRefreshTokenByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a still-valid refresh token revoked. Returns false when the hash is unknown,
    /// already revoked, or expired.
    /// </summary>
    Task<bool> TryRevokeRefreshTokenAsync(
        string tokenHash,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes a still-valid refresh token, stores <paramref name="replacement"/>, and
    /// links the old token to it, all in one transaction. Returns false and stores
    /// nothing when the old hash is unknown, already revoked, or expired, so a failed
    /// store can never leave a revoked grant with no successor. An execution-strategy retry
    /// of the same invocation may acknowledge its exact already-committed successor;
    /// a separate replay still returns false, even with the same replacement entity.
    /// </summary>
    Task<bool> TryRotateRefreshTokenAsync(
        string oldTokenHash,
        MobileAuthRefreshTokenEntity replacement,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<int> RevokeAllRefreshTokensForMemberAsync(
        Guid memberAccountId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes authorization codes and refresh tokens that expired before
    /// <paramref name="expiredBefore"/>, revoked or not. Returns the number of rows removed.
    /// </summary>
    Task<int> PurgeExpiredAsync(DateTime expiredBefore, CancellationToken cancellationToken = default);
}
