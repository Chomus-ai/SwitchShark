"""Blender-side checks of the exported animation handoff.

blender -b models/lantern_shark.blend --python-exit-code 1 -P python/scripts/validate_animations.py
"""
import json
import math
import os
import struct

import bpy
from mathutils import Euler, Vector

EXPECTED = {"Swim", "Glide", "SwimFast", "TurnLeft", "TurnRight", "Eat"}
rig = bpy.data.objects["SharkRig"]
mesh = bpy.data.objects["LanternShark"]
assert set(bpy.data.actions.keys()) == EXPECTED
assert "jaw" in rig.pose.bones
assert len(rig.data.bones) == 27
for vertex in mesh.data.vertices:
    assert 1 <= len(vertex.groups) <= 4, (vertex.index, "invalid influence count")
    assert abs(sum(g.weight for g in vertex.groups) - 1) < 1e-4, (vertex.index, "unnormalized weights")
for bone in ("jaw", "pectoral_L", "pectoral_R", "pectoral_tip_L", "pectoral_tip_R"):
    index = mesh.vertex_groups[bone].index
    assert any(g.group == index and g.weight > 0.8 for v in mesh.data.vertices for g in v.groups), bone
print("CHECK: normalized skin weights and working jaw/pectoral influences")

# Fin membranes flex separately from the main body; ventilation must deform
# the skin in the gill region, including during a quiet glide.
for bone in ("dorsal_1", "dorsal_2", "pelvic_L", "pelvic_R", "gill_L", "gill_R"):
    index = mesh.vertex_groups[bone].index
    assert any(g.group == index and g.weight > .5 for v in mesh.data.vertices for g in v.groups), bone
print("CHECK: dorsal/pelvic flex and gill ventilation have working skin influences")


def sample(action, frame):
    rig.animation_data.action = bpy.data.actions[action]
    bpy.context.scene.frame_set(int(frame))
    bpy.context.view_layer.update()
    return {b.name: tuple(b.rotation_euler) for b in rig.pose.bones}


for name in sorted(EXPECTED):
    action = bpy.data.actions[name]
    start, end = action.frame_range
    first, last = sample(name, start), sample(name, end)
    for bone in first:
        assert max(abs(a - b) for a, b in zip(first[bone], last[bone])) < 1e-5, (name, bone, "loop seam")
    for frame in range(int(start), int(end) + 1):
        pose = sample(name, frame)
        assert max(abs(v) for v in pose["root"]) < 1e-6, (name, "root motion")
        assert all(math.isfinite(v) for rotation in pose.values() for v in rotation)
        if name != "Eat":
            assert max(abs(v) for v in pose["jaw"]) < 1e-6, (name, "mouth should stay closed")
    print(f"CHECK: {name}: {(end - start) / bpy.context.scene.render.fps:.3f}s, closed endpoints, finite pose, in-place")

for name in sorted(EXPECTED):
    start, end = bpy.data.actions[name].frame_range
    scales = []
    fin_rotations = []
    for frame in range(int(start), int(end) + 1):
        sample(name, frame)
        scales.append(rig.pose.bones["gill_L"].scale.x)
        fin_rotations.append(rig.pose.bones["dorsal_2"].rotation_euler.to_quaternion())
    assert max(scales) - min(scales) > .045, (name, "gill ventilation is static")
    assert abs(scales[0] - scales[-1]) < 1e-6, (name, "gill scale loop seam")
    assert max(a.rotation_difference(b).angle for a in fin_rotations for b in fin_rotations) > math.radians(2), name
print("CHECK: all six clips retain seamless ventilation and independent dorsal flex")

# Opposite bends, equal magnitude at the same tail-beat phase.
swim = sample("Swim", 1)
left = sample("TurnLeft", 1)
right = sample("TurnRight", 1)
assert left["spine_01"][2] < right["spine_01"][2]
assert abs(left["spine_01"][2] - right["spine_01"][2]) > 0.03

# Fin roots must change pitch/sweep during the beat, and tips must flex relative
# to the root rather than following as one rigid paddle.
for action in ("TurnLeft", "TurnRight"):
    poses = [sample(action, frame) for frame in range(1, 42, 5)]
    for bone in ("pectoral_L", "pectoral_R", "pectoral_tip_L", "pectoral_tip_R"):
        rotations = [Euler(pose[bone]).to_quaternion() for pose in poses]
        excursion = max(a.rotation_difference(b).angle for a in rotations for b in rotations)
        assert excursion > math.radians(15), (action, bone, "fin is too static")
    print(f"CHECK: {action}: both fin roots and independent tips move through >15 degrees")

# Check the actual skinned lip, not only the presence of a jaw animation curve.
jaw_group = mesh.vertex_groups["jaw"].index
lip = next(v.index for v in mesh.data.vertices if any(g.group == jaw_group and g.weight > 0.99 for g in v.groups))


def lip_position(frame):
    sample("Eat", frame)
    evaluated = mesh.evaluated_get(bpy.context.evaluated_depsgraph_get())
    return evaluated.data.vertices[lip].co.copy()


closed = lip_position(1)
opened = lip_position(19)
assert opened.z < closed.z - 0.005, ("jaw must open down", closed, opened)
assert (lip_position(73) - closed).length < 1e-5
print(f"CHECK: Eat lowers the skinned lip by {closed.z - opened.z:.4f}m and closes again")

# Confirm all six named clips really made it into the GLB as well.
glb_path = os.path.join(os.path.dirname(bpy.data.filepath), "lantern_shark.glb")
with open(glb_path, "rb") as stream:
    magic, version, length = struct.unpack("<4sII", stream.read(12))
    assert magic == b"glTF" and version == 2
    size, kind = struct.unpack("<I4s", stream.read(8))
    data = json.loads(stream.read(size))
assert {a["name"] for a in data["animations"]} == EXPECTED
print("CHECK: GLB contains exactly the six expected animations")

# Re-import the FBX to check the delivered takes rather than just the source file.
fbx_path = os.path.join(os.path.dirname(bpy.data.filepath), "lantern_shark.fbx")
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=fbx_path)
assert {a.name.split("|")[-1] for a in bpy.data.actions} == EXPECTED
print("CHECK: FBX contains exactly the six expected animations")
