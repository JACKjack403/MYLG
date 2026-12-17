"""Package the same FBX for the standalone OpenGL/OBS diagnostic viewer."""
from pathlib import Path
import struct
import bpy
import numpy as np

root = Path(__file__).resolve().parents[1]
dest = root / 'Build' / 'Preview'
dest.mkdir(parents=True, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=str(root/'Assets/OCLive/Avatar.fbx'), colors_type='LINEAR')
rig = next(o for o in bpy.context.scene.objects if o.type == 'ARMATURE')
head = rig.data.bones['頭']
names = {head.name, *(b.name for b in head.children_recursive)}
for image in bpy.data.images:
    (dest / (image.name.split('.')[0] + '.png')).write_bytes(image.packed_file.data)


def rgb(x):
    return np.where(x < .00313, 12.92*x, 1.055*np.maximum(x,0)**(1/2.4)-.055)


def coords(data):
    a = np.empty((len(data), 3), 'f')
    data.foreach_get('co', a.ravel())
    return a


with (dest / 'model.bin').open('wb') as out:
    out.write(struct.pack('<3f', *(rig.matrix_world @ head.head_local)))
    for ob in bpy.context.scene.objects:
        if ob.type != 'MESH':
            continue
        m = ob.data
        world = np.array(ob.matrix_world, 'f')
        v = coords(m.vertices) @ world[:3,:3].T + world[:3,3]
        ids = {g.index for g in ob.vertex_groups if g.name in names}
        follow = sum(g.weight for p in m.vertices for g in p.groups if g.group in ids) > len(v)/2
        tri = np.array([t.loops[:] for t in m.loop_triangles])
        slots = np.array([t.material_index for t in m.loop_triangles])
        vi = np.array([p.vertex_index for p in m.loops])
        uv = np.zeros((len(vi),2),'f')
        if m.uv_layers:
            m.uv_layers[0].data.foreach_get('uv', uv.ravel())
        col = None
        if ob.name.startswith('EcoLocks'):
            attr = m.color_attributes[0]
            c = np.empty((len(attr.data),4),'f')
            attr.data.foreach_get('color',c.ravel())
            col = rgb(c[vi if attr.domain=='POINT' else np.arange(len(vi)),:3])
        normals = np.array([p.normal[:] for p in m.vertices]) @ np.linalg.inv(world[:3,:3])
        normals /= np.maximum(np.linalg.norm(normals,axis=1,keepdims=True),1e-8)
        for i in np.unique(slots):
            mat = m.materials[i]
            shader = next(n for n in mat.node_tree.nodes if n.type=='BSDF_PRINCIPLED')
            base = shader.inputs['Base Color']
            if shader.inputs['Alpha'].default_value == 0 and not shader.inputs['Alpha'].is_linked:
                continue
            tex = int(base.links[0].from_node.image.name[3:5]) if base.is_linked else 0
            ix = tri[slots == i].reshape(-1)
            points = vi[ix]
            rgbv = np.ones((len(ix),3),'f')
            if col is not None:
                rgbv[:] = col[ix]
            elif not tex:
                rgbv[:] = rgb(np.array(base.default_value[:3]))
                light = normals[points] @ np.array([-.32,-.65,.65])
                rgbv *= (.84 + .16*np.maximum(0,light))[:,None]
            data = np.column_stack([uv[ix],rgbv,v[points]]).astype('<f')
            mask = mat.name[:2] in {'01','02','03','06','09'}
            out.write(struct.pack('<ii???',len(ix),tex,mask,follow,bool(m.shape_keys)))
            out.write(data.tobytes())
            if m.shape_keys:
                keys = m.shape_keys.key_blocks
                for name in ('ウィンク','ウィンク右','あ','にやり'):
                    diff = (coords(keys[name].data)-coords(keys[0].data)) @ world[:3,:3].T
                    out.write(diff[points].astype('<f').tobytes())
    out.write(struct.pack('<i',0))
