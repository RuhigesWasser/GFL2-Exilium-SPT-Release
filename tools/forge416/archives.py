"""Verify the R2 candidate ZIPs or reproduce their ZIP layer from a prepared staging tree."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import tempfile
import zipfile


HERE = Path(__file__).resolve().parent
RELEASE = json.loads((HERE / "r2.json").read_text(encoding="utf-8"))
LIMIT = 5_000_000_000  # Deployment budget in decimal bytes, applied to each complete ZIP.
ZIP_DATE = (2026, 12, 27, 18, 30, 0)


def verify(directory):
    """Check the complete release set. Never extract or load a plugin."""
    seen = set()
    for module, spec in RELEASE.items():
        path = directory / spec["file"]
        with path.open("rb") as stream:
            size = stream.seek(0, 2)
            if size >= LIMIT:
                raise ValueError(f"{path.name} exceeds the R2 ZIP budget")
            with zipfile.ZipFile(stream) as archive:
                paths = archive.namelist()
                for name in paths:
                    if name.casefold() in seen:
                        raise ValueError(f"Duplicate destination across ZIP entries: {name}")
                    seen.add(name.casefold())
                if set(paths) != set(spec["paths"]):
                    raise ValueError(f"{path.name} has missing or unexpected paths: "
                                     f"{sorted(set(paths) ^ set(spec['paths']))[:3]}")
            stream.seek(0)
            if hashlib.file_digest(stream, "sha256").hexdigest() != spec["sha256"]:
                raise ValueError(f"{path.name} does not match the R2 candidate SHA-256")
        print(f"{module:12} {len(paths):2} files  {size:13,} bytes  {LIMIT - size:13,} bytes spare  OK")


def write_checksums(directory):
    # Match the Windows release on every platform.
    sums = "".join(f"{s['sha256']}  {s['file']}\n" for s in RELEASE.values())
    (directory / "SHA256SUMS.txt").write_text(sums, encoding="ascii", newline="\r\n")


def pack(stage, output):
    """Only accept the completed R2 split staging tree. Never include unlisted files."""
    stage = stage.resolve(strict=True)
    output = output.resolve()
    if output.exists() or output.is_relative_to(stage) or output.is_relative_to(HERE.parents[1]):
        raise ValueError("Choose a new output directory outside staging and the source checkout")
    allowed = {name for spec in RELEASE.values() for name in spec["paths"]}
    actual = set()
    for path in stage.rglob("*"):
        if path.is_symlink() or path.is_junction():
            raise ValueError(f"Links are not allowed in staging: {path}")
        if path.is_file():
            actual.add(path.relative_to(stage).as_posix())
    if actual != allowed:
        raise ValueError(f"Missing or unexpected staging paths: {sorted(allowed ^ actual)[:3]}")

    # Keep incomplete or mismatched archives out of the destination.
    with tempfile.TemporaryDirectory(dir=output.parent) as temp:
        ready = Path(temp) / "delivery"
        ready.mkdir()
        for spec in RELEASE.values():
            with zipfile.ZipFile(ready / spec["file"], "x", allowZip64=True) as archive:
                for name in spec["paths"]:
                    source = stage / name
                    info = zipfile.ZipInfo(name, ZIP_DATE)
                    info.create_system = 0
                    info.external_attr = 0x20
                    info.file_size = source.stat().st_size
                    with source.open("rb") as src, archive.open(info, "w") as dst:
                        shutil.copyfileobj(src, dst, 4 * 1024 * 1024)
        verify(ready)
        write_checksums(ready)
        ready.rename(output)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    check = commands.add_parser("verify", help="Read the three ZIPs and check the R2 reference")
    check.add_argument("directory", type=Path)
    bundle = commands.add_parser("pack", help="Reproduce ZIPs from the already sealed R2 staging tree")
    bundle.add_argument("stage", type=Path)
    bundle.add_argument("output", type=Path)
    args = parser.parse_args()
    try:
        if args.action == "verify":
            verify(args.directory)
        else:
            pack(args.stage, args.output)
    except (OSError, ValueError, zipfile.BadZipFile) as error:
        parser.exit(1, f"Error: {error}\n")


if __name__ == "__main__":
    main()
