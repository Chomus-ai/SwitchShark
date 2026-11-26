"""Build the prawn and eel-like animal observed in the local lander recordings.

blender -b --python-exit-code 1 -P python/scripts/build_marine_life.py -- --out models/marine_life
Head is -Y, Z is up, dimensions are metres. Species/scale remain provisional.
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
parser.add_argument("--only", choices=("prawn", "eel"), help="Rebuild one animal without touching the other handoff")
args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
OUT = os.path.abspath(args.out)
os.makedirs(OUT, exist_ok=True)


def material(name, color, roughness=0.4, texture=False):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    shader = mat.node_tree.nodes["Principled BSDF"]
    shader.inputs["Base Color"].default_value = (*color, 1)
    shader.inputs["Roughness"].default_value = roughness
    if texture:
        rng = np.random.default_rng(17)
        h, w = 256, 1024
        yy, xx = np.mgrid[:h, :w]
        mottling = 1 + 0.09 * np.sin(xx * 0.07 + np.sin(yy * 0.08) * 2) + rng.normal(0, 0.025, (h, w))
        shade = 0.70 + 0.30 * np.sin(np.pi * yy / h) ** 2
        pixels = np.ones((h, w, 4), dtype=np.float32)
        pixels[:, :, :3] = np.asarray(color)[None, None, :] * (mottling * shade)[:, :, None]
        image = bpy.data.images.new(name, width=w, height=h)
        image.pixels.foreach_set(pixels.ravel())
        image.filepath_raw = os.path.join(OUT, name + ".png")
        image.file_format = "PNG"
        image.save()
        node = mat.node_tree.nodes.new("ShaderNodeTexImage")
        node.image = image
        mat.node_tree.links.new(node.outputs["Color"], shader.inputs["Base Color"])
    return mat


def mesh_object(name, vertices, faces, mat, weights, uvs=None):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    assert not mesh.validate(verbose=True), name + " generated invalid geometry"
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    mesh.materials.append(mat)
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    if uvs is not None:
        layer = mesh.uv_layers.new(name="UVMap")
        for polygon in mesh.polygons:
            for loop in polygon.loop_indices:
                layer.data[loop].uv = uvs[mesh.loops[loop].vertex_index]
    groups = {}
    for index, influences in enumerate(weights):
        for bone, weight in influences.items():
            if weight <= 1e-6:
                continue
            if bone not in groups:
                groups[bone] = obj.vertex_groups.new(name=bone)
            groups[bone].add([index], weight, "REPLACE")
    return obj


def ellipsoid(name, center, radii, mat, bone, rings=12, sides=20, tilt=0):
    vertices, uvs = [], []
    rotation = Matrix.Rotation(tilt, 3, "X")
    # Small polar rings avoid degenerate duplicate pole vertices.
    for i in range(rings + 1):
        phi = math.pi * (0.002 + 0.996 * i / rings)
        for j in range(sides):
            theta = 2 * math.pi * j / sides
            p = Vector((radii[0] * math.sin(phi) * math.cos(theta),
                        radii[1] * math.sin(phi) * math.sin(theta), radii[2] * math.cos(phi)))
            vertices.append(tuple(Vector(center) + rotation @ p))
            uvs.append((j / sides, i / rings))
    faces = []
    for i in range(rings):
        for j in range(sides):
            a, b = i * sides + j, i * sides + (j + 1) % sides
            faces.append((a, b, b + sides, a + sides))
    faces += [tuple(reversed(range(sides))), tuple(rings * sides + j for j in range(sides))]
    return mesh_object(name, vertices, faces, mat, [{bone: 1}] * len(vertices), uvs)


def tube(name, points, radii, mat, influences, sides=8):
    vertices, uvs = [], []
    points = [Vector(p) for p in points]
    for i, point in enumerate(points):
        tangent = (points[min(i + 1, len(points) - 1)] - points[max(i - 1, 0)]).normalized()
        reference = Vector((0, 0, 1)) if abs(tangent.z) < 0.9 else Vector((1, 0, 0))
        x = tangent.cross(reference).normalized()
        y = tangent.cross(x).normalized()
        for j in range(sides):
            angle = 2 * math.pi * j / sides
            vertices.append(tuple(point + float(radii[i]) * (x * math.cos(angle) + y * math.sin(angle))))
            uvs.append((i / (len(points) - 1), j / sides))
    faces = []
    for i in range(len(points) - 1):
        for j in range(sides):
            a, b = i * sides + j, i * sides + (j + 1) % sides
            faces.append((a, a + sides, b + sides, b))
    faces += [tuple(reversed(range(sides))), tuple((len(points) - 1) * sides + j for j in range(sides))]
    weights = [weight for weight in influences for _ in range(sides)]
    return mesh_object(name, vertices, faces, mat, weights, uvs)


def rig_object(name, definitions):
    armature = bpy.data.armatures.new(name)
    rig = bpy.data.objects.new(name, armature)
    bpy.context.collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    rig.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    for name, head, tail, parent in definitions:
        bone = armature.edit_bones.new(name)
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


def action(rig, name, frames, pose):
    animation = bpy.data.actions.new(name)
    animation.use_fake_user = True
    rig.animation_data.action = animation
    for frame in range(frames + 1):
        for bone in rig.pose.bones:
            bone.rotation_euler = (0, 0, 0)
        pose(2 * math.pi * frame / frames, frame / frames)
        for bone in rig.pose.bones:
            bone.keyframe_insert("rotation_euler", frame=frame + 1)
    for curve in animation.fcurves:
        for key in curve.keyframe_points:
            key.interpolation = "LINEAR"
    track = rig.animation_data.nla_tracks.new()
    track.name = name
    track.strips.new(name, 1, animation)
    track.mute = True
    return animation


def export(name, rig, parts, default_action, length, reference, notes):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in parts:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.join()
    model = parts[0]
    model.name = name
    modifier = model.modifiers.new("Armature", "ARMATURE")
    modifier.object = rig
    model.parent = rig
    rig.animation_data.action = bpy.data.actions[default_action]
    scene = bpy.context.scene
    scene.render.fps = 30
    scene.frame_start = 1
    scene.frame_end = int(rig.animation_data.action.frame_range[1])
    scene.frame_set(1)
    # Pack the source file so the .blend is portable along with the FBX/GLB.
    bpy.ops.file.pack_all()
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, name + ".blend"))
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, name + ".glb"), export_format="GLB",
        export_animations=True, export_skins=True, export_yup=True, export_animation_mode="ACTIONS")
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, name + ".fbx"), path_mode="COPY", embed_textures=True,
        add_leaf_bones=False, bake_anim=True, bake_anim_use_nla_strips=False, bake_anim_use_all_actions=True,
        axis_forward="-Z", axis_up="Y")
    metadata = {"asset": name, "display_name": notes[0], "length_metres": length,
        "scale_status": "placeholder; no calibrated measurement", "species_status": "unconfirmed",
        "reference": reference, "observations": notes[1:],
        "animations": [{"name": a.name, "seconds": (a.frame_range[1] - a.frame_range[0]) / 30,
                        "loop": a.name != "TailFlip"} for a in bpy.data.actions],
        "bones": len(rig.data.bones), "triangles": sum(len(p.vertices) - 2 for p in model.data.polygons)}
    with open(os.path.join(OUT, name + ".json"), "w") as stream:
        json.dump(metadata, stream, indent=2)
    print("MARINE:", json.dumps(metadata))


def build_eel():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    length = 0.65
    def point(s, x=0, z=0):
        return Vector((x * length, (s - 0.38) * length, z * length))
    skin = material("EelSkin", (0.12, 0.07, 0.11), 0.34, texture=True)
    fin = material("EelFin", (0.065, 0.04, 0.075), 0.45)
    eye = material("EelEye", (0.025, 0.035, 0.025), 0.13)
    iris = material("EelIris", (0.36, 0.38, 0.20), 0.22)
    mouth = material("EelMouth", (0.012, 0.007, 0.011), 0.5)
    joints = [0, 0.14] + list(np.linspace(0.20, 1, 17))
    definitions = [("root", point(0.12, z=-0.03), point(0.15, z=-0.03), None)]
    names, centers = [], []
    for i, (a, b) in enumerate(zip(joints, joints[1:])):
        name = "head" if i == 0 else f"body_{i:02}"
        definitions.append((name, point(a), point(b), "root" if i == 0 else names[-1]))
        names.append(name)
        centers.append((a + b) / 2)
    for side, sign in (("L", 1), ("R", -1)):
        definitions.append(("pectoral_" + side, point(0.16, sign * 0.035, -0.015),
                            point(0.22, sign * 0.085, -0.035), "body_01"))
    rig = rig_object("EelRig", definitions)
    def weight(s):
        k = min(max(int(np.searchsorted(centers, s)), 1), len(centers) - 1)
        t = float(np.clip((s - centers[k - 1]) / (centers[k] - centers[k - 1]), 0, 1))
        return {names[k - 1]: 1 - t, names[k]: t}
    def radius(s):
        return float(np.interp(s, [0, .025, .08, .18, .35, .55, .75, .90, 1],
                               [.012, .028, .045, .049, .043, .033, .023, .012, .0006]))
    vertices, uvs, weights = [], [], []
    count, sides = 100, 32
    for i in range(count + 1):
        s = i / count
        for j in range(sides):
            theta = 2 * math.pi * j / sides
            r = radius(s)
            vertices.append(point(s, r * 0.82 * math.cos(theta), r * math.sin(theta)))
            uvs.append((s, j / sides))
            weights.append(weight(s))
    faces = []
    for i in range(count):
        for j in range(sides):
            a, b = i * sides + j, i * sides + (j + 1) % sides
            faces.append((a, a + sides, b + sides, b))
    faces += [tuple(reversed(range(sides))), tuple(count * sides + j for j in range(sides))]
    parts = [mesh_object("EelBody", vertices, faces, skin, weights, uvs)]
    # Narrow dorsal/ventral ribbons follow the long tapered tail seen in the footage.
    for sign in (1, -1):
        verts, faces, weights = [], [], []
        for i in range(61):
            s = .30 + .70 * i / 60
            span = .018 * math.sin(math.pi * i / 60) ** .7
            for edge in (0, 1):
                verts.append(point(s, 0, sign * (radius(s) * .93 + span * edge)))
                weights.append(weight(s))
        for i in range(60):
            faces.append((2*i, 2*i+1, 2*i+3, 2*i+2))
        ribbon = mesh_object("TailRibbon", verts, faces, fin, weights)
        bpy.ops.object.select_all(action="DESELECT")
        ribbon.select_set(True)
        bpy.context.view_layer.objects.active = ribbon
        thickness = ribbon.modifiers.new("Membrane thickness", "SOLIDIFY")
        thickness.thickness = .0006 * length
        bpy.ops.object.modifier_apply(modifier=thickness.name)
        parts.append(ribbon)
    for side, sign in (("L", 1), ("R", -1)):
        parts.append(ellipsoid("Pectoral_" + side, point(.185, sign * .055, -.024),
                               (.027*length, .043*length, .0025*length), fin, "pectoral_" + side, tilt=-.2))
        parts.append(ellipsoid("EyeSocket_" + side, point(.06, sign * .027, .017),
                               (.009*length, .012*length, .008*length), iris, "head"))
        parts.append(ellipsoid("Eye_" + side, point(.059, sign * .032, .019),
                               (.005*length, .007*length, .005*length), eye, "head"))
        points = [point(s, sign * (.014 + .019*t), -.008 - .014*t) for t, s in zip(np.linspace(0, 1, 16), np.linspace(.004, .09, 16))]
        parts.append(tube("MouthSeam", points, [.0012*length]*16, mouth, [{"head": 1}]*16))
        for g in range(2):
            points = [point(.155 + g*.009, sign*.035, z) for z in np.linspace(-.016, .018, 8)]
            parts.append(tube("GillOpening", points, [.001*length]*8, mouth, [{"body_01": 1}]*8))
    for name, frames, amplitude, turn in [("Swim", 54, 1, 0), ("Glide", 90, .17, 0),
                                          ("TurnLeft", 54, .85, -1), ("TurnRight", 54, .85, 1)]:
        def pose(phase, t, amplitude=amplitude, turn=turn):
            previous = 0
            for bone, s in zip(names, centers):
                a = .007 + .065 * s**1.8
                slope = amplitude * ((.117*s**.8)*math.sin(phase-2*math.pi*s/.85)
                                     - a*2*math.pi/.85*math.cos(phase-2*math.pi*s/.85))
                angle = -math.atan(slope) + turn * 1.35 * (s - .12)
                rotate_world(rig, bone, angle - previous)
                previous = angle
            for side, sign in (("L", 1), ("R", -1)):
                rotate_world(rig, "pectoral_" + side, sign * (.06*math.sin(phase-.4) + turn*sign*.18), "Y")
        action(rig, name, frames, pose)
    export("eel_like_fish", rig, parts, "Swim", length,
        [{"file": "Solo251012_165605.mp4", "seconds": 40}, {"file": "Solo251012_165105.mp4", "seconds": 20}],
        ["Eel-like fish", "Long plum/brown body, rounded snout, small paired fins and tapered tail visible in lander footage.",
         "Body thickness, fin membrane details and unseen underside are authored approximations."])


def build_prawn():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    length = .16
    def point(s, x=0, z=0):
        return Vector((x * length, (s - .4) * length, z * length))
    def abdomen_z(s):
        t = max(0, (s - .42) / .58)
        return .045 + .028*math.sin(math.pi*t) - .095*t*t
    def abdomen_radius(s):
        return float(np.interp(s, [.40, .49, .57, .66, .75, .84, .94, 1.0],
                               [.075, .079, .073, .063, .053, .043, .027, .019]))
    shell = material("PrawnShell", (.48, .12, .065), .30, texture=True)
    joint = material("PrawnJoint", (.30, .065, .034), .43)
    limb = material("PrawnLimb", (.27, .055, .028), .36)
    eye = material("PrawnEye", (.012, .008, .006), .10)
    definitions = [("root", point(.3, z=.02), point(.35, z=.02), None),
                   ("carapace", point(.05, z=.05), point(.44, z=.05), "root")]
    abdomen = []
    for i in range(6):
        a, b = .43+i*.085, .43+(i+1)*.085
        name = f"abdomen_{i+1:02}"
        definitions.append((name, point(a, z=abdomen_z(a)), point(b, z=abdomen_z(b)), "carapace" if i == 0 else abdomen[-1]))
        abdomen.append(name)
    leg_points = {}
    for side, sign in (("L", 1), ("R", -1)):
        for i in range(5):
            s = .16 + i*.067
            points = [point(s, sign*.052, -.010), point(s+.025, sign*(.142+i*.009), -.050),
                      point(s-.085+i*.029, sign*(.205+i*.014), -.17)]
            base, tip = f"leg_{side}_{i+1:02}", f"leg_tip_{side}_{i+1:02}"
            definitions += [(base, points[0], points[1], "carapace"), (tip, points[1], points[2], base)]
            leg_points[base] = points
        base = point(.035, sign*.055, .09)
        middle = point(-.31, sign*.20, .13)
        tip = point(-.72, sign*.34, .10)
        definitions += [("antenna_"+side, base, middle, "carapace"),
                        ("antenna_tip_"+side, middle, tip, "antenna_"+side)]
    rig = rig_object("PrawnRig", definitions)
    parts = []

    def shell_surface(name, start, end, profile, influences, mat, rows=24, sides=48, pleura=False):
        """Longitudinal cuticle, rather than a string of closed round beads.

        The abdominal skirts curve below each flank; each rear edge overlaps
        the next plate. A continuous weighted inner abdomen covers flexed joints.
        """
        verts, faces, weights, uvs = [], [], [], []
        for row in range(rows + 1):
            t = row / rows
            s = start + (end - start) * t
            width, height, center = profile(s, t)
            for col in range(sides):
                theta = 2 * math.pi * col / sides
                x, z = width * math.sin(theta), height * math.cos(theta)
                if pleura:
                    # Broad, rounded side skirts, with a swept rear lower edge.
                    flank = math.exp(-((math.cos(theta) + .48) / .33)**2)
                    z -= .013 * flank * math.sin(math.pi * t)**.7
                verts.append(point(s, x, center + z))
                weights.append(influences(s, t))
                uvs.append((s, col / sides))
        for row in range(rows):
            for col in range(sides):
                a, b = row * sides + col, row * sides + (col + 1) % sides
                faces.append((a, b, b + sides, a + sides))
        faces += [tuple(reversed(range(sides))), tuple(rows * sides + j for j in range(sides))]
        parts.append(mesh_object(name, verts, faces, mat, weights, uvs))

    def carapace_profile(s, t):
        samples = [.015, .065, .14, .25, .36, .43, .475]
        width = float(np.interp(s, samples, [.024, .048, .070, .082, .080, .075, .070]))
        height = float(np.interp(s, samples, [.030, .057, .078, .088, .084, .077, .070]))
        return width, height, .046
    shell_surface("TaperedCarapace", .015, .475, carapace_profile,
                  lambda s, t: {"carapace": 1}, shell, rows=48)

    centers = [.4725 + i*.085 for i in range(6)]
    def soft_weights(s, t):
        k = min(max(int(np.searchsorted(centers, s)), 1), 5)
        blend = float(np.clip((s - centers[k-1]) / .085, 0, 1))
        return {abdomen[k-1]: 1-blend, abdomen[k]: blend}
    shell_surface("ContinuousAbdomen", .415, .985,
                  lambda s, t: (abdomen_radius(s)*.94, abdomen_radius(s)*.86, abdomen_z(s)),
                  soft_weights, joint, rows=72)
    for i, bone in enumerate(abdomen):
        s = .4725 + i*.085
        a, b = .43+i*.085, .43+(i+1)*.085
        def plate_profile(s, t):
            # Almost cylindrical taper: a tiny turned lip, never a bulging oval.
            edge = .0011 * math.exp(-((t-.94)/.055)**2)
            r = abdomen_radius(s) + edge
            return r, r*.94, abdomen_z(s)
        shell_surface(f"OverlappingPlate_{i+1:02}", a-.017, b+.009,
                      plate_profile, lambda s, t, bone=bone: {bone: 1}, shell, rows=16, pleura=True)
        r = abdomen_radius(s)
        if i < 5:
            for sign in (-1, 1):
                points = [point(s, sign*.026, abdomen_z(s)-r*.68),
                          point(s+.014, sign*.040, abdomen_z(s)-r-.018),
                          point(s+.042, sign*.053, abdomen_z(s)-r-.034)]
                parts.append(tube("SwimmeretStem", points, [.0035*length, .0024*length, .0008*length], limb, [{bone: 1}]*3))
                for fork in (-1, 1):
                    end = points[-1] + Vector((sign*fork*.009, .018, -.003))*length
                    parts.append(tube("SwimmeretFork", [points[1], end], [.002*length, .0004*length], limb, [{bone: 1}]*2, 6))
    for side, sign in (("L", 1), ("R", -1)):
        for i in range(5):
            base = f"leg_{side}_{i+1:02}"
            hip, knee, foot = leg_points[base]
            tip = f"leg_tip_{side}_{i+1:02}"
            ankle = knee.lerp(foot, .73) + Vector((sign*.004, -.008, .004))*length
            points = [hip, hip.lerp(knee, .36), knee, ankle, foot]
            parts.append(tube("JointedWalkingLeg", points,
                [v*length for v in (.0045, .0041, .0033, .0019, .00045)], limb,
                [{base: 1}, {base: 1}, {base: .5, tip: .5}, {tip: 1}, {tip: 1}]))
            # The front two pairs end in very small chelae, not thick rods.
            if i < 2:
                claw = foot + Vector((-sign*.006, -.011, .003))*length
                parts.append(tube("FineChela", [ankle, claw], [.0015*length, .0003*length], limb, [{tip: 1}]*2, 6))
        points = []
        influences = []
        for t in np.linspace(0, 1, 40):
            points.append(point(.035-.80*t, sign*(.055+.35*t-.055*t*t), .09+.065*math.sin(math.pi*t)))
            flex = float(np.clip((t-.3)/.4, 0, 1))
            influences.append({"antenna_"+side: 1-flex, "antenna_tip_"+side: flex})
        parts.append(tube("Antenna", points, list(np.linspace(.0026*length, .00025*length, 40)), limb, influences, 6))
        stalk = [point(.060, sign*.037, .085), point(.008, sign*.068, .122)]
        parts.append(tube("EyeStalk", stalk, [.007*length, .005*length], shell, [{"carapace": 1}]*2))
        parts.append(ellipsoid("Eye", stalk[-1], (.014*length, .018*length, .014*length), eye, "carapace", 12, 20))
        # Shorter feelers and mouth appendages are separate from the long antennae.
        for offset in range(2):
            points = [point(.03, sign*(.022+offset*.010), .060),
                      point(-.10, sign*(.050+offset*.018), .055),
                      point(-.28-offset*.06, sign*(.090+offset*.035), .040)]
            parts.append(tube("Antennule", points, [.0024*length, .0013*length, .00025*length], limb, [{"antenna_"+side: 1}]*3, 6))
        for i in range(3):
            points = [point(.08+i*.023, sign*.024, .015), point(.015+i*.025, sign*.048, -.030),
                      point(-.025+i*.02, sign*.018, -.048)]
            parts.append(tube("MouthAppendage", points, [.003*length, .002*length, .0004*length], limb, [{"carapace": 1}]*3, 6))
    rostrum = [point(.19, z=.129), point(.055, z=.129), point(-.08, z=.143), point(-.18, z=.149)]
    parts.append(tube("SlenderRostrum", rostrum, [v*length for v in (.008, .007, .004, .0003)], shell, [{"carapace": 1}]*4))
    for i in range(8):
        s = -.12 + i*.032
        z = float(np.interp(s, [-.18, -.08, .055, .19], [.149, .143, .129, .129]))
        points = [point(s, z=z+.002), point(s-.009, z=z+.015)]
        parts.append(tube("RostrumTooth", points, [.0018*length, .00015*length], shell, [{"carapace": 1}]*2, 5))

    def tail_leaf(name, root, end, width):
        # Tapered, shallowly cupped uropods with a fine setose border.
        axis = end-root
        across = Vector((axis.y, -axis.x, 0)).normalized()
        verts, faces, uvs = [], [], []
        rows, cols = 18, 8
        for row in range(rows+1):
            t = .002 + .996*row/rows
            span = width * math.sin(math.pi*t)**.70
            for col in range(cols+1):
                q = 2*col/cols-1
                p = root + axis*t + across*span*q
                p.z += length*(.004*math.sin(math.pi*t)*(1-q*q))
                verts.append(p)
                uvs.append((.83+.16*t, col/cols))
        for row in range(rows):
            for col in range(cols):
                a = row*(cols+1)+col
                faces.append((a, a+1, a+cols+2, a+cols+1))
        leaf = mesh_object(name, verts, faces, shell, [{abdomen[-1]: 1}]*len(verts), uvs)
        bpy.ops.object.select_all(action="DESELECT")
        leaf.select_set(True)
        bpy.context.view_layer.objects.active = leaf
        thickness = leaf.modifiers.new("Thin cuticle", "SOLIDIFY")
        thickness.thickness = .0012*length
        bpy.ops.object.modifier_apply(modifier=thickness.name)
        parts.append(leaf)
        for edge in (-1, 1):
            for t in np.linspace(.28, .94, 11):
                p = root + axis*t + across*width*math.sin(math.pi*t)**.70*edge
                end_hair = p + across*.006*length*edge + axis*.026
                parts.append(tube("TailSeta", [p, end_hair], [.00035*length, .00008*length], limb, [{abdomen[-1]: 1}]*2, 5))
    for sign in (-1, 1):
        tail_leaf("OuterUropod", point(.925, sign*.012, -.033), point(1.075, sign*.107, -.063), .027*length)
        tail_leaf("InnerUropod", point(.942, sign*.008, -.038), point(1.12, sign*.052, -.067), .024*length)
    tail_leaf("PointedTelson", point(.925, z=-.023), point(1.13, z=-.058), .019*length)
    for name, frames in [("Idle", 90), ("Swim", 48), ("Feed", 72), ("TailFlip", 30)]:
        def pose(phase, t, name=name):
            for i, bone in enumerate(abdomen):
                curl = .025*math.sin(phase-i*.5)
                if name == "Swim": curl = .07*math.sin(phase-i*.6)
                if name == "TailFlip": curl += .36*math.sin(math.pi*t)**4
                rotate_world(rig, bone, curl, "X")
            for side, sign in (("L", 1), ("R", -1)):
                for i in range(5):
                    swing = phase-i*.75+(0 if sign == 1 else math.pi)
                    amplitude = .20 if name == "Swim" else .055
                    if name == "Feed" and i < 2: amplitude = .34
                    rotate_world(rig, f"leg_{side}_{i+1:02}", sign*amplitude*math.sin(swing), "Z")
                    rotate_world(rig, f"leg_tip_{side}_{i+1:02}", amplitude*math.cos(swing), "X")
                rotate_world(rig, "antenna_"+side, sign*.09*math.sin(phase+sign*.4), "Z")
                rotate_world(rig, "antenna_tip_"+side, sign*.12*math.sin(phase-.8+sign*.4), "Z")
        action(rig, name, frames, pose)
    export("deep_sea_prawn", rig, parts, "Idle", length,
        [{"file": "Solo251012_173605.mp4", "seconds": 40}, {"file": "Solo251012_173605.mp4", "seconds": 60}],
        ["Red deep-sea prawn", "Red-orange segmented abdomen, carapace, stalked eyes, thin legs and long antennae visible beneath the bait.",
         "Continuous tapered abdomen beneath six overlapping cuticle plates, finer jointed appendages and cupped uropods replace the former bead geometry.",
         "Occluded appendages and underside are authored approximations; shell transparency is approximated by an opaque game material."])


if args.only != "prawn":
    build_eel()
if args.only != "eel":
    build_prawn()
