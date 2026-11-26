"""Validate both handoffs. blender -b --python-exit-code 1 -P this.py -- models/marine_life"""
import json
import math
import os
import struct
import sys

import bpy

source = os.path.abspath(sys.argv[sys.argv.index("--") + 1])
for name in ("eel_like_fish", "deep_sea_prawn"):
    with open(os.path.join(source, name + ".json")) as stream:
        metadata = json.load(stream)
    expected = {a["name"] for a in metadata["animations"]}
    bpy.ops.wm.open_mainfile(filepath=os.path.join(source, name + ".blend"))
    mesh = bpy.data.objects[name]
    rig = mesh.parent
    assert len(rig.data.bones) == metadata["bones"]
    assert not mesh.data.validate(), "Invalid mesh: " + name
    for vertex in mesh.data.vertices:
        assert 1 <= len(vertex.groups) <= 4
        assert abs(sum(g.weight for g in vertex.groups) - 1) < 1e-4
        assert all(math.isfinite(v) for v in vertex.co)
    assert set(bpy.data.actions.keys()) == expected
    for action in bpy.data.actions:
        rig.animation_data.action = action
        bpy.context.scene.frame_set(int(action.frame_range[0]))
        first = {b.name: b.rotation_euler.copy() for b in rig.pose.bones}
        bpy.context.scene.frame_set(int(action.frame_range[1]))
        for bone in rig.pose.bones:
            assert max(abs(a-b) for a, b in zip(first[bone.name], bone.rotation_euler)) < 1e-5, (name, action.name, "seam")
        for curve in action.fcurves:
            assert all(math.isfinite(key.co.y) for key in curve.keyframe_points)
            if '"root"' in curve.data_path:
                assert max(abs(key.co.y) for key in curve.keyframe_points) < 1e-6
    with open(os.path.join(source, name + ".glb"), "rb") as stream:
        header = stream.read(12)
        size, kind = struct.unpack("<I4s", stream.read(8))
        data = json.loads(stream.read(size))
    assert {a["name"] for a in data["animations"]} == expected
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(source, name + ".fbx"))
    assert {a.name.split("|")[-1] for a in bpy.data.actions} == expected
    print(f"CHECK: {name}: valid mesh, normalized skin weights, finite in-place clips, closed endpoints, FBX/GLB action sets")
