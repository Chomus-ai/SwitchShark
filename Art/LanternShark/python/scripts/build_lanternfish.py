"""Author an editable, generalized Indo-Pacific lanternfish exhibit model.

Blender 4.2 -b --python-exit-code 1 -P this.py -- --out models/marine_life
Mesh and textures are original approximations, not a scan or species identification.
Reference photographs inform anatomy only; no external image pixels are used.
"""
import argparse
import json
import math
import sys
from pathlib import Path
import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector

p = argparse.ArgumentParser()
p.add_argument('--out', type=Path, required=True)
out = p.parse_args(sys.argv[sys.argv.index('--')+1:]).out.resolve()
out.mkdir(parents=True, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
L = .08

def image(name, pixels, data=False):
    im = bpy.data.images.new(name, width=pixels.shape[1], height=pixels.shape[0])
    im.colorspace_settings.name = 'Non-Color' if data else 'sRGB'
    if pixels.shape[2] == 3:
        pixels = np.concatenate((pixels, np.ones((*pixels.shape[:2], 1))), axis=2)
    im.pixels.foreach_set(np.asarray(np.clip(pixels, 0, 1), dtype=np.float32).ravel())
    im.filepath_raw = str(out / (name+'.png'))
    im.file_format = 'PNG'
    im.save()
    return im

def texture_maps():
    h, w = 1024, 2048
    v, u = np.mgrid[:h, :w].astype(np.float32)
    u /= w
    v /= h
    theta = v*math.tau
    dorsal = np.clip(np.sin(theta), 0, 1)**1.7
    base = np.array([.18, .205, .22])[None,None,:]*(1-dorsal[...,None])
    base += np.array([.023, .033, .042])[None,None,:]*dorsal[...,None]
    # Small overlapping scale edges; restrained relief, not large reptile scales.
    rows = v*18
    stagger = (np.floor(rows)%2)*.5
    cell = ((u*38+stagger)%1)-.5
    arc = (rows%1) - (.34+.40*np.sqrt(np.clip(1-(cell*2)**2, 0, 1)))
    edges = np.exp(-(arc/.055)**2)
    rng = np.random.default_rng(4331)
    grain = rng.normal(0, 1, (h,w))
    scale_colors = rng.uniform(.88,1.10,(20,40))
    scale_shade = scale_colors[np.floor(rows).astype(int),np.floor(u*38+stagger).astype(int)]
    variation = .08*np.sin(u*32+np.sin(v*19)) + .01*grain - .12*edges
    base *= scale_shade[...,None]
    base *= (1+variation[...,None])
    # Broken silver-blue lateral highlights with a subdued brown dorsal surface.
    lateral = np.exp(-(np.sin(theta)/.28)**2)*np.clip((u-.22)*8,0,1)
    base += lateral[...,None]*np.array([.035,.065,.085])*(.6+.4*np.sin(u*83+v*27))[...,None]
    base = base*(1-dorsal[...,None]*.2)+dorsal[...,None]*np.array([.018,.012,.006])
    # A pale cheek/gill cover and dark upper head, with an authored opercular seam.
    head = np.exp(-((u-.21)/.095)**4)
    base *= (1-.16*head[...,None])
    seam = np.exp(-((u-(.247+.025*np.cos(theta*2)-.018*np.sin(theta)))/.0028)**2)
    seam *= np.clip(1-np.abs(np.sin(theta)), 0, 1)
    base *= (1-.62*seam[...,None])
    jaw = np.exp(-((np.sin(theta)-(-.33-.36*np.clip(u/.26,0,1)))/.018)**2)
    jaw *= ((u>.008)&(u<.26))
    base *= (1-.85*jaw[...,None])
    emission = np.zeros((h,w,3), dtype=np.float32)
    lenses = np.zeros((h,w), dtype=np.float32)
    rims = np.zeros_like(lenses)
    # Representative ventral/ventrolateral series. Arrangement is intentionally
    # labelled generalized; species-level light-organ patterns need curator review.
    organs = []
    for s in [.285,.33,.38,.43,.48,.535,.59,.64,.69,.74,.79,.835]:
        organs.append((s,-.88))
    for s,a in [(.29,-.34),(.40,-.27),(.50,-.08),(.58,-.35),(.66,-.37),(.78,-.40)]:
        organs.append((s,a))
    organs += [(.07,-.37),(.20,-.75),(.24,-.90)]
    for s, a in organs:
        for angle in [a, math.pi-a]:
            vp = (angle/math.tau)%1
            dv = np.minimum(np.abs(v-vp), 1-np.abs(v-vp))
            distance = ((u-s)/.0038)**2 + (dv/(.008 if s<.74 else .016))**2
            lenses = np.maximum(lenses, np.exp(-distance*2.8))
            rims = np.maximum(rims, np.exp(-distance*.85))
    base *= (1-.88*rims[...,None])
    base = base*(1-lenses[...,None]) + np.array([.16,.29,.33])*lenses[...,None]
    emission[:] = lenses[...,None]*np.array([.055,.36,.78])
    height = -edges*.20 + grain*.006 + lenses*.016
    dy = (np.roll(height,-1,0)-np.roll(height,1,0))*.5
    dx = (np.roll(height,-1,1)-np.roll(height,1,1))*.5
    normal = np.stack((-dx,dy,np.ones_like(height)), axis=-1)
    normal /= np.linalg.norm(normal,axis=-1,keepdims=True)
    surface = np.zeros((h,w,4), dtype=np.float32)
    surface[:,:,:3] = (.24-.19*dorsal)[...,None]
    surface[:,:,3] = np.clip(.59+.025*grain-.035*edges+.15*lenses, .36, .82)
    image('LanternfishSkin', base)
    image('LanternfishSkin_Emission', emission)
    image('LanternfishSkin_Normal', normal*.5+.5, True)
    image('LanternfishSkin_Surface', surface, True)
    image('LanternfishSkin_Occlusion', np.full((h,w,3), .98), True)
    fv, fu = np.mgrid[:256,:512].astype(np.float32)
    fu /= 512
    fv /= 256
    rays = np.sin(fu*math.pi*28 + .8*fv)
    fin = np.array([.16,.17,.145])*(.82+.18*fv[...,None])
    fin *= (1+.15*rays[...,None])
    opacity = .24+.52*np.clip(rays,0,1)**6
    image('LanternfishFin', np.concatenate((fin,opacity[...,None]),axis=-1))
    fn = np.stack((-.04*np.cos(fu*math.pi*28+.8*fv),np.zeros_like(fu),np.ones_like(fu)),axis=-1)
    fn /= np.linalg.norm(fn,axis=-1,keepdims=True)
    image('LanternfishFin_Normal', fn*.5+.5, True)
    fs = np.zeros((256,512,4),dtype=np.float32)
    fs[:,:,3] = .45+.025*rays
    image('LanternfishFin_Surface', fs, True)
    image('LanternfishFin_Occlusion', np.full((256,512,3),.99), True)
    y,x=np.mgrid[:256,:256].astype(np.float32)
    radius=np.sqrt(((x-127.5)/127.5)**2+((y-127.5)/127.5)**2)
    rim=np.exp(-((radius-.90)/.075)**2)
    eye=np.array([.004,.007,.009]) + rim[...,None]*np.array([.10,.12,.115])
    image('LanternfishEye',eye)

texture_maps()

def mat(name, color, roughness, tex=None):
    m=bpy.data.materials.new(name)
    m.use_nodes=True
    shader=m.node_tree.nodes['Principled BSDF']
    shader.inputs['Base Color'].default_value=(*color,1)
    shader.inputs['Roughness'].default_value=roughness
    if tex:
        n=m.node_tree.nodes.new('ShaderNodeTexImage')
        n.image=bpy.data.images[tex]
        m.node_tree.links.new(n.outputs['Color'],shader.inputs['Base Color'])
        surface_image=bpy.data.images.get(tex+'_Surface')
        if surface_image:
            packed=m.node_tree.nodes.new('ShaderNodeTexImage')
            packed.image=surface_image
            channels=m.node_tree.nodes.new('ShaderNodeSeparateColor')
            m.node_tree.links.new(packed.outputs['Color'],channels.inputs['Color'])
            m.node_tree.links.new(channels.outputs['Red'],shader.inputs['Metallic'])
            inverse=m.node_tree.nodes.new('ShaderNodeMath')
            inverse.operation='SUBTRACT'
            inverse.inputs[0].default_value=1
            m.node_tree.links.new(packed.outputs['Alpha'],inverse.inputs[1])
            m.node_tree.links.new(inverse.outputs[0],shader.inputs['Roughness'])
        normal_image=bpy.data.images.get(tex+'_Normal')
        if normal_image:
            normal=m.node_tree.nodes.new('ShaderNodeTexImage')
            normal.image=normal_image
            tangent=m.node_tree.nodes.new('ShaderNodeNormalMap')
            tangent.inputs['Strength'].default_value=.35 if tex=='LanternfishSkin' else .15
            m.node_tree.links.new(normal.outputs['Color'],tangent.inputs['Color'])
            m.node_tree.links.new(tangent.outputs['Normal'],shader.inputs['Normal'])
        if tex=='LanternfishFin':
            m.node_tree.links.new(n.outputs['Alpha'],shader.inputs['Alpha'])
            m.surface_render_method='DITHERED'
    return m

skin=mat('LanternfishSkin',(1,1,1),.4,'LanternfishSkin')
fin=mat('LanternfishFin',(1,1,1),.5,'LanternfishFin')
eye=mat('LanternfishEye',(1,1,1),.12,'LanternfishEye')
mouth=mat('LanternfishMouth',(.004,.006,.008),.5)
em=skin.node_tree.nodes.new('ShaderNodeTexImage')
em.image=bpy.data.images['LanternfishSkin_Emission']
skin.node_tree.links.new(em.outputs['Color'],skin.node_tree.nodes['Principled BSDF'].inputs['Emission Color'])
skin.node_tree.nodes['Principled BSDF'].inputs['Emission Strength'].default_value=2.5

def point(s,x=0,z=0):
    return Vector((x*L,(s-.5)*L,z*L))

stations=np.array([0,.03,.08,.15,.24,.32,.45,.60,.73,.84,.89])
widths=np.array([.009,.028,.052,.063,.060,.050,.039,.029,.020,.011,.005])
heights=np.array([.025,.060,.086,.101,.105,.098,.087,.070,.044,.020,.008])
centres=np.array([.003,.006,.008,.006,0,-.004,-.005,-.003,-.001,0,0])
def profile(s, values):
    i=min(max(int(np.searchsorted(stations,s))-1,0),len(stations)-2)
    d=stations[i+1]-stations[i]
    t=float(np.clip((s-stations[i])/d,0,1))
    slopes=np.gradient(values,stations)
    return ((2*t**3-3*t*t+1)*values[i]+(t**3-2*t*t+t)*d*slopes[i]
        +(-2*t**3+3*t*t)*values[i+1]+(t**3-t*t)*d*slopes[i+1])
def surface(s,theta,extra=0):
    return point(s,(profile(s,widths)+extra)*math.cos(theta),
                 profile(s,centres)+(profile(s,heights)+extra)*math.sin(theta))

data=bpy.data.armatures.new('LanternfishRig')
rig=bpy.data.objects.new('LanternfishRig',data)
bpy.context.collection.objects.link(rig)
bpy.context.view_layer.objects.active=rig
rig.select_set(True)
bpy.ops.object.mode_set(mode='EDIT')
root=data.edit_bones.new('root')
root.head,root.tail=point(.1,z=-.02),point(.2,z=-.02)
knots=[0,.30,.46,.62,.76,.88,1]
names=['head','body_01','body_02','body_03','peduncle','tail']
for i,name in enumerate(names):
    b=data.edit_bones.new(name)
    b.head,b.tail=point(knots[i]),point(knots[i+1])
    b.parent=data.edit_bones[names[i-1] if i else 'root']
for sign,side in [(-1,'R'),(1,'L')]:
    for name,s,z,parent in [('pectoral',.30,-.025,'head'),('pelvic',.54,-.09,'body_02')]:
        b=data.edit_bones.new(name+'_'+side)
        b.head,b.tail=point(s,sign*.035,z),point(s+.08,sign*.12,z-.035)
        b.parent=data.edit_bones[parent]
bpy.ops.object.mode_set(mode='OBJECT')
bone_centres=np.array([.14,.38,.54,.69,.82,.94])
def weights(s):
    i=min(max(int(np.searchsorted(bone_centres,s)),1),len(names)-1)
    t=float(np.clip((s-bone_centres[i-1])/(bone_centres[i]-bone_centres[i-1]),0,1))
    return {names[i-1]:1-t,names[i]:t}

parts=[]
def mesh(name,vertices,faces,material,influences,uvs):
    data=bpy.data.meshes.new(name)
    data.from_pydata(vertices,[],faces)
    data.update()
    assert not data.validate()
    bm=bmesh.new()
    bm.from_mesh(data)
    bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
    bm.to_mesh(data)
    bm.free()
    obj=bpy.data.objects.new(name,data)
    bpy.context.collection.objects.link(obj)
    data.materials.append(material)
    layer=data.uv_layers.new(name='UVMap')
    for polygon in data.polygons:
        polygon.use_smooth=True
        for loop in polygon.loop_indices:
            layer.data[loop].uv=uvs[data.loops[loop].vertex_index]
    groups={}
    for i,assignments in enumerate(influences):
        for bone,value in assignments.items():
            if value>1e-7:
                if bone not in groups: groups[bone]=obj.vertex_groups.new(name=bone)
                groups[bone].add([i],value,'REPLACE')
    parts.append(obj)
    return obj

vertices,uvs,influences,faces=[],[],[],[]
rows,sides=116,48
for row in range(rows+1):
    s=.89*row/rows
    for col in range(sides+1):
        angle=math.tau*col/sides
        vertices.append(surface(s,angle))
        uvs.append((s,col/sides))
        influences.append(weights(s))
for row in range(rows):
    for col in range(sides):
        a=row*(sides+1)+col
        faces.append((a,a+1,a+sides+2,a+sides+1))
faces += [tuple(reversed(range(sides+1))),tuple(rows*(sides+1)+j for j in range(sides+1))]
mesh('ContinuousBody',vertices,faces,skin,influences,uvs)

def membrane(name,root,border,material=fin,bone=None):
    # Closed thin membranes render from both sides without transparent sorting.
    vertices,uvs,influences=[],[],[]
    n=len(border)
    for side in [-1,1]:
        for ray,end in enumerate(border):
            base=root
            if name in ('SoftDorsal','AnalFin'):
                s=float(end.y/L+.5)
                sbase=(.405+.72*(s-.405)) if name=='SoftDorsal' else (.55+.78*(s-.55))
                direction=1 if name=='SoftDorsal' else -1
                base=point(sbase,z=profile(sbase,centres)+direction*(profile(sbase,heights)-.001))
            for row in range(9):
                t=row/8
                p=base.lerp(end,t)
                p.x += side*.00016*L + .0005*L*math.sin(t*math.pi)*math.cos(ray*math.pi)
                vertices.append(p)
                uvs.append((ray/max(1,n-1),t))
                influences.append({bone:1} if bone else weights(float(p.y/L+.5)))
    faces=[]
    count=n*9
    for side in range(2):
        offset=side*count
        for ray in range(n-1):
            for row in range(8):
                a=offset+ray*9+row
                faces.append((a,a+9,a+10,a+1) if side else (a,a+1,a+10,a+9))
    for ray in range(n-1):
        a=ray*9+8
        faces.append((a,a+9,a+9+count,a+count))
    mesh(name,vertices,faces,material,influences,uvs)

def sampled_border(points, count=33):
    points=np.asarray(points)
    positions=np.linspace(0,len(points)-1,count)
    return [point(float(np.interp(t,np.arange(len(points)),points[:,0])),
                  float(np.interp(t,np.arange(len(points)),points[:,1])),
                  float(np.interp(t,np.arange(len(points)),points[:,2]))) for t in positions]

membrane('SoftDorsal',point(.50,z=.064),sampled_border([
    (.405,0,.082),(.438,0,.191),(.48,0,.184),(.55,0,.155),(.66,0,.057)]))
membrane('AnalFin',point(.66,z=-.059),sampled_border([
    (.55,0,-.08),(.60,0,-.170),(.69,0,-.13),(.79,0,-.027)]))
membrane('AdiposeFin',point(.795,z=.026),sampled_border([
    (.765,0,.04),(.79,0,.082),(.82,0,.071),(.85,0,.021)],17))
membrane('ForkedCaudal',point(.855),sampled_border([
    (.85,0,.023),(.95,0,.137),(1,0,.155),(.975,0,.08),(.92,0,0),
    (.973,0,-.08),(.998,0,-.14),(.95,0,-.127),(.85,0,-.023)],49),bone='tail')
for sign,side in [(-1,'R'),(1,'L')]:
    membrane('Pectoral_'+side,point(.29,sign*.048,-.025),sampled_border([
        (.30,sign*.055,-.022),(.37,sign*.17,-.08),(.44,sign*.13,-.115),(.38,sign*.07,-.055)],25),bone='pectoral_'+side)
    membrane('Pelvic_'+side,point(.53,sign*.022,-.09),sampled_border([
        (.52,sign*.025,-.09),(.575,sign*.073,-.157),(.64,sign*.04,-.116)],17),bone='pelvic_'+side)
    verts,uv=[],[]
    for row in range(17):
        phi=math.pi*(.002+.996*row/16)
        for col in range(32):
            a=math.tau*col/32
            verts.append(point(.135+.048*math.sin(phi)*math.cos(a),
                sign*(.050+.025*math.cos(phi)),.035+.053*math.sin(phi)*math.sin(a)))
            uv.append((.5+.5*math.sin(phi)*math.cos(a),.5+.5*math.sin(phi)*math.sin(a)))
    fs=[]
    for row in range(16):
        for col in range(32):
            a=row*32+col
            b=row*32+(col+1)%32
            fs.append((a,b,b+32,a+32))
    fs += [tuple(reversed(range(32))),tuple(16*32+j for j in range(32))]
    mesh('LowProfileEye_'+side,verts,fs,eye,[{'head':1}]*len(verts),uv)

bpy.ops.object.select_all(action='DESELECT')
for obj in parts: obj.select_set(True)
bpy.context.view_layer.objects.active=parts[0]
bpy.ops.object.join()
model=parts[0]
model.name='Lanternfish'
model.parent=rig
mod=model.modifiers.new('Swimming skin','ARMATURE')
mod.object=rig
rig.animation_data_create()
clip=bpy.data.actions.new('Swim')
rig.animation_data.action=clip
for b in rig.pose.bones: b.rotation_mode='XYZ'
for frame in range(1,50):
    phase=math.tau*(frame-1)/48
    for b in rig.pose.bones: b.rotation_euler=(0,0,0)
    for i,name in enumerate(names):
        amplitude=[.003,.025,.055,.095,.125,.14][i]
        b=rig.pose.bones[name]
        basis=b.bone.matrix_local.to_3x3()
        yaw=amplitude*math.sin(phase*3-i*.58)
        b.rotation_euler=(basis.inverted()@Matrix.Rotation(yaw,3,'Z')@basis).to_euler()
    for sign,side in [(-1,'R'),(1,'L')]:
        rig.pose.bones['pectoral_'+side].rotation_euler.z=sign*.12*math.sin(phase*2+.3)
        rig.pose.bones['pelvic_'+side].rotation_euler.z=sign*.045*math.sin(phase*2-.4)
    for b in rig.pose.bones: b.keyframe_insert('rotation_euler',frame=frame)
for curve in clip.fcurves:
    for key in curve.keyframe_points: key.interpolation='LINEAR'
scene=bpy.context.scene
scene.render.fps=30
scene.frame_start,scene.frame_end=1,49
scene.frame_set(1)
assert not model.data.validate()
for v in model.data.vertices:
    assert all(math.isfinite(c) for c in v.co)
    assert 1<=len(v.groups)<=4
    assert abs(sum(g.weight for g in v.groups)-1)<1e-5
scene.frame_set(1)
first_pose=[b.matrix.copy() for b in rig.pose.bones]
scene.frame_set(49)
assert max(abs(a-b) for first,bone in zip(first_pose,rig.pose.bones)
           for row_a,row_b in zip(first,bone.matrix) for a,b in zip(row_a,row_b))<1e-5
scene.frame_set(1)
triangles=sum(len(f.vertices)-2 for f in model.data.polygons)
metadata={'asset':'lanternfish','display_name':'Generalized lanternfish (Diaphus-type)',
    'authorship':'Original project mesh and textures','species_status':'unconfirmed; generalized exhibit illustration',
    'length_metres':L,'scale_status':'provisional exhibit size','bones':len(data.bones),'triangles':triangles,
    'animations':[{'name':'Swim','seconds':1.6,'loop':True}],
    'references':[
        'https://australian.museum/learn/animals/fishes/headlight-lanternfish-diaphus-sp/',
        'https://fishesofaustralia.net.au/home/species/1433',
        'https://journals.plos.org/plosone/article?id=10.1371/journal.pone.0310976'],
    'notes':['Reference anatomy studied; no external photographs copied into textures.',
        'Photophore layout, fin shapes, body width and swim timing are authored approximations, not a species diagnosis.',
        'Reflective flanks use an artistic metallic/smoothness approximation to fish iridophores.']}
(out/'lanternfish.json').write_text(json.dumps(metadata,indent=2))
bpy.ops.file.pack_all()
bpy.ops.wm.save_as_mainfile(filepath=str(out/'lanternfish.blend'))
bpy.ops.object.select_all(action='SELECT')
bpy.ops.export_scene.fbx(filepath=str(out/'lanternfish.fbx'),add_leaf_bones=False,
    bake_anim=True,bake_anim_use_all_actions=True,bake_anim_use_nla_strips=False,
    bake_anim_simplify_factor=0,axis_forward='-Z',axis_up='Y',path_mode='STRIP')
bpy.ops.export_scene.gltf(filepath=str(out/'lanternfish.glb'),export_format='GLB',
    export_animations=True,export_animation_mode='ACTIONS')
print('LANTERNFISH CHECK:',json.dumps(metadata),flush=True)
