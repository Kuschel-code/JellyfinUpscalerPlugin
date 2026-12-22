import json
import unittest
from unittest.mock import patch

from policy import CONTROL, BASELINE, next_tag, passes, validate
from readme import update, START, END
from scan import verify_source
from prepare import StableAdvanced, apply, base_tag, scan_base, stamp_site
from publish import branch_for

MODEL = dict(id='2x-Example', scale=2, author='renarchi', architecture='span', license='CC-BY-4.0',
             sha='a'*64, size=121, url='https://github.com/renarchi/Re-SISR/releases/download/v2/example.onnx')
GOOD = dict(gains=[.4, .2, .3], ms=[1, 2, 3], bicubic_ms=[.1, .2, .3])


class PolicyTests(unittest.TestCase):
    def test_release_sequence(self):
        self.assertEqual(next_tag('v1.8.3.39-alpha.2'), 'v1.8.3.40-alpha.3')
        self.assertEqual(branch_for('v1.8.3.40-alpha.3'), 'refs/heads/alpha/v1.8.3.40')
        for tag in ('v1.8.3.37', 'main', 'v1.8.3.39-beta.2'):
            with self.assertRaises(ValueError):
                next_tag(tag)

    def test_source_boundary(self):
        validate(MODEL)
        for key, value in [('scale', 4), ('license', 'unknown'), ('author', 'a"'), ('id', '../model'),
                           ('size', 2**31), ('url', MODEL['url']+'?k=x'), ('sha', '0'*63),
                           ('url', MODEL['url'].replace('renarchi', 'anotheruser'))]:
            with self.subTest(key=key), self.assertRaises(ValueError):
                validate(dict(MODEL, **{key: value}))

    def test_reject_regressions_and_slow_inference(self):
        self.assertTrue(passes(GOOD))
        self.assertFalse(passes(dict(GOOD, gains=[1, 1, -.6])))
        self.assertFalse(passes(dict(GOOD, gains=[.01, .02, .03])))
        self.assertFalse(passes(dict(GOOD, ms=[2, 501, 602])))
        with self.assertRaises(ValueError):
            passes(dict(GOOD, gains=[0, float('nan'), 1]))

    def test_upstream_digest(self):
        asset = dict(size=121, digest='sha256:'+MODEL['sha'])
        verify_source(MODEL, {MODEL['url']: asset})
        with self.assertRaises(ValueError):
            verify_source(MODEL, {MODEL['url']: dict(asset, digest=None)})

    def test_hugging_face_pinned_revision(self):
        sha = 'a'*40
        model = dict(MODEL, url=f'https://huggingface.co/Kim2091/Model/resolve/{sha}/file.onnx')
        validate(model)
        row = dict(sha=sha, tags=['license:cc-by-4.0'], siblings=[dict(rfilename='file.onnx', size=121, lfs={'sha256': MODEL['sha']})])
        with patch('scan.api', return_value=row):
            verify_source(model, {})
            row['tags'] = ['license:other']
            with self.assertRaises(ValueError):
                verify_source(model, {})

    def test_release_links_keep_their_historical_version(self):
        html = '<span class="brand-version">v1.8.3.41</span><a href="/v1.8.3.41-alpha.4">rc-v1.8.3.41</a>'
        self.assertEqual(stamp_site(html, '1.8.3.41', '1.8.3.42'), html.replace('41', '42', 1))

    def test_a_newer_stable_release_pauses_publishing_but_not_the_scan(self):
        def github(stable):
            rows = [dict(prerelease=True, draft=False, tag_name='v1.8.3.42-alpha.5')]
            return lambda *args: (json.dumps(rows) if 'per_page' in args[2] else
                                  'v'+stable if 'latest' in args[2] else json.dumps(dict(version=stable)))
        with patch('prepare.output', side_effect=github('1.8.3.37')):
            self.assertEqual(scan_base(), ('v1.8.3.42-alpha.5', False))
        with patch('prepare.output', side_effect=github('1.8.3.43')):
            self.assertEqual(scan_base(), ('v1.8.3.43', True))
            with self.assertRaises(StableAdvanced):    # publish.py must still refuse
                base_tag()

    def test_control_cannot_publish(self):
        self.assertIn(CONTROL, BASELINE)
        with self.assertRaises(ValueError):
            apply('v1.8.3.39-alpha.2', dict(model=dict(MODEL, sha=CONTROL), metrics=GOOD))

    def test_readme_only_changes_banner(self):
        raw = 'intro\n'+START+'before'+END+'\nstable'
        tag = 'v1.8.3.40-alpha.3'
        after = update(raw, tag)
        self.assertIn('/download/'+tag+'/', after)
        self.assertTrue(after.startswith('intro\n') and after.endswith('\nstable'))
        self.assertEqual(after, update(after, tag))


if __name__ == '__main__':
    unittest.main()
