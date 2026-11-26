"""Render a labelled pose sheet from the six actions. Run against the built .blend.

blender -b models/lantern_shark.blend -P python/scripts/render_animation_preview.py -- docs/images/animation_poses.png
"""
import math
import os
import sys

import bpy
from mathutils import Vector

out = os.path.abspath(sys.argv[sys.argv.index("--") + 1])
scene = bpy.context.scene
rig = bpy.data.objects["SharkRig"]
shark = bpy.data.objects["LanternShark"]
poses = [("Swim", 11), ("Glide", 21), ("SwimFast", 7), ("TurnLeft", 11), ("TurnRight", 11), ("Eat", 19)]
label_mat = bpy.data.materials.new("Label")
label_mat.use_nodes = True
shader = label_mat.node_tree.nodes["Principled BSDF"]
shader.inputs["Base Color"].default_value = (0.6, 0.85, 0.9, 1)
shader.inputs["Emission Color"].default_value = (0.6, 0.85, 0.9, 1)
shader.inputs["Emission Strength"].default_value = 1
bpy.data.materials["SharkBody"].node_tree.nodes["Principled BSDF"].inputs["Emission Strength"].default_value = 0

for index, (name, frame) in enumerate(poses):
    rig.animation_data.action = bpy.data.actions[name]
    scene.frame_set(frame)
    bpy.context.view_layer.update()
    evaluated = shark.evaluated_get(bpy.context.evaluated_depsgraph_get())
    mesh = bpy.data.meshes.new_from_object(evaluated)
    obj = bpy.data.objects.new(name + " pose", mesh)
    scene.collection.objects.link(obj)
    x, y = (index % 3 - 1) * 0.34, (0.5 - index // 3) * 0.64
    obj.location = (x, y, 0)
    if name == "Eat":
        obj.rotation_euler.y = math.radians(145)  # show the ventral mouth
    text = bpy.data.curves.new(name, "FONT")
    text.body = name if name != "Eat" else "Eat (underside)"
    text.align_x = "CENTER"
    text.size = 0.027
    label = bpy.data.objects.new(name + " label", text)
    scene.collection.objects.link(label)
    label.location = (x, y - 0.245, 0.06)
    label.data.materials.append(label_mat)

shark.hide_render = True
rig.hide_render = True
world = bpy.data.worlds.new("Preview World")
scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.025, 0.05, 0.065, 1)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.6
for name, location, energy, size in [
    ("Key", (0.1, -0.4, 1.2), 180, 1.2),
    ("Fill", (-0.8, 0.5, 0.6), 90, 1.0),
]:
    light = bpy.data.lights.new(name, "AREA")
    light.energy = energy
    light.size = size
    obj = bpy.data.objects.new(name, light)
    scene.collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler = (-obj.location).to_track_quat("-Z", "Y").to_euler()
camera = bpy.data.cameras.new("Preview Camera")
camera.type = "ORTHO"
camera.ortho_scale = 1.45
obj = bpy.data.objects.new("Preview Camera", camera)
scene.collection.objects.link(obj)
obj.location = (0, 0.015, 3)
obj.rotation_euler = (0, 0, 0)
scene.camera = obj
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = 32
scene.cycles.use_denoising = True
scene.render.resolution_x = 1200
scene.render.resolution_y = 1200
scene.render.resolution_percentage = 100
scene.view_settings.view_transform = "AgX"
scene.render.filepath = out
os.makedirs(os.path.dirname(out), exist_ok=True)
bpy.ops.render.render(write_still=True)
print("RENDER: animation poses saved to", out)
