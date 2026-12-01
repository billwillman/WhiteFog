"""Create a Unity SkillCooldownCatalog from game-owned source and classification data.

Existing output assets are preserved. This tool contains no game-specific skill IDs.
"""

import argparse
import json
import re
import uuid
from pathlib import Path


def source_id(text):
    match = re.search(r"^  sourceId: (\d+)$", text, re.M)
    return int(match.group(1)) if match else 0


def guid(meta):
    match = re.search(r"^guid: (\S+)$", meta.read_text(encoding="utf-8"), re.M)
    if not match:
        raise ValueError(f"缺少 Unity GUID: {meta}")
    return match.group(1)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source_catalog", type=Path)
    parser.add_argument("skill_folder", type=Path)
    parser.add_argument("classification", type=Path)
    parser.add_argument("script_meta", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    output_meta = Path(str(args.output) + ".meta")
    if args.output.exists() or output_meta.exists():
        raise FileExistsError("冷却配置已存在，请在 Unity 工作台编辑，导入工具不会覆盖")

    source_text = args.source_catalog.read_text(encoding="utf-8")
    match = re.search(r'<script type="application/json" id="catalog">(.*?)</script>', source_text, re.S)
    if not match:
        raise ValueError("找不到原表目录")
    catalog = json.loads(match.group(1))
    spec = json.loads(args.classification.read_text(encoding="utf-8"))
    existing = set()
    for asset in args.skill_folder.glob("*.asset"):
        text = asset.read_text(encoding="utf-8")
        if not re.search(r"^  previewAsOpponent: 0$", text, re.M):
            continue
        skill_id = source_id(text)
        if skill_id and str(skill_id) in catalog["runtime"]:
            if skill_id in existing:
                raise ValueError(f"重复的主角技能编号 {skill_id}")
            existing.add(skill_id)

    ids = sorted(existing | set(spec["plannedSkills"]))
    lines = [
        "%YAML 1.1", "%TAG !u! tag:yousandi.cn,2023:", "--- !u!114 &11400000", "MonoBehaviour:",
        "  m_ObjectHideFlags: 0", "  m_CorrespondingSourceObject: {fileID: 0}",
        "  m_PrefabInstance: {fileID: 0}", "  m_PrefabAsset: {fileID: 0}", "  m_GameObject: {fileID: 0}",
        "  m_Enabled: 1", "  m_EditorHideFlags: 0",
        f"  m_Script: {{fileID: 11500000, guid: {guid(args.script_meta)}, type: 3}}",
        '  m_Name: "\\u6280\\u80FD\\u51B7\\u5374\\u914D\\u7F6E"',
        "  m_EditorClassIdentifier: ", "  skills:",
    ]
    for skill_id in ids:
        runtime = catalog["runtime"].get(str(skill_id))
        if runtime is None:
            raise ValueError(f"原作主表缺少技能 {skill_id}")
        # Source IDs are stable across the imported variants. Some historic Tuanjie
        # graph metas use non-hex identifiers; refer to those graphs by sourceId.
        reference = "{fileID: 0}"
        lines.extend((f"  - graph: {reference}", f"    sourceId: {skill_id}",
                      f"    baseSeconds: {runtime[1] / 1000:g}"))
        tags = spec.get("tags", {}).get(str(skill_id), [])
        lines.append("    tags:" if tags else "    tags: []")
        lines.extend(f"    - {tag}" for tag in tags)
    lines.append("  eventRules:")
    for event in spec.get("events", []):
        lines.extend(("  - emitterGraph: {fileID: 0}",
                      f"    emitterSourceId: {event['emitterSourceId']}",
                      f"    eventUid: {event['eventUid']}",
                      f"    amountSeconds: {event['amountSeconds']}",
                      f"    excludeSourceId: {event['excludeSourceId']}", "    requiredTags:"))
        lines.extend(f"    - {tag}" for tag in event["requiredTags"])
    args.output.write_text("\n".join(lines) + "\n", encoding="utf-8")
    output_meta.write_text(
        "fileFormatVersion: 2\n"
        f"guid: {spec.get('assetGuid') or uuid.uuid4().hex}\n"
        "NativeFormatImporter:\n"
        "  externalObjects: {}\n"
        "  mainObjectFileID: 11400000\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n", encoding="utf-8")
    print(f"新增冷却配置：{len(ids)} 招，其中现有技能图 {len(existing)} 招")


if __name__ == "__main__":
    main()
