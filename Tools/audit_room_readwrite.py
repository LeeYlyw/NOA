"""Audit model readability for map room and corridor prefab dependencies."""

import argparse
import re
from collections import deque
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "Assets"
GUID = re.compile(rb"(?m)^guid: ([0-9a-f]{32})\r?$")
REF = re.compile(rb"guid: ([0-9a-f]{32})")
READABLE_OFF = re.compile(rb"(?m)^([ \t]*isReadable: )0([ \t]*\r?)$")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--write", action="store_true")
    parser.add_argument("--list", action="store_true")
    args = parser.parse_args()

    assets_by_guid = {}
    for meta in ASSETS.rglob("*.meta"):
        data = meta.read_bytes()
        match = GUID.search(data)
        if match:
            assets_by_guid[match.group(1)] = meta.with_suffix("")

    roots = list((ASSETS / "5. Prefab" / "Room").rglob("*.prefab"))
    for scene_name in ("Demo.unity", "MapGeneration_Test.unity"):
        scene = ASSETS / "1.Scenes" / scene_name
        if not scene.exists():
            continue
        data = scene.read_bytes()
        for field in (b"prefabI", b"prefabL", b"prefabU", b"prefabO"):
            match = re.search(rb"(?m)^  " + field + rb": \{[^\n]*guid: ([0-9a-f]{32})", data)
            if match and match.group(1) in assets_by_guid:
                roots.append(assets_by_guid[match.group(1)])

    queue = deque(roots)
    visited = set()
    models = set()
    while queue:
        asset = queue.popleft()
        if asset in visited or not asset.exists():
            continue
        visited.add(asset)
        if asset.suffix.lower() in (".fbx", ".obj"):
            models.add(asset)
            continue
        if asset.suffix.lower() != ".prefab":
            continue
        for guid in REF.findall(asset.read_bytes()):
            dependency = assets_by_guid.get(guid)
            if dependency and dependency not in visited:
                queue.append(dependency)

    off = []
    on = []
    unknown = []
    for model in sorted(models):
        meta = Path(str(model) + ".meta")
        data = meta.read_bytes()
        if READABLE_OFF.search(data):
            off.append(meta)
        elif b"isReadable: 1" in data:
            on.append(meta)
        else:
            unknown.append(meta)

    print(f"roots={len(roots)} prefabs={len(visited) - len(models)} models={len(models)} off={len(off)} on={len(on)} unknown={len(unknown)}")
    if args.list:
        for path in off:
            print(path.relative_to(ROOT).as_posix())
    if unknown:
        print("UNKNOWN:")
        for path in unknown:
            print(path.relative_to(ROOT).as_posix())
    if args.write:
        for path in off:
            data = path.read_bytes()
            updated, count = READABLE_OFF.subn(rb"\g<1>1\g<2>", data, count=1)
            if count != 1:
                raise RuntimeError(f"Expected one isReadable field: {path}")
            path.write_bytes(updated)
        print(f"updated={len(off)}")


if __name__ == "__main__":
    main()
