"""Create new Unity SkillLevelTable assets from a restored catalog page.

Usage: python scripts/import_skill_level_tables.py CATALOG.html OUTPUT_DIR 24010 24020
Only creates missing assets; existing tables are never changed.
"""

import argparse
import html
import json
import re
import uuid
from pathlib import Path


SCRIPT_GUID = "b6dcd15255374263b02050666b318663"


def yaml_name(value):
    return json.dumps(value, ensure_ascii=True)


def create_table(entry, destination):
    path = destination / f"{entry['name']}{entry['id']}_原表等级.asset"
    meta = Path(str(path) + ".meta")
    if path.exists() or meta.exists():
        print(f"保留已有资产: {path.name}")
        return

    lines = [
        "%YAML 1.1",
        "%TAG !u! tag:yousandi.cn,2023:",
        "--- !u!114 &11400000",
        "MonoBehaviour:",
        "  m_ObjectHideFlags: 0",
        "  m_CorrespondingSourceObject: {fileID: 0}",
        "  m_PrefabInstance: {fileID: 0}",
        "  m_PrefabAsset: {fileID: 0}",
        "  m_GameObject: {fileID: 0}",
        "  m_Enabled: 1",
        "  m_EditorHideFlags: 0",
        f"  m_Script: {{fileID: 11500000, guid: {SCRIPT_GUID}, type: 3}}",
        f"  m_Name: {yaml_name(path.stem)}",
        "  m_EditorClassIdentifier: ",
        "  rows:",
    ]
    for index, (advance, level, skill, ratio, flat, *_rest) in enumerate(entry["levels"], 1):
        fields = (
            ("ratio", ratio / 1000),
            ("flat", flat),
            ("source.advance", advance),
            ("source.level", level),
            ("source.skillId", skill),
        )
        lines.extend((f"  - level: {index}", "    fields:"))
        for key, value in fields:
            lines.extend((f"    - key: {key}", f"      value: {value:g}"))
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")
    meta.write_text(
        "fileFormatVersion: 2\n"
        f"guid: {uuid.uuid4().hex}\n"
        "NativeFormatImporter:\n"
        "  externalObjects: {}\n"
        "  mainObjectFileID: 11400000\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n",
        encoding="utf-8",
    )
    print(f"新增 {path.name}: {len(entry['levels'])} 行")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("catalog", type=Path)
    parser.add_argument("destination", type=Path)
    parser.add_argument("skill_ids", type=int, nargs="+")
    args = parser.parse_args()
    source = args.catalog
    text = source.read_text(encoding="utf-8")
    match = re.search(r'<script type="application/json" id="catalog">(.*?)</script>', text, re.S)
    if not match:
        raise ValueError("找不到还原工程 CombatMath 页面中的原表目录")
    catalog = json.loads(html.unescape(match.group(1)))
    for skill_id in args.skill_ids:
        entries = [item for item in catalog["skills"] if item["id"] == skill_id]
        if len(entries) != 1:
            raise ValueError(f"功法 {skill_id} 匹配 {len(entries)} 条，停止导入")
        create_table(entries[0], args.destination)


if __name__ == "__main__":
    main()

