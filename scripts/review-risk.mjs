import { readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

const rules = [
  { id: 'security', reason: 'Review identity, permissions, private-data visibility and credential handling.', patterns: [
    /^src\/.*(Auth|Account|Credential|Session|Permission|Privacy|PrivateMessage)/i,
    /^src\/.*(MemberBlock|Token|Jwt|Role|Policy|Visibility|Secret)/i,
    /^src\/QueenZone\.Web\/Api\/(Me|Member)/i,
    /^src\/QueenZone\.Mobile\/src\/(session|screens\/account)\//i,
  ] },
  { id: 'data', reason: 'Review generated SQL, data loss, backfills, indexes, locks and deployment order.', pattern: /(^src\/QueenZone\.Data\/(Migrations|Entities|Configurations?)\/|QueenZoneDbContext|\.sql$)/i },
  { id: 'api', reason: 'Review installed-client compatibility, response semantics and supported API versions.', pattern: /(^src\/QueenZone\.Web\/Api\/|^src\/QueenZone\.Mobile\/(src\/api|contracts)\/|supported-mobile|json-api-v1|api-versioning)/i },
  { id: 'native', reason: 'Review native permissions, config plugins, dependency changes and platform evidence.', pattern: /^src\/QueenZone\.Mobile\/(package(-lock)?\.json$|app\.(json|config\.[^/]+)$|eas\.json$|google-services\.json$|(plugins|modules|ios|android|src\/widgets)\/)/i },
  { id: 'reliability', reason: 'Follow docs/architecture/testing-policy.md#failure-triage. Check first-failure evidence, the cause or tracking issue, and proof that the original defect still fails the test.', patterns: [
    /^src\/QueenZone\.Mobile\/(maestro\/|.*\.test\.tsx?$)/i,
    /^tests\//i,
    /^\.github\/workflows\/(ci|mobile-device-smoke|expo-weekly-update)\.yml$/i,
    /^scripts\/(.*maestro|.*mobile-device|Run-E2E|Smoke-)/i,
  ] },
  { id: 'delivery', reason: 'Review deployment authority and whether changes weaken tests, coverage or review gates.', patterns: [
    /^(\.github|scripts|config|infra|\.config)\//i,
    /(^|\/)(eslint\.config\.[^/]+|tsconfig[^/]*\.json|jest\.config\.[^/]+)$/i,
    /(^|\/)(AGENTS\.md|development-standards(\.lock)?\.json|coverlet\.runsettings|global\.json)$/i,
    /\.(csproj|props|targets)$/i,
  ] },
];

export function classifyReviewRisk(paths) {
  const files = [...new Set(paths.filter(Boolean))].sort((left, right) => left.localeCompare(right, 'en'));
  if (!files.length) return [{ id: 'unknown', reason: 'No changed paths were supplied; inspect the change range before relying on this report.', files: [] }];
  return rules.map(rule => ({ id: rule.id, reason: rule.reason,
    files: files.filter(file => (rule.patterns ?? [rule.pattern]).some(pattern => pattern.test(file))) }))
    .filter(rule => rule.files.length > 0);
}

export function markdown(risks) {
  const lines = ['## Review attention', '', 'Advisory path flags, not approval or an auto-merge decision. Unmatched changes may still be high risk.', ''];
  if (!risks.length) lines.push('No configured risk paths matched. Keep normal tests, UI proof and merge-queue checks.');
  for (const risk of risks) {
    lines.push(`### ${risk.id}`, '', risk.reason, '');
    for (const file of risk.files) lines.push(`- ${JSON.stringify(file).replaceAll('<', '&lt;').replaceAll('>', '&gt;')}`);
    lines.push('');
  }
  return lines.join('\n');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const risks = classifyReviewRisk(readFileSync(0, 'utf8').split(/\r?\n/));
  if (process.argv[2] === '--outputs') {
    console.log(`review_attention=${risks.length > 0}`);
    console.log(`review_reasons=${risks.map(risk => risk.id).join(',')}`);
  } else if (process.argv[2] === '--markdown') console.log(markdown(risks));
  else { console.error('Usage: review-risk.mjs --outputs|--markdown (changed paths on stdin)'); process.exitCode = 1; }
}
