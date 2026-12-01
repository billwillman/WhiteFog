"""Extract texture dependencies for materials referenced by the configured effects."""
import argparse
import json
from pathlib import Path
import UnityPy

parser = argparse.ArgumentParser()
parser.add_argument("manifest", type=Path)
manifest = json.loads(parser.parse_args().manifest.read_text(encoding="utf-8-sig"))
root = Path(manifest["sourceRoot"])
project = Path.cwd().resolve()
entries = manifest["entries"]
bundles = {name for entry in entries for name in [entry["bundle"], *entry["dependencies"]]}
env = UnityPy.load(*(str(root / name) for name in sorted(bundles)))
seen = set()
for entry in entries:
    folder = (project / entry["textureFolder"]).resolve()
    if not folder.is_relative_to(project / "Assets"):
        raise ValueError(folder)
    folder.mkdir(parents=True, exist_ok=True)
    go = env.container[entry["asset"]].read()
    def visit(obj):
        for component in obj.m_Component:
            child = component.component.read()
            for transform in getattr(child, "m_Children", []):
                visit(transform.read().m_GameObject.read())
            for slot in getattr(child, "m_Materials", []):
                if not slot.path_id:
                    continue
                for _, tex in slot.read().m_SavedProperties.m_TexEnvs:
                    if not tex.m_Texture.path_id:
                        continue
                    item = tex.m_Texture.deref()
                    if item.type.name != "Texture2D":
                        continue
                    name = item.peek_name()
                    if Path(name).name != name:
                        raise ValueError(name)
                    path = folder / (name + ".png")
                    if path not in seen and not path.exists():
                        item.read().image.save(path)
                    seen.add(path)
    visit(go)
print("Referenced textures:", len(seen))
