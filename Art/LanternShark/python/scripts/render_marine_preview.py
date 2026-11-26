"""Render both new animal assets: blender -b -P this.py -- models/marine_life docs/images"""
import os
import sys

import bpy
from mathutils import Vector

source, out = [os.path.abspath(p) for p in sys.argv[sys.argv.index("--") + 1:]]
os.makedirs(out, exist_ok=True)
for name in ("eel_like_fish", "deep_sea_prawn"):
    bpy.ops.wm.open_mainfile(filepath=os.path.join(source, name + ".blend"))
    scene = bpy.context.scene
    scene.frame_set(1)
    mesh = bpy.data.objects[name]
    length = .65 if name == "eel_like_fish" else .16
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = 1280, 800
    scene.render.resolution_percentage = 100
    scene.view_settings.view_transform = "AgX"
    world = bpy.data.worlds.new("Marine Preview")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (.025, .055, .075, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = .6
    scene.world = world
    target = Vector((0, -.08*length, 0))
    if name == "deep_sea_prawn":
        target.y = -.20 * length
    for label, location, energy in [("Key", (1, -.7, 1.8), 100), ("Fill", (-1, .4, 1), 50)]:
        light = bpy.data.lights.new(label, "AREA")
        light.energy = energy * length * length
        light.size = length
        obj = bpy.data.objects.new(label, light)
        scene.collection.objects.link(obj)
        obj.location = Vector(location) * length
        obj.rotation_euler = (target - obj.location).to_track_quat("-Z", "Y").to_euler()
    camera = bpy.data.cameras.new("Camera")
    camera.type = "ORTHO"
    camera.ortho_scale = (1.8 if name == "deep_sea_prawn" else 1.18) * length
    obj = bpy.data.objects.new("Camera", camera)
    scene.collection.objects.link(obj)
    obj.location = target + Vector((1.4, -1.5, 1.2)) * length
    obj.rotation_euler = (target - obj.location).to_track_quat("-Z", "Y").to_euler()
    scene.camera = obj
    scene.render.filepath = os.path.join(out, name + "_preview.png")
    bpy.ops.render.render(write_still=True)
    print("RENDER:", scene.render.filepath)
