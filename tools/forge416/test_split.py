"""Small synthetic catalogs and ZIPs. No game content or runtime required."""

import json
from pathlib import Path
import tempfile
import unittest
import zipfile

import archives
import plan


class OwnershipTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        self.files = {}

        def add(name, data=None):
            path = root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(json.dumps(data), encoding="utf-8")
            self.files[name] = path

        def skin(name, folder):
            return {"id": name, "folder": folder, "variants": [{"id": "first"}]}

        add(plan.WARDROBE, {"characters": [
            {"id": "doll", "skins": [skin("base", "."), skin("coat", "Characters/doll/coat")]},
            {"id": "gfl2.enemy.test", "skins": []},
        ]})
        add(plan.WARD + "rig-policy.json", {"model": "stock"})
        add(plan.WARD + "Characters/doll/coat/rig-policy.json", {"model": "extra"})
        add(plan.WARD + "Enemies/shared-enemy-shaders.bundle")
        add(plan.WARD + "Enemies/test.bin")
        add(plan.BRIDGE + "extra.bin")
        add(plan.WARD + "WardrobeUI/Cards/doll.coat.png")
        add(plan.SIGNATURE, {
            "characters": [{"id": "doll", "skinId": "default"}],
            "skins": [{"id": "default", "model": "default", "icon": "a"}],
            "parts": [{"model": "part", "icon": "b"}],
            "slots": ["test"],
        })
        visual = plan.WARD + "SignatureVisual/"
        stock, shared_fx, part = "a" * 64, "b" * 64, "c" * 64
        add(visual + "models/default.json", [stock])
        add(visual + "models/part.json", [stock, shared_fx, part])
        add(visual + "events/event.json", [shared_fx])
        for key in (stock, shared_fx, part):
            add(visual + "meshes/" + key)
        add(plan.WARD + "WardrobeUI/Signature/b.png")

    def test_optional_views_and_shared_dependencies(self):
        groups = plan.plan(self.files)
        core, outfits, weapons = (groups[key] for key in plan.MODULES)
        self.assertEqual(core.keys() & outfits.keys(), {plan.WARDROBE})
        self.assertEqual(core.keys() & weapons.keys(), {plan.SIGNATURE})
        self.assertTrue(outfits.keys().isdisjoint(weapons))
        self.assertEqual(core | outfits | weapons, self.files)
        wardrobe = json.loads(core[plan.WARDROBE])
        self.assertEqual(wardrobe["optionalOutfits"], {"doll.coat.first": "doll.base.first"})
        self.assertEqual(len(wardrobe["characters"]), 1)
        self.assertEqual(json.loads(core[plan.SIGNATURE])["parts"], [])
        self.assertIn(plan.WARD + "Enemies/shared-enemy-shaders.bundle", core)
        self.assertIn(plan.WARD + "Enemies/test.bin", outfits)
        self.assertIn(plan.BRIDGE + "extra.bin", outfits)
        self.assertIn(plan.WARD + "WardrobeUI/Cards/doll.coat.png", outfits)
        meshes = plan.WARD + "SignatureVisual/meshes/"
        self.assertIn(meshes + "a" * 64, core)
        self.assertIn(meshes + "b" * 64, core)
        self.assertIn(meshes + "c" * 64, weapons)

    def test_referenced_file_missing(self):
        self.files.pop(plan.WARD + "SignatureVisual/meshes/" + "a" * 64)
        with self.assertRaisesRegex(KeyError, "a{64}"):
            plan.plan(self.files)


class ArchiveTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.core = archives.RELEASE["Core"]

    def test_catalog_has_disjoint_destinations(self):
        paths = [p.casefold() for spec in archives.RELEASE.values() for p in spec["paths"]]
        self.assertEqual(len(paths), len(set(paths)))
        self.assertEqual(len(paths), 28)
        for key in ("Appearance", "Armory"):
            add_on = archives.RELEASE[key]["paths"]
            self.assertEqual(len(add_on), 3)
            self.assertTrue(all(f"/Forge416/{key}/" in p for p in add_on))

    def test_checksum_list_preserves_release_format(self):
        archives.write_checksums(self.root)
        raw = (self.root / "SHA256SUMS.txt").read_bytes()
        self.assertEqual(raw.count(b"\r\n"), 3)
        lines = raw.decode("ascii").splitlines()
        self.assertEqual([row.split("  ")[1] for row in lines],
                         [s["file"] for s in archives.RELEASE.values()])

    def test_duplicate_destination_with_other_case(self):
        with zipfile.ZipFile(self.root / self.core["file"], "w") as z:
            path = self.core["paths"][0]
            z.writestr(path, b"A")
            z.writestr(path.upper(), b"B")
        with self.assertRaisesRegex(ValueError, "Duplicate destination"):
            archives.verify(self.root)

    def test_wrong_contents_never_published(self):
        stage = self.root / "stage"
        for spec in archives.RELEASE.values():
            for name in spec["paths"]:
                target = stage / name
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(b"fixture")
        out = self.root / "release"
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            archives.pack(stage, out)
        self.assertFalse(out.exists())
        (stage / "private.json").write_text("{}")
        with self.assertRaisesRegex(ValueError, "unexpected staging"):
            archives.pack(stage, out)
        self.assertFalse(out.exists())

    def test_existing_destination_preserved(self):
        with self.assertRaisesRegex(ValueError, "new output"):
            archives.pack(self.root, self.root)


if __name__ == "__main__":
    unittest.main()
