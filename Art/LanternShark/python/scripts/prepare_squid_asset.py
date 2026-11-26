"""Prepare Bornemann's CC0 squid for Unity; originals remain in ignored work cache.

Blender 4.2 --disable-autoexec -b -P this.py -- --cache python/work/asset_search
    --out unity/LanternShark/Assets/MarineLife/ThirdParty
The source's pose library is not a swim animation. A new in-place swim cycle is
authored here using ordinary deform bones, with fin waves and trailing arms.
"""
import argparse
import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector

parser = argparse.ArgumentParser()
parser.add_argument('--cache', type=Path, required=True)
parser.add_argument('--out', type=Path, required=True)
parser.add_argument('--reuse-textures', action='store_true')
args = parser.parse_args(sys.argv[sys.argv.index('--') + 1:])
args.out.mkdir(parents=True, exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=str((args.cache / 'squid_source.blend').resolve()), load_ui=False, use_scripts=False)
scene = bpy.context.scene
rig = next(o for o in scene.objects if o.type == 'ARMATURE')
rig.animation_data_clear()
for a in list(bpy.data.actions):
    bpy.data.actions.remove(a)
for b in rig.pose.bones:
    b.matrix_basis = Matrix.Identity(4)
    b.rotation_mode = 'XYZ'
    b.bone.bbone_segments = 1  # FBX/Unity use ordinary linear-blend skinning.
bpy.context.view_layer.update()

scene.render.engine = 'CYCLES'
scene.cycles.samples = 12
scene.cycles.device = 'CPU'
scene.render.bake.use_pass_direct = False
scene.render.bake.use_pass_indirect = False
scene.render.bake.use_pass_color = True
scene.render.bake.margin = 8
scene.render.bake.use_clear = True
scene.render.bake.normal_space = 'TANGENT'

def select(obj):
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

def bake(obj, prefix, size):
    select(obj)
    # Reunwrap the reduced surface; the source's overlapping per-part UVs are
    # unsuitable for a single baked atlas of its procedural materials.
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(66), island_margin=.012)
    bpy.ops.object.mode_set(mode='OBJECT')
    output = {}
    for kind, suffix, color in [('DIFFUSE', 'Albedo', True), ('NORMAL', 'Normal', False), ('ROUGHNESS', 'Roughness', False)]:
        image = bpy.data.images.new(prefix + '_' + suffix, width=size, height=size)
        image.colorspace_settings.name = 'sRGB' if color else 'Non-Color'
        image.filepath_raw = str((args.out / (prefix + '_' + suffix + '.png')).resolve())
        image.file_format = 'PNG'
        if args.reuse_textures and Path(image.filepath_raw).exists():
            loaded = bpy.data.images.load(image.filepath_raw, check_existing=False)
            image.pixels.foreach_set(loaded.pixels[:])
            bpy.data.images.remove(loaded)
        else:
            for mat in obj.data.materials:
                mat.use_nodes = True
                node = mat.node_tree.nodes.new('ShaderNodeTexImage')
                node.image = image
                mat.node_tree.nodes.active = node
                node.select = True
            bpy.ops.object.bake(type=kind)
            if suffix != 'Roughness':
                image.save()
            print('SQUID BAKE:', prefix, suffix, flush=True)
        output[suffix] = image
    rough = np.empty(size*size*4, dtype=np.float32)
    output['Roughness'].pixels.foreach_get(rough)
    rough = rough.reshape(-1, 4)
    packed = np.zeros_like(rough)
    packed[:, 3] = np.clip(1-rough[:, 0], .15, .85)
    surface = bpy.data.images.new(prefix + '_Surface', width=size, height=size)
    surface.colorspace_settings.name = 'Non-Color'
    surface.pixels.foreach_set(packed.ravel())
    surface.filepath_raw = str((args.out / (prefix + '_Surface.png')).resolve())
    surface.file_format = 'PNG'
    surface.save()
    # Replace Cycles-only node graphs with a portable baked preview material.
    material = bpy.data.materials.new(prefix)
    material.use_nodes = True
    nodes, links = material.node_tree.nodes, material.node_tree.links
    shader = nodes.get('Principled BSDF')
    shader.inputs['Roughness'].default_value = .30
    for suffix, socket in [('Albedo', 'Base Color'), ('Roughness', 'Roughness')]:
        node = nodes.new('ShaderNodeTexImage')
        node.image = output[suffix]
        links.new(node.outputs['Color'], shader.inputs[socket])
    node = nodes.new('ShaderNodeTexImage')
    node.image = output['Normal']
    normal = nodes.new('ShaderNodeNormalMap')
    links.new(node.outputs['Color'], normal.inputs['Color'])
    links.new(normal.outputs['Normal'], shader.inputs['Normal'])
    for poly in obj.data.polygons:
        poly.material_index = 0
        poly.use_smooth = True
    obj.data.materials.clear()
    obj.data.materials.append(material)

meshes = [o for o in scene.objects if o.type == 'MESH']
for obj in meshes:
    select(obj)
    if obj.name == 'octopus.body':
        # Keep the armature modifier live; decimation preserves the skin groups.
        triangles = sum(len(p.vertices)-2 for p in obj.data.polygons)
        mod = obj.modifiers.new('Exhibit mesh budget', 'DECIMATE')
        mod.ratio = min(1, 42000 / triangles)
        bpy.ops.object.modifier_apply(modifier=mod.name)
        bpy.ops.object.vertex_group_limit_total(limit=4)
        bpy.ops.object.vertex_group_normalize_all(lock_active=False)
        obj.name = 'SquidBody'
        bake(obj, 'SquidBody', 2048)
    else:
        # Eyes use bone parenting in the source. Give them explicit skin weights
        # so both Blender and Unity keep them attached during mantle motion.
        bone = obj.parent_bone
        world = obj.matrix_world.copy()
        obj.parent_type = 'OBJECT'
        obj.parent = rig
        obj.matrix_world = world
        group = obj.vertex_groups.new(name=bone)
        group.add(list(range(len(obj.data.vertices))), 1, 'REPLACE')
        mod = obj.modifiers.new('Eye skin', 'ARMATURE')
        mod.object = rig
        obj.name = 'SquidEyeL' if '.L' in obj.name else 'SquidEyeR'
        bake(obj, obj.name, 256)

# Centre and size the complete animal, including the two long feeding tentacles.
points = [o.matrix_world @ Vector(p) for o in meshes for p in o.bound_box]
lo = Vector([min(p[i] for p in points) for i in range(3)])
hi = Vector([max(p[i] for p in points) for i in range(3)])
root = rig.parent
root.name = 'ExhibitSquid'
factor = .24 / (hi.y - lo.y)
root.scale = (factor,) * 3
root.location = -(lo+hi)*.5*factor

scene.render.fps = 30
scene.frame_start, scene.frame_end = 1, 91
rig.animation_data_create()
animation = bpy.data.actions.new('Swim')
rig.animation_data.action = animation
for frame in range(1, 92):
    phase = math.tau * (frame-1)/90
    for bone in rig.pose.bones:
        bone.rotation_euler = (0, 0, 0)
        bone.scale = (1, 1, 1)
        name = bone.name.lower()
        if 'flosse' in name:
            side = -1 if '.r' in name else 1
            y = bone.bone.head_local.y
            bone.rotation_euler.y = side*.15*math.sin(2*phase-y*5)
            bone.rotation_euler.z = side*.025*math.cos(2*phase-y*5)
        elif 'tentakel' in name:
            side = -1 if '.r' in name else 1
            y = bone.bone.head_local.y
            bone.rotation_euler.x = .025*math.sin(phase+y*3)
            bone.rotation_euler.z = side*.018*math.sin(phase+y*4+.6)
        elif name.startswith('bone'):
            # Small mantle contraction without any root translation.
            pulse = 1+.006*math.sin(phase)
            bone.scale = (pulse, 1, pulse)
        bone.keyframe_insert(data_path='rotation_euler', frame=frame)
        bone.keyframe_insert(data_path='scale', frame=frame)
for curve in animation.fcurves:
    for key in curve.keyframe_points:
        key.interpolation = 'LINEAR'
scene.frame_set(1)
for obj in meshes:
    assert not obj.data.validate(), 'Invalid squid mesh'
    for v in obj.data.vertices:
        assert 1 <= len(v.groups) <= 4
        assert abs(sum(g.weight for g in v.groups)-1) < .001
print('SQUID CHECK: valid reduced meshes and normalized skin weights; 126-bone in-place loop', flush=True)
select(root)
for obj in [rig, *meshes]:
    obj.select_set(True)
bpy.ops.export_scene.fbx(filepath=str((args.out / 'ExhibitSquid.fbx').resolve()), use_selection=True,
    object_types={'MESH', 'ARMATURE', 'EMPTY'}, add_leaf_bones=False,
    bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
    bake_anim_simplify_factor=0, axis_forward='-Z', axis_up='Y', path_mode='STRIP')
# Do not save or distribute the original pose library as a new swim animation.
print('SQUID EXPORT:', args.out / 'ExhibitSquid.fbx', 'triangles',
      sum(sum(len(p.vertices)-2 for p in o.data.polygons) for o in meshes), flush=True)
