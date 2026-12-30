"""Procedural X3 Pro model. blender -b --factory-startup -P mouse.py -- OUTDIR HEIGHT SAMPLES colour[,colour] [masks]"""
import bpy, sys, math, json, os
import numpy as np
from mathutils import Vector
from bpy_extras.object_utils import world_to_camera_view

out, H, SAMPLES, cols = sys.argv[sys.argv.index('--') + 1:][:4]
MASKS = 'masks' in sys.argv; SIDE = 'side' in sys.argv; H = int(H); SAMPLES = int(SAMPLES)
bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene
opt = lambda k, d: float(next((a[len(k) + 1:] for a in sys.argv if a.startswith(k + '=')), d))
HS = opt('hs', .81)                                          # drawn a little lower than measured: reads slimmer from above
PX = 6.13; Y = lambda p: (387 - p) / PX                       # reference picture pixels -> mm, front is +y

# half width of the outline, measured from above
op = np.array([24, 27, 34, 45, 60, 80, 110, 150, 200, 250, 300, 350, 400, 450, 500, 540, 580, 620, 660, 700, 725, 740, 747, 750], float)
ow = np.array([0, 38, 74, 103, 128, 150, 168, 173, 176, 177, 176, 175, 176, 180, 187, 189, 187, 177, 157, 122, 87, 55, 28, 0], float) / PX
def smooth(x, xp, fp):                                        # monotone cubic through the points
    h = np.diff(xp); d = np.diff(fp) / h; m = np.zeros_like(fp); m[0] = d[0]; m[-1] = d[-1]
    s = d[:-1] * d[1:] > 0; m[1:-1][s] = (2 * d[:-1] * d[1:] / (d[:-1] + d[1:]))[s]
    i = np.clip(np.searchsorted(xp, x) - 1, 0, len(h) - 1); t = (x - xp[i]) / h[i]
    return fp[i]*(1+2*t)*(1-t)**2 + m[i]*h[i]*t*(1-t)**2 + fp[i+1]*t*t*(3-2*t) + m[i+1]*h[i]*t*t*(t-1)
def W(p): return np.maximum(smooth(p, op, ow), 0)
# profile measured on the manufacturer's side view: distance from the front (mm), height (mm)
PROFILE = np.array([(0,15.2),(1.6,17),(4.8,19.1),(8,20.8),(11.1,22.6),(17.5,25.4),(23.8,28.1),(30.2,30.7),(36.5,33.4),(42.9,35.6),(49.2,37.4),(55.6,38.8),
                    (61.9,39.4),(65,39.5),(71.4,39),(77.8,37.9),(84.1,36),(90.5,33.3),(96.8,29.8),(103.2,25),(109.5,18.8),(115.2,12),(117.4,7.5),(118.6,1)])
def S(p): return smooth(np.clip((p - 24) / PX, 0, 118.6), PROFILE[:, 0], PROFILE[:, 1])
def blend(p, a, b): t = np.clip((p - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)
def PQ(p): k = blend(p, 330, 600); return 7.5 - 4.1 * k, 2.6 - .55 * k          # upright walls in front, soft dome behind
def surf(xmm, p):
    P_, Q_ = PQ(p)
    z = S(p) * np.maximum(1 - np.minimum(np.abs(xmm) / np.maximum(W(p), 1e-6), 1) ** P_, 0) ** (1 / Q_)
    return z - 1.1 * np.exp(-((np.abs(xmm) - 14.5) / 6.5) ** 2) * blend(p, 30, 110) * (1 - blend(p, 230, 340))   # finger grooves
def wall(z, p):                                               # half width of the shell at height z
    P_, Q_ = PQ(p); return W(p) * np.maximum(1 - np.clip(z / S(p), 0, 1) ** Q_, 0) ** (1 / P_)
SEAM = np.array([(24, 11), (37, 11.8), (102, 15.8), (199, 22), (270, 25.2), (345, 27.6), (400, 28)], float)       # lower edge of the main buttons

def rrect(x, y, cx, cy, hx, hy, r):
    qx = np.abs(x - cx) - hx + r; qy = np.abs(y - cy) - hy + r
    return np.hypot(np.maximum(qx, 0), np.maximum(qy, 0)) + np.minimum(np.maximum(qx, qy), 0) - r
def mesh(name, X, Yy, Z, mats, matidx=None, wrap=False):
    n, m = X.shape; v = np.stack([X, Yy, Z], -1).reshape(-1, 3)
    i = np.arange(n * m).reshape(n, m)
    if wrap: i = np.concatenate([i, i[:, :1]], 1)
    f = np.stack([i[:-1, :-1], i[:-1, 1:], i[1:, 1:], i[1:, :-1]], -1).reshape(-1, 4)
    me = bpy.data.meshes.new(name); me.vertices.add(len(v)); me.vertices.foreach_set('co', v.ravel().astype('f4'))
    me.loops.add(f.size); me.loops.foreach_set('vertex_index', f.ravel().astype('i4'))
    me.polygons.add(len(f)); me.polygons.foreach_set('loop_start', np.arange(0, f.size, 4, dtype='i4'))
    for a in mats: me.materials.append(a)
    if matidx is not None: me.polygons.foreach_set('material_index', matidx.ravel().astype('i4'))
    me.update(calc_edges=True); me.polygons.foreach_set('use_smooth', np.ones(len(f), bool)); me.validate()
    o = bpy.data.objects.new(name, me); sc.collection.objects.link(o); return o

def mat(name, rgb, rough, coat=0, metal=0, emit=None, strength=0):
    m = bpy.data.materials.new(name); m.use_nodes = True; b = m.node_tree.nodes['Principled BSDF']
    b.inputs['Base Color'].default_value = (*rgb, 1); b.inputs['Roughness'].default_value = rough
    b.inputs['Coat Weight'].default_value = coat; b.inputs['Coat Roughness'].default_value = .08; b.inputs['Metallic'].default_value = metal
    if emit: b.inputs['Emission Color'].default_value = (*emit, 1); b.inputs['Emission Strength'].default_value = strength
    return m
shell = mat('shell', (.012, .013, .015), .5); dark = mat('dark', (.003, .003, .004), .7)
gloss = mat('gloss', (.012, .013, .015), .14, .6); rubber = mat('rubber', (.01, .01, .011), .5)
rim = mat('rim', (.55, .56, .58), .3); led = mat('led', (.6, .6, .6), .3, emit=(1, 1, 1), strength=1.2)
sideF = gloss.copy(); sideF.name = 'sideF'; sideB = gloss.copy(); sideB.name = 'sideB'
left = shell.copy(); left.name = 'left'; right = shell.copy(); right.name = 'right'; plate = shell.copy(); plate.name = 'plate'

# ---- body: dense height field, so seams and the wheel well are carved by distance functions
N, M = 2800, 2400
t = np.linspace(0, math.pi, N); pr = 387 - 363 * np.cos(t); pr[0] += .02; pr[-1] -= .02
u = np.sin(np.linspace(-math.pi / 2, math.pi / 2, M)); Pg, U = np.meshgrid(pr, u, indexing='ij')
X = U * W(Pg); Yy = Y(Pg); Z = surf(X, Pg); Xp = 412 + X * PX
def groove(d, w, depth): return depth * np.exp(-(d / w) ** 4)
sh = rrect(Xp, Pg, 412, 140, wall(smooth(np.clip(Pg, 24, 400), SEAM[:, 0], SEAM[:, 1]), np.clip(Pg, 24, 400)) * PX, 205, 34)   # main buttons: one plate, open at the front
front = Pg < 48
steep = np.abs(np.gradient(Z, axis=1) / np.maximum(np.gradient(X, axis=1), 1e-6))
seam = np.where(front, 99, np.abs(sh) * np.sqrt(1 + np.minimum(steep, 6) ** 2));   # constant width on the walls too
centre = np.where((Pg < 97) | ((Pg > 313) & (Pg < 345)), np.abs(Xp - 412), 99)
slot = rrect(Xp, Pg, 412, 205, 29.5, 108, 27)                 # wheel and indicator
cut = np.minimum(np.minimum(seam, centre), np.abs(slot))
Z = Z - groove(cut, 2.0, 1.5)
well = (slot < 0) & (Pg < 217); Z = np.where(well, Z - 14 * np.clip(-slot / 1.5, 0, 1), Z)
Z = Z + np.where((slot < 0) & ~well, -.35, 0)
Z = np.maximum(Z, .2)
fc = lambda a: (a[:-1, :-1] + a[1:, 1:]) / 2
idx = np.zeros((N - 1, M - 1), int); inside = (fc(sh) < 0) | (fc(Pg) < 60)
inside &= fc(slot) > 0
idx[inside & (fc(U) < 0)] = 2; idx[inside & (fc(U) > 0)] = 3
idx[(fc(slot) < 0) & (fc(Pg) >= 217)] = 4
idx[(rrect(fc(Xp), fc(Pg), 412, 289, 3.6, 10, 3.5) < 0)] = 5
idx[(fc(cut) < 1.5) | ((fc(slot) < 0) & (fc(Pg) < 217))] = 1
low = np.clip(1 - Z / 17, 0, 1) ** 1.6                         # the shell narrows towards the base, most at the nose
Xb = X * (1 - .13 * low); Yb = np.where(Yy > 0, Yy * (1 - .13 * low), Yy * (1 - .06 * low))
body = mesh('body', Xb, Yb, Z * HS, [shell, dark, left, right, plate, led], idx)

# ---- wheel
R, WP = 10.6, 167.; zc = 31.7 * HS - R
a = np.linspace(0, 2 * math.pi, 720, endpoint=False); w = np.linspace(-1, 1, 81); Wg, A = np.meshgrid(w, a, indexing='ij')
rr = R * (1 - .10 * np.abs(Wg) ** 6) - .38 * (np.cos(A * 46) > .35) * (np.abs(Wg) < .8)
rr = np.where(np.abs(Wg) > .995, 5, rr)
wheel = mesh('wheel', Wg * 3.7, Y(WP) + rr * np.cos(A), zc + rr * np.sin(A), [rubber, rim],
             np.where(np.abs((Wg[:-1] + Wg[1:]) / 2) > .84, 1, 0), wrap=True)

# ---- side buttons: tapered pills sitting on the left wall
ZB = np.array([(232, 18.9), (262, 20.6), (300, 22.2), (340, 23.1), (395, 23.1), (446, 21.9)], float)               # arc of the two buttons, parallel to the seam
def pill(name, p0, p1, m, tip, grow=0., out=2.0):
    s = np.linspace(-1, 1, 220); b = np.linspace(0, 2 * math.pi, 128, endpoint=False); Sg, B = np.meshgrid(s, b, indexing='ij')
    p = (p0 + p1) / 2 + Sg * ((p1 - p0) / 2 + grow * PX); far = Sg * tip                  # tip = -1: the rounded, slimmer end is the front one
    k = np.maximum(1 - np.abs(Sg) ** np.where(far > 0, 5, 16), 0) ** .5
    half = (2.6 - .7 * blend(far, -.6, 1)) * k + grow * (k > 0)
    zz = smooth(np.clip(p, 232, 446), ZB[:, 0], ZB[:, 1]) + half * np.sign(np.sin(B)) * np.abs(np.sin(B)) ** .7
    xx = -(wall(zz, p) - .8 + (out + .8) * k ** .7 * np.sign(np.cos(B)) * np.abs(np.cos(B)) ** .6)
    return mesh(name, xx, Y(p), zz * HS, [m], wrap=True)
pill('sf', 236, 334, sideF, -1); pill('sb', 345, 443, sideB, 1)
pill('gapf', 236, 334, dark, -1, .45, .12); pill('gapb', 345, 443, dark, 1, .45, .12)

# ---- camera from above, leaning to the left side so the thumb buttons are visible
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
target = Vector((0, 0, 12)); el, az = math.radians(opt('el', 56)), math.radians(opt('az', 229))
cam.location = target + Vector((math.cos(el) * math.sin(az), math.cos(el) * math.cos(az), math.sin(el))) * 1240
if SIDE: cam.location = target + Vector((-620, 0, 8))
cam.rotation_euler = (target - cam.location).to_track_quat('-Z', 'Y').to_euler(); cam.data.lens = opt('lens', 372); cam.data.clip_end = 5000
sc.render.resolution_x, sc.render.resolution_y = int(H * 1.2), H

def area(name, loc, size, power, col=(1, 1, 1)):
    l = bpy.data.lights.new(name, 'AREA'); l.shape = 'RECTANGLE'; l.size, l.size_y = size; l.energy = power; l.color = col
    o = bpy.data.objects.new(name, l); sc.collection.objects.link(o); o.location = loc
    o.rotation_euler = (Vector((0, 0, 18)) - o.location).to_track_quat('-Z', 'Y').to_euler(); return l
lights = [area('key', (120, 210, 260), (260, 120), 1.5e6), area('left', (-330, 20, 90), (240, 60), .8e6, (.86, .95, 1)),
          area('right', (330, -60, 70), (300, 50), 1.1e6), area('back', (0, -320, 120), (260, 60), .3e6)]
sc.world = bpy.data.worlds.new('w'); sc.world.use_nodes = True
bg = sc.world.node_tree.nodes['Background']; bg.inputs[0].default_value = (.5, .55, .6, 1); bg.inputs[1].default_value = .12

sc.render.engine = 'CYCLES'; cy = sc.cycles
pr_ = bpy.context.preferences.addons['cycles'].preferences
for kind in ('HIP', 'OPTIX', 'CUDA'):
    try:
        pr_.compute_device_type = kind; pr_.get_devices()
        if any(d.type == kind for d in pr_.devices):
            for d in pr_.devices: d.use = d.type == kind and 'Graphics' not in d.name
            cy.device = 'GPU'; print('GPU', [d.name for d in pr_.devices if d.use]); break
    except TypeError: pass
cy.samples = SAMPLES; cy.use_denoising = True; sc.render.film_transparent = True
sc.view_settings.view_transform = 'AgX'; sc.view_settings.look = 'AgX - Medium High Contrast'
sc.render.image_settings.file_format = 'PNG'; sc.render.image_settings.color_mode = 'RGBA'

COL = {'negru': (.012, .013, .015), 'alb': (.78, .79, .80), 'rosu': (.50, .012, .018), 'mov': (.16, .07, .42), 'portocaliu': (.85, .16, .015)}
EXP = {'negru': .35, 'alb': -.35, 'rosu': .1, 'mov': .3, 'portocaliu': -.2}
bpy.context.view_layer.update()
def at(x, p, z=None): return Vector((x, float(Y(p)), HS * float(surf(np.array([x]), np.array([float(p)]))[0]) if z is None else z))
pts = {'left': at(-14, 190), 'right': at(14, 190), 'wheel': at(0, WP, zc + R), 'front': at(-float(W(np.array([290.]))[0]) - .5, 290, 21.6 * HS),
       'rear': at(-float(W(np.array([404.]))[0]) - .5, 400, 23 * HS), 'led': at(0, 289)}
json.dump({k: [round(c, 4) for c in (lambda q: (q.x, 1 - q.y))(world_to_camera_view(sc, cam, v))] for k, v in pts.items()}, open(os.path.join(out, 'points.json'), 'w'))
for c in cols.split(','):
    for m in (shell, left, right, plate, sideF, sideB):
        k = .55 if m in (sideF, sideB) and c != 'negru' else 1      # thumb buttons a shade darker, so they read
        m.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value = (*[v * k for v in COL[c]], 1)
    sc.view_settings.exposure = EXP[c]; sc.render.filepath = os.path.join(out, 'mouse-' + c + '.png'); bpy.ops.render.render(write_still=True)

if MASKS:                                                     # white where the part is visible, transparent elsewhere
    sc.view_settings.view_transform = 'Standard'; sc.view_settings.look = 'None'; sc.view_settings.exposure = 0
    cy.samples = 24; cy.use_denoising = False
    holdout = bpy.data.materials.new('hold'); holdout.use_nodes = True; nt = holdout.node_tree; nt.nodes.clear()
    nt.links.new(nt.nodes.new('ShaderNodeHoldout').outputs[0], nt.nodes.new('ShaderNodeOutputMaterial').inputs[0])
    white = bpy.data.materials.new('white'); white.use_nodes = True; nt = white.node_tree; nt.nodes.clear()
    nt.links.new(nt.nodes.new('ShaderNodeEmission').outputs[0], nt.nodes.new('ShaderNodeOutputMaterial').inputs[0])
    slots = [(o, i, o.data.materials[i]) for o in sc.objects if o.type == 'MESH' for i in range(len(o.data.materials))]
    for name, ms in {'left': [left], 'right': [right], 'wheel': [rubber, rim], 'front': [sideF], 'rear': [sideB], 'dpi': [plate, led], 'led': [led]}.items():
        for o, i, m in slots: o.data.materials[i] = white if m in ms else holdout
        sc.render.filepath = os.path.join(out, 'mask-' + name + '.png'); bpy.ops.render.render(write_still=True)
