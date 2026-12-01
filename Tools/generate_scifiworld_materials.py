"""Create Unity URP materials for the imported SciFiWorld texture sets."""

from pathlib import Path
import re
import uuid


ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "Assets" / "Map" / "SciFiWorld"
TEMPLATE = (ROOT / "Assets" / "3.Model" / "Item" / "item_texture" / "Materials" / "M_cloak.mat").read_text(encoding="utf-8")
TEMPLATE = TEMPLATE.split("--- !u!114", 1)[0].rstrip() + "\n"


def guid_for(texture: Path) -> str:
    match = re.search(r"(?m)^guid: ([0-9a-f]{32})$", texture.with_name(texture.name + ".meta").read_text(encoding="utf-8"))
    if not match:
        raise ValueError(f"Missing GUID: {texture}")
    return match.group(1)


def set_texture(material: str, property_name: str, guid: str | None) -> str:
    reference = f"{{fileID: 2800000, guid: {guid}, type: 3}}" if guid else "{fileID: 0}"
    pattern = rf"(?m)(    - {re.escape(property_name)}:\n        m_Texture: )[^\n]+"
    result, count = re.subn(pattern, lambda match: match.group(1) + reference, material)
    if count != 1:
        raise ValueError(f"Missing material property: {property_name}")
    return result


def generate(texture_dir: Path, material_dir: Path) -> int:
    textures = {p.name.lower(): p for p in texture_dir.iterdir() if p.suffix.lower() == ".png"}
    created = 0
    for diffuse in sorted(textures.values()):
        if not diffuse.stem.lower().endswith("_d"):
            continue
        stem = diffuse.stem[:-2]
        if not stem.startswith("T_"):
            continue
        name = "MI_" + stem[2:]
        target = material_dir / f"{name}.mat"
        if target.exists():
            continue
        maps = {suffix: textures.get(f"{stem}_{suffix}.png".lower()) for suffix in ("M", "N", "E")}
        if not maps["M"] or not maps["N"]:
            raise ValueError(f"Incomplete texture set: {stem}")
        material = re.sub(r"(?m)^  m_Name: .*?$", f"  m_Name: {name}", TEMPLATE, count=1)
        keywords = ["_METALLICSPECGLOSSMAP", "_NORMALMAP"]
        if maps["E"]:
            keywords.append("_EMISSION")
        material = material.replace("  m_ValidKeywords: []", "  m_ValidKeywords:\n" + "\n".join(f"  - {word}" for word in keywords))
        for property_name, texture in (
            ("_BaseMap", diffuse), ("_MainTex", diffuse),
            ("_BumpMap", maps["N"]), ("_MetallicGlossMap", maps["M"]),
            ("_EmissionMap", maps["E"]),
        ):
            material = set_texture(material, property_name, guid_for(texture) if texture else None)
        material = material.replace("    - _GlossMapScale: 0", "    - _GlossMapScale: 0.5")
        material = material.replace("    - _Metallic: 0", "    - _Metallic: 1")
        if maps["E"]:
            material = material.replace("    - _EmissionColor: {r: 0, g: 0, b: 0, a: 1}", "    - _EmissionColor: {r: 1, g: 1, b: 1, a: 1}")
        target.write_text(material, encoding="utf-8", newline="\n")
        target.with_name(target.name + ".meta").write_text(
            "fileFormatVersion: 2\n"
            f"guid: {uuid.uuid4().hex}\n"
            "NativeFormatImporter:\n"
            "  externalObjects: {}\n"
            "  mainObjectFileID: 2100000\n"
            "  userData: \n"
            "  assetBundleName: \n"
            "  assetBundleVariant: \n",
            encoding="utf-8", newline="\n",
        )
        created += 1
    return created


def normalize_import_settings() -> None:
    for meta in ASSETS.rglob("*.png.meta"):
        name = meta.name.lower()
        contents = meta.read_text(encoding="utf-8")
        if name.endswith("_n.png.meta"):
            contents = contents.replace("    sRGBTexture: 1", "    sRGBTexture: 0")
            contents = contents.replace("  textureType: 0", "  textureType: 1")
        elif name.endswith("_m.png.meta"):
            contents = contents.replace("    sRGBTexture: 1", "    sRGBTexture: 0")
        else:
            continue
        meta.write_text(contents, encoding="utf-8", newline="\n")


if __name__ == "__main__":
    normalize_import_settings()
    root_count = generate(ASSETS / "Materials", ASSETS / "Materials")
    module_count = generate(ASSETS / "Modules" / "Textures", ASSETS / "Modules" / "Materials")
    print(f"Created {root_count} main and {module_count} module materials")
