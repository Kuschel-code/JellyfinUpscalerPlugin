import importlib.util
import json
import shutil
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).parents[1]
spec = importlib.util.spec_from_file_location("sync_models", ROOT / "Scripts/sync-models.py")
sync_models = importlib.util.module_from_spec(spec)
spec.loader.exec_module(sync_models)


class SyncModelsTests(unittest.TestCase):
    def test_plugin_and_website_carry_the_catalog_of_the_service(self):
        self.assertEqual(sync_models.outdated(ROOT), [], "run: python3 Scripts/sync-models.py")

    def test_a_changed_catalog_is_noticed_and_written_everywhere(self):
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            for name in (sync_models.CATALOG, sync_models.EMBEDDED, sync_models.PAGE):
                (repo / name).parent.mkdir(parents=True, exist_ok=True)
                shutil.copy(ROOT / name, repo / name)
            source = (repo / sync_models.CATALOG).read_text(encoding="utf-8")
            (repo / sync_models.CATALOG).write_text(
                source.replace('"fsrcnn-x2": {', '"brand-new-x2": {', 1), encoding="utf-8")
            self.assertEqual(sync_models.outdated(repo), [sync_models.EMBEDDED, sync_models.PAGE])
            sync_models.write(repo)
            self.assertEqual(sync_models.outdated(repo), [])
            ids = [m["id"] for m in json.loads((repo / sync_models.EMBEDDED).read_text(encoding="utf-8"))["models"]]
            self.assertIn("brand-new-x2", ids)
            self.assertNotIn("fsrcnn-x2", ids)
            self.assertIn("<code>brand-new-x2</code>", (repo / sync_models.PAGE).read_text(encoding="utf-8"))

    def test_the_website_shows_every_model_once(self):
        page = (ROOT / sync_models.PAGE).read_text(encoding="utf-8")
        for model in sync_models.read_catalog(ROOT):
            self.assertEqual(page.count(f"<td><code>{model['id']}</code></td>"), 1, model["id"])


if __name__ == "__main__":
    unittest.main()
