import { test } from 'node:test';
import assert from 'node:assert/strict';
import { checkRenewal, readExpiry } from './imagesharp-renewal.mjs';

const expiry = '2027-11-11T05:33:44.1861445Z';
const license = `SyntheticFixture;ExpiryDateUtc=${expiry};Signature=not-a-real-key`;
const bot = { login: 'github-actions[bot]' };

function harness() {
  const issues = [];
  const comments = [];
  const writes = [];
  let labelExists = false;
  const api = {
    listForRepo: 'issues', listComments: 'comments',
    async getLabel() { if (!labelExists) throw Object.assign(new Error('Not found'), { status: 404 }); },
    async createLabel(args) { labelExists = true; writes.push(args); },
    async create(args) {
      const issue = { ...args, number: issues.length + 1, state: 'open', user: bot };
      issues.push(issue); writes.push(args); return { data: issue };
    },
    async update(args) { Object.assign(issues.find((issue) => issue.number === args.issue_number), args); writes.push(args); },
    async createComment(args) { comments.push({ ...args, user: bot }); writes.push(args); },
  };
  const github = { rest: { issues: api }, async paginate(route, args) {
    return route === 'issues' ? issues : comments.filter((comment) => comment.issue_number === args.issue_number);
  } };
  const run = (days, key = license) => checkRenewal({ github, repo: { owner: 'example', repo: 'project' },
    license: key, assignee: 'maintainer', now: new Date(new Date(expiry).getTime() - days * 86_400_000) });
  return { run, issues, comments, writes, api };
}

test('reads .NET fractional UTC timestamp without emitting the key', () => {
  assert.equal(readExpiry(license).toISOString(), '2027-11-11T05:33:44.186Z');
});

test('missing, malformed, impossible and ambiguous expiries fail safely', () => {
  for (const value of [undefined, 'private-value', 'ExpiryDateUtc=invalid-private-value',
    license.replace('11-11', '02-30'), `${license};${license}`, license.replace('Z;', '+08:00;')]) {
    assert.throws(() => readExpiry(value), (error) => {
      assert.match(error.message, /licence expiry/);
      assert.equal(error.message.includes('private-value'), false);
      assert.equal(error.message.includes('SyntheticFixture'), false);
      return true;
    });
  }
});

test('no writes before the renewal window; one assigned issue at 90 days', async () => {
  const h = harness();
  assert.equal((await h.run(91)).action, 'not-due');
  assert.equal(h.writes.length, 0);
  assert.equal((await h.run(90)).action, 'created');
  assert.deepEqual(h.issues[0].assignees, ['maintainer']);
  assert.match(h.issues[0].body, /Bitwarden/);
  assert.equal((await h.run(89)).action, 'unchanged');
  assert.equal(h.issues.length, 1);
  assert.equal(h.comments.length, 0);
  assert.equal(JSON.stringify(h.writes).includes('SyntheticFixture'), false);
});

test('30-day, 7-day and expired reminders are each sent once', async () => {
  const h = harness();
  await h.run(90);
  for (const days of [30, 7, 0]) {
    assert.equal((await h.run(days)).action, 'reminded');
    assert.equal((await h.run(days)).action, 'unchanged');
  }
  assert.equal(h.comments.length, 3);
  assert.match(h.comments[2].body, /has expired/);
  assert.equal((await h.run(-8)).action, 'unchanged');
});

test('late first run creates one issue with current urgency, without backfilling reminders', async () => {
  const h = harness();
  await h.run(6);
  assert.match(h.issues[0].body, /imagesharp-reminder:7/);
  assert.equal((await h.run(5)).action, 'unchanged');
  assert.equal((await h.run(20)).action, 'unchanged');
});

test('premature closure is reopened while the same key remains due', async () => {
  const h = harness();
  await h.run(30);
  h.issues[0].state = 'closed';
  await h.run(29);
  assert.equal(h.issues.length, 1);
  assert.equal(h.issues[0].state, 'open');
  assert.equal(h.comments.length, 0);
});

test('later key closes the old issue once and enables next year renewal', async () => {
  const h = harness();
  await h.run(30);
  const renewed = license.replace('2027-', '2028-');
  assert.equal((await h.run(29, renewed)).action, 'not-due');
  assert.equal(h.issues[0].state, 'closed');
  assert.match(h.comments[0].body, /GitHub copy only/);
  await h.run(28, renewed);
  assert.equal(h.comments.length, 1);
  assert.equal((await h.run(90 - 366, renewed)).action, 'created');
  assert.equal(h.issues.length, 2);
});

test('invalid key does not close issues or write anything', async () => {
  const h = harness();
  await h.run(30);
  const before = h.writes.length;
  await assert.rejects(h.run(29, ''), /expiry/);
  assert.equal(h.writes.length, before);
  assert.equal(h.issues[0].state, 'open');
});

test('does not alter unrelated issues or close an issue for a newer expiry', async () => {
  const h = harness();
  await h.run(30);
  h.issues[0].user = { login: 'human' };
  h.issues.push({ ...h.issues[0], number: 2, user: bot, body: 'Unrelated issue' });
  h.issues.push({ ...h.issues[0], number: 3, user: bot, body: h.issues[0].body.replace('2027-', '2029-') });
  await h.run(29, license.replace('2027-', '2028-'));
  assert.ok(h.issues.every((issue) => issue.state === 'open'));
  assert.equal(h.comments.length, 0);
});

test('permission errors fail rather than pretending the reminder was created', async () => {
  const h = harness();
  h.api.getLabel = async () => { throw Object.assign(new Error('Forbidden'), { status: 403 }); };
  await assert.rejects(h.run(30), /Forbidden/);
  assert.equal(h.issues.length, 0);
});
