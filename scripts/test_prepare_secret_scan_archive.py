import hashlib
import importlib.util
import io
import json
from pathlib import Path
import tarfile
import tempfile
import unittest


spec = importlib.util.spec_from_file_location(
    "prepare_secret_scan_archive", Path(__file__).with_name("prepare-secret-scan-archive.py")
)
helper = importlib.util.module_from_spec(spec)
spec.loader.exec_module(helper)


def tar_bytes(entries, archive):
    for name, value in entries.items():
        member = tarfile.TarInfo(name)
        if value is None:
            member.type = tarfile.DIRTYPE
            archive.addfile(member)
        else:
            member.size = len(value)
            archive.addfile(member, io.BytesIO(value))


def layer_bytes(entries):
    data = io.BytesIO()
    with tarfile.open(fileobj=data, mode="w") as archive:
        tar_bytes(entries, archive)
    return data.getvalue()


def digest(data):
    return "sha256:" + hashlib.sha256(data).hexdigest()


class PrepareArchiveTests(unittest.TestCase):
    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.source = Path(scratch.name) / "original.tar"
        self.target = Path(scratch.name) / "layers.tar"
        self.layers = [layer_bytes({"base.txt": b"base"}), layer_bytes({"app.txt": b"app"})]
        self.ids = [digest(layer) for layer in self.layers]
        self.manifest = [{"Config": "image.json", "Layers": ["base.tar", "app.tar"]}]
        self.config = {"config": {"Env": ["FIXTURE=synthetic"]},
                       "history": [{"created_by": "CMD fixture"}], "rootfs": {"diff_ids": self.ids}}

    def write_input(self, overrides=None, missing=None):
        entries = {"manifest.json": json.dumps(self.manifest).encode(),
                   "image.json": json.dumps(self.config).encode(),
                   "base.tar": self.layers[0], "app.tar": self.layers[1]}
        entries.update(overrides or {})
        if missing:
            del entries[missing]
        with tarfile.open(self.source, "w") as archive:
            tar_bytes(entries, archive)

    def prepare(self):
        helper.prepare(self.source, self.target, json.dumps(self.ids))

    def test_preserves_layer_order_and_config_except_history(self):
        self.write_input()
        self.prepare()
        with tarfile.open(self.target) as archive:
            item, = json.load(archive.extractfile("manifest.json"))
            self.assertEqual(self.layers, [archive.extractfile(name).read() for name in item["Layers"]])
            self.assertEqual({"config": self.config["config"], "rootfs": self.config["rootfs"]},
                             json.load(archive.extractfile(item["Config"])))

    def test_rejects_mismatched_layer_order(self):
        self.write_input()
        self.ids = self.ids[::-1]
        with self.assertRaisesRegex(ValueError, "did not match"):
            self.prepare()
        self.assertFalse(self.target.exists())

    def test_rejects_multiple_manifest_entries(self):
        self.manifest *= 2
        self.write_input()
        with self.assertRaisesRegex(ValueError, "Expected one image"):
            self.prepare()

    def test_rejects_missing_or_non_regular_config_and_layers(self):
        for name in ("image.json", "base.tar"):
            with self.subTest(name=name, form="missing"):
                self.write_input(missing=name)
                with self.assertRaises(KeyError):
                    self.prepare()
            with self.subTest(name=name, form="directory"):
                self.write_input(overrides={name: None})
                with self.assertRaises(ValueError):
                    self.prepare()

    def test_empty_layer_lists_must_match_inspected_image(self):
        for layers in (None, []):
            with self.subTest(layers=layers):
                self.manifest[0]["Layers"] = layers
                self.write_input()
                with self.assertRaises(ValueError):
                    self.prepare()
        for layers in (None, []):
            with self.subTest(clean_scratch=layers):
                self.manifest[0]["Layers"] = layers
                self.config["rootfs"]["diff_ids"] = layers
                self.ids = layers
                self.write_input()
                self.prepare()
                with tarfile.open(self.target) as archive:
                    item, = json.load(archive.extractfile("manifest.json"))
                    self.assertEqual([], item["Layers"])

    def test_exposes_only_regular_dependency_bytes_at_synthetic_paths(self):
        marker = b"synthetic test marker"
        self.layers[0] = layer_bytes({
            "app/node_modules/package/marker.txt": marker,
            "app/node_modules/package/subdir": None,
            "app/public/ordinary.txt": b"not copied",
        })
        self.ids[0] = digest(self.layers[0])
        self.write_input()
        self.prepare()
        with tarfile.open(self.target) as archive:
            item, = json.load(archive.extractfile("manifest.json"))
            original_layers = [archive.extractfile(name).read() for name in item["Layers"][:-1]]
            self.assertEqual(self.layers, original_layers)
            extra = archive.extractfile(item["Layers"][-1]).read()
            config = json.load(archive.extractfile(item["Config"]))
            self.assertEqual([*self.ids, digest(extra)], config["rootfs"]["diff_ids"])
            with tarfile.open(fileobj=io.BytesIO(extra)) as dependencies:
                entry, = dependencies.getmembers()
                self.assertTrue(entry.name.startswith("scan-runtime-dependencies/"))
                self.assertNotIn("node_modules", entry.name)
                self.assertEqual(marker, dependencies.extractfile(entry).read())


if __name__ == "__main__":
    unittest.main()
