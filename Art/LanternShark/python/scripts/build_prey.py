"""Build extra prey for the lantern shark game: bristlemouth, firefly squid and glass squid.

blender -b --python-exit-code 1 -P python/scripts/build_prey.py -- --out models/prey [--preview]
Head is -Y, Z is up, dimensions are metres. Original procedural meshes and textures (no scans or
photographs); anatomy is generalized from public references, not a species identification.
  bristlemouth  : Cyclothone-type - slender, dark, big mouth, rows of small ventral light organs.
  firefly_squid : Watasenia-type - small reddish squid covered in blue light organs, bright arm tips.
  glass_squid   : cranchiid-type - pale barrel-shaped body, short arms, big eyes with light organs.
"""
import argparse
import json
import math
import os
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector

parser = argparse.ArgumentParser()
parser.add_argument("--out", required=True)
parser.add_argument("--only", choices=("bristlemouth", "firefly_squid", "glass_squid"))
parser.add_argument("--preview", action="store_true", help="Also render a PNG preview of each animal")
args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
OUT = os.path.abspath(args.out)
os.makedirs(OUT, exist_ok=True)


# ---------------------------------------------------------------- textures and materials
def save_image(name, pixels, data=False):
    pixels = np.asarray(pixels, dtype=np.float32)
    h, w = pixels.shape[:2]
    if pixels.shape[2] == 3:
        pixels = np.concatenate((pixels, np.ones((h, w, 1), dtype=np.float32)), axis=2)
    image = bpy.data.images.new(name, width=w, height=h)
    image.colorspace_settings.name = "Non-Color" if data else "sRGB"
    image.pixels.foreach_set(np.clip(pixels, 0, 1).ravel())
    image.filepath_raw = os.path.join(OUT, name + ".png")
    image.file_format = "PNG"
    image.save()
    return image


def material(name, color=(1, 1, 1), base=None, emission=None, roughness=0.45, strength=2.0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*color, 1)
    bsdf.inputs["Roughness"].default_value = roughness
    if base is None:   # a small solid-colour texture, so every material has a map (Unity matches them by name)
        base = save_image(name, np.broadcast_to(np.asarray(color, np.float32), (4, 4, 3)).copy())
    if base is not None:
        node = mat.node_tree.nodes.new("ShaderNodeTexImage")
        node.image = base
        mat.node_tree.links.new(node.outputs["Color"], bsdf.inputs["Base Color"])
    if emission is not None:
        node = mat.node_tree.nodes.new("ShaderNodeTexImage")
        node.image = emission
        mat.node_tree.links.new(node.outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = strength
    return mat


def grid(h, w):
    v, u = np.mgrid[:h, :w].astype(np.float32)
    return u / w, v / h


def spots(u, v, centres, su, sv):
    """Soft round spots (light organs, chromatophores) at (u, v) centres; v wraps around the body."""
    out = np.zeros(u.shape, np.float32)
    for cu, cv in centres:
        dv = np.minimum(np.abs(v - cv), 1 - np.abs(v - cv))
        out = np.maximum(out, np.exp(-(((u - cu) / su) ** 2 + (dv / sv) ** 2) * 2.0))
    return out


def eye_image(name, iris=(0.004, 0.007, 0.010), rim=(0.10, 0.12, 0.12)):
    y, x = np.mgrid[:128, :128].astype(np.float32)
    r = np.sqrt(((x - 63.5) / 63.5) ** 2 + ((y - 63.5) / 63.5) ** 2)
    ring = np.exp(-((r - 0.88) / 0.08) ** 2)
    return save_image(name, np.array(iris)[None, None, :] + ring[..., None] * np.array(rim)[None, None, :])


# ---------------------------------------------------------------- geometry helpers
PARTS = []


def mesh(name, vertices, faces, mat, influences, uvs, recalc=True):
    data = bpy.data.meshes.new(name)
    data.from_pydata([tuple(v) for v in vertices], [], faces)
    data.update()
    assert not data.validate(verbose=True), name + " generated invalid geometry"
    if recalc:
        bm = bmesh.new()
        bm.from_mesh(data)
        bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
        bm.to_mesh(data)
        bm.free()
    obj = bpy.data.objects.new(name, data)
    bpy.context.collection.objects.link(obj)
    data.materials.append(mat)
    layer = data.uv_layers.new(name="UVMap")
    for polygon in data.polygons:
        polygon.use_smooth = True
        for loop in polygon.loop_indices:
            layer.data[loop].uv = uvs[data.loops[loop].vertex_index]
    groups = {}
    for index, assignments in enumerate(influences):
        total = sum(w for w in assignments.values() if w > 1e-7)
        for bone, weight in assignments.items():
            if weight <= 1e-7:
                continue
            if bone not in groups:
                groups[bone] = obj.vertex_groups.new(name=bone)
            groups[bone].add([index], weight / total, "REPLACE")
    PARTS.append(obj)
    return obj


def hermite(stations, values):
    stations, values = np.asarray(stations, float), np.asarray(values, float)
    slopes = np.gradient(values, stations)

    def f(s):
        i = min(max(int(np.searchsorted(stations, s)) - 1, 0), len(stations) - 2)
        d = stations[i + 1] - stations[i]
        t = float(np.clip((s - stations[i]) / d, 0, 1))
        return ((2 * t ** 3 - 3 * t * t + 1) * values[i] + (t ** 3 - 2 * t * t + t) * d * slopes[i]
                + (-2 * t ** 3 + 3 * t * t) * values[i + 1] + (t ** 3 - t * t) * d * slopes[i + 1])
    return f


def loft(name, L, stations, widths, heights, centres, mat, weight, s_range=(0.0, 1.0), rows=80, sides=36):
    """A smooth closed body along Y: half-width / half-height / centre-height profiles (x L) per station."""
    width, height, centre = hermite(stations, widths), hermite(stations, heights), hermite(stations, centres)
    vertices, uvs, influences, faces = [], [], [], []
    for row in range(rows + 1):
        s = s_range[0] + (s_range[1] - s_range[0]) * row / rows
        for col in range(sides + 1):
            a = math.tau * col / sides
            vertices.append(Vector((width(s) * math.cos(a) * L, (s - 0.5) * L,
                                    (centre(s) + height(s) * math.sin(a)) * L)))
            uvs.append(((s - s_range[0]) / (s_range[1] - s_range[0]), col / sides))
            influences.append(weight(s))
    for row in range(rows):
        for col in range(sides):
            a = row * (sides + 1) + col
            faces.append((a, a + 1, a + sides + 2, a + sides + 1))
    faces += [tuple(reversed(range(sides + 1))), tuple(rows * (sides + 1) + j for j in range(sides + 1))]
    return mesh(name, vertices, faces, mat, influences, uvs), (width, height, centre)


def ellipsoid(name, centre, radii, mat, bone, rings=10, sides=18):
    vertices, uvs = [], []
    for i in range(rings + 1):
        phi = math.pi * (0.002 + 0.996 * i / rings)
        for j in range(sides):
            theta = math.tau * j / sides
            vertices.append(Vector(centre) + Vector((radii[0] * math.sin(phi) * math.cos(theta),
                                                     radii[1] * math.cos(phi),
                                                     radii[2] * math.sin(phi) * math.sin(theta))))
            uvs.append((0.5 + 0.5 * math.sin(phi) * math.cos(theta), 0.5 + 0.5 * math.sin(phi) * math.sin(theta)))
    faces = []
    for i in range(rings):
        for j in range(sides):
            a, b = i * sides + j, i * sides + (j + 1) % sides
            faces.append((a, b, b + sides, a + sides))
    faces += [tuple(reversed(range(sides))), tuple(rings * sides + j for j in range(sides))]
    return mesh(name, vertices, faces, mat, [{bone: 1}] * len(vertices), uvs)


def tube(name, points, radii, mat, influences, sides=8):
    vertices, uvs = [], []
    points = [Vector(p) for p in points]
    for i, point in enumerate(points):
        tangent = (points[min(i + 1, len(points) - 1)] - points[max(i - 1, 0)]).normalized()
        reference = Vector((0, 0, 1)) if abs(tangent.z) < 0.9 else Vector((1, 0, 0))
        x = tangent.cross(reference).normalized()
        y = tangent.cross(x).normalized()
        for j in range(sides):
            a = math.tau * j / sides
            vertices.append(point + float(radii[i]) * (x * math.cos(a) + y * math.sin(a)))
            uvs.append((i / (len(points) - 1), j / sides))
    faces = []
    for i in range(len(points) - 1):
        for j in range(sides):
            a, b = i * sides + j, i * sides + (j + 1) % sides
            faces.append((a, a + sides, b + sides, b))
    faces += [tuple(reversed(range(sides))), tuple((len(points) - 1) * sides + j for j in range(sides))]
    return mesh(name, vertices, faces, mat, [w for w in influences for _ in range(sides)], uvs)


def fin(name, outline, mat, influence, thickness):
    """A thin two-sided fan (fins): one sheet per side, wound opposite ways, so both faces render."""
    points = [Vector(p) for p in outline]
    centre = sum(points, Vector()) / len(points)
    normal = (points[0] - centre).cross(points[len(points) // 2] - centre).normalized()
    a_axis = (points[0] - centre).normalized()
    b_axis = normal.cross(a_axis)
    span = max((p - centre).length for p in points)
    vertices, uvs, influences, faces = [], [], [], []
    for side in (-1, 1):
        start = len(vertices)
        for p in [centre] + points:
            q = p + normal * thickness * side
            vertices.append(q)
            d = p - centre
            uvs.append((0.5 + 0.5 * d.dot(a_axis) / span, 0.5 + 0.5 * d.dot(b_axis) / span))
            influences.append(influence(p))
        k = len(points)
        for i in range(k):   # the last triangle closes the fin along its base
            tri = (start, start + 1 + i, start + 1 + (i + 1) % k)
            faces.append(tri if side > 0 else tuple(reversed(tri)))
    return mesh(name, vertices, faces, mat, influences, uvs, recalc=False)


def rig_object(name, definitions):
    armature = bpy.data.armatures.new(name)
    rig = bpy.data.objects.new(name, armature)
    bpy.context.collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    rig.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    for bone_name, head, tail, parent in definitions:
        bone = armature.edit_bones.new(bone_name)
        bone.head, bone.tail = head, tail
        if parent:
            bone.parent = armature.edit_bones[parent]
    bpy.ops.object.mode_set(mode="OBJECT")
    rig.animation_data_create()
    for bone in rig.pose.bones:
        bone.rotation_mode = "XYZ"
    return rig


def rotate_world(rig, bone, angle, axis="Z"):
    pose = rig.pose.bones[bone]
    basis = pose.bone.matrix_local.to_3x3()
    pose.rotation_euler = (basis.inverted() @ Matrix.Rotation(angle, 3, axis) @ basis).to_euler("XYZ")


def swim_action(rig, frames, pose):
    """One looping 'Swim' clip: pose(phase) is called for each frame with phase 0..2pi."""
    clip = bpy.data.actions.new("Swim")
    clip.use_fake_user = True
    rig.animation_data.action = clip
    for frame in range(frames + 1):
        for bone in rig.pose.bones:
            bone.rotation_euler = (0, 0, 0)
        pose(math.tau * frame / frames)
        for bone in rig.pose.bones:
            bone.keyframe_insert("rotation_euler", frame=frame + 1)
    for curve in clip.fcurves:
        for key in curve.keyframe_points:
            key.interpolation = "LINEAR"
    return clip


def finish(asset, display, rig, L, notes, references):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in PARTS:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = PARTS[0]
    bpy.ops.object.join()
    model = PARTS[0]
    model.name = asset
    model.parent = rig
    modifier = model.modifiers.new("Swimming skin", "ARMATURE")
    modifier.object = rig
    scene = bpy.context.scene
    scene.render.fps = 30
    scene.frame_start, scene.frame_end = 1, int(rig.animation_data.action.frame_range[1])
    scene.frame_set(1)
    for v in model.data.vertices:
        assert all(math.isfinite(c) for c in v.co)
        assert 1 <= len(v.groups) <= 4, (asset, v.index, len(v.groups))
        assert abs(sum(g.weight for g in v.groups) - 1) < 1e-4
    triangles = sum(len(p.vertices) - 2 for p in model.data.polygons)
    meta = {"asset": asset, "display_name": display, "authorship": "Original project mesh and textures (procedural)",
            "species_status": "generalized exhibit illustration, not a species identification",
            "length_metres": L, "scale_status": "game size is set in Unity (ImportedCreaturesSetup)",
            "bones": len(rig.data.bones), "triangles": triangles,
            "animations": [{"name": "Swim", "seconds": (scene.frame_end - 1) / 30, "loop": True}],
            "references": references, "notes": notes}
    with open(os.path.join(OUT, asset + ".json"), "w") as stream:
        json.dump(meta, stream, indent=2)
    bpy.ops.file.pack_all()
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, asset + ".blend"))
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, asset + ".fbx"), add_leaf_bones=False,
                             bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
                             bake_anim_simplify_factor=0, axis_forward="-Z", axis_up="Y", path_mode="STRIP")
    bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, asset + ".glb"), export_format="GLB",
                              export_animations=True, export_animation_mode="ACTIONS")
    if args.preview:
        preview(asset, model, L)
    print("PREY:", json.dumps(meta), flush=True)


def preview(asset, model, L):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "TEXTURE"
    scene.render.resolution_x, scene.render.resolution_y = 900, 600
    scene.world = bpy.data.worlds.new("Preview") if scene.world is None else scene.world
    scene.world.color = (0.02, 0.04, 0.07)
    cam_data = bpy.data.cameras.new("PreviewCam")
    cam = bpy.data.objects.new("PreviewCam", cam_data)
    bpy.context.collection.objects.link(cam)
    cam.location = (L * 1.8, -L * 0.1, L * 0.5)
    direction = Vector((0, 0, 0)) - cam.location
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam
    scene.frame_set(8)
    scene.render.filepath = os.path.join(OUT, asset + "_preview.png")
    bpy.ops.render.render(write_still=True)


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    PARTS.clear()


# ---------------------------------------------------------------- bristlemouth
def build_bristlemouth():
    reset()
    L = 0.065
    u, v = grid(256, 1024)
    up = np.sin(v * math.tau)                               # +1 back, -1 belly
    rng = np.random.default_rng(91)
    base = np.array([0.050, 0.040, 0.033])[None, None, :] * (1 + 0.35 * np.clip(-up, 0, 1))[..., None]
    base = base * (1 + 0.07 * rng.normal(0, 1, u.shape))[..., None]
    gape = np.exp(-((up + 0.05 + 0.5 * np.clip(u / 0.2, 0, 1)) / 0.045) ** 2) * (u < 0.2)   # long jaw line
    base *= (1 - 0.75 * gape[..., None])
    organs = [(s, c + d) for s in np.linspace(0.2, 0.82, 17) for c in (0.75,) for d in (-0.075, 0.075, -0.15, 0.15)]
    lens = spots(u, v, organs, 0.0055, 0.011)
    base = base * (1 - lens[..., None]) + np.array([0.55, 0.60, 0.62])[None, None, :] * lens[..., None]
    skin = material("BristlemouthSkin", base=save_image("BristlemouthSkin", base),
                    emission=save_image("BristlemouthSkin_Emission", lens[..., None] * np.array([0.05, 0.30, 0.75])),
                    roughness=0.5, strength=2.5)
    fin_mat = material("BristlemouthFin", color=(0.035, 0.03, 0.028), roughness=0.6)
    eye = material("BristlemouthEye", base=eye_image("BristlemouthEye"), roughness=0.15)

    names = ["head", "body_01", "body_02", "body_03", "peduncle", "tail"]
    knots = [0, 0.22, 0.40, 0.58, 0.74, 0.88, 1.0]

    def P(s, x=0.0, z=0.0):
        return Vector((x * L, (s - 0.5) * L, z * L))

    rig = rig_object("BristlemouthRig", [(n, P(knots[i]), P(knots[i + 1]), names[i - 1] if i else None)
                                          for i, n in enumerate(names)])
    centres = np.array([0.10, 0.31, 0.49, 0.66, 0.81, 0.94])

    def weight(s):
        i = min(max(int(np.searchsorted(centres, s)), 1), len(names) - 1)
        t = float(np.clip((s - centres[i - 1]) / (centres[i] - centres[i - 1]), 0, 1))
        return {names[i - 1]: 1 - t, names[i]: t}

    stations = [0, 0.04, 0.10, 0.20, 0.36, 0.52, 0.68, 0.82, 0.90]
    loft("Body", L, stations,
         widths=[0.010, 0.024, 0.033, 0.036, 0.033, 0.027, 0.019, 0.011, 0.006],
         heights=[0.018, 0.045, 0.062, 0.068, 0.064, 0.055, 0.043, 0.024, 0.012],
         centres=[0.004, 0.004, 0.003, 0.0, -0.002, -0.002, -0.001, 0.0, 0.0],
         mat=skin, weight=weight, s_range=(0.0, 0.90))
    fin("Caudal", [P(0.88, 0, 0.012), P(0.97, 0, 0.075), P(1.0, 0, 0.07), P(0.95, 0, 0.0),
                   P(1.0, 0, -0.07), P(0.97, 0, -0.075), P(0.88, 0, -0.012)],
        fin_mat, lambda p: {"tail": 1}, 0.0004 * L)
    fin("Dorsal", [P(0.53, 0, 0.05), P(0.56, 0, 0.085), P(0.61, 0, 0.08), P(0.64, 0, 0.042)],
        fin_mat, lambda p: weight(p.y / L + 0.5), 0.0004 * L)
    fin("Anal", [P(0.50, 0, -0.05), P(0.53, 0, -0.08), P(0.70, 0, -0.07), P(0.74, 0, -0.032)],
        fin_mat, lambda p: weight(p.y / L + 0.5), 0.0004 * L)
    for sign in (-1, 1):
        ellipsoid("Eye", (sign * 0.026 * L, -0.43 * L, 0.018 * L), (0.006 * L, 0.012 * L, 0.012 * L), eye, "head")

    def pose(phase):
        for i, n in enumerate(names):
            rotate_world(rig, n, [0.004, 0.03, 0.065, 0.10, 0.13, 0.15][i] * math.sin(phase * 3 - i * 0.6))

    swim_action(rig, 48, pose)
    finish("bristlemouth", "Generalized bristlemouth (Cyclothone-type)", rig, L,
           ["Bristlemouths are among the most numerous vertebrates on Earth; many migrate up at night.",
            "Body depth, fins and light-organ rows are authored approximations, not a species diagnosis."],
           ["https://ocean.si.edu/ocean-life/fish/bristlemouth",
            "https://en.wikipedia.org/wiki/Cyclothone"])


# ---------------------------------------------------------------- squids
def build_squid(asset, display, L, mantle, arm_length, tentacle_length, colors, notes, references):
    """Mantle tip at s = 0 (-Y), arms toward +Y. mantle = (stations, radii) over s 0..0.72."""
    reset()
    prefix = asset.title().replace("_", "")      # material and texture names match (Unity maps them by name)
    u, v = grid(256, 512)
    rng = np.random.default_rng(len(asset))
    base = np.array(colors["skin"])[None, None, :] * (1 + 0.08 * rng.normal(0, 1, u.shape))[..., None]
    chrom = spots(u, v, [(rng.uniform(0.05, 0.95), rng.uniform(0, 1)) for _ in range(colors["chromatophores"])],
                  0.008, 0.012)
    base = base * (1 - 0.5 * chrom[..., None]) + np.array(colors["chromatophore"])[None, None, :] * 0.5 * chrom[..., None]
    lights = spots(u, v, [(rng.uniform(0.1, 0.9), rng.uniform(0.55, 0.95)) for _ in range(colors["lights"])],
                   0.006, 0.010)
    glow = lights[..., None] * np.array(colors["light"]) + np.array(colors["ambient_glow"])[None, None, :]
    skin = material(prefix + "Skin", base=save_image(prefix + "Skin", base),
                    emission=save_image(prefix + "Skin_Emission", glow), roughness=0.3, strength=2.5)
    au, av = grid(32, 256)
    arm_glow = np.clip((au - 0.86) / 0.14, 0, 1)[..., None] * np.array(colors["arm_tip"])
    arm = material(prefix + "Arm", base=save_image(prefix + "Arm", np.broadcast_to(
        np.array(colors["skin"]) * 0.9, (32, 256, 3)).copy()), emission=save_image(prefix + "Arm_Emission", arm_glow),
        roughness=0.35, strength=3.0)
    fin_mat = material(prefix + "Fin", color=tuple(float(c) for c in np.array(colors["skin"]) * 1.1), roughness=0.35)
    eye = material(prefix + "Eye", base=eye_image(prefix + "Eye", rim=(0.18, 0.2, 0.22)), roughness=0.1)

    def P(s, x=0.0, z=0.0):
        return Vector((x * L, (s - 0.5) * L, z * L))

    arm_names = [f"arm_{i}" for i in range(8)]
    defs = [("mantle_rear", P(0.0), P(0.32), None), ("mantle_front", P(0.32), P(0.62), "mantle_rear"),
            ("head", P(0.62), P(0.72), "mantle_front"),
            ("fin_L", P(0.10, 0.03), P(0.10, 0.16), "mantle_rear"), ("fin_R", P(0.10, -0.03), P(0.10, -0.16), "mantle_rear")]
    ring = mantle[1][-1] * 0.85
    angles = [math.tau * (i + 0.5) / 8 for i in range(8)]
    for name, a in zip(arm_names, angles):
        root = P(0.72, ring * math.cos(a), ring * math.sin(a))
        defs.append((name, root, root + Vector((0, arm_length * L, 0)), "head"))
    if tentacle_length > 0:
        for name, a in (("tentacle_L", math.pi * 0.08), ("tentacle_R", -math.pi * 0.08)):
            root = P(0.72, ring * 0.5 * math.cos(a - math.pi / 2), ring * 0.5 * math.sin(a - math.pi / 2))
            defs.append((name, root, root + Vector((0, tentacle_length * L, 0)), "head"))
    rig = rig_object(prefix + "Rig", defs)

    def body_weight(s):
        if s < 0.32:
            t = s / 0.32
            return {"mantle_rear": 1 - 0.5 * t, "mantle_front": 0.5 * t}
        if s < 0.62:
            t = (s - 0.32) / 0.30
            return {"mantle_rear": 0.5 * (1 - t), "mantle_front": 0.5 + 0.5 * t}
        t = (s - 0.62) / 0.10
        return {"mantle_front": max(0.0, 1 - t), "head": min(1.0, t)}

    stations, radii = mantle
    _, (width, _, _) = loft("Mantle", L, stations, radii, radii, [0.0] * len(stations), skin, body_weight,
                            s_range=(0.0, 0.72), rows=70, sides=32)
    # Terminal fins on the mantle's rear, flat (horizontal), both sides.
    fin_w = 0.11 if tentacle_length > 0 else 0.08
    for sign, bone in ((1, "fin_L"), (-1, "fin_R")):
        fin("Fin", [P(0.26, sign * width(0.26) * 0.9), P(0.13, sign * (width(0.13) + fin_w)),
                    P(0.04, sign * (width(0.04) + fin_w * 0.6)), P(0.0, sign * 0.004)],
            fin_mat, lambda p, b=bone: {b: 1}, 0.0006 * L)
    for sign in (-1, 1):
        r = width(0.67)
        ellipsoid("Eye", P(0.67, sign * r * 0.92, 0.0), (0.33 * r * L, 0.4 * r * L, 0.36 * r * L), eye, "head")
    for name, a in zip(arm_names, angles):
        start = P(0.72, ring * math.cos(a), ring * math.sin(a))
        out = Vector((math.cos(a), 0, math.sin(a)))
        points = [start + Vector((0, arm_length * L * t, 0)) + out * (0.25 * ring * L * math.sin(t * math.pi * 0.8))
                  for t in np.linspace(0, 1, 10)]
        radii_arm = [L * ring * (0.32 - 0.26 * t) for t in np.linspace(0, 1, 10)]
        tube("Arm", points, radii_arm, arm, [{"head": max(0.0, 1 - 4 * t), name: min(1.0, 4 * t) + 1e-4}
                                             for t in np.linspace(0, 1, 10)])
    if tentacle_length > 0:
        for name, a in (("tentacle_L", math.pi * 0.08), ("tentacle_R", -math.pi * 0.08)):
            start = P(0.72, ring * 0.5 * math.cos(a - math.pi / 2), ring * 0.5 * math.sin(a - math.pi / 2))
            points = [start + Vector((0, tentacle_length * L * t, 0)) for t in np.linspace(0, 1, 14)]
            radii_t = [L * ring * (0.16 - 0.05 * t + 0.08 * max(0, t - 0.8) / 0.2) for t in np.linspace(0, 1, 14)]
            tube("Tentacle", points, radii_t, arm, [{"head": max(0.0, 1 - 4 * t), name: min(1.0, 4 * t) + 1e-4}
                                                    for t in np.linspace(0, 1, 14)], sides=6)

    def pose(phase):
        # Gentle mantle pulse, flapping fins, arms waving in a ripple.
        rotate_world(rig, "mantle_rear", 0.04 * math.sin(phase), "X")
        rotate_world(rig, "head", -0.05 * math.sin(phase), "X")
        rotate_world(rig, "fin_L", 0.45 * math.sin(phase * 2), "Y")
        rotate_world(rig, "fin_R", -0.45 * math.sin(phase * 2), "Y")
        for i, (name, a) in enumerate(zip(arm_names, angles)):
            wave = 0.18 * math.sin(phase + i * 0.8)
            rotate_world(rig, name, wave, "X" if abs(math.cos(a)) > 0.5 else "Z")
        for name in ("tentacle_L", "tentacle_R"):
            if name in rig.pose.bones:
                rotate_world(rig, name, 0.12 * math.sin(phase + 1.3), "X")

    swim_action(rig, 48, pose)
    finish(asset, display, rig, L, notes, references)


def build_firefly_squid():
    build_squid("firefly_squid", "Generalized firefly squid (Watasenia-type)", 0.075,
                ([0, 0.03, 0.09, 0.20, 0.34, 0.48, 0.58, 0.63, 0.67, 0.72],
                 [0.004, 0.030, 0.052, 0.066, 0.071, 0.068, 0.060, 0.052, 0.058, 0.046]),
                arm_length=0.22, tentacle_length=0.34,
                colors={"skin": (0.34, 0.11, 0.08), "chromatophore": (0.16, 0.03, 0.02), "chromatophores": 70,
                        "light": (0.10, 0.45, 1.0), "lights": 140, "ambient_glow": (0.0, 0.004, 0.01),
                        "arm_tip": (0.25, 0.65, 1.0)},
                notes=["Firefly squid are small squid covered in light organs; bright organs tip the fourth arm pair.",
                       "Light-organ layout, arm length and fins are authored approximations."],
                references=["https://en.wikipedia.org/wiki/Firefly_squid"])


def build_glass_squid():
    build_squid("glass_squid", "Generalized glass squid (cranchiid-type)", 0.16,
                ([0, 0.04, 0.10, 0.20, 0.34, 0.48, 0.57, 0.62, 0.67, 0.72],
                 [0.004, 0.045, 0.090, 0.125, 0.140, 0.135, 0.110, 0.075, 0.072, 0.055]),
                arm_length=0.12, tentacle_length=0.0,
                colors={"skin": (0.70, 0.74, 0.76), "chromatophore": (0.55, 0.12, 0.08), "chromatophores": 45,
                        "light": (0.10, 0.35, 0.80), "lights": 10, "ambient_glow": (0.010, 0.028, 0.045),
                        "arm_tip": (0.05, 0.15, 0.35)},
                notes=["Glass squid (Cranchiidae) are nearly transparent deep-sea squid with barrel-shaped bodies.",
                       "Transparency is approximated by a pale opaque material with a faint glow for the game."],
                references=["https://en.wikipedia.org/wiki/Cranchiidae"])


BUILDERS = {"bristlemouth": build_bristlemouth, "firefly_squid": build_firefly_squid, "glass_squid": build_glass_squid}
for key, build in BUILDERS.items():
    if args.only in (None, key):
        build()
