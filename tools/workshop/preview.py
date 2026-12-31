"""Offline art check of the actual .egscene stream, not an in-game screenshot.
Requires numpy, Pillow and embreex. Lighting and exposure approximate the Unity rig.
"""
import io
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'obj' / 'render_deps'))
from embreex import rtcore_scene, mesh_construction

KEY = np.array([-.54, .82, -.42], 'f')
PITCH = np.radians(46)
FORWARD = np.array([0, -np.sin(PITCH), np.cos(PITCH)], 'f')
UP = np.array([0, np.cos(PITCH), np.sin(PITCH)], 'f')
TARGET = np.array([0, 0, .075], 'f')
HALF_HEIGHT = .71


def load(material_ids=None):
    points, materials, ids = [], [], []
    with (ROOT / 'assets' / 'Bay06.egscene').open('rb') as data:
        assert data.read(4) == b'EGS1'
        for i in range(struct.unpack('<i', data.read(4))[0]):
            name = data.read(data.read(1)[0]).decode('ascii')
            if material_ids is not None:
                material_ids.setdefault(name.split('/')[-1], i)
            tint = np.array(list(data.read(3)), 'f') / 255
            metal, gloss, emission, nv, nf, length = struct.unpack('<fffiii', data.read(24))
            v = np.frombuffer(data.read(nv*32), '<f4').reshape(-1,8)
            idx = np.frombuffer(data.read(nf*12), '<i4').reshape(-1,3)
            assert idx.min() >= 0 and idx.max() < len(v) and np.isfinite(v).all()
            geom = v[idx]
            a, b, c = geom.transpose(1,0,2)[:,:,:3]
            assert np.all(dot(np.cross(b-a,c-a), geom[:,0,3:6]) > 0), name
            points.append(geom)
            tex = np.asarray(Image.open(io.BytesIO(data.read(length)))) if length else None
            materials.append((tint, metal, gloss, emission, tex))
            ids.extend([i]*nf)
        assert not data.read(1)
    return np.concatenate(points), np.array(ids), materials


def dot(a,b):
    return np.sum(a*b, axis=1, keepdims=True)


def normalized(a):
    return a/np.maximum(1e-6,np.sqrt(dot(a,a)))


def rays(scene, vertices, ids, materials, camera, directions, rng):
    hit = scene.run(np.tile(camera, (len(directions),1)), directions, output=1)
    face = hit['primID']
    assert face.min() >= 0, 'background gap'
    u, v = hit['u'][:,None], hit['v'][:,None]
    tri = vertices[face]
    data = tri[:,0]*(1-u-v) + tri[:,1]*u + tri[:,2]*v
    p, n, st = data[:,:3].copy(), normalized(data[:,3:6]), data[:,6:]
    assert np.mean(dot(n,directions) > 0) < .005, 'backfacing geometry'
    base, props = np.empty_like(n), np.empty_like(n)
    slots = ids[face]
    for i,(tint,metal,gloss,glow,tex) in enumerate(materials):
        m = slots == i
        base[m] = tint
        if tex is not None:
            h,w = tex.shape[:2]
            a,b = np.rint(np.clip(st[m],0,1)*[w-1,h-1]).astype(int).T
            base[m] *= tex[h-1-b,a]/255
        props[m] = metal,gloss,glow
    base **= 2.2
    metal,gloss,glow = np.split(props,3,axis=1)
    origin = p + n*.0003
    # Short, cosine-weighted occlusion rays for contact and creases.
    ao = np.zeros_like(gloss)
    for _ in range(6):
        d = normalized(n + normalized(rng.standard_normal(size=n.shape,dtype='f')))
        t = scene.run(origin, d, output=1)['tfar'][:,None]
        ao += np.clip(t/.13, 0, 1) / 6
    color = base * (.14 * (.22+ao*.78) + glow)
    aim = normalized((np.array([[-.08,0,-.08]], 'f') - KEY))
    outer, inner = np.cos(np.radians([56,32]))
    for pos, tint, intensity, radius, samples in [
            (KEY, (1,.82,.59), 1.45, .018, 8),
            ((.84,.79,-.33), (.55,.72,1), .38, .08, 3),
            ((-.69,.60,-.085), (1,.67,.36), .12, .01, 2)]:
        for _ in range(samples):
            delta = (pos+rng.normal(size=3)*radius).astype('f') - origin
            l = normalized(delta)
            d = np.sqrt(dot(delta,delta))
            visible = 1
            if pos is KEY:
                occluded = scene.run(origin,l,output=1)['tfar'][:,None] < d
                cone = np.clip((dot(-l, aim) - outer)/(inner - outer), 0, 1)
                visible = (1 - .88 * occluded) * cone * cone * (3 - 2*cone)
            nl = np.maximum(dot(l,n),0)
            nh = np.maximum(dot(normalized(l-directions),n),0)
            shine = 7+gloss**2*300
            spec = (.032*(1-metal)+base*metal)*nh**shine*(shine+2)*.125
            light = intensity / (d*d+.11) * np.clip(1-d**2/6,0,1)**2
            color += (base*(1-metal*.72)+spec)*nl*visible*light*np.array(tint)**1.7 / samples
    return color


def render(width, fov, data):
    vertices,ids,materials = data
    rng = np.random.default_rng(42)
    scene = rtcore_scene.EmbreeScene()
    mesh = mesh_construction.TriangleMesh(scene, vertices[:,:,:3].copy())
    height = round(width * 9/16)
    distance = HALF_HEIGHT/np.tan(np.radians(fov)/2)
    camera = (TARGET - FORWARD*distance).astype('f')
    result = np.zeros((height,width,3),'f')
    for y0 in range(0,height,64):
        y1 = min(height,y0+64)
        y,x = np.mgrid[y0:y1,:width].reshape(2,-1).astype('f')
        x = (x+.5-width/2)*2*HALF_HEIGHT/height
        y = (height/2-y-.5)*2*HALF_HEIGHT/height
        d = normalized((FORWARD*distance + y[:,None]*UP + x[:,None]*[1,0,0]).astype('f'))
        hdr = rays(scene, vertices, ids, materials, camera, d, rng)
        result[y0:y1] = hdr.reshape(y1-y0,width,3)
    result = (result * (2.51*result+.03)) / (result * (2.43*result+.59)+.14)
    im = Image.fromarray((np.clip(result,0,1)**(1/2.2)*255).astype('uint8'))
    print(f'Checked {len(vertices)} triangles, {len(materials)} materials @ {width}x{height}, {fov} degrees')
    return im


if __name__ == '__main__':
    image = render(int(sys.argv[1]) if len(sys.argv)>1 else 1600,
                   float(sys.argv[2]) if len(sys.argv)>2 else 22, load())
    (ROOT / 'dist').mkdir(exist_ok=True)
    image.save(ROOT / 'dist' / 'Bay06-preview.jpg', quality=95, subsampling=0)
