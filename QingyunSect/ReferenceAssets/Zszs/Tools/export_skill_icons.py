"""Export the sprites named by the H5 martial book and combat skill tables.

Run after export_skill_progression.py. PNGs shared by multiple rows are exported once.
"""
import argparse
import json
from collections import defaultdict
from pathlib import Path

from export_models import DEFAULT_PACKAGE, LIB, Library

# The 1.3 table names this skill sprite, but the archive only contains the owner's portrait.
PORTRAIT_FALLBACKS = {'206260': 'mon_jinlianyt_001'}


def export(package, art):
    text = (art / 'skill-tables.js').read_text(encoding='utf8')
    tables = json.loads(text.removeprefix('window.qingyunSkillTables = ').rstrip(';\r\n'))
    refs = set()
    for table_name in ('kungfu_info', 'skill_info'):
        table = tables[table_name]
        column = table['columns'].index('icon')
        refs.update(str(row[column]) for row in table['rows'] if row[column])

    db = Library(package)
    roots = ('resourcesab/ui_new/uiimage/icon/skill', 'resourcesab/ui_new/uiimage/icon/pet/skill')
    by_name = defaultdict(list)
    for root in roots:
        for bundle in sorted(db.items):
            if bundle != root + '.ab' and not bundle.startswith(root + '/'):
                continue
            folder = Path(bundle).with_suffix('').as_posix()[len(root):].strip('/')
            for obj in db.load(bundle).values():
                if obj.type.name == 'Sprite':
                    by_name[obj.peek_name().lower()].append((folder, bundle, obj))

    legacy = json.loads((art / 'interface-source.json').read_text(encoding='utf8'))['sprites']
    output = art / 'skill-icons'
    output.mkdir(exist_ok=True)
    saved = {}
    registry = {}
    missing = []
    for ref in sorted(refs):
        folder, _, name = ref.lower().rpartition('/')
        matches = by_name.get(name, [])
        exact = [entry for entry in matches if entry[0] == folder]
        candidates = exact or (matches if not folder else [])
        portrait = PORTRAIT_FALLBACKS.get(ref)
        if not candidates and portrait:
            bundle = 'resourcesab/ui_new/uiimage/icon/monsterhead.ab'
            candidates = [('monsterhead', bundle, obj) for obj in db.load(bundle).values()
                          if obj.type.name == 'Sprite' and obj.peek_name() == portrait]
            name = portrait
        if len(candidates) != 1:
            missing.append(ref)
            continue
        _, bundle, sprite = candidates[0]
        key = (bundle, sprite.path_id)
        if key not in saved:
            origin = legacy.get(name, {})
            if origin.get('bundle') == bundle and origin.get('pathId') == str(sprite.path_id):
                dest = art / (name + '.png')
            else:
                # Keep equal basenames from different bundles distinct.
                dest = output / Path(bundle).stem / (name + '.png')
            dest.parent.mkdir(parents=True, exist_ok=True)
            if dest.is_relative_to(output) or not dest.exists():
                sprite.read().image.save(dest)
            saved[key] = {'file': 'battle-art/' + dest.relative_to(art).as_posix(),
                          'bundle': bundle, 'pathId': str(sprite.path_id)}
        registry[ref] = saved[key]
        if bundle.endswith('/monsterhead.ab'):
            registry[ref] = dict(saved[key], fallback='monsterPortrait')

    lines = [json.dumps(ref) + ':' + json.dumps(record, separators=(',', ':'))
             for ref, record in registry.items()]
    (art / 'skill-icons.js').write_text('window.qingyunSkillIcons = {\n' + ',\n'.join(lines) + '\n};\n',
                                       encoding='utf8')
    print(f'{len(saved)} distinct sprites, {len(registry)} icon keys. Unresolved: {", ".join(missing)}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--package', type=Path, default=DEFAULT_PACKAGE)
    parser.add_argument('--art', type=Path, default=LIB.parents[1] / 'LoginDemo/battle-art')
    args = parser.parse_args()
    export(args.package, args.art)
