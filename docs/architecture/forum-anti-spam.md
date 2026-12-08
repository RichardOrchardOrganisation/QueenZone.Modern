# Forum anti-spam defenses

Ship A for #2626 (Bob's locked design). PRs 1–7 are in: tiered limits, hold storage, the
moderation queue, link hold, duplicate detection, auto-suspend Rule A, and signup velocity.
Turnstile is optional and needs Richard.

This note records what shipped, not the pre-hold 60-second-only heuristic.

## 1. New-member tier

`ForumMemberTier` treats a member as **new** when account age is under
`NewMember:AccountAgeDays` (7) **or** they have fewer than
`NewMember:MinApprovedPosts` (3) visible posts. Unknown account age is
**established**, matching the old `accountCreatedAt is null` bail-out.
`MemberAccounts.ForumTrustedAt` (set by **Approve and trust**) always makes
them established. Trusted system authors stay exempt everywhere.

## 2. Tiered member and IP rate limits (PR 1)

`Forum:AntiSpam` configures rolling DB-backed limits of 2/minute, 4/10 minutes
and 10/hour for new members, and 5/minute, 30/10 minutes and 120/hour for
established members. Hidden and held posts still count toward rate limits, but
not toward approved-post history. Probe failures deny the write.

A singleton process-local IP counter allows 10 new-member posts and 30 total
posts per 10 minutes. IPv4-mapped addresses normalize to IPv4; IPv6 addresses
share a /64 bucket. Unknown IPs skip this check. Member checks run first, and
denied IP attempts consume no capacity. These counters reset on restart and are
not shared between instances. IPs are never stored, logged, or used as metric
tags.

`public const int MaxPostsPerMinute = 5` remains the established default.

## 3. Hold queue (PRs 2–4)

Held means `IsHidden = 1` plus `HeldAt` on posts and threads. Every existing
`IsHidden = 0` read filter keeps working. Admins review held rows at
`/admin/forum/moderation` (25 per page). Approve publishes the post and applies
counters, search upsert, notifications, and stats once. Reject keeps it hidden
and sets `RejectedAt`. Approve and trust also sets `ForumTrustedAt`. Reject and
suspend uses the existing member suspend path. Every queue action writes
`ForumModerationLog`. Approving a held post whose author is currently suspended
is refused so a suspended starter cannot unhide their thread.

`UnhideAuthorForumContentAsync` skips rows with `HeldAt` set, so reinstating a
member never publishes the queue or rejected posts.

`NewMember:HoldMode` defaults to `Links`. `All` holds every new-member post
(option B). `Off` skips hold evaluation entirely (no link scan, no timeout
hold, no near-duplicate or link-host-reuse hold, and no established
`MaxLinksPerPost` hold). Exact duplicate creates are still rejected.

`ForumLinkExtractor` reads sanitised HTML (anchors, `http(s)://`, `www.`, and
bare `label.tld` tokens; TLD list configurable) and drops allowlisted hosts.
Allowlist matching is host equals an entry or ends with `.` + entry. Create
(web and `/api/v1`) holds a post when a new member includes a non-allowlisted
host, or when anyone exceeds `Established:MaxLinksPerPost` (while HoldMode is
not `Off`). Members with `ForumTrustedAt` skip the new-member hold. Held
creates skip search upsert, watcher notifications, and stats cache
invalidation; Approve runs those. The website shows "Thanks! Your post is
awaiting a quick moderator check..." and redirects a held new thread to the
category (the topic 404s until approved). `/api/v1` create responses stay 201
with additive `held: true`.

Edits do not re-hold. If a new member adds a non-allowlisted host that was not
in the previous body, the edit is rejected (`422`) with "New members can't add
links yet. Post a new reply and a moderator will review it." Already-held posts
remain editable. API clients that `PATCH` a held post without `updatedAt`
receive Problem Details `409` (same concurrency message as a stale stamp).

Queue rows show an inferred hold reason (`held_link` / `held_dup`) from the
current body. That is display-only; it is not stored.

## 4. Duplicate detector (PR 5)

`ForumDuplicateDetector` compares a create against the author's last 20 posts
in the past 24 hours, including hidden and held rows. Bodies under 20
normalised characters are ignored. Normalisation strips tags, decodes entities,
lowercases, drops `http(s)://` and `www.`, and collapses whitespace and
punctuation (`[a-z0-9]` word characters).

- Exact SHA-256 match inside 10 minutes: reject for everyone (website message,
  `/api/v1` Problem Details `409`) with "You've already posted this."
- Word 3-shingle Jaccard ≥ 0.80 inside 60 minutes: new members held
  (`held_dup`); established members allowed.
- The same non-allowlisted link host inside 24 hours: new members held
  (`held_dup`); established members allowed.

Near-duplicate and host-reuse holds use the existing hold storage, moderation
queue, and `ForumHoldDecisionEffects`. They do not run when HoldMode is `Off`.
Exact still runs. Exact wins over hold: a matching body inside 10 minutes is
`409`, not a held post.

## 5. Auto-suspend (PR 6)

Both rules run *after* a successful topic or reply create. The post itself is
never blocked pre-write. Nothing is deleted; a false positive is recoverable
through admin Reinstate. Trusted system-authored news topics skip both checks.

### Existing 60-second rule (unchanged)

`FlagIfLikelySpamAsync` still auto-suspends when the post is within
`SpamCandidateWindow` (60 seconds) of `CreatedAt` and either:

- The post body contains a link (`https?://|www\.`), **or**
- The registration email matches `AutoGeneratedFreemailPattern` — a short word,
  an underscore, and a 12-20 character hex run, on a Microsoft freemail domain
  (`outlook.com`, `hotmail.com`, `live.com`, `msn.com`).

Either signal alone is enough once the account is that new. The email regex is
deliberately that exact shape only.

### Rule A

A **new** member (per `ForumMemberTier`) with **zero approved posts** who makes
≥ `NewMember:RuleALinkPosts` (3) link posts (non-allowlisted hosts via
`ForumLinkExtractor`, counting held and hidden) within
`NewMember:RuleAWindowMinutes` (30) is auto-suspended.

On trigger, both rules use the same action as before: `SuspendAsync` as
`automod@queenzone.internal` plus `HideAuthorForumContentAsync`. Rule A emits
`forum.antispam.decisions` with `reason=suspend_rule_a` (no bodies, emails, or
IPs in tags).

`/admin/forum/moderation` lists auto-suspensions from the last 7 days
(read-only) with **Reinstate**. Reinstate restores sign-in and unhides ordinary
hidden posts; it never publishes held or rejected posts.

Replay of the December 2026 burst under these defaults: posts 1–3 land held
(all links) and Rule A suspends the account at post 3 (03:04:31 UTC), so posts
4 and 5 are refused as suspended. Established members posting the same burst
stay visible and unsuspended.

## 6. Telemetry

One `Meter` counter `forum.antispam.decisions`, tags limited to `reason`
(`member_rate`, `ip_rate`, `duplicate`, `held_link`, `held_dup`,
`suspend_rule_a`, `signup_throttled`), `route` (`web`/`api`) and
`tier` (`new`/`established`). No bodies, emails, or IPs. #1646 wires export.

## 7. Signup velocity (PR 7, shipped)

Public sign-in is social-only with a provider-verified email
(`MemberAuthenticationService.FindOrCreateFromExternalLoginAsync`). There is no
public registration form, so signup defenses are a per-IP velocity cap only:
**3 new accounts per client IP per hour and 8 per day** (`Forum:AntiSpam:Signup`).
The cap is enforced only on the account-create branch; existing members always
sign in. Website `ExternalLoginCallback` and mobile
`MobileAuthService.CompleteExternalLoginAsync` pass
`HttpContext.Connection.RemoteIpAddress`. IPv4-mapped addresses normalize to
IPv4; IPv6 addresses share a /64 bucket, using the same `ForumClientIp` helper
as the post IP counter. Unknown IPs skip the check. Counters are process-local
(production is single-instance) and reset on restart. IPs are never stored,
logged, or used as metric tags.

Over the limit, no account is created. The website shows a friendly “try again
later or contact us” message on `/account/login?signupThrottled=1`.
`/api/v1/auth/callback` keeps the RFC 6749 error object (or app redirect) with
`error: temporarily_unavailable` and `ExternalLoginMessages.SignupThrottled`,
so older app builds keep working. One warning log line is written without the
IP, and `forum.antispam.decisions` is emitted with `reason=signup_throttled`.

There is no disposable-domain blocklist, honeypot, or extra email-shape check
at signup (#1648). `MemberAuthenticationService.RegisterAsync` is the out-of-band
reviewer/password path and still only checks for a duplicate email.

## 8. Turnstile (optional, needs Richard)

Web-only, behind `Forum:AntiSpam:Turnstile:Enabled=false`. Needs a Cloudflare
widget and secret as an app setting. Recommendation: skip. Sign-in is already
via Google/Microsoft and the native API cannot carry a captcha (#1642).

## 9. Known limits

- `HoldMode` `Off` skips hold evaluation entirely, including established
  `MaxLinksPerPost` holds. Exact duplicate creates are still rejected.
- Two concurrent identical posts can both land; the exact-duplicate check
  reads already-committed rows.
- Duplicate hash/shingles ignore images, attachments, and hrefs (body text
  after tag strip only).
- `[a-z0-9]` normalisation drops non-Latin text, so those bodies may fall
  under the 20-character ignore floor.
- The existing 60-second auto-suspend regex still requires `https?://` or
  `www.`; bare hosts such as `kinpict.com` are visible to `ForumLinkExtractor`
  (hold and Rule A) but not to that regex.
- Queue hold reason is inferred from the current body (`held_link` if
  non-allowlisted hosts remain, otherwise `held_dup`), not stored at create.

## 10. Threshold defaults (`Forum:AntiSpam`)

| Setting | New member | Established |
|---|---|---|
| Definition | age < 7 days **or** < 3 approved posts | otherwise (or `ForumTrustedAt`) |
| Posts per member, 1 min | 2 | 5 |
| Posts per member, 10 min | 4 | 30 |
| Posts per member, 1 hour | 10 | 120 |
| Links per post before hold | 0 (any non-allowlisted host) | 10 |
| Hold mode | `Links` (`All` / `Off`) | n/a |
| Posts per IP, 10 min | 10 (new-member posts only) | 30 (all members) |
| Exact-duplicate window | 10 min, reject | 10 min, reject |
| Near-duplicate | ≥ 0.80 within 60 min, hold | allow |
| Link host reuse | 24h, hold | allow |
| Rule A auto-suspend | zero approved posts and ≥ 3 link posts / 30 min | n/a |
| Signups per IP | 3 / hour, 8 / day | n/a |

Starter allowlist: queenzone.org, youtube.com, youtu.be, wikipedia.org,
spotify.com, music.apple.com, imdb.com, bbc.co.uk, discogs.com, setlist.fm,
queenonline.com.

## Tests

`tests/QueenZone.Web.Tests/ForumPostWriteServiceTests.cs` covers the 60-second
rule (link + new account, generator-shaped email, trusted-system bypass) and
Rule A on the third distinct link post.

`ForumAutoSuspendEvaluatorTests` covers Rule A boundaries: fires at the 3rd
link post within 30 minutes for a zero-approved new member; not for
established, not with an approved post, not outside 30 minutes; held/hidden
counted; allowlisted hosts ignored.

`ForumLinkHoldBurstTests` replays 03:01:40, 03:02:14, 03:04:31, 03:05:39,
03:06:10 UTC: a new member is suspended at post 3 and posts 4–5 are refused;
an established member stays visible.

`AdminForumModerationRoutesTests` covers admin auth for the queue and the
auto-suspension Reinstate list.

`tests/QueenZone.SqlServerTests/MemberAccountAutoSuspendSqlServerTests.cs`
covers `ListAutoSuspendedSinceAsync` against SQL Server.

`ForumSignupIpCounterTests` covers hour and day caps, IPv6 /64 grouping,
unknown IPs, and window roll-off with `FakeTimeProvider`.
`ForumSignupVelocityTests` covers existing-member sign-in (never throttled)
and website/mobile over-limit behaviour (no account created).
