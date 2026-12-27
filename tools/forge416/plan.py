"""Plan R2 module ownership in memory from the public 4.1.6 build inputs."""

import argparse
import json
from pathlib import Path, PurePosixPath
import re


BUILD = Path(__file__).resolve().parents[2] / "build"
WARD = "DestroyerAppearance/"
BRIDGE = "Gfl2MainMenuOverhaul/Assets/Interaction/Motions/"
WARDROBE = WARD + "wardrobe.json"
SIGNATURE = WARD + "SignatureCatalog/signature-catalog.json"
MODULES = ("Core", "Appearance", "Armory")


def inventory(root):
    # The font files and their notices ship separately from logical assets.
    runtime = (BUILD / "runtime.txt").read_text(encoding="utf-8-sig").splitlines()
    files = {name: root / "Runtime" / name for name in runtime
             if not name.startswith(WARD + "en/fonts/")}
    for row in (BUILD / "embedded.tsv").read_text(encoding="utf-8-sig").splitlines():
        path, resource = row.split("\t")
        assembly = "Gfl2ElmoAudio" if path == "TarkovDisc.png" else "DestroyerAppearance"
        files[f"@{assembly}/{resource}"] = root / "Embedded" / path
    if len(files) != 10550 or len({key.casefold() for key in files}) != len(files):
        raise ValueError("Expected the R2 runtime and embedded inventories")
    for name, source in files.items():
        if not source.is_file():
            raise ValueError(f"Missing input for {name}")
    return files


def document(files, name):
    # A reference from a catalog can only select a declared build input.
    return json.loads(files[name].read_text(encoding="utf-8-sig"))


def compact(data):
    return json.dumps(data, ensure_ascii=False, separators=(",", ":")).encode("utf-8")


def outfits(files):
    full = document(files, WARDROBE)
    defaults, aliases = [], {}
    base_models, extra_models, folders, cards = set(), set(), set(), set()
    for actor in full["characters"]:
        doll = actor["id"]
        if doll.startswith("gfl2.enemy."):
            continue
        base, = [s for s in actor["skins"] if s["id"] == "base"]
        defaults.append(dict(actor, skins=[base]))
        destination = f"{doll}.base.{base['variants'][0]['id']}"
        for skin in actor["skins"]:
            folder = skin["folder"]
            rig = (PurePosixPath(folder) / "rig-policy.json").as_posix()
            model = document(files, WARD + rig)["model"]
            if skin["id"] == "base":
                base_models.add(model)
                continue
            extra_models.add(model)
            folders.add(folder)
            key = doll + "." + skin["id"]
            for variant in skin["variants"]:
                aliases[key + "." + variant["id"]] = destination
            for group in ("", "Cards/", "FullStandees/", "TallCards/"):
                cards.add("WardrobeUI/" + group + key + ".png")
    reduced = dict(full, characters=defaults, optionalOutfits=aliases)
    return reduced, folders, cards, extra_models - base_models


def weapons(files, roster):
    full = document(files, SIGNATURE)
    dolls = [d for d in full["characters"] if d["id"]]
    if {d["id"] for d in dolls} != {d["id"] for d in roster if not d.get("selfOnly")}:
        raise ValueError("The wardrobe and weapon rosters disagree")
    stock = {d["skinId"] for d in dolls}
    defaults = [s for s in full["skins"] if s["id"] in stock]
    if len(defaults) != len(stock) or {s["id"] for s in defaults} != stock:
        raise ValueError("Missing or duplicated default weapon")
    all_items = full["skins"] + full["parts"]
    visual = WARD + "SignatureVisual/"
    payload = [n for n in files if n.startswith((visual + "meshes/", visual + "textures/"))]
    blobs = {n.rsplit("/", 1)[1]: n for n in payload}
    if len(blobs) != len(payload):
        raise ValueError("Ambiguous weapon mesh or texture reference")

    def dependencies(name):
        ids = re.findall(r'"([0-9a-f]{64})"', json.dumps(document(files, name)))
        return {name, *(blobs[key] for key in ids)}

    # Shared events and all references reachable from a default weapon stay in Core.
    models = {item["model"] for item in all_items}
    graph = {m: dependencies(visual + "models/" + m + ".json") for m in models}
    shared = set()
    for name in files:
        if name.startswith(visual + "events/"):
            shared.update(dependencies(name))
    for item in defaults:
        shared.update(graph[item["model"]])
    extras = set().union(*graph.values()) - shared
    icons = {s["icon"] for s in all_items} - {s["icon"] for s in defaults}
    extras.update(WARD + "WardrobeUI/Signature/" + icon + ".png" for icon in icons)
    if not extras.issubset(files):
        raise ValueError("Missing weapon icon")
    reduced = dict(full, characters=dolls, skins=defaults, parts=[], slots=[])
    return reduced, extras


def plan(files):
    wardrobe, folders, cards, extra_models = outfits(files)
    catalog, armory = weapons(files, wardrobe["characters"])
    groups = {module: {} for module in MODULES}
    for name, source in files.items():
        rel = name.removeprefix(WARD)
        motion = name.startswith(BRIDGE) or rel.startswith(("CharacterMotion/", "SignatureMotion/"))
        model = name.rsplit("/", 1)[-1].split(".", 1)[0]
        if name == SIGNATURE or name in armory:
            module = "Armory"
        elif rel.startswith(("Enemies/shared-enemy-", "WardrobeUI/Enemies/Roles_68/")):
            # Required by lighting initialization and the role picker even with no enemy skins.
            module = "Core"
        elif (name == WARDROBE or rel == "enemy-defaults.json"
              or rel.startswith(("Enemies/", "WardrobeUI/Enemies/", "WardrobeUI/gfl2.enemy."))
              or "/".join(rel.split("/")[:3]) in folders or rel in cards
              or (motion and model in extra_models)):
            module = "Appearance"
        else:
            module = "Core"
        groups[module][name] = source

    # Only these two logical paths have two versions. ZIP destinations never overlap.
    groups["Core"][WARDROBE] = compact(wardrobe)
    groups["Core"][SIGNATURE] = compact(catalog)
    if {**groups["Core"], **groups["Appearance"], **groups["Armory"]} != files:
        raise ValueError("The combined view must resolve every original input")
    return groups


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("assets", type=Path, help="Root containing Runtime/ and Embedded/")
    args = parser.parse_args()
    try:
        groups = plan(inventory(args.assets))
        for module, count in zip(MODULES, (3619, 2490, 4443)):
            if len(groups[module]) != count:
                raise ValueError(f"Unexpected R2 inventory for {module}: expected {count} logical entries")
        for selection in (("Core",), ("Core", "Appearance"), ("Core", "Armory"), MODULES):
            view = {}
            for module in selection:
                view.update(groups[module])
            print(f"{' + '.join(selection):30} {len(view):5} logical entries")
    except (OSError, ValueError, KeyError, TypeError, IndexError) as error:
        parser.exit(1, f"Cannot plan this R2 input: {error}\n")


if __name__ == "__main__":
    main()
