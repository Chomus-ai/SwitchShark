"""Blender 4.2: optimise licensed public assets for the built-in Unity renderer.

--cache is the downloaded asset folder (see THIRD_PARTY_ASSETS.md); --out is
Assets/MarineLife/ThirdParty. Originals remain unmodified in the ignored cache.
Exports preserve UVs and the jellyfish rig. The barramundi swim rig is authored here.
"""
import argparse
import json
import math
import sys
from pathlib import Path

import bpy
import bmesh
from mathutils import Matrix, Vector

p = argparse.ArgumentParser()
p.add_argument('--cache', required=True)
p.add_argument('--out', required=True)
args = p.parse_args(sys.argv[sys.argv.index('--') + 1:])
cache, out = Path(args.cache), Path(args.out)
out.mkdir(parents=True, exist_ok=True)


def load(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(path))


def save_images(prefix):
    mapping = {}
    for i, image in enumerate(bpy.data.images):
        if image.type != 'IMAGE':
            continue
        image.filepath_raw = str(out / f'{prefix}_{i}.png')
        image.file_format = 'PNG'
        image.save()
        mapping[image.name] = Path(image.filepath_raw).name
    (out / f'{prefix}_textures.json').write_text(json.dumps(mapping, indent=2))


def export(name, animated=False):
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.export_scene.fbx(filepath=str(out / f'{name}.fbx'), use_selection=True,
        object_types={'MESH', 'ARMATURE', 'EMPTY'}, add_leaf_bones=False,
        bake_anim=animated, bake_anim_use_all_actions=animated,
        bake_anim_use_nla_strips=False, bake_anim_simplify_factor=0,
        axis_forward='-Z', axis_up='Y', path_mode='STRIP', embed_textures=False)
    print('PREPARED', name, sum(len(o.data.polygons) for o in bpy.context.scene.objects if o.type == 'MESH'), flush=True)


def join_static(name, triangle_budget):
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    # Bake importer hierarchy transforms before removing its empty nodes.
    for o in meshes:
        world = o.matrix_world.copy()
        o.parent = None
        o.data.transform(world)
        o.matrix_world = Matrix.Identity(4)
    for o in list(bpy.context.scene.objects):
        if o.type != 'MESH':
            bpy.data.objects.remove(o, do_unlink=True)
    bpy.ops.object.select_all(action='SELECT')
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.join()
    o = bpy.context.object
    o.name = name
    lo = Vector([min(v.co[i] for v in o.data.vertices) for i in range(3)])
    hi = Vector([max(v.co[i] for v in o.data.vertices) for i in range(3)])
    length = max(hi - lo)
    origin = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))
    for v in o.data.vertices:
        v.co = (v.co - origin) / length
    # Scans are split at UV/primitive boundaries. Weld coincident positions before
    # decimation so those boundaries do not collapse into disconnected slivers.
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=list(bm.verts), dist=0.000002)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bm.to_mesh(o.data)
    bm.free()
    triangles = sum(len(f.vertices) - 2 for f in o.data.polygons)
    if triangles > triangle_budget:
        mod = o.modifiers.new('Museum mesh budget', 'DECIMATE')
        mod.ratio = triangle_budget / triangles
        bpy.ops.object.modifier_apply(modifier=mod.name)
    for polygon in o.data.polygons:
        polygon.use_smooth = True
    return o


load(cache / 'coast_rocks_02/coast_rocks_02.gltf')
join_static('CoastRock', 22000)
save_images('CoastRock')
export('CoastRock')

load(cache / '3780c9260b7e49f0ab4582dc3f8f73dd.glb')
join_static('Sponge', 14000)
save_images('Sponge')
export('Sponge')

load(cache / 'f5aa69dbc26d493ba8090ac1c8f5c4c1.glb')
# The source includes four variants; retain the most detailed single colony.
meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
keep = max(meshes, key=lambda o: len(o.data.polygons))
for o in meshes:
    if o != keep:
        bpy.data.objects.remove(o, do_unlink=True)
join_static('DeepCoral', 18000)
export('DeepCoral')

load(cache / '38ac0d91213d447eb3366f615298ce8f.glb')
for o in list(bpy.context.scene.objects):
    if o.type == 'MESH' and o.name == 'Icosphere':
        bpy.data.objects.remove(o, do_unlink=True)  # Non-animal helper sphere.
bpy.context.scene.frame_set(0)
points = [o.matrix_world @ Vector(c) for o in bpy.context.scene.objects if o.type == 'MESH' for c in o.bound_box]
lo = Vector([min(v[i] for v in points) for i in range(3)])
hi = Vector([max(v[i] for v in points) for i in range(3)])
root = bpy.data.objects.new('CrystalJelly', None)
bpy.context.collection.objects.link(root)
for o in list(bpy.context.scene.objects):
    if o != root and o.parent is None:
        world = o.matrix_world.copy()
        o.parent = root
        o.matrix_world = world
scale = .32 / (hi.z - lo.z)
root.scale = (scale,) * 3
root.location = -Vector(((hi.x + lo.x) / 2, (hi.y + lo.y) / 2, (hi.z + lo.z) / 2)) * scale
for a in bpy.data.actions:
    a.name = 'Pulse'
bpy.context.scene.frame_start = 0
bpy.context.scene.frame_end = 200
save_images('CrystalJelly')
export('CrystalJelly', True)

load(cache / 'BarramundiFish.glb')
fish = join_static('Barramundi', 5000)
save_images('Barramundi')
# Four smoothly weighted caudal bones, keeping the head mostly steady.
armature = bpy.data.armatures.new('FishRig')
rig = bpy.data.objects.new('FishRig', armature)
bpy.context.collection.objects.link(rig)
bpy.ops.object.select_all(action='DESELECT')
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.mode_set(mode='EDIT')
centres = [-.28, .02, .20, .36]
for i, y in enumerate(centres):
    b = armature.edit_bones.new(f'fish_{i}')
    b.head = (0, y, .20)
    b.tail = (0, centres[i + 1] if i < 3 else .50, .20)
    if i:
        b.parent = armature.edit_bones[f'fish_{i-1}']
bpy.ops.object.mode_set(mode='OBJECT')
groups = [fish.vertex_groups.new(name=f'fish_{i}') for i in range(4)]
for v in fish.data.vertices:
    y = v.co.y
    if y <= centres[0]:
        groups[0].add([v.index], 1, 'REPLACE')
    elif y >= centres[-1]:
        groups[-1].add([v.index], 1, 'REPLACE')
    else:
        for i in range(3):
            if centres[i] <= y < centres[i+1]:
                t = (y - centres[i]) / (centres[i+1] - centres[i])
                groups[i].add([v.index], 1-t, 'REPLACE')
                groups[i+1].add([v.index], t, 'REPLACE')
                break
fish.parent = rig
mod = fish.modifiers.new('Swim skin', 'ARMATURE')
mod.object = rig
bpy.context.scene.render.fps = 30
bpy.context.scene.frame_start, bpy.context.scene.frame_end = 1, 49
for frame in range(1, 50):
    phase = (frame - 1) / 48 * math.tau
    for i, bone in enumerate(rig.pose.bones):
        bone.rotation_mode = 'XYZ'
        bone.rotation_euler.z = (.012 + i * .045) * math.sin(phase - i * .65)
        bone.keyframe_insert(data_path='rotation_euler', frame=frame)
rig.animation_data.action.name = 'Swim'
for curve in rig.animation_data.action.fcurves:
    for k in curve.keyframe_points:
        k.interpolation = 'LINEAR'
export('Barramundi', True)
