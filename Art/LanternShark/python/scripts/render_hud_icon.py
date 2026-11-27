# Blender 4.2 (background): render a side-view icon of the lantern shark, head facing right,
# transparent background, framed tightly. Used for the game HUD's status portrait
# (Assets/Resources/UI/LanternSharkIcon.png, loaded by LoopHud). From the repository root:
#   blender -b Art/LanternShark/models/lantern_shark.blend --python Art/LanternShark/python/scripts/render_hud_icon.py -- Assets/Resources/UI/LanternSharkIcon.png 640
import sys
import math
import bpy
from mathutils import Vector, Matrix

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
out_path = argv[0] if argv else "//lantern_shark_icon.png"
width = int(argv[1]) if len(argv) > 1 else 512

scene = bpy.context.scene

# Remove existing cameras / lights so only ours count.
for ob in list(scene.objects):
    if ob.type in {"CAMERA", "LIGHT"}:
        bpy.data.objects.remove(ob, do_unlink=True)

meshes = [ob for ob in scene.objects if ob.type == "MESH" and ob.visible_get()]
print("[icon] meshes:", [m.name for m in meshes])

# All evaluated vertex positions in world space (includes armature deformation).
deps = bpy.context.evaluated_depsgraph_get()
pts = []
for ob in meshes:
    ev = ob.evaluated_get(deps)
    me = ev.to_mesh()
    mw = ev.matrix_world
    pts.extend(mw @ v.co for v in me.vertices)
    ev.to_mesh_clear()

xs = [p.x for p in pts]; ys = [p.y for p in pts]; zs = [p.z for p in pts]
mn = Vector((min(xs), min(ys), min(zs)))
mx = Vector((max(xs), max(ys), max(zs)))
size = mx - mn
centre = (mn + mx) / 2
print("[icon] bbox size:", tuple(round(c, 3) for c in size))

# Body length runs along the longer horizontal axis.
length_axis = 0 if size.x >= size.y else 1
side_axis = 1 - length_axis
L = size[length_axis]
H = size.z

# Head end = the end that is wider sideways (the tail fin is flat).
def side_width(lo, hi):
    vals = [p[side_axis] for p in pts if lo <= p[length_axis] <= hi]
    return (max(vals) - min(vals)) if vals else 0.0

a0 = mn[length_axis]; a1 = mx[length_axis]
w_low = side_width(a0 + 0.10 * L, a0 + 0.25 * L)
w_high = side_width(a1 - 0.25 * L, a1 - 0.10 * L)
head_sign = 1.0 if w_high > w_low else -1.0
print("[icon] side width near ends:", round(w_low, 3), round(w_high, 3), "head sign:", head_sign)

right = Vector((0, 0, 0)); right[length_axis] = head_sign       # head points to screen-right
up = Vector((0, 0, 1))
z_cam = right.cross(up)                                          # camera looks along -z_cam
look = -z_cam

cam_data = bpy.data.cameras.new("IconCam")
cam_data.type = "ORTHO"
margin = 1.06
cam_data.ortho_scale = L * margin
cam = bpy.data.objects.new("IconCam", cam_data)
scene.collection.objects.link(cam)
rot = Matrix((right, up, z_cam)).transposed()                    # columns = camera X, Y, Z
cam.matrix_world = Matrix.Translation(centre - look * (max(size) * 3)) @ rot.to_4x4()
cam_data.clip_end = max(size) * 10
scene.camera = cam

# Lights: key from above-front, soft fill from below, rim from behind.
def add_light(name, kind, energy, direction, size_=1.0):
    ld = bpy.data.lights.new(name, kind)
    ld.energy = energy
    if kind == "SUN":
        ld.angle = math.radians(20)
    lo = bpy.data.objects.new(name, ld)
    scene.collection.objects.link(lo)
    d = Vector(direction).normalized()
    lo.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
    return lo

add_light("Key", "SUN", 7.0, look * 0.6 + Vector((0, 0, -1)) * 0.8 + right * 0.2)
add_light("Fill", "SUN", 2.5, look * 0.8 + Vector((0, 0, 0.6)))
rim = add_light("Rim", "SUN", 9.0, -look * 0.6 + Vector((0, 0, -0.6)))
rim.data.color = (0.55, 0.85, 1.0)   # the shark's blue glow, outlines it on a dark HUD

# Make the bioluminescent belly (emission) visible in a still image.
for mat in bpy.data.materials:
    if not mat.use_nodes:
        continue
    for node in mat.node_tree.nodes:
        # Only the body's light organs (and a little on the spines) - fins and eye stay natural.
        boost = {"SharkBody": 8.0, "SharkSpine": 3.0}.get(mat.name)
        if boost and node.type == "BSDF_PRINCIPLED" and "Emission Strength" in node.inputs:
            strength = node.inputs["Emission Strength"]
            strength.default_value = max(strength.default_value, boost)
            print("[icon] emission boosted on", mat.name)

# Render: Cycles CPU (works headless), transparent background.
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = 96
scene.cycles.use_denoising = True
scene.render.film_transparent = True
if scene.world is None:
    scene.world = bpy.data.worlds.new("World")
scene.world.use_nodes = True
bg = scene.world.node_tree.nodes.get("Background")
if bg:
    bg.inputs[0].default_value = (0.05, 0.12, 0.18, 1.0)   # deep-sea blue ambient
    bg.inputs[1].default_value = 0.6
scene.view_settings.view_transform = "Standard"
scene.view_settings.look = "None"
scene.view_settings.exposure = 0.3

scene.render.resolution_x = width
scene.render.resolution_y = max(16, int(round(width * (H * 1.14) / (L * margin))))
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGBA"
scene.render.filepath = out_path
print("[icon] resolution:", scene.render.resolution_x, "x", scene.render.resolution_y)

bpy.ops.render.render(write_still=True)
print("[icon] wrote", out_path)
