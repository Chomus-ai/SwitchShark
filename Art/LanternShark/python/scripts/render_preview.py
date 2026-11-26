"""Render preview stills of the built shark (lit views + a 'lights off' bioluminescence view).

Run:  blender -b out/lantern_shark.blend -P scripts/render_preview.py -- <out_dir> [frame]
"""
import sys, os, math
import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
out = os.path.abspath(argv[0]); frame = int(argv[1]) if len(argv) > 1 else 1
os.makedirs(out, exist_ok=True)
scn = bpy.context.scene
scn.frame_set(frame)
scn.render.engine = "CYCLES"
prefs = bpy.context.preferences.addons["cycles"].preferences
try:
    prefs.compute_device_type = "CUDA"; prefs.get_devices()
    for d in prefs.devices:
        d.use = True
    scn.cycles.device = "GPU"
except Exception as e:
    print("GPU unavailable, using CPU:", e)
scn.cycles.samples = 96
scn.cycles.use_denoising = True
scn.render.resolution_x, scn.render.resolution_y = 1280, 720
scn.view_settings.view_transform = "AgX"

shark = bpy.data.objects["LanternShark"]
L = shark.dimensions.y

world = bpy.data.worlds.new("W"); scn.world = world; world.use_nodes = True
bg = world.node_tree.nodes["Background"]


def light(name, kind, loc, energy, size=1.0, color=(1, 1, 1)):
    ld = bpy.data.lights.new(name, kind); ld.energy = energy; ld.color = color
    if kind == "AREA":
        ld.size = size
    ob = bpy.data.objects.new(name, ld); scn.collection.objects.link(ob)
    ob.location = loc
    ob.rotation_euler = (Vector((0, 0, 0)) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    return ob


lights = [light("key", "AREA", (1.2 * L, -0.6 * L, 1.4 * L), 12 * L * L * 10, 0.8 * L),
          light("fill", "AREA", (-1.5 * L, 0.3 * L, 0.4 * L), 3 * L * L * 10, 1.2 * L, (0.7, 0.85, 1.0)),
          light("rim", "AREA", (0, 1.5 * L, 1.0 * L), 6 * L * L * 10, 0.6 * L)]

cam_d = bpy.data.cameras.new("cam"); cam_d.lens = 85
cam = bpy.data.objects.new("cam", cam_d); scn.collection.objects.link(cam); scn.camera = cam


def shoot(name, direction, dist=3.0, target=Vector((0, 0, 0))):
    d = Vector(direction).normalized()
    cam.location = target + d * dist * L
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
    scn.render.filepath = os.path.join(out, name)
    bpy.ops.render.render(write_still=True)


body_mat = bpy.data.materials["SharkBody"].node_tree.nodes["Principled BSDF"]
bg.inputs["Color"].default_value = (0.012, 0.03, 0.035, 1); bg.inputs["Strength"].default_value = 1.0
body_mat.inputs["Emission Strength"].default_value = 0.0
rig = bpy.data.objects["SharkRig"]
rig.data.pose_position = "REST"
shoot("view_side.png", (1, 0, 0.08))
rig.data.pose_position = "POSE"
shoot("view_three_quarter.png", (0.9, -0.7, 0.55))
rig.data.pose_position = "REST"
shoot("view_top.png", (0.05, 0, 1))
rig.data.pose_position = "POSE"
shoot("view_belly.png", (0.5, -0.2, -1))

# lights off: photophores only
for l in lights:
    l.hide_render = True
bg.inputs["Strength"].default_value = 0.0
body_mat.inputs["Emission Strength"].default_value = 6.0
light("moon", "AREA", (0, 0, 2 * L), 0.4 * L * L * 10, 2 * L, (0.4, 0.6, 1.0))
shoot("view_glow_belly.png", (0.55, -0.15, -1))
shoot("view_glow_side.png", (1, 0, -0.25))
print("RENDER: done")
