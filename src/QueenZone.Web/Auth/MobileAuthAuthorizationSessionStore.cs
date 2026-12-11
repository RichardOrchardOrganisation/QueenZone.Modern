using System.Collections.Concurrent;

namespace QueenZone.Web;

/// <summary>
/// Process-local pending PKCE sessions for the few minutes between /authorize and the
/// provider callback. Single-instance hosting makes a distributed store unnecessary.
/// </summary>
public sealed class MobileAuthAuthorizationSessionStore(TimeProvider timeProvider)
{
    private readonly ConcurrentDictionary<string, MobileAuthAuthorizationSession> sessions = new(StringComparer.Ordinal);

    internal int Count => sessions.Count;

    public MobileAuthAuthorizationSession Create(
        string clientId,
        string redirectUri,
        string codeChallenge,
        string state,
        string provider,
        TimeSpan lifetime)
    {
        // Abandoned sign-ins never reach Peek or Take, so drop expired ones here or they stay until restart.
        var now = timeProvider.GetUtcNow();
        foreach (var (requestId, pending) in sessions)
        {
            if (pending.ExpiresAt <= now)
            {
                sessions.TryRemove(requestId, out _);
            }
        }

        var session = new MobileAuthAuthorizationSession(
            RequestId: MobileAuthPkce.CreateOpaqueToken(),
            ClientId: clientId,
            RedirectUri: redirectUri,
            CodeChallenge: codeChallenge,
            State: state,
            Provider: provider,
            ExpiresAt: now.Add(lifetime));

        sessions[session.RequestId] = session;
        return session;
    }

    public MobileAuthAuthorizationSession? Peek(string requestId)
    {
        if (!sessions.TryGetValue(requestId, out var session))
        {
            return null;
        }

        if (session.ExpiresAt <= timeProvider.GetUtcNow())
        {
            sessions.TryRemove(requestId, out _);
            return null;
        }

        return session;
    }

    public MobileAuthAuthorizationSession? Take(string requestId)
    {
        if (!sessions.TryRemove(requestId, out var session))
        {
            return null;
        }

        if (session.ExpiresAt <= timeProvider.GetUtcNow())
        {
            return null;
        }

        return session;
    }
}
