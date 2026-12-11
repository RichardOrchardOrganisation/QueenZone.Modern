using Microsoft.Extensions.Logging;
using QueenZone.Data;
using QueenZone.Data.Entities;


namespace QueenZone.Web.Tests;

internal static class MobileAuthServiceTestDoubles
{
    internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan delta) => now += delta;
    }

    internal sealed class RecordingAuthLogger : ILogger<MobileAuthAccountRateLimiter>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull =>
            null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }

    /// <summary>
    /// Rotation loser: the grant is readable and unrevoked, but a concurrent
    /// refresh claims it first, so <c>TryRotateRefreshTokenAsync</c> comes back
    /// false. Forcing it beats racing two real refreshes in a test.
    /// </summary>
    internal sealed class RotationRaceLoserGrantRepository(IMobileAuthGrantRepository inner)
        : IMobileAuthGrantRepository
    {
        /// <summary>Fail the next rotation without touching the grant (the winner hasn't committed yet).</summary>
        public bool LoseNextRotation { get; set; }

        /// <summary>
        /// Let a concurrent winner rotate the grant into this raw token first, then fail
        /// the caller's rotation, as the conditional UPDATE does once the winner commits.
        /// </summary>
        public string? WinnerRefreshToken { get; set; }

        public Task StoreAuthorizationCodeAsync(
            MobileAuthAuthorizationCodeEntity code,
            CancellationToken cancellationToken = default) =>
            inner.StoreAuthorizationCodeAsync(code, cancellationToken);

        public Task<MobileAuthAuthorizationCodeEntity?> RedeemAuthorizationCodeAsync(
            string codeHash,
            DateTime utcNow,
            CancellationToken cancellationToken = default) =>
            inner.RedeemAuthorizationCodeAsync(codeHash, utcNow, cancellationToken);

        public Task StoreRefreshTokenAsync(
            MobileAuthRefreshTokenEntity token,
            CancellationToken cancellationToken = default) =>
            inner.StoreRefreshTokenAsync(token, cancellationToken);

        public Task<MobileAuthRefreshTokenEntity?> FindRefreshTokenByHashAsync(
            string tokenHash,
            CancellationToken cancellationToken = default) =>
            inner.FindRefreshTokenByHashAsync(tokenHash, cancellationToken);

        public Task<bool> TryRevokeRefreshTokenAsync(
            string tokenHash,
            DateTime utcNow,
            CancellationToken cancellationToken = default) =>
            inner.TryRevokeRefreshTokenAsync(tokenHash, utcNow, cancellationToken);

        public async Task<bool> TryRotateRefreshTokenAsync(
            string oldTokenHash,
            MobileAuthRefreshTokenEntity replacement,
            DateTime utcNow,
            CancellationToken cancellationToken = default)
        {
            if (LoseNextRotation)
            {
                LoseNextRotation = false;
                return false;
            }

            if (WinnerRefreshToken is { } winner)
            {
                WinnerRefreshToken = null;
                var winnerGrant = new MobileAuthRefreshTokenEntity
                {
                    Id = Guid.NewGuid(),
                    TokenHash = MobileAuthPkce.Sha256Hex(winner),
                    MemberAccountId = replacement.MemberAccountId,
                    ClientId = replacement.ClientId,
                    CreatedAt = utcNow,
                    ExpiresAt = replacement.ExpiresAt,
                };
                Assert.True(await inner.TryRotateRefreshTokenAsync(oldTokenHash, winnerGrant, utcNow, cancellationToken));
                return false;
            }

            return await inner.TryRotateRefreshTokenAsync(oldTokenHash, replacement, utcNow, cancellationToken);
        }

        public Task<int> RevokeAllRefreshTokensForMemberAsync(
            Guid memberAccountId,
            DateTime utcNow,
            CancellationToken cancellationToken = default) =>
            inner.RevokeAllRefreshTokensForMemberAsync(memberAccountId, utcNow, cancellationToken);

        public Task<int> PurgeExpiredAsync(DateTime expiredBefore, CancellationToken cancellationToken = default) =>
            inner.PurgeExpiredAsync(expiredBefore, cancellationToken);
    }

    internal sealed class RecordingServiceLogger : ILogger<MobileAuthService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull =>
            null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
