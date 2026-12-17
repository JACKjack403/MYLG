"""Run only in a disposable background Blender process. Never save the blend."""
from pathlib import Path
import sys
import bpy
import numpy as np

live = Path(__file__).resolve().parents[1]
source = live.parent / 'OC-study/Cardigan/HairChoice/A-Original.blend'
dest = live / ('diagnostics/Avatar-A.fbx' if '--stage' in sys.argv else 'Assets/OCLive/Avatar.fbx')
if not bpy.app.background or not source.is_file() or dest.exists():
    raise RuntimeError('Requires background Blender, A-Original.blend and an unused Avatar.fbx path.')
bpy.ops.wm.open_mainfile(filepath=str(source), load_ui=False)
scene = bpy.context.scene
rig = next(o for o in scene.objects if o.type == 'ARMATURE')
keep = set('あ にやり ウィンク ウィンク右 まばたき い１ う え お 上左 上右 下左 下右 困る左 困る右 怒り左 怒り右 笑い びっくり 瞳小'.split())


def visible(collection):
    if collection.hide_render:
        return
    for ob in collection.objects:
        if ob.type == 'MESH' and not ob.hide_render and not ob.name.startswith('Ink'):
            yield ob
    for child in collection.children:
        yield from visible(child)


def coords(points):
    data = np.empty(3 * len(points), dtype=np.float32)
    points.foreach_get('co', data)
    return data


def simplify(ob):
    # Preserve the authored neutral mix (including chin and hair). Rebuild
    # the facial deltas. Drivers are Blender-only and never exported.
    if not ob.data.shape_keys:
        return
    if ob.data.users > 1:
        ob.data = ob.data.copy()
    keys = ob.data.shape_keys.key_blocks
    deltas = {k.name: coords(k.data) - coords(k.relative_key.data)
              for k in keys if k.name in keep}
    mixed = coords(ob.shape_key_add(name='EcoNeutral', from_mix=True).data)
    ob.shape_key_clear()
    ob.data.vertices.foreach_set('co', mixed)
    ob.data.update()
    if deltas:
        ob.shape_key_add(name='Basis', from_mix=False)
        for name, delta in deltas.items():
            k = ob.shape_key_add(name=name, from_mix=False)
            k.value = 0.0
            k.data.foreach_set('co', mixed + delta)
        ob.data.update()


def round_cardigan_side(ob):
    """Remove the second visible ridge in the A cardigan's underarm folds."""
    mesh = ob.data
    # knit.py builds horizontal rows running from the placket to centre back.
    if len(mesh.vertices) != 119 * 88:
        raise RuntimeError('Unexpected A-Original cardigan topology')
    points = coords(mesh.vertices).reshape(119, 88, 3)

    def fade(t):
        t = np.clip(t, 0., 1.)
        return t*t*(3.-2.*t)

    row, col = np.ogrid[:119, :88]
    weight = (fade((row-10)/19) * fade((102-row)/20) *
              fade((col-6)/11) * fade((52-col)/14))
    # Smooth across the folds in the horizontal plane. Restore the original
    # width per row so the curved side still covers the upper sleeve.
    k = np.arange(88)
    kernel = np.exp(-.5 * ((k[:, None]-k) / 5.2)**2)
    kernel /= kernel.sum(axis=1, keepdims=True)
    xy = points[:, :, :2]
    curve = kernel @ xy
    side = np.sign(xy[56, 20, 0])
    width = (side * xy[:, :, 0]).max(axis=1)
    curve[:, :, 0] += side * (width - (side * curve[:, :, 0]).max(axis=1))[:, None]
    xy += weight[:, :, None] * (curve - xy)
    mesh.vertices.foreach_set('co', points.ravel())
    mesh.update()


def fringe_sections(mesh):
    """Find the four free ends on both the hair surface and its blue accents."""
    # The centre, brow and swept tips share a clump at the parting. Cut
    # only the traversal at their junctions, never the mesh itself.
    clumps = mesh.attributes['Clump'].data
    free = set()
    for v in mesh.vertices:
        x, _, z = v.co
        if round(clumps[v.index].value) in (2, 12) and (
                z < .450 or abs(x) > .046 or (z < .462 and x < -.010)):
            free.add(v.index)
    edges = [[] for _ in mesh.vertices]
    for e in mesh.edges:
        a, b = e.vertices
        edges[a].append(b)
        edges[b].append(a)
    sections = {}
    while free:
        pending = [free.pop()]
        strip = []
        while pending:
            i = pending.pop()
            strip.append(i)
            for j in edges[i]:
                if j in free:
                    free.remove(j)
                    pending.append(j)
        tip = min(mesh.vertices[i].co.z for i in strip)
        outer = max(mesh.vertices[i].co.x for i in strip)
        if tip < .400:
            name = 'Center'
        elif outer < -.046:
            name = 'Left'
        elif outer > .110:
            name = 'Sweep'
        elif tip < .440:
            name = 'Brow'
        else:
            continue
        sections.update(dict.fromkeys(strip, name))
    if set(sections.values()) != {'Center','Left','Sweep','Brow'}:
        raise RuntimeError('Unexpected A-Original fringe topology')
    return sections


def rig_hair(main, locks):
    """Add secondary bones only in the disposable FBX copy. P/M are +/- X."""
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode='EDIT')
    bones = rig.data.edit_bones

    def joint(name, x, y, z, parent='頭'):
        bone = bones.new('A_' + name)
        bone.head = (x, y, z)
        bone.tail = (x, y, z + .024)
        bone.parent = bones[parent]

    # Preserve rest weights. Each helper inherits the exact parent it replaces.
    joint('Collar', 0, -.090, .245, '上半身2')
    joint('Strap', .102, -.079, .272, '上半身2')
    for label, sign, arm in [('L',1,'左'), ('R',-1,'右')]:
        joint('Sleeve'+label, sign*.165, 0, .217, arm+'腕')
        joint('Cuff'+label, sign*.36, 0, .060, arm+'ひじ')
    joint('Fringe', 0, -.112, .515)
    for section in ('Center','Left','Brow','Sweep','Wisp'):
        joint('Fringe'+section, 0, -.112, .515, 'A_Fringe')
    joint('Bangs', 0, -.083, .555)
    joint('Mantle', 0, .059, .557)
    for side, s in [('P', 1), ('M', -1)]:
        joint('Temple'+side, s*.055, -.016, .557)
        joint('Curl'+side, s*.098, -.048, .410)
        joint('End'+side, s*.076, -.052, .347, 'A_Curl'+side)
        joint('Side'+side, s*.105, -.012, .434)
        joint('Nape'+side, s*.070, .046, .397)
        joint('Back'+side, s*.067, .074, .473)
    bpy.ops.object.mode_set(mode='OBJECT')
    rig.select_set(False)

    def fade(t):
        t = max(0., min(1., t))
        return t*t*(3-2*t)

    def assign(ob, i, weights):
        for name, weight in weights.items():
            if weight > 0:
                group = ob.vertex_groups.get(name) or ob.vertex_groups.new(name=name)
                group.add([i], weight, 'REPLACE')

    def cloth(ob, parent, name, influence):
        source = ob.vertex_groups.get(parent)
        if not source:
            return
        aux = ob.vertex_groups.new(name='A_'+name)
        for v in ob.data.vertices:
            w = next((g.weight for g in v.groups if g.group == source.index), 0)
            fraction = .96 * influence(*(ob.matrix_world @ v.co))
            if w * fraction > .00001:
                source.add([v.index],w*(1-fraction),'REPLACE')
                aux.add([v.index],w*fraction,'REPLACE')

    for ob in objects:
        if ob.name.startswith(('03  圆领包边','圆领明线')):
            cloth(ob,'上半身2','Collar',lambda x,y,z:fade((-y-.025)/.07))
        elif any(word in ob.name for word in ('肩带','鞍缝线','银调节环','皮革压线','回折尾线')):
            cloth(ob,'上半身2','Strap',lambda x,y,z:fade((.30-z)/.085)*fade((z-.04)/.085))
        elif ob.name.startswith(('06  落肩袖','07  袖口','袖口收边')):
            side = ob.name[-1]
            arm = '左' if side == 'L' else '右'
            cloth(ob,arm+'腕','Sleeve'+side,lambda x,y,z:fade((abs(x)-.10)/.07))
            cloth(ob,arm+'ひじ','Cuff'+side,lambda x,y,z:fade((abs(x)-.23)/.10))
    # Painted blue accents and their underlying strands use identical weights.
    main.vertex_groups.clear()
    clumps = main.data.attributes['Clump'].data
    sections = fringe_sections(main.data)
    for v in main.data.vertices:
        k = round(clumps[v.index].value)
        x, y, z = v.co
        side = 'P' if x > 0 else 'M'
        if k in (4, 5, 8, 10):
            a = fade((.422-z)/.060)
            b = fade((.371-z)/.064)
            weights = {'A_Curl'+side: a-b, 'A_End'+side: b}
        elif k in (2, 12, 22, 27, 36, 40):
            # Keep the old parent influence when the individual springs
            # are disabled. Blend each free end back into its shared root.
            w = fade((.518-z)/.108)
            section = {22:'Left', 40:'Left', 27:'Sweep', 36:'Brow'}.get(k, sections.get(v.index))
            weights = {'A_Fringe': w}
            if section:
                # The long tip curves diagonally across the face. Following
                # its arc keeps the bend gradual all the way to the point.
                if section == 'Center':
                    arc = .462-z + .36*(x+.022)
                    share = w * min(1., max(0., arc/.086))**1.25
                else:
                    blend = {'Left': (-x-.046)/.052, 'Brow': (x-.014)/.063,
                             'Sweep': (x-.046)/.070}[section]
                    share = w * fade(blend)
                weights['A_Fringe'] -= share
                weights['A_Fringe'+section] = share
        elif k in (6, 7, 13, 14, 18, 24, 28, 29, 44, 49):
            weights = {'A_Side'+side: fade((.448-z)/.108)}
        else:
            a = fade((.485-z)/.135)*fade((y+.019)/.070)
            right = fade((x+.045)/.090)
            weights = {'A_BackP': a*right, 'A_BackM': a*(1-right)}
        # Split only the rigid share. A disabled upper layer then follows
        # the head exactly, with the original eleven spring weights intact.
        rigid = 1 - sum(weights.values())
        upper = None
        if k in (2, 12, 22, 27, 36, 40, 50, 51, 52, 53, 55, 56):
            upper = 'A_Bangs'
            outer = fade((-y-.060)/.035)
        elif k in (15, 16, 23, 32, 6, 7, 13, 44):
            upper = 'A_Temple'+side
            outer = fade((abs(x)-.045)/.046)
        elif k in (1, 19, 21, 26, 33):
            upper = 'A_Mantle'
            outer = fade((y-.010)/.064)
        if upper:
            share = rigid * outer * fade((.562-z)/.052) * fade((z-.415)/.064)
            weights[upper] = share
            rigid -= share
        weights['頭'] = rigid
        assign(main, v.index, weights)
    for ob in locks:
        index = int(ob.name[:2])
        side = 'P' if index in (2, 4, 6, 8, 10) else 'M'
        if index in (3, 4, 9, 10):
            name = 'Nape'+side
        elif index in (1, 2, 12):
            name = 'Side'+side
        elif index == 11:
            name = 'FringeWisp'
        else:
            name = 'Back'+side
        length = ob.data.uv_layers['Length'].data
        ob.vertex_groups['頭'].remove(range(len(ob.data.vertices)))
        for loop in ob.data.loops:
            t = fade((length[loop.index].uv.y-.06)/.85)
            if index in (5, 6, 7, 8, 11):
                t *= .44
            assign(ob, loop.vertex_index, {'頭': 1-t, 'A_'+name: t})


def pack_fit_layers(ob):
    # Unity imports one vertex color set. Keep Tone in COLOR and store the
    # original linear shadow RGB and warm fill strength in two unused UVs.
    mesh = ob.data
    if mesh.uv_layers or mesh.color_attributes[0].name != 'Tone':
        raise RuntimeError('Unexpected layer layout: ' + ob.name)
    layers = mesh.color_attributes
    data = np.zeros((len(mesh.vertices), 4), dtype=np.float32)
    layers['GarmentShadow'].data.foreach_get('color', data.ravel())
    data[:, 3] = 0
    if 'Fill' in layers:
        fill = np.empty_like(data)
        layers['Fill'].data.foreach_get('color', fill.ravel())
        data[:, 3] = fill[:, 0]
    indices = np.empty(len(mesh.loops), dtype=np.int32)
    mesh.loops.foreach_get('vertex_index', indices)
    for offset, name in ((0,'ShadowRG'), (2,'ShadowB_Fill')):
        uv = mesh.uv_layers.new(name=name, do_init=False)
        uv.data.foreach_set('uv', data[indices,offset:offset+2].ravel())
    mesh.update()


def fbx_material(mat):
    # FBX cannot read the custom emission graphs. Translate the source
    # textures, alpha masks and representative fabric colors in memory.
    tree = mat.node_tree
    if not tree:
        return
    nodes = tree.nodes
    image = next((n.image for n in nodes if n.type == 'TEX_IMAGE' and n.image), None)
    transparent = any(n.type == 'BSDF_TRANSPARENT' for n in nodes)
    color = next((tuple(n.inputs[0].default_value) for n in nodes
                  if n.type == 'EMISSION' and not n.inputs[0].is_linked), None)
    if not color:
        color = next((tuple(n.color_ramp.evaluate(.68)) for n in nodes
                      if n.type == 'VALTORGB'), (1, 1, 1, 1))
    nodes.clear()
    out = nodes.new('ShaderNodeOutputMaterial')
    surface = nodes.new('ShaderNodeBsdfPrincipled')
    tree.links.new(surface.outputs[0], out.inputs['Surface'])
    surface.inputs['Base Color'].default_value = (1, 1, 1, 1) if image else color
    if image:
        tex = nodes.new('ShaderNodeTexImage')
        tex.image = image
        tree.links.new(tex.outputs['Color'], surface.inputs['Base Color'])
        if transparent:
            tree.links.new(tex.outputs['Alpha'], surface.inputs['Alpha'])
    elif transparent:
        surface.inputs['Alpha'].default_value = 0


objects = list(dict.fromkeys(visible(scene.collection)))
face = next(o for o in objects if o.name.startswith('01 • 面部'))
if not keep.issubset(face.data.shape_keys.key_blocks.keys()):
    raise RuntimeError('Unexpected face shape keys')
bpy.context.view_layer.update()
# Read the driven ear mix before removing its driver target on the face.
for ob in sorted(objects, key=lambda item: item == face):
    simplify(ob)
    if ob.name.startswith('04  开衫衣身  '):
        round_cardigan_side(ob)
    if 'GarmentShadow' in ob.data.color_attributes:
        pack_fit_layers(ob)
    if ob.name.startswith('03  圆领包边'):
        # The binding is an open strip of ten rings (see knit.py). Provide
        # seam distance so the fine line follows the opening, even edge-on.
        mesh = ob.data
        if mesh.uv_layers or len(mesh.vertices) != 10*176:
            raise RuntimeError('Unexpected A-Original collar topology')
        trim = mesh.uv_layers.new(name='Collar', do_init=False)
        for loop in mesh.loops:
            trim.data[loop.index].uv = ((loop.vertex_index//176)/9., 0)
for collection in bpy.data.collections:
    collection.hide_viewport = False
    collection.hide_select = False
bpy.context.view_layer.update()
bpy.ops.object.select_all(action='DESELECT')
for ob in objects + [rig]:
    ob.hide_viewport = ob.hide_select = False
    ob.hide_set(False)
bpy.context.view_layer.update()
bpy.ops.object.select_all(action='DESELECT')
locks = [o for o in objects if o.data.color_attributes.get('Silk') is not None
         and any(c.name.startswith('09 ') for c in o.users_collection)]
if not locks or any(c.name.startswith('10 ') for c in bpy.data.collections):
    raise RuntimeError('Expected the original A hair collection 09')
print('A-Original locks:', len(locks), 'vertices:', sum(len(o.data.vertices) for o in locks))
rig_hair(next(o for o in objects if o.name.startswith('02 • 短发')), locks)
for ob in locks:
    ob.select_set(True)
bpy.context.view_layer.objects.active = locks[0]
objects = [ob for ob in objects if ob not in locks]
if len(locks) > 1 and 'FINISHED' not in bpy.ops.object.join():
    raise RuntimeError('Hair join failed')
locks[0].name = locks[0].data.name = 'EcoLocks'
objects.append(locks[0])
for ob in objects + [rig]:
    ob.select_set(True)
# The source iris uses its own UV map. Keep both viewers on the same UV0.
uv = face.data.uv_layers
ice = uv['OC • Twin ice']
for poly in face.data.polygons:
    if face.data.materials[poly.material_index].name.startswith('08 '):
        for idx in poly.loop_indices:
            uv[0].data[idx].uv = ice.data[idx].uv
for mat in {slot.material for ob in objects for slot in ob.material_slots if slot.material}:
    fbx_material(mat)
bpy.context.view_layer.objects.active = rig
result = bpy.ops.export_scene.fbx(
    filepath=str(dest), use_selection=True, object_types={'MESH', 'ARMATURE'},
    use_mesh_modifiers=False, add_leaf_bones=False, bake_anim=False, colors_type='LINEAR',
    path_mode='COPY', embed_textures=True, axis_forward='-Z', axis_up='Y')
if 'FINISHED' not in result:
    raise RuntimeError('FBX export failed')
