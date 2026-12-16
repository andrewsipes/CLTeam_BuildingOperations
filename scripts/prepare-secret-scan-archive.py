"""Prepare a private scan-only Docker archive without base-layer hints."""

import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import sys
import tarfile
import tempfile


def add_bytes(archive, name, data):
    entry = tarfile.TarInfo(name)
    entry.size = len(data)
    archive.addfile(entry, io.BytesIO(data))


def copy_dependency_files(data, destination, index):
    with tarfile.open(fileobj=data, mode="r|*") as layer:
        for number, entry in enumerate(layer):
            if entry.isfile() and "node_modules" in PurePosixPath(entry.name).parts[:-1]:
                # Trivy 0.70 skips node_modules before applying secret rules.
                # Copy regular file bytes to synthetic paths; never extract supplied paths.
                alias = tarfile.TarInfo(f"scan-runtime-dependencies/{index}/{number}.txt")
                alias.size = entry.size
                with layer.extractfile(entry) as content:
                    destination.addfile(alias, content)


def prepare(source, destination, inspected_layers):
    with tarfile.open(source) as original:
        manifest_entry = original.getmember("manifest.json")
        if not manifest_entry.isfile():
            raise ValueError("Invalid image manifest")
        manifest = json.load(original.extractfile(manifest_entry))
        if not isinstance(manifest, list) or len(manifest) != 1:
            raise ValueError("Expected one image")
        image = manifest[0]
        config_entry = original.getmember(image["Config"])
        if not config_entry.isfile():
            raise ValueError("Invalid image config")
        config = json.load(original.extractfile(config_entry))
        layers = [] if image["Layers"] is None else image["Layers"]
        diff_ids = config["rootfs"]["diff_ids"]
        diff_ids = [] if diff_ids is None else diff_ids
        expected = json.loads(inspected_layers)
        expected = [] if expected is None else expected
        if not isinstance(layers, list) or not isinstance(diff_ids, list) or len(layers) != len(diff_ids):
            raise ValueError("Invalid image layer list")
        if diff_ids != expected:
            raise ValueError("Archive did not match the inspected image filesystem")
        # Trivy 0.70 guesses which layers to skip from image history.
        # Preserve the original ordered layers and append any scan-only copies.
        config.pop("history", None)
        with tarfile.open(destination, "w") as scan_archive, \
                tempfile.TemporaryFile(dir=Path(destination).parent) as dependencies:
            scan_layers = []
            with tarfile.open(fileobj=dependencies, mode="w") as dependency_layer:
                for index, name in enumerate(layers):
                    layer = original.getmember(name)
                    if not layer.isfile():
                        raise ValueError("Invalid image layer")
                    layer_name = f"layer-{index}.tar"
                    entry = tarfile.TarInfo(layer_name)
                    entry.size = layer.size
                    with original.extractfile(layer) as data:
                        scan_archive.addfile(entry, data)
                    with original.extractfile(layer) as data:
                        copy_dependency_files(data, dependency_layer, index)
                    scan_layers.append(layer_name)
                has_dependencies = bool(dependency_layer.getmembers())
            if has_dependencies:
                entry = tarfile.TarInfo("runtime-dependencies.tar")
                entry.size = dependencies.tell()
                dependencies.seek(0)
                digest = hashlib.sha256()
                for chunk in iter(lambda: dependencies.read(1024 * 1024), b""):
                    digest.update(chunk)
                dependencies.seek(0)
                scan_archive.addfile(entry, dependencies)
                scan_layers.append(entry.name)
                config["rootfs"]["diff_ids"] = [*diff_ids, "sha256:" + digest.hexdigest()]
            add_bytes(scan_archive, "config.json", json.dumps(config).encode("utf-8"))
            add_bytes(scan_archive, "manifest.json", json.dumps([
                {"Config": "config.json", "Layers": scan_layers, "RepoTags": ["secret-scan:local"]}
            ]).encode("utf-8"))


if __name__ == "__main__":
    try:
        prepare(*sys.argv[1:])
    except (OSError, EOFError, tarfile.TarError, ValueError, KeyError, TypeError, AttributeError):
        sys.exit("Could not prepare the image archive for a complete layer scan.")
