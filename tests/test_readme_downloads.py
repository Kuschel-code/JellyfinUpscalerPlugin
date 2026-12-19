import unittest

from Scripts.readme_downloads import count_downloads, render


class ReadmeDownloads(unittest.TestCase):
    def test_includes_previews_and_older_pages_but_skips_drafts_and_checksums(self):
        def release(n, draft=False, preview=False):
            return dict(draft=draft, prerelease=preview, assets=[
                dict(name='plugin.ZIP', download_count=n),
                dict(name='SHA256SUMS.txt', download_count=42)])
        rows = [release(1)] * 100 + [release(6, preview=True), release(7, draft=True)]
        self.assertEqual(count_downloads(iter(rows)), 106)
        with self.assertRaises(ValueError):
            count_downloads([])

    def test_refresh_updates_accessible_text_and_image_once(self):
        old = 'before\r\n<img alt="2 GitHub ZIP downloads" src="old">\r\nafter'
        result = render(old, 23456)
        self.assertIn('23,456 GitHub ZIP downloads', result)
        self.assertIn('23%2C456', result)
        self.assertEqual(render(result, 23456), result)
        self.assertTrue(result.startswith('before\r\n') and result.endswith('\r\nafter'))
        with self.assertRaises(ValueError):
            render(old * 2, 23456)
