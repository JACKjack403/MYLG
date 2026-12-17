"""Load the exported file in a fresh scene, exercise each morph, render two frames."""
from pathlib import Path
import sys
import bpy
import numpy as np
from mathutils import Vector

live = Path(__file__).resolve().parents[1]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=str(live / ('diagnostics/Avatar-A.fbx' if '--stage' in sys.argv else 'Assets/OCLive/Avatar.fbx')), colors_type='LINEAR')
scene = bpy.context.scene
meshes = [o for o in scene.objects if o.type == 'MESH']
face = next(o for o in meshes if o.name.startswith('01 • 面部'))
rig = face.find_armature()
locks = bpy.data.objects['EcoLocks']
assert locks.find_armature() == rig and locks.data.color_attributes
assert '頭' in rig.pose.bones and '頭' in locks.vertex_groups
print('meshes', len(meshes), 'triangles', sum(len(o.data.loop_triangles) for o in meshes))
images = {i.name.split('.')[0] for i in bpy.data.images if i.packed_file and i.size[0] > 0}
print('images', sorted(images))
assert images == {'tex19', 'tex20', 'tex22'}
keys = face.data.shape_keys.key_blocks
expected = 'あ にやり ウィンク ウィンク右 まばたき い１ う え お 上左 上右 下左 下右 困る左 困る右 怒り左 怒り右 笑い びっくり 瞳小'.split()
assert set(keys.keys()) == {'Basis', *expected}
print('default weights', [k.value for k in keys[1:]])
assert all(k.value == 0 for k in keys[1:])
for name in ('01  肩颈与锁骨', '02  珍珠白圆领内搭'):
    mesh = bpy.data.objects[name].data
    assert len(mesh.uv_layers) == 2
    values = []
    for uv in mesh.uv_layers:
        arr = np.empty((len(mesh.loops), 2), np.float32)
        uv.data.foreach_get('uv',arr.ravel())
        values.append(arr)
    for layer, actual in [('GarmentShadow',np.column_stack(values)[:,:3]),('Fill',values[1][:,1:])]:
        if layer not in mesh.color_attributes:
            assert not actual.any()
            continue
        attr = mesh.color_attributes[layer]
        ref = np.empty((len(attr.data),4),np.float32)
        attr.data.foreach_get('color',ref.ravel())
        if attr.domain == 'POINT':
            ref = ref[[l.vertex_index for l in mesh.loops]]
        assert np.allclose(actual,ref[:,:actual.shape[1]],atol=1e-5)
        print('PASS: shading',name,layer,actual.min(),actual.max())


def positions(ob):
    bpy.context.view_layer.update()
    obj = ob.evaluated_get(bpy.context.evaluated_depsgraph_get())
    points = np.empty(len(obj.data.vertices) * 3, np.float32)
    obj.data.vertices.foreach_get('co', points)
    return points.reshape(-1, 3)


for label, side in [('R', -1), ('L', 1)]:
    panel = bpy.data.objects['04  开衫衣身  ' + label]
    section = positions(panel).reshape(119, 88, 3)[30:79, 10:39]
    # Each underarm cross-section should turn away from the viewer once,
    # including during the small torso turns applied by UpperBodyFollow.
    for yaw in range(-7, 8):
        lateral = side * section[:, :, 0] + np.tan(np.radians(yaw)) * section[:, :, 1]
        slope = np.diff(lateral, axis=1)
        peaks = ((slope[:, :-1] > 0) & (slope[:, 1:] <= 0)).sum(axis=1)
        assert np.all(peaks == 1), (label, yaw, np.where(peaks != 1)[0] + 30)
    print('PASS: single cardigan edge', label, 'yaw -7 to +7 deg')


rest = positions(face)
hair = next(o for o in meshes if o.name.startswith('02 • 短发'))
hair_rest = [positions(o) for o in (hair, locks)]
for o in (hair, locks):
    for v in o.data.vertices:
        weights = [g.weight for g in v.groups if o.vertex_groups[g.group].name in rig.data.bones]
        assert abs(sum(weights)-1) < .001 and len(weights) <= 4
upper = ['Bangs','Mantle','TempleP','TempleM']
fringe = ['Fringe'+s for s in ('Center','Left','Brow','Sweep','Wisp')]
for suffix in ['Fringe'] + fringe + upper + [part+side for part in ('Back','Side','Curl','End','Nape') for side in 'PM']:
    bone = rig.pose.bones['A_'+suffix]
    bone.rotation_mode = 'XYZ'
    bone.rotation_euler.z = .1
    moved = [np.linalg.norm(positions(o)-r, axis=1).max() for o,r in zip((hair,locks),hair_rest)]
    print('motion', suffix, 'maximum displacement', max(moved))
    assert max(moved) > .001 and np.allclose(positions(face),rest)
    bone.rotation_euler.z = 0
    if suffix in fringe:
        assert bone.parent.name == 'A_Fringe'
        bone.location.x = .01
        for mesh, base in zip((hair, locks), hair_rest):
            d = np.linalg.norm(positions(mesh)-base, axis=1)
            for v in mesh.data.vertices:
                if d[v.index] > 1e-5:
                    assert any(mesh.vertex_groups[g.group].name == 'A_'+suffix for g in v.groups)
        bone.location.x = 0
    if suffix in upper:
        bone.location.x = .003
        d = np.linalg.norm(positions(hair)-hair_rest[0], axis=1)
        z = hair_rest[0][:,2]
        assert d[z >= .563].max() < 1e-6 and d[z >= .485].max() > .001
        print('Upper',suffix,'peak mm',1000*d.max(),'above 518 mm',1000*d[z >= .518].max())
        bone.location.x = 0
for name in ('左目','右目'):
    bone = rig.pose.bones[name]
    bone.rotation_mode = 'XYZ'
    bone.rotation_euler.y = .12
    shift = np.linalg.norm(positions(face)-rest,axis=1)
    assert (shift > .0001).sum() >= 80 and np.max(shift) < .006
    bone.rotation_euler.y = 0
assert all(np.allclose(positions(o),r) for o,r in zip((hair,locks),hair_rest))
for suffix in ('Collar','Strap','SleeveL','SleeveR','CuffL','CuffR'):
    bone = rig.pose.bones['A_'+suffix]
    targets = [m for m in meshes if bone.name in m.vertex_groups]
    assert targets
    for m in targets:
        base = positions(m)
        bone.location.x = .001
        travel = np.linalg.norm(positions(m)-base,axis=1).max()
        assert .00001 < travel < .00101,(suffix,m.name,travel)
        bone.location.x = 0
        assert np.allclose(positions(m),base)
        assert all(len([w for w in v.groups if w.weight>0])<=4 for v in m.data.vertices)
    print('PASS cloth',suffix,len(targets))
for name in expected:
    keys[name].value = 1
    change = np.linalg.norm(positions(face) - rest, axis=1)
    count = int((change > 1e-6).sum())
    print(name, 'moved vertices', count, 'mean x', rest[change > 1e-6, 0].mean())
    assert count > 0 and np.isfinite(change).all()
    keys[name].value = 0
assert np.allclose(positions(face), rest)
cam = bpy.data.objects.new('Preview', bpy.data.cameras.new('Camera'))
scene.collection.objects.link(cam)
scene.camera = cam
cam.data.type = 'ORTHO'
cam.data.ortho_scale = .96
cam.location = (0, -2, .35)
cam.rotation_euler = (Vector((0, 0, .35)) - cam.location).to_track_quat('-Z', 'Y').to_euler()
scene.world = bpy.data.worlds.new('Soft')
scene.world.use_nodes = True
background = scene.world.node_tree.nodes.get('Background')
background.inputs[0].default_value = (.76, .85, 1, 1)
background.inputs[1].default_value = 1.1
# Approximate the Unity Silk shader from the imported color layer.
tree = locks.active_material.node_tree
tree.nodes.clear()
emit = tree.nodes.new('ShaderNodeEmission')
attr = tree.nodes.new('ShaderNodeVertexColor')
attr.layer_name = locks.data.color_attributes[0].name
tree.links.new(attr.outputs[0], emit.inputs[0])
tree.links.new(emit.outputs[0], tree.nodes.new('ShaderNodeOutputMaterial').inputs['Surface'])
for mat in face.data.materials:
    if mat.node_tree:
        shader = next((n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)
        if shader:
            tree = mat.node_tree
            color = shader.inputs['Base Color'].links[0].from_node
            emission = tree.nodes.new('ShaderNodeEmission')
            tree.links.new(color.outputs[0], emission.inputs[0])
            surface = emission.outputs[0]
            if mat.name[:2] in {'01','02','03','06','09'}:
                test = tree.nodes.new('ShaderNodeMath')
                test.operation = 'GREATER_THAN'
                tree.links.new(color.outputs[1], test.inputs[0])
                test.inputs[1].default_value = .42
                mix = tree.nodes.new('ShaderNodeMixShader')
                tree.links.new(test.outputs[0], mix.inputs[0])
                tree.links.new(tree.nodes.new('ShaderNodeBsdfTransparent').outputs[0], mix.inputs[1])
                tree.links.new(surface, mix.inputs[2])
                surface = mix.outputs[0]
            tree.links.new(surface, next(n for n in tree.nodes if n.type=='OUTPUT_MATERIAL').inputs[0])
scene.render.engine = 'CYCLES'
scene.cycles.samples = 6
scene.cycles.max_bounces = 1
scene.cycles.transparent_max_bounces = 16
scene.render.resolution_x = 960
scene.render.resolution_y = 540
scene.render.resolution_percentage = 100
scene.view_settings.view_transform = 'Standard'
for tag in ['neutral', 'wink']:
    if tag == 'wink':
        old = positions(locks)
        rig.pose.bones['頭'].rotation_mode = 'XYZ'
        rig.pose.bones['頭'].rotation_euler.y = .21
        keys['ウィンク'].value = 1
        keys['あ'].value = .65
        keys['にやり'].value = .3
        assert not np.allclose(old, positions(locks))
    scene.render.filepath = str(live / (tag + '.png'))
    bpy.ops.render.render(write_still=True)
print('PASS: FBX textures, bones, deformations and neutral reset')
