const DAY = 86_400_000;
const LABEL = 'license-renewal';
const MARKER = '<!-- imagesharp-renewal:';
const BOT = 'github-actions[bot]';

// Read only the expiry metadata. Never include the licence or parser input in errors.
export function readExpiry(license) {
  const matches = [...String(license ?? '').matchAll(/ExpiryDateUtc=(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?Z)(?=$|[^\w:])/g)];
  if (matches.length !== 1) throw new Error('Six Labors licence expiry is missing or unrecognised. Check SIXLABORS_LICENSE_KEY.');
  const value = matches[0][1];
  const date = new Date(value);
  if (!Number.isFinite(date.getTime()) || date.toISOString().slice(0, 19) !== value.slice(0, 19)) {
    throw new Error('Six Labors licence expiry is invalid. Check SIXLABORS_LICENSE_KEY.');
  }
  return date;
}

function stageFor(days) {
  return [0, 7, 30, 90].find((threshold) => days <= threshold);
}

export async function checkRenewal({ github, repo, license, assignee, now = new Date() }) {
  const expiry = readExpiry(license);
  const expiryIso = expiry.toISOString();
  const date = expiryIso.slice(0, 10);
  const days = Math.ceil((expiry - now) / DAY);
  const stage = stageFor(days);
  const marker = `${MARKER}${expiryIso} -->`;
  const stamp = (threshold) => `<!-- imagesharp-reminder:${threshold} -->`;
  const api = github.rest.issues;

  // The dedicated label keeps pagination bounded to renewal history, not all issues.
  const issues = await github.paginate(api.listForRepo, { ...repo, labels: LABEL, state: 'all', per_page: 100 });
  const managed = issues.filter((issue) => !issue.pull_request && issue.user?.login === BOT
    && issue.body?.startsWith(MARKER));
  for (const issue of managed) {
    const previous = /^<!-- imagesharp-renewal:([^ ]+) -->/.exec(issue.body)?.[1];
    if (issue.state === 'open' && Number.isFinite(Date.parse(previous)) && Date.parse(previous) < expiry.getTime()) {
      await api.createComment({ ...repo, issue_number: issue.number,
        body: `GitHub's SIXLABORS_LICENSE_KEY now records a later expiry: **${date}**. This confirms the GitHub copy only; confirm Bitwarden and local/hosted copies using the checklist.` });
      await api.update({ ...repo, issue_number: issue.number, state: 'closed', state_reason: 'completed' });
    }
  }
  if (stage === undefined) return { expiry: expiryIso, days, action: 'not-due' };

  let issue = managed.find((item) => item.body.startsWith(marker));
  const message = `@${assignee} ImageSharp licence ${days <= 0 ? 'has expired' : `expires in ${days} days`} (**${date}**). Renew at https://licensing.sixlabors.com/.`;
  if (!issue) {
    try {
      await api.getLabel({ ...repo, name: LABEL });
    } catch (error) {
      if (error.status !== 404) throw error;
      await api.createLabel({ ...repo, name: LABEL, color: 'fbca04', description: 'Licence expiry and renewal tracking' });
    }
    const body = `${marker}\n${stamp(stage)}\n\n${message}\n\n`
      + 'Renew using the existing email address. The renewal window opens 90 days before expiry.\n\n'
      + '- [ ] Obtain the renewed community key (include exact assembly names if required).\n'
      + '- [ ] Replace SIXLABORS_LICENSE_KEY in Bitwarden: Queenzone Development.\n'
      + '- [ ] Replace the GitHub repository secret SIXLABORS_LICENSE_KEY.\n'
      + '- [ ] Refresh local and hosted development environments; restart persistent IDE processes.\n'
      + '- [ ] Verify restore/build and the new expiry without logging the key.\n'
      + '- [ ] Update the calendar backup for the next renewal window.\n\n'
      + 'See docs/agent-bitwarden-secrets.md (Renewal). No Azure runtime setting is required.\n\n'
      + 'The weekly check adds reminders at 30 days, 7 days, and expiry, once per threshold. '
      + 'It closes this issue when the GitHub key records a later expiry; other copies still require manual verification.';
    await api.create({ ...repo, title: `Renew ImageSharp community licence before ${date}`, body, labels: [LABEL], assignees: [assignee] });
    return { expiry: expiryIso, days, action: 'created' };
  }
  if (issue.state === 'closed') {
    await api.update({ ...repo, issue_number: issue.number, state: 'open' });
  }
  const comments = await github.paginate(api.listComments, { ...repo, issue_number: issue.number, per_page: 100 });
  const notified = [90, 30, 7, 0].filter((threshold) => issue.body.includes(stamp(threshold))
    || comments.some((comment) => comment.user?.login === BOT && comment.body?.includes(stamp(threshold))));
  // Never send an older, less urgent threshold after a retry or clock rollback.
  if (notified.some((threshold) => threshold <= stage)) return { expiry: expiryIso, days, action: 'unchanged' };
  await api.createComment({ ...repo, issue_number: issue.number, body: `${stamp(stage)}\n\n${message}` });
  return { expiry: expiryIso, days, action: 'reminded' };
}
