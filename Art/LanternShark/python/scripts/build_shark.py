"""Build a rigged, textured, animated lantern shark in Blender from a measured lateral profile.

Run:  blender -b -P scripts/build_shark.py -- --profile work/profile.json --tex work/tex --out out

Conventions
  s in [0, 1]  position along the body (0 = snout tip, 1 = caudal tip), in units of total length.
  Blender axes: head points to -Y (exports as +Z forward in glTF / Unity), +Z up, X lateral.
"""
import sys, os, json, math, argparse
import numpy as np
import bpy, bmesh
from mathutils import Vector, Matrix

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
ap = argparse.ArgumentParser()
ap.add_argument("--profile", required=True)
ap.add_argument("--tex", required=True)
ap.add_argument("--out", required=True)
ap.add_argument("--length", type=float, default=0.45, help="total length in metres")
ap.add_argument("--tailbeat", type=float, default=0.75, help="tail beats per second")
ap.add_argument("--fps", type=int, default=30)
ap.add_argument("--render", action="store_true", help="also render preview images")
A = ap.parse_args(argv)
os.makedirs(A.out, exist_ok=True)

L = A.length
ORIGIN_S = 0.40            # pivot point along the body (roughly centre of mass)
SUPER_N = 2.15             # cross-section superellipse exponent (shared with gen_textures.py)
RING_VERTS = 72

# ------------------------------------------------------------------ profile
P = json.load(open(A.profile))
px = np.array(P["x"]); ptop = np.array(P["top"]); pbot = np.array(P["bottom"])


def smooth1d(a, k=7):
    a = np.copy(a); m = np.isnan(a)
    a[m] = np.interp(np.flatnonzero(m), np.flatnonzero(~m), a[~m])
    pad = np.pad(a, k // 2, mode="edge")
    return np.convolve(pad, np.ones(k) / k, mode="valid")


ptop, pbot = smooth1d(ptop), smooth1d(pbot)
top_at = lambda s: float(np.interp(s, px, ptop))
bot_at = lambda s: float(np.interp(s, px, pbot))


def bridge(f, a, b):
    """f with the interval [a, b] replaced by a straight line (removes a fin from the outline)."""
    fa, fb = f(a), f(b)
    return lambda s: fa + (fb - fa) * (s - a) / (b - a) if a < s < b else f(s)


# fins removed -> body envelope
D1 = (0.370, 0.485)      # first dorsal fin base
D2 = (0.620, 0.735)      # second dorsal fin base
PV = (0.550, 0.650)      # pelvic fins
TAIL0 = 0.745            # start of caudal fin
TIP = 0.99

_bt = bridge(bridge(top_at, *D1), *D2)
_bb = bridge(bot_at, *PV)
_ped_depth = _bt(TAIL0) - _bb(TAIL0)


def body_top(s):
    if s <= TAIL0:
        return _bt(s)
    # along the caudal axis the body follows the upper lobe's leading edge
    return top_at(s) - 0.004 * (s - TAIL0) / (TIP - TAIL0)


def body_bot(s):
    if s <= TAIL0:
        return _bb(s)
    t = min((s - TAIL0) / (TIP - TAIL0), 1.0)
    return body_top(s) -(_ped_depth * (1 - t) ** 1.3 + 0.004 * (1 - t) + 0.0015)


def width_ratio(s):
    # half-width / half-height: depressed head, compressed tail
    return float(np.interp(s, [0, .025, .06, .12, .20, .30, .50, .70, .80, 1.0],
                              [.65, .82, 1.04, 1.12, 1.03, .95, .86, .74, .60, .50]))


def section(s):
    t, b = body_top(s), body_bot(s)
    a = max((t - b) / 2, 1e-4)
    # Round the very tip instead of closing a full-width ring with a flat cap.
    # The measured envelope is unchanged behind the first 2.5% of body length.
    nose_t = min(max(s / .025, 0), 1)
    a *= max(.001, math.sqrt(nose_t * (2 - nose_t)))
    half_width = a * width_ratio(s)
    # The side silhouette alone made a round, capsule-like rostrum. Give the
    # anterior head the depressed cross-section visible in the oblique footage.
    flatten = float(np.interp(s, [0, .03, .075, .12, .20, .28], [.72, .72, .78, .90, 1, 1]))
    return (t + b) / 2, a * flatten, half_width


def W(s, x, z):
    """normalised body coords -> Blender world coords (metres)."""
    return Vector((x * L, (s - ORIGIN_S) * L, z * L))


def ring_point(s, th):
    c, a, b = section(s)
    sx, cz = math.sin(th), math.cos(th)
    x = b * math.copysign(abs(sx) ** (2 / SUPER_N), sx)
    z = c - a * math.copysign(abs(cz) ** (2 / SUPER_N), cz)
    theta = min(th, 2 * math.pi - th)
    # Shallow anatomical folds change the highlights as the head turns. Keep the
    # measured dorsal/ventral outline intact; relief is confined to the flanks.
    eye_th = math.acos(-0.30 ** (SUPER_N / 2))
    eye_r = math.sqrt(((s - .087) / .022) ** 2 + ((theta - eye_th) / .33) ** 2)
    relief = -.0009 * math.exp(-eye_r * eye_r * 2)
    relief += .0003 * math.exp(-((eye_r - 1.05) / .18) ** 2)
    for k in range(5):
        gate = math.exp(-((theta - 1.45) / (.24 - .008 * k)) ** 6)
        gill_s = .150 + .0115 * k + .006 * (theta - 1.45) ** 2
        relief -= .00055 * math.exp(-((s - gill_s) / .0011) ** 2) * gate
        relief += .00022 * math.exp(-((s - gill_s - .0015) / .0012) ** 2) * gate
    mouth_s = .084 + .040 * (min(theta, 1.30) / 1.30) ** 2
    relief -= .0005 * math.exp(-((s - mouth_s) / .0012) ** 2) * math.exp(-(theta / 1.30) ** 12)
    relief -= .0007 * math.exp(-((s - .118) / .004) ** 2 - ((theta - 2.05) / .075) ** 2)
    relief -= .0008 * math.exp(-((s - .025) / .005) ** 2 - ((theta - .66) / .13) ** 2)
    x += relief * sx
    z -= relief * cz
    return x, z


# ------------------------------------------------------------------ helpers
def new_obj(name, bm, mat_index_list=None):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me); bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    for p in me.polygons:
        p.use_smooth = True
    return ob


def apply_mods(ob):
    bpy.context.view_layer.objects.active = ob
    for o in bpy.context.selected_objects:
        o.select_set(False)
    ob.select_set(True)
    for m in list(ob.modifiers):
        bpy.ops.object.modifier_apply(modifier=m.name)


def image(path, colorspace="sRGB"):
    img = bpy.data.images.load(os.path.abspath(path))
    img.colorspace_settings.name = colorspace
    return img


# ------------------------------------------------------------------ body tube
def body_samples():
    # dense near the snout and tail tip
    u = np.linspace(0, 1, 176)
    s = 0.5 - 0.5 * np.cos(np.pi * u)             # cosine spacing
    s = s * (TIP - 0.0003) + 0.0003
    folds = [g + delta for g in (.150 + .0115 * k for k in range(5))
             for delta in (-.003, -.0015, 0, .0015, .0035)]
    return np.unique(np.concatenate((s, folds, np.linspace(.055, .12, 25))))


def build_body():
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    jaw_layer = bm.verts.layers.float.new("jaw_w")
    # Split the ventral mouth line so the lower lip can open without stretching
    # a closed tube across the opening. The two corners remain welded.
    mouth_ring = 0.084
    ss = sorted(list(body_samples()) + [mouth_ring])
    mouth_i = ss.index(mouth_ring)
    mouth_j = 15
    rings = []
    for s in ss:
        ring = []
        for j in range(RING_VERTS):
            th = 2 * math.pi * j / RING_VERTS
            theta = min(th, 2 * math.pi - th)
            # Follow the same curved mouth line as the skin texture.
            warp = max(0, 1 - abs(s - mouth_ring) / mouth_ring)
            q = s + 0.040 * (min(theta, 1.30) / 1.30) ** 2 * warp
            x, z = ring_point(q, th)
            v = bm.verts.new(W(q, x, z))
            if s > mouth_ring:
                side_weight = max(0, 1 - (theta / (mouth_j * 2 * math.pi / RING_VERTS)) ** 2)
                v[jaw_layer] = side_weight * max(0, 1 - (s - mouth_ring) / 0.10) ** 2
            ring.append(v)
        rings.append(ring)
    lower_lip = list(rings[mouth_i])
    for j in range(RING_VERTS):
        theta = min(j, RING_VERTS - j) * 2 * math.pi / RING_VERTS
        if min(j, RING_VERTS - j) < mouth_j:
            v = bm.verts.new(rings[mouth_i][j].co)
            v[jaw_layer] = max(0, 1 - (theta / (mouth_j * 2 * math.pi / RING_VERTS)) ** 2)
            lower_lip[j] = v
    c0, _, _ = section(ss[0])
    nose = bm.verts.new(W(0.0, 0, (top_at(0.0) + bot_at(0.0)) / 2 * 0.3 + c0 * 0.7))
    cT, _, _ = section(TIP)
    tail = bm.verts.new(W(TIP + 0.004, 0, cT))

    def uvv(j):
        return j / RING_VERTS
    for i in range(len(ss) - 1):
        for j in range(RING_VERTS):
            j2 = (j + 1) % RING_VERTS
            # winding chosen so normals face outward
            front = lower_lip if i == mouth_i else rings[i]
            f = bm.faces.new((front[j], front[j2], rings[i + 1][j2], rings[i + 1][j]))
            vs = (uvv(j), uvv(j) + 1 / RING_VERTS, uvv(j) + 1 / RING_VERTS, uvv(j))
            us = tuple(v.co.y / L + ORIGIN_S for v in f.verts)
            for lp, uu, vv in zip(f.loops, us, vs):
                lp[uv].uv = (uu, vv)
    for cap, ring, s_cap, s_ring, flip in ((nose, rings[0], 0.0, ss[0], False), (tail, rings[-1], 1.0, ss[-1], True)):
        for j in range(RING_VERTS):
            j2 = (j + 1) % RING_VERTS
            vs = (ring[j], ring[j2], cap) if flip else (ring[j2], ring[j], cap)
            f = bm.faces.new(vs)
            for lp in f.loops:
                if lp.vert is cap:
                    lp[uv].uv = (s_cap, (j + 0.5) / RING_VERTS)
                else:
                    jj = ring.index(lp.vert)
                    lp[uv].uv = (s_ring, (jj if not (jj == 0 and j == RING_VERTS - 1) else RING_VERTS) / RING_VERTS)
    # Dark inner palate and mouth floor close the cavity behind the lips.
    c, a, _ = section(0.155)
    throat = bm.verts.new(W(0.155, 0, c - a * 0.45))
    lip_indices = [j % RING_VERTS for j in range(-mouth_j, mouth_j + 1)]
    for ja, jb in zip(lip_indices, lip_indices[1:]):
        for lip, reverse in ((rings[mouth_i], False), (lower_lip, True)):
            verts = (lip[ja], lip[jb], throat)
            f = bm.faces.new(tuple(reversed(verts)) if reverse else verts)
            f.material_index = 1
    bm.normal_update()
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return new_obj("Body", bm)


# ------------------------------------------------------------------ fins
def band_fin(name, s_list, lower, upper, place, rows=7, thickness=0.004):
    """Fin as a grid between two curves in its own plane.

    lower(s), upper(s): extent in the fin's span direction (normalised units)
    place(s, w) -> Vector: world position for body position s and span coordinate w
    UV: u = s, v = row fraction (root 0 .. margin 1)
    """
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    grid = []
    for s in s_list:
        lo, hi = lower(s), upper(s)
        hi = max(hi, lo + 1e-4)
        grid.append([bm.verts.new(place(s, lo + (hi - lo) * r / (rows - 1))) for r in range(rows)])
    for i in range(len(s_list) - 1):
        for r in range(rows - 1):
            f = bm.faces.new((grid[i][r], grid[i + 1][r], grid[i + 1][r + 1], grid[i][r + 1]))
            for lp, (ii, rr) in zip(f.loops, ((i, r), (i + 1, r), (i + 1, r + 1), (i, r + 1))):
                lp[uv].uv = (s_list[ii], rr / (rows - 1))
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    ob = new_obj(name, bm)
    m = ob.modifiers.new("solid", "SOLIDIFY")
    m.thickness = thickness * L; m.offset = 0; m.use_rim = True
    taper = ob.vertex_groups.new(name="FinThickness")
    for vertex in ob.data.vertices:
        # A soft fin root carries thickness; the margin tapers to a thin edge.
        column = min(range(len(s_list)), key=lambda i: abs(vertex.co.y / L + ORIGIN_S - s_list[i]))
        lo, hi = lower(s_list[column]), upper(s_list[column])
        row = min(range(rows), key=lambda r: (vertex.co - place(s_list[column], lo + (hi - lo) * r / (rows - 1))).length)
        taper.add([vertex.index], max(.05, (1 - row / (rows - 1)) ** .7), "REPLACE")
    m.vertex_group = taper.name
    m.thickness_vertex_group = .12
    apply_mods(ob)
    ob.vertex_groups.remove(ob.vertex_groups["FinThickness"])
    return ob


def lateral_place(s, z):
    return W(s, 0, z)


def build_fins():
    fins = []
    sink = 0.010
    # dorsal fins and caudal fin lie in the mid-sagittal plane
    for name, (a, b) in (("Dorsal1", D1), ("Dorsal2", D2)):
        sl = list(np.linspace(a, b, 24))
        fins.append(band_fin(name, sl, lambda s: body_top(s) - sink,
                             lambda s: max(top_at(s), body_top(s) - sink * 0.5), lateral_place, thickness=0.003))
    sl = list(np.linspace(TAIL0 - 0.02, 1.0, 46))
    fins.append(band_fin("Caudal", sl, lambda s: min(bot_at(s), body_bot(s)) if s > TAIL0 else body_bot(s) + sink,
                         lambda s: max(top_at(s), body_top(s)) if s > TAIL0 else body_top(s) - sink,
                         lateral_place, rows=9, thickness=0.003))

    # pelvic fins: lateral silhouette depth, splayed outward and down
    for side in (1, -1):
        def place(s, w, side=side):
            c, a, b = section(s)
            root = Vector((side * b * 0.45, 0, c - a * 0.80))
            d = Vector((side * 0.55, 0, -1)).normalized()
            p = root + d * (w)
            return W(s, p.x, p.z)
        sl = list(np.linspace(PV[0], PV[1] + 0.01, 18))
        fins.append(band_fin("Pelvic_" + ("L" if side > 0 else "R"), sl, lambda s: -0.006,
                             lambda s: max(body_bot(s) - bot_at(s), 0.0) * 1.15 + 0.002, place, rows=6))

    # pectoral fins (hidden in the side views): small, rounded, low on the flank
    PS0, PS1 = 0.205, 0.320
    def pec_span(s):
        t = (s - PS0) / (PS1 - PS0)
        return 0.075 * max(0.0, math.sin(math.pi * t)) ** 0.7 * (1 - 0.60 * t)
    for side in (1, -1):
        def place(s, w, side=side):
            c, a, b = section(s)
            root = Vector((side * b * 0.80, 0, c - a * 0.48))
            d = Vector((side * 1.0, 0, -0.30)).normalized()
            p = root + d * w
            sweep = 0.65 * w                       # rakes backward toward the tip
            return W(s + sweep, p.x, p.z)
        sl = list(np.linspace(PS0, PS1, 18))
        fins.append(band_fin("Pectoral_" + ("L" if side > 0 else "R"), sl, lambda s: -0.006, pec_span, place, rows=7, thickness=.002))
    return fins


# ------------------------------------------------------------------ eyes & spines
def build_eyes():
    eyes = []
    s = 0.087
    c, a, b = section(s)
    h = 0.30
    th = math.acos(-math.copysign(abs(h) ** (SUPER_N / 2), h))
    x, z = ring_point(s, th)
    for side in (1, -1):
        bm = bmesh.new()
        bmesh.ops.create_uvsphere(bm, u_segments=40, v_segments=24, radius=1.0)
        ob = new_obj("Eye_" + ("L" if side > 0 else "R"), bm)
        uv = ob.data.uv_layers.new(name="UVMap")
        for polygon in ob.data.polygons:
            for loop_index in polygon.loop_indices:
                point = ob.data.vertices[ob.data.loops[loop_index].vertex_index].co
                uv.data[loop_index].uv = (.5 + .5 * point.y, .5 + .5 * point.z)
        ob.scale = (0.0055 * L, 0.019 * L, 0.0095 * L)
        ob.location = W(s, side * (x - 0.0025), z)
        ob.rotation_euler = (0, side * -0.12, 0)
        apply_transform(ob)
        eyes.append(ob)
    return eyes


def build_spines():
    sp = []
    for name, (a, b), frac in (("Spine1", D1, 0.65), ("Spine2", D2, 0.95)):
        s0 = a + 0.012
        base = W(s0, 0, body_top(s0) - 0.004)
        fin_h = max(top_at(x) - body_top(x) for x in np.linspace(a, b, 40))
        tip = W(s0 + 0.03 * frac, 0, body_top(s0) + fin_h * frac)
        bm = bmesh.new()
        bmesh.ops.create_cone(bm, cap_ends=True, segments=12, radius1=0.002 * L, radius2=0.0002 * L, depth=1.0)
        ob = new_obj(name, bm)
        d = tip - base
        ob.scale = (1, 1, d.length)
        ob.rotation_euler = d.to_track_quat("Z", "Y").to_euler()
        ob.location = (base + tip) / 2
        apply_transform(ob)
        sp.append(ob)
    return sp


def apply_transform(ob):
    bpy.context.view_layer.objects.active = ob
    for o in bpy.context.selected_objects:
        o.select_set(False)
    ob.select_set(True)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)


# ------------------------------------------------------------------ materials
def make_materials():
    def principled(name):
        m = bpy.data.materials.new(name); m.use_nodes = True
        return m, m.node_tree.nodes["Principled BSDF"], m.node_tree
    def surface_maps(bsdf, nt, prefix, strength):
        normal = nt.nodes.new("ShaderNodeTexImage")
        normal.image = image(os.path.join(A.tex, prefix + "_Normal.png"), "Non-Color")
        bump = nt.nodes.new("ShaderNodeNormalMap")
        bump.inputs["Strength"].default_value = strength
        nt.links.new(normal.outputs["Color"], bump.inputs["Color"])
        nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
        smoothness = nt.nodes.new("ShaderNodeTexImage")
        smoothness.image = image(os.path.join(A.tex, prefix + "_Surface.png"), "Non-Color")
        roughness = nt.nodes.new("ShaderNodeMath"); roughness.operation = "SUBTRACT"
        roughness.inputs[0].default_value = 1
        nt.links.new(smoothness.outputs["Alpha"], roughness.inputs[1])
        nt.links.new(roughness.outputs[0], bsdf.inputs["Roughness"])
    body, bsdf, nt = principled("SharkBody")
    tex = nt.nodes.new("ShaderNodeTexImage"); tex.image = image(os.path.join(A.tex, "shark_body_basecolor.png"))
    em = nt.nodes.new("ShaderNodeTexImage"); em.image = image(os.path.join(A.tex, "shark_body_emission.png"))
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(em.outputs["Color"], bsdf.inputs["Emission Color"])
    bsdf.inputs["Emission Strength"].default_value = 0.04
    bsdf.inputs["Roughness"].default_value = 0.42          # satin sheen seen in the lander footage
    bsdf.inputs["Specular IOR Level"].default_value = 0.5
    surface_maps(bsdf, nt, "SharkSkin", .15)

    fin, bsdf, nt = principled("SharkFin")
    tex = nt.nodes.new("ShaderNodeTexImage"); tex.image = image(os.path.join(A.tex, "shark_fin_basecolor.png"))
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.5
    surface_maps(bsdf, nt, "FinDetail", .12)

    eye, bsdf, nt = principled("SharkEye")
    tex = nt.nodes.new("ShaderNodeTexImage"); tex.image = image(os.path.join(A.tex, "shark_eye_basecolor.png"))
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Roughness"].default_value = 0.10
    bsdf.inputs["Coat Weight"].default_value = 1.0

    spine, bsdf, _ = principled("SharkSpine")
    bsdf.inputs["Base Color"].default_value = (0.075, 0.070, 0.065, 1)
    bsdf.inputs["Roughness"].default_value = 0.35
    return body, fin, eye, spine


# ------------------------------------------------------------------ rig
JOINTS = [0.0, 0.12, 0.22, 0.31, 0.40, 0.47, 0.54, 0.60, 0.66, 0.71, 0.76, 0.81, 0.86, 0.91, 0.955, 1.0]
ROOT_J = JOINTS.index(0.31)


def axis_point(s):
    s = min(max(s, 0.0), TIP)
    c, _, _ = section(s)
    return W(s, 0, c)


def build_rig():
    arm = bpy.data.armatures.new("SharkRig")
    ob = bpy.data.objects.new("SharkRig", arm)
    bpy.context.collection.objects.link(ob)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm.edit_bones
    root = eb.new("root"); root.head = axis_point(JOINTS[ROOT_J]) + Vector((0, 0, -0.05 * L)); root.tail = root.head + Vector((0, 0.05 * L, 0))
    bones = {}
    # head chain: from the root joint forward to the snout
    parent = root
    for k, i in enumerate(range(ROOT_J, 0, -1)):
        b = eb.new(f"head_{k+1:02d}")
        b.head = axis_point(JOINTS[i]); b.tail = axis_point(JOINTS[i - 1]); b.roll = 0
        b.parent = parent; b.use_connect = parent is not root
        bones[b.name] = ((JOINTS[i - 1], JOINTS[i]), "head"); parent = b
    parent = root
    for k, i in enumerate(range(ROOT_J, len(JOINTS) - 1)):
        b = eb.new(f"spine_{k+1:02d}")
        b.head = axis_point(JOINTS[i]); b.tail = axis_point(JOINTS[i + 1]); b.roll = 0
        b.parent = parent; b.use_connect = parent is not root
        bones[b.name] = ((JOINTS[i], JOINTS[i + 1]), "spine"); parent = b
    for side, sx in (("L", 1), ("R", -1)):
        c, a, w = section(0.24)
        b = eb.new(f"pectoral_{side}")
        b.head = W(0.24, sx * w * 0.8, c - a * 0.55)
        tip = b.head + Vector((sx * 0.06 * L, 0.02 * L, -0.03 * L))
        b.tail = b.head.lerp(tip, 0.55)
        b.parent = eb["head_01"]
        flex = eb.new(f"pectoral_tip_{side}")
        flex.head = b.tail
        flex.tail = tip
        flex.parent = b
        flex.use_connect = True
    for name, s, side, parent in (("dorsal_1", .415, 0, "spine_02"),
                                  ("dorsal_2", .675, 0, "spine_06"),
                                  ("pelvic_L", .585, 1, "spine_04"),
                                  ("pelvic_R", .585, -1, "spine_04")):
        c, a, width = section(s)
        b = eb.new(name)
        b.head = W(s, side * width * .5, c + a if not side else c - a * .8)
        b.tail = b.head + Vector((side * .025 * L, .015 * L, (.025 if not side else -.018) * L))
        b.parent = eb[parent]
    for side, sx in (("L", 1), ("R", -1)):
        c, a, width = section(.175)
        b = eb.new("gill_" + side)
        b.head = W(.155, sx * width * .6, c)
        b.tail = W(.205, sx * width * .6, c)
        b.parent = eb["head_02"]
    b = eb.new("jaw")
    c, a, _ = section(0.155)
    b.head = W(0.155, 0, c - a * 0.45)
    b.tail = W(0.084, 0, bot_at(0.084))
    b.parent = eb["head_02"]
    bpy.ops.object.mode_set(mode="OBJECT")
    return ob, bones


def skin(mesh_ob, rig_ob, bones):
    """Smooth hat-function weights along the body axis; pectoral fins blend to their own bone."""
    me = mesh_ob.data
    names = list(bones.keys())
    centres = np.array([(r[0] + r[1]) / 2 for (r, _) in bones.values()])
    order = np.argsort(centres); centres = centres[order]; names = [names[i] for i in order]
    groups = {n: mesh_ob.vertex_groups.new(name=n) for n in names}
    for side in ("L", "R"):
        groups[f"pectoral_{side}"] = mesh_ob.vertex_groups.new(name=f"pectoral_{side}")
        groups[f"pectoral_tip_{side}"] = mesh_ob.vertex_groups.new(name=f"pectoral_tip_{side}")
    groups["jaw"] = mesh_ob.vertex_groups.new(name="jaw")
    flex_names = {1: "dorsal_1", 2: "dorsal_2", 3: "pelvic_L", 4: "pelvic_R"}
    for name in list(flex_names.values()) + ["gill_L", "gill_R"]:
        groups[name] = mesh_ob.vertex_groups.new(name=name)
    pec_flag = me.attributes.get("pec_side")
    pec_w = me.attributes.get("pec_w")
    jaw_w = me.attributes.get("jaw_w")
    assert jaw_w is not None and max(d.value for d in jaw_w.data) > 0.99, "Missing lower-lip weights"
    # Adding deform weights can reallocate mesh custom data. Copy these values
    # before the first vertex_groups.add instead of keeping stale RNA handles.
    pec_sides = [d.value for d in pec_flag.data] if pec_flag else [0] * len(me.vertices)
    pec_weights = [d.value for d in pec_w.data] if pec_w else [0] * len(me.vertices)
    jaw_weights = [d.value for d in jaw_w.data]
    fin_ids = [d.value for d in me.attributes["fin_id"].data]
    fin_weights = [d.value for d in me.attributes["fin_w"].data]
    for v in me.vertices:
        s = v.co.y / L + ORIGIN_S
        s = min(max(s, centres[0]), centres[-1])
        k = int(np.searchsorted(centres, s)); k = min(max(k, 1), len(centres) - 1)
        t = (s - centres[k - 1]) / (centres[k] - centres[k - 1])
        w = {names[k - 1]: 1 - t, names[k]: t}
        side = pec_sides[v.index]
        if side:
            span = pec_weights[v.index]
            pw = min(span / 0.30, 1.0)
            pw = pw * pw * (3 - 2 * pw)
            flex = min(max((span - 0.35) / 0.65, 0), 1)
            flex = 0.85 * flex * flex * (3 - 2 * flex)
            nm = f"pectoral_{'L' if side > 0 else 'R'}"
            tip_nm = f"pectoral_tip_{'L' if side > 0 else 'R'}"
            w = {n: x * (1 - pw) for n, x in w.items()}
            w[nm] = pw * (1 - flex)
            w[tip_nm] = pw * flex
        jw = jaw_weights[v.index]
        if jw > 0:
            # Jaw and upper lip share the same parent so the seam stays closed
            # throughout swimming, including during head counter-motion.
            w = {"head_02": 1 - jw, "jaw": jw}
        elif s < 0.18 and not side:
            w = {"head_02": 1}
        if fin_ids[v.index]:
            fw = fin_weights[v.index]
            fw = .9 * fw * fw * (3 - 2 * fw)
            w = {n: x * (1 - fw) for n, x in w.items()}
            w[flex_names[fin_ids[v.index]]] = fw
        elif .14 < s < .215 and not side and abs(v.co.x) > section(s)[2] * L * .5:
            c, a, _ = section(s)
            h = (v.co.z / L - c) / a
            gw = .8 * math.exp(-((s - .175) / .032) ** 6 - ((h + .08) / .50) ** 6)
            if gw > .001:
                w = {n: x * (1 - gw) for n, x in w.items()}
                w["gill_L" if v.co.x > 0 else "gill_R"] = gw
        w = {n: x for n, x in w.items() if x > 1e-5}
        total = sum(w.values())
        for n, x in w.items():
            groups[n].add([v.index], x / total, "REPLACE")
    mod = mesh_ob.modifiers.new("Armature", "ARMATURE"); mod.object = rig_ob
    mesh_ob.parent = rig_ob


def tag_pectoral(ob, side):
    """Mark pectoral fin verts with blend weight = distance from the fin root (0 root .. 1 tip)."""
    me = ob.data
    me.attributes.new("pec_side", "INT", "POINT")
    me.attributes.new("pec_w", "FLOAT", "POINT")
    # Creating the second layer may invalidate the first layer's RNA handle.
    fl = me.attributes["pec_side"]
    fw = me.attributes["pec_w"]
    xs = np.array([abs(v.co.x) for v in me.vertices])
    lo, hi = xs.min(), xs.max()
    for v in me.vertices:
        fl.data[v.index].value = side
        fw.data[v.index].value = float(np.clip((abs(v.co.x) - lo) / (hi - lo), 0, 1))


def tag_fin_flex(ob):
    ids = {"Dorsal1": 1, "Dorsal2": 2, "Pelvic_L": 3, "Pelvic_R": 4}
    if ob.name not in ids:
        return
    ob.data.attributes.new("fin_id", "INT", "POINT")
    ob.data.attributes.new("fin_w", "FLOAT", "POINT")
    for v in ob.data.vertices:
        s = v.co.y / L + ORIGIN_S
        if ob.name.startswith("Dorsal"):
            span = (v.co.z / L - body_top(s)) / max(.008, top_at(s) - body_top(s))
        else:
            _, _, width = section(s)
            span = (abs(v.co.x) / L - width * .45) / .025
        ob.data.attributes["fin_id"].data[v.index].value = ids[ob.name]
        ob.data.attributes["fin_w"].data[v.index].value = float(np.clip(span, 0, 1))


def animate_actions(rig_ob, bones):
    scn = bpy.context.scene
    swim_frames = max(8, int(round(A.fps / A.tailbeat)))
    scn.render.fps = A.fps
    rig_ob.animation_data_create()
    lam = 0.95                                     # body wavelength (fraction of length)

    def amp(s):                                     # lateral amplitude envelope (fraction of length)
        if s >= 0.31:
            return 0.012 + 0.085 * ((s - 0.31) / 0.69) ** 2
        return 0.012 + 0.020 * ((0.31 - s) / 0.31) ** 2

    def slope(s, ph):
        h = 1e-3
        y = lambda q: amp(q) * math.sin(ph - 2 * math.pi * q / lam)
        return (y(s + h) - y(s - h)) / (2 * h)

    pbs = rig_ob.pose.bones
    for pb in pbs:
        pb.rotation_mode = "XYZ"
    specs = [
        ("Swim", swim_frames, 1.0, 0),
        ("Glide", swim_frames * 2, 0.12, 0),
        ("SwimFast", max(8, round(swim_frames * 0.6)), 1.35, 0),
        ("TurnLeft", swim_frames, 1.0, -1),
        ("TurnRight", swim_frames, 1.0, 1),
        ("Eat", round(A.fps * 2.4), 0.24, 0),
    ]
    for name, n_frames, amplitude, turn in specs:
        act = bpy.data.actions.new(name)
        act.use_fake_user = True
        rig_ob.animation_data.action = act
        for f in range(n_frames + 1):
            t = f / n_frames
            ph = 2 * math.pi * t
            world = {}
            for bone, ((a, b), kind) in bones.items():
                s = (a + b) / 2
                # A sustained C-bend with a delayed loading pulse down the body,
                # superimposed on the travelling tail beat.
                bend = turn * 1.40 * (s - 0.31) * (1 + 0.14 * math.sin(ph - 2.2 * s))
                stroke = amplitude * (1 + 0.20 * turn * math.sin(ph))
                world[bone] = -math.atan(slope(s, ph) * stroke) + bend
            for bone in bones:
                pb = pbs[bone]
                par = pb.parent.name if pb.parent and pb.parent.name in world else None
                pb.rotation_euler = (0, 0, world[bone] - (world[par] if par else 0))
            for side, sx in (("L", 1), ("R", -1)):
                inside = -turn * sx
                load = abs(turn)
                # Pitch and sweep the inside/outside fins differently. The tip
                # yields behind the fin root, keeping the membrane flexible.
                pitch = sx * math.radians(load * (5 + 15 * inside)
                    + amplitude * (4.5 + 7 * load) * math.sin(ph + 0.4 * sx))
                sweep = sx * math.radians(load * (6 + 12 * inside)
                    + amplitude * (3 + 6 * load) * math.sin(ph - 0.6))
                tip_pitch = sx * math.radians(-load * (4 + 7 * inside)
                    + amplitude * (5 + 10 * load) * math.sin(ph - 0.9 + 0.4 * sx))
                tip_sweep = sx * math.radians(amplitude * (2 + 5 * load) * math.sin(ph - 1.3))
                for bone_name, pitch_angle, sweep_angle in (
                    (f"pectoral_{side}", pitch, sweep),
                    (f"pectoral_tip_{side}", tip_pitch, tip_sweep),
                ):
                    basis = pbs[bone_name].bone.matrix_local.to_3x3()
                    rotation = Matrix.Rotation(sweep_angle, 3, "Z") @ Matrix.Rotation(pitch_angle, 3, "Y")
                    pbs[bone_name].rotation_euler = (basis.inverted() @ rotation @ basis).to_euler("XYZ")
            # Small delayed flex in the dorsal/pelvic fins, plus subtle gill
            # ventilation. These remain active during the quiet glide.
            for bone_name, phase in (("dorsal_1", .5), ("dorsal_2", 1.5), ("pelvic_L", 1.0), ("pelvic_R", 1.3)):
                angle = math.radians((1.2 + 2.8 * amplitude) * math.sin(ph - phase) + turn * 3)
                basis = pbs[bone_name].bone.matrix_local.to_3x3()
                rotation = Matrix.Rotation(angle, 3, "Y")
                pbs[bone_name].rotation_euler = (basis.inverted() @ rotation @ basis).to_euler("XYZ")
            for side in ("L", "R"):
                pbs["gill_" + side].scale = (1 + .025 * math.sin(ph), 1, 1)
            # Two bites with a closed mouth at both ends; no root translation.
            bite = 0
            if name == "Eat":
                for start, end, strength in ((0.08, 0.43, 1), (0.47, 0.80, 0.75)):
                    if start < t < end:
                        bite += strength * math.sin(math.pi * (t - start) / (end - start)) ** 2
            jaw_axis = pbs["jaw"].bone.matrix_local.to_3x3().inverted() @ Vector((1, 0, 0))
            pbs["jaw"].rotation_euler = jaw_axis * math.radians(28) * bite
            pbs["root"].rotation_euler = (0, 0, 0)
            for pb in pbs:
                pb.keyframe_insert("rotation_euler", frame=f + 1)
                if pb.name.startswith("gill_"):
                    pb.keyframe_insert("scale", frame=f + 1)
        for fc in act.fcurves:
            for kp in fc.keyframe_points:
                kp.interpolation = "LINEAR"
        # Named, muted NLA tracks give glTF and FBX the same explicit clip set.
        track = rig_ob.animation_data.nla_tracks.new()
        track.name = name
        track.strips.new(name, 1, act)
        track.mute = True
        print(f"BUILD: clip={name} frames={n_frames} seconds={n_frames / A.fps:.3f}")
    rig_ob.animation_data.action = bpy.data.actions["Swim"]
    scn.frame_start = 1; scn.frame_end = swim_frames + 1
    scn.frame_set(1)
    return swim_frames


# ------------------------------------------------------------------ main
bpy.ops.wm.read_factory_settings(use_empty=True)
mat_body, mat_fin, mat_eye, mat_spine = make_materials()
mat_mouth = bpy.data.materials.new("SharkMouth")
mat_mouth.use_nodes = True
mat_mouth.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.025, 0.008, 0.012, 1)
mat_mouth.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.7
mat_mouth.use_backface_culling = False

body = build_body(); body.data.materials.append(mat_body)
body.data.materials.append(mat_mouth)
fins = build_fins()
for f in fins:
    f.data.materials.append(mat_fin)
    if f.name.startswith("Pectoral"):
        tag_pectoral(f, 1 if f.name.endswith("L") else -1)
    tag_fin_flex(f)
eyes = build_eyes()
for e in eyes:
    e.data.materials.append(mat_eye)
spines = build_spines()
for s_ in spines:
    s_.data.materials.append(mat_spine)

# unify UV layer names so the join keeps one map
for ob in [body] + fins + eyes + spines:
    if not ob.data.uv_layers:
        ob.data.uv_layers.new(name="UVMap")
    ob.data.uv_layers[0].name = "UVMap"

bpy.ops.object.select_all(action="DESELECT")
for ob in [body] + fins + eyes + spines:
    ob.select_set(True)
bpy.context.view_layer.objects.active = body
bpy.ops.object.join()
shark = body; shark.name = "LanternShark"; shark.data.name = "LanternShark"

rig, bones = build_rig()
skin(shark, rig, bones)
for nm in ("pec_side", "pec_w", "jaw_w", "fin_id", "fin_w"):
    if shark.data.attributes.get(nm):
        shark.data.attributes.remove(shark.data.attributes[nm])
n_frames = animate_actions(rig, bones)

tris = sum(len(p.vertices) - 2 for p in shark.data.polygons)
print(f"BUILD: verts={len(shark.data.vertices)} tris={tris} bones={len(rig.data.bones)} swim_frames={n_frames} length={L}m")

bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(os.path.join(A.out, "lantern_shark.blend")))
bpy.ops.object.select_all(action="SELECT")
bpy.ops.export_scene.gltf(filepath=os.path.abspath(os.path.join(A.out, "lantern_shark.glb")), export_format="GLB",
                          export_animations=True, export_skins=True, export_yup=True, export_apply=False,
                          export_animation_mode="ACTIONS")
bpy.ops.export_scene.fbx(filepath=os.path.abspath(os.path.join(A.out, "lantern_shark.fbx")), path_mode="COPY",
                         embed_textures=True, add_leaf_bones=False, bake_anim=True,
                         bake_anim_use_nla_strips=False, bake_anim_use_all_actions=True,
                         axis_forward="-Z", axis_up="Y")
print("BUILD: exported")
