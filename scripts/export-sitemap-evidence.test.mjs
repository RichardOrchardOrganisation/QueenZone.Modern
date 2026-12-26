import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const script = fileURLToPath(new URL("./Export-SitemapEvidence.ps1", import.meta.url));
function report(t, input) {
  const dir = mkdtempSync(join(tmpdir(), "sitemap-"));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  if (input) writeFileSync(join(dir, "e2e-LiveSite_net10.0.trx"), input);
  writeFileSync(join(dir, "e2e-RealData.trx"), "<broken>");
  const path = join(dir, "report.json");
  const log = execFileSync("pwsh", ["-NoProfile", "-File", script, "-Results", dir, "-OutputPath", path], { encoding: "utf8" });
  const json = readFileSync(path, "utf8");
  assert.doesNotMatch(log + json, /private|cf-ray|cookie|<urlset/i);
  return { ...JSON.parse(json), log };
}

function trx(lines, error = "") {
  const output = lines.map(line => "Sitemap discovery: " + line).join("\n");
  return '<TestRun xmlns="urn:trx"><Results><UnitTestResult><Output><StdOut><![CDATA[' +
    output + "]]></StdOut><ErrorInfo><Message>" + error +
    "</Message></ErrorInfo></Output></UnitTestResult></Results></TestRun>";
}
const child = "/sitemap-forum-3.xml";
const complete = path => "completed " + path + ": status=200, 153 bytes in 42 ms, HTTP=2, cf-ray=private, cookie=private";
const retry = [complete(child), "incomplete sitemap body from " + child + " (<urlset>private); retrying once", complete(child)];

test("reports complete and recovered attempts without retaining raw diagnostics", t => {
  const result = report(t, trx([
    complete("/sitemap.xml?token=private"), "index returned 1 child sitemaps in 44ms",
    "fetching " + child + " (section=forum)", ...retry, child + " retry succeeded",
    child + " returned 8 URLs in 92ms (total 136ms)",
  ]));
  assert.deepEqual(result.attempts.map(a => [a.section, a.attempt, a.outcome, a.count]), [
    ["index", 1, "complete", 1], ["forum", 1, "incomplete", null], ["forum", 2, "recovered", 8],
  ]);
  assert.deepEqual(result.attempts[2], { discovery: 1, path: child, section: "forum", attempt: 2,
    status: "200", bytes: 153, milliseconds: 42, outcome: "recovered", count: 8 });
  assert.equal(result.recovered, 1);
  assert.doesNotMatch(result.log, /::warning/);
});

test("counts the final exception as persistent truncation", t => {
  const result = report(t, trx(retry, "IncompleteSitemapBodyException : PRODUCTION LIVE-SITE: incomplete sitemap body from " + child + ": private"));
  assert.equal(result.incomplete, 2);
  assert.equal(result.recovered, 0);
  assert.equal(result.unconfirmed, 0);
});

test("unknown output and incomplete records cannot count as clean", t => {
  const result = report(t, trx(["completed https://private", complete(child)]));
  assert.equal(result.unparsed, 1);
  assert.equal(result.unconfirmed, 1);
  assert.match(result.log, /::warning/);
});

test("missing and malformed traces warn without echoing file content", t => {
  for (const input of [null, "<broken>private"]) {
    const result = report(t, input);
    assert.deepEqual(result.attempts, []);
    assert.equal(result.unparsed, input ? 1 : 0);
    assert.match(result.log, /::warning/);
  }
});
