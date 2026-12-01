"""Export the three H5 companions as GLB models with skeletal animation."""
import base64
import argparse
from io import BytesIO
import zlib
from pathlib import Path

import numpy as np
from PIL import Image
from UnityPy.helpers.MeshHelper import MeshHandler

from animation_curves import read_curves
from export_models import DEFAULT_PACKAGE, GLB, Library, gltf_trs, trs

OUTPUT = Path(__file__).resolve().parents[3] / 'LoginDemo' / 'battle-art'
PETS = {'adept': 'pet_yyxm_01', 'blade': 'pet_xylh_01', 'ward': 'pet_qxql_01'}


def encoded(data):
    return base64.b64encode(data).decode('ascii')


def export_skin(db, pet):
    bundle = f'resourcesab/prefabs/charactor/pet/{pet}.ab'
    objects = db.load(bundle)
    renderer = next(r for o in objects.values() if o.type.name == 'SkinnedMeshRenderer'
                    for r in [o.read()] if r.m_Mesh.read().m_Name == pet + '_lod2'
                    and 'yise' not in r.m_Materials[0].read().m_Name)
    root = renderer.m_Bones[0].read()
    while root.m_GameObject.read().m_Name != 'root':
        root = root.m_Father.read()
    paths, transforms, indices = [], [], {}
    glb = GLB()
    model = glb.j

    def visit(node, path, parent):
        index = len(paths)
        indices[node.object_reader.path_id] = index
        paths.append(path)
        transforms.append(trs(node))
        local = gltf_trs(transforms[-1])
        model['nodes'].append(dict(name=path.rsplit('/', 1)[-1], translation=local[:3].tolist(),
                                   rotation=local[3:7].tolist(), scale=local[7:].tolist()))
        if parent >= 0:
            model['nodes'][parent].setdefault('children', []).append(index)
        else:
            model['scenes'][0]['nodes'].append(index)
        for child in node.m_Children:
            t = child.read()
            visit(t, path + '/' + t.m_GameObject.read().m_Name, index)

    visit(root, 'root', -1)
    # Bindings are relative to the Animator. Some LODs omit animated secondary bones.
    lookup = {zlib.crc32(path.encode()): i for i, path in enumerate(paths)}
    rest = np.array(transforms)
    mesh = renderer.m_Mesh.read()
    h = MeshHandler(mesh)
    h.process()
    positions = np.array(h.m_Vertices, dtype='<f4')
    positions[:, 0] *= -1
    uv = np.array(h.m_UV0, dtype='<f4')
    uv[:, 1] = 1 - uv[:, 1]
    joints = np.array(h.m_BoneIndices, dtype='<u2')
    weights = np.array(h.m_BoneWeights, dtype='<f4')
    joints = np.pad(joints, ((0, 0), (0, 4 - joints.shape[1])))
    weights = np.pad(weights, ((0, 0), (0, 4 - weights.shape[1])))
    weights /= np.maximum(1e-8, weights.sum(axis=1, keepdims=True))
    bones = [indices[b.path_id] for b in renderer.m_Bones]
    bind = np.array([[[getattr(m, f'e{i}{j}') for j in range(4)] for i in range(4)] for m in mesh.m_BindPose])
    material = renderer.m_Materials[0].read()
    texture = dict(material.m_SavedProperties.m_TexEnvs)['_BaseMap'].m_Texture
    image = db.resolve(bundle, texture)[1].read().image.convert('RGBA')
    image.thumbnail((384, 384), Image.Resampling.LANCZOS)
    buf = BytesIO()
    image.save(buf, format='PNG', optimize=True)
    model['images'] = [dict(mimeType='image/png', bufferView=glb.view(buf.getvalue()))]
    model['textures'] = [dict(source=0)]
    model['materials'] = [dict(pbrMetallicRoughness=dict(baseColorTexture=dict(index=0), metallicFactor=0),
                               extensions={'KHR_materials_unlit': {}}, doubleSided=True, alphaMode='MASK', alphaCutoff=.1)]
    triangles, = h.get_triangles()
    indices = np.asarray(triangles, dtype='<u2').reshape(-1, 3)[:, [0, 2, 1]].ravel()
    attributes = dict(POSITION=glb.accessor(positions, 'VEC3', True), TEXCOORD_0=glb.accessor(uv, 'VEC2'),
                      JOINTS_0=glb.accessor(joints, 'VEC4'), WEIGHTS_0=glb.accessor(weights, 'VEC4'))
    reflect = np.diag([-1, 1, 1, 1])
    inverse_bind = (reflect @ bind @ reflect).transpose(0, 2, 1).reshape(-1, 16).astype('<f4')
    model['skins'] = [dict(joints=bones, inverseBindMatrices=glb.accessor(inverse_bind, 'MAT4'))]
    model['meshes'] = [dict(primitives=[dict(attributes=attributes, indices=glb.accessor(indices), material=0)])]
    model['scenes'][0]['nodes'].append(len(model['nodes']))
    model['nodes'].append(dict(name=mesh.m_Name, mesh=0, skin=0))
    model['animations'] = []
    model['extras'] = dict(idle='idle')
    for obj in db.load('resourcesab/animation/pet/' + pet + '.ab').values():
        if obj.type.name != 'AnimationClip':
            continue
        name = obj.peek_name().split('@')[-1]
        if name != 'attidle' and not name.startswith('attack_01'):
            continue
        clip = obj.read_typetree()
        duration = clip['m_MuscleClip']['m_StopTime']
        times = np.linspace(0, duration, round(duration * 15) + 1)
        values = np.tile(rest, (len(times), 1, 1))
        samples = read_curves(clip, times)
        offset = 0
        matched = 0
        for binding in clip['m_ClipBindingConstant']['genericBindings']:
            start, width = {1: (0, 3), 2: (3, 4), 3: (7, 3)}[binding['attribute']]
            if binding['path'] in lookup:
                values[:, lookup[binding['path']], start:start+width] = samples[:, offset:offset+width]
                matched += 1
            offset += width
        assert matched > 5 and offset == samples.shape[1], (pet, name, matched)
        values = gltf_trs(values)
        rest_gltf = gltf_trs(rest)
        channel_times = glb.accessor(times.astype('<f4'), bounds=True)
        animation = dict(name='idle' if name == 'attidle' else 'attack', samplers=[], channels=[])
        for bone, baseline in enumerate(rest_gltf):
            for field, start, width in [('translation', 0, 3), ('rotation', 3, 4), ('scale', 7, 3)]:
                channel = values[:, bone, start:start + width]
                if np.allclose(channel, baseline[start:start + width], atol=1e-6):
                    continue
                sampler = len(animation['samplers'])
                output = glb.accessor(channel.astype('<f4'), f'VEC{width}')
                animation['samplers'].append(dict(input=channel_times, output=output, interpolation='LINEAR'))
                animation['channels'].append(dict(sampler=sampler, target=dict(node=bone, path=field)))
        model['animations'].append(animation)
    assert {c['name'] for c in model['animations']} == {'idle', 'attack'}
    return glb


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--output', type=Path, default=OUTPUT)
    output = parser.parse_args().output
    actors = output / 'actors'
    actors.mkdir(parents=True, exist_ok=True)
    db = Library(DEFAULT_PACKAGE)
    for ally, pet in PETS.items():
        heads = db.load('resourcesab/ui_new/uiimage/icon/pet/head.ab')
        head = next(o for o in heads.values() if o.type.name == 'Sprite' and o.peek_name() == pet)
        portrait = head.read().image.convert('RGBA')
        portrait.thumbnail((128, 128), Image.Resampling.LANCZOS)
        if not (portrait_file := output / ('pet-' + ally + '.webp')).exists():
            portrait.save(portrait_file, quality=90)
        binding = 'pet-' + ally
        path = actors / (binding + '.glb')
        export_skin(db, pet).write(path)
        (actors / (binding + '.glb.js')).write_text(
            f"window.localBattleGlbs ??= {{}};\nwindow.localBattleGlbs['{binding}']='{encoded(path.read_bytes())}';\n",
            encoding='utf-8')
