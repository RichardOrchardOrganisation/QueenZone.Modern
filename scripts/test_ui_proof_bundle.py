import io
import struct
import zlib
import json
from pathlib import Path
import tempfile
import unittest
import zipfile
from ui_proof_bundle import PNG, passed_cases, route_matches, validate_archive, package_web

def chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))


IMAGE = PNG + chunk(b"IHDR", struct.pack(">IIBBBBB", 1, 1, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(b"\x00\x00\x00\x00")) + chunk(b"IEND", b"")

TRX = b'''<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><TestDefinitions><UnitTest id="1"><TestMethod className="QueenZone.Web.E2E.SmokeTests" /></UnitTest></TestDefinitions><Results><UnitTestResult testId="1" outcome="Passed" /></Results></TestRun>'''
JUNIT = b'<testsuites><testsuite><testcase name="flow" /></testsuite></testsuites>'


def bundle(platform="web", report=TRX, shot=IMAGE, **changes):
    entry = {"feature": "web.home.index" if platform == "web" else "mobile.home.index", "platform": platform,
             "tests": 1, "fixtures": ["SmokeTests"] if platform == "web" else [], "report": "results.xml", "screenshots": ["screen.png"]}
    manifest = {"version": 1, "headSha": "a" * 40, "testedSha": "b" * 40, "runId": "10", "attempt": "1", "job": "web-browser-tests", "entries": [entry]}
    manifest.update(changes)
    stream = io.BytesIO()
    with zipfile.ZipFile(stream, "w") as archive:
        archive.writestr("manifest.json", json.dumps(manifest))
        archive.writestr("results.xml", report)
        archive.writestr("screen.png", shot)
    return stream.getvalue()


class ProofTests(unittest.TestCase):
    def test_web_and_mobile_archives(self):
        self.assertEqual(validate_archive(bundle())["entries"][0]["tests"], 1)
        self.assertEqual(validate_archive(bundle("android", JUNIT))["entries"][0]["platform"], "android")

    def test_missing_screenshot_or_bad_identity(self):
        for args in [{"shot": b""}, {"shot": PNG}, {"headSha": "old"}, {"entries": []}, {"testedSha": "unknown"}]:
            archive = bundle(**args)
            with self.assertRaises(ValueError):
                validate_archive(archive)

    def test_zero_skipped_failed_and_wrong_fixture(self):
        for report in [TRX.replace(b'Passed', b'Failed'), TRX.replace(b'Passed', b'NotExecuted'), TRX.replace(b'SmokeTests', b'OtherTests')]:
            archive = bundle(report=report)
            with self.assertRaises(ValueError):
                validate_archive(archive)
        for content in [b'<testsuites/>', b'<testsuites><testcase><skipped/></testcase></testsuites>', b'<testsuites><testcase><failure/></testcase></testsuites>']:
            self.assertEqual(passed_cases(content), 0)

    def test_unsafe_and_duplicate_archive_paths(self):
        for name in ['../outside', '/outside', 'screen.png']:
            data = io.BytesIO(bundle())
            with zipfile.ZipFile(data, 'a') as archive:
                archive.writestr(name, 'bad')
            invalid_archive = data.getvalue()
            with self.assertRaises(ValueError):
                validate_archive(invalid_archive)

    def test_xml_entities_rejected(self):
        with self.assertRaises(ValueError):
            passed_cases(b'<!DOCTYPE a [<!ENTITY x "bad">]><testsuites/>')

    def test_route_matching(self):
        self.assertTrue(route_matches('/', 'http://localhost:5099/'))
        self.assertTrue(route_matches('/news/{id}/{slug}', 'http://localhost:5099/news/1003/example'))
        self.assertFalse(route_matches('/', 'http://localhost:5099/news'))
        self.assertFalse(route_matches('/news/{id}', 'http://localhost:5099/news/1003/other'))

    def test_packaging_requires_all_fixtures_and_matching_page(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            reports = root / 'test-results/local-trx/e2e'
            snapshots = root / 'test-results/e2e/passed-proof'
            maps = root / 'docs/feature-map/web'
            for folder in [reports, snapshots, maps]:
                folder.mkdir(parents=True)
            (reports / 'run.trx').write_bytes(TRX)
            (snapshots / 'one.png').write_bytes(IMAGE)
            (snapshots / 'one.json').write_text(json.dumps({'fixture': 'SmokeTests', 'url': 'http://localhost:5099/', 'screenshot': 'one.png'}))
            feature = {'id': 'web.home.index', 'url': '/', 'specs': ['tests/SmokeTests.cs']}
            (maps / 'home.json').write_text(json.dumps({'entries': [feature]}))
            self.assertEqual(len(package_web(root, root / 'out')), 1)
            feature['specs'].append('tests/MissingTests.cs')
            (maps / 'home.json').write_text(json.dumps({'entries': [feature]}))
            self.assertEqual(package_web(root, root / 'out'), [])

    def test_packaging_prefers_the_captured_page_over_shared_navigation_history(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            reports = root / 'test-results/local-trx/e2e'
            snapshots = root / 'test-results/e2e/passed-proof'
            maps = root / 'docs/feature-map/web'
            for folder in [reports, snapshots, maps]:
                folder.mkdir(parents=True)
            (reports / 'run.trx').write_bytes(TRX)

            # A single test can capture both the member receipt and the admin review page.
            pages = {'receipt': '/submit/confirmation/123', 'review': '/admin/review/123'}
            urls = {name: 'http://localhost:5099' + route for name, route in pages.items()}
            entries = []
            for name, url in urls.items():
                entries.append({'id': 'web.' + name, 'url': pages[name], 'specs': ['tests/SmokeTests.cs']})
                (snapshots / (name + '.png')).write_bytes(IMAGE)
                (snapshots / (name + '.json')).write_text(json.dumps({
                    'fixture': 'SmokeTests', 'url': url, 'navigatedUrls': list(urls.values()),
                    'screenshot': name + '.png',
                }))
            (maps / 'review.json').write_text(json.dumps({'entries': entries}))

            proof = package_web(root, root / 'out')
            self.assertEqual({entry['feature']: entry['screenshots'] for entry in proof}, {
                'web.receipt': ['web.receipt/receipt.png'],
                'web.review': ['web.review/review.png'],
            })

    def test_packaging_accepts_redirect_navigated_urls(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            reports = root / 'test-results/local-trx/e2e'
            snapshots = root / 'test-results/e2e/passed-proof'
            maps = root / 'docs/feature-map/web'
            for folder in [reports, snapshots, maps]:
                folder.mkdir(parents=True)
            trx = TRX.replace(b'SmokeTests', b'AccountAuthenticationTests')
            (reports / 'run.trx').write_bytes(trx)
            (snapshots / 'one.png').write_bytes(IMAGE)
            (snapshots / 'one.json').write_text(json.dumps({
                'fixture': 'AccountAuthenticationTests',
                'url': 'http://localhost:5099/account/login',
                'navigatedUrls': [
                    'http://localhost:5099/account/external-login-callback',
                    'http://localhost:5099/account/login',
                ],
                'screenshot': 'one.png',
            }))
            feature = {
                'id': 'web.auth.externalLoginCallback',
                'url': '/account/external-login-callback',
                'specs': ['tests/QueenZone.Web.E2E/AccountAuthenticationTests.cs'],
            }
            (maps / 'auth.json').write_text(json.dumps({'entries': [feature]}))
            self.assertEqual(len(package_web(root, root / 'out')), 1)


if __name__ == '__main__':
    unittest.main()
