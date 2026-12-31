"""Author the original Bay 06 diorama. Metres: X right, Y up, Z toward wall."""
import io
import math
from pathlib import Path
import random
import struct

import numpy as np
from scipy.spatial.transform import Rotation

import surfaces

ROOT = Path(__file__).resolve().parents[2]
DATA = ROOT / 'assets' / 'Bay06.egscene'
UP = np.array([0., 1., 0.])
X = np.array([1., 0., 0.])
Z = np.array([0., 0., 1.])
# Albedo tint, metalness, smoothness, incandescent. Textured batches use white tint.
MATERIALS = {
    'wall': ('ffffff', 0, .15), 'planks': ('ffffff', 0, .29), 'mat': ('ffffff', 0, .22),
    'chart': ('ffffff', 0, .14), 'label': ('ffffff', 0, .2), 'enamel': ('ffffff', .31, .44),
    'steel': ('ffffff', .58, .44), 'vise': ('ffffff', .32, .34),
    'rubber': ('262623', .04, .27), 'blacked': ('3e4242', .51, .4), 'nickel': ('afafa2', .67, .5),
    'oxide': ('6e4029', .25, .27), 'brass': ('bf9050', .63, .48), 'red': ('9d2d1f', .08, .34),
    'amber': ('a3652b', .01, .35), 'paper': ('c9ba95', 0, .16), 'cloth': ('887b60', 0, .12),
    'glass': ('514a29', .12, .55), 'reflector': ('e3cb9d', .18, .4, .56),
    'bulb': ('ffeacb', 0, .3, 3.6),
}


def unit(v):
    return v / np.linalg.norm(v)


def rotation(x=0, y=0, z=0):
    return Rotation.from_euler('xyz', (x, y, z), degrees=True).as_matrix()


class Batch:
    def __init__(self):
        self.points, self.triangles = [], []

    def face(self, points, normals=None, uv=None):
        first = len(self.points)
        if normals is None:
            n = unit(np.cross(points[1]-points[0], points[2]-points[0]))
            normals = [n] * len(points)
        if uv is None:
            uv = [(0., 0.), (1., 0.), (1., 1.), (0., 1.)]
        self.points.extend([(*p, *n, *t) for p, n, t in zip(points, normals, uv)])
        for i in range(1, len(points)-1):
            self.triangles.append((first, first+i, first+i+1))


batches = {name: Batch() for name in MATERIALS}


def sheet(mat, center, width, height):
    # UV origin at the lower left. Order the corners so the normal faces out.
    a, b = np.array(width)/2, np.array(height)/2
    batches[mat].face([center-a-b, center-a+b, center+a+b, center+a-b],
                      uv=[(0., 0.), (0., 1.), (1., 1.), (1., 0.)])


def box(mat, pos, size, rot=np.eye(3)):
    x, y, z = (rot * size).T
    for a, b, c in [(x, y, z), (z, x, y), (y, z, x)]:
        sheet(mat, pos+c/2, a, -b)
        sheet(mat, pos-c/2, a, b)


def lathe(mat, pos, axis, profile, count=20, smooth=True):
    # Profile runs in (distance along axis, radius) order. Reversing it creates a liner.
    n = unit(np.array(axis))
    u = unit(np.cross(n, X if abs(n[0]) < .9 else Z))
    v = np.cross(n, u)
    angle = np.arange(count+1) * (math.tau/count)
    ring = np.outer(np.cos(angle), u) + np.outer(np.sin(angle), v)
    for (h, a), (k, b) in zip(profile, profile[1:]):
        lo, hi = pos+n*h, pos+n*k
        normal = (ring*(k-h) - n*(b-a)) / math.hypot(k-h, b-a)
        for i in range(count):
            j = i+1
            p = [lo+a*ring[i], lo+a*ring[j], hi+b*ring[j], hi+b*ring[i]]
            ns = [normal[i], normal[j], normal[j], normal[i]]
            uv = [(i/count,0), (j/count,0), (j/count,1), (i/count,1)]
            if a == 0 or b == 0:
                idx = 0 if a == 0 else 2
                for data in (p, ns, uv):
                    data.pop(idx)
            batches[mat].face(p, ns if smooth else None, uv)


def bar(mat, start, end, radius, count=16):
    p, q = np.array(start), np.array(end)
    h = np.linalg.norm(q-p)
    lathe(mat, p, q-p, [(0, 0), (0, radius), (h, radius), (h, 0)], count, count > 8)


def cable(mat, points, radius):
    for p, q in zip(points, points[1:]):
        bar(mat, p, q, radius, 10)


def shell(pos, angle):
    a = rotation(y=angle) @ X
    lathe('brass', pos, a, [(0,0), (0,.011), (.003,.011), (.003,.010), (.017,.010), (.018,0)])
    lathe('red', pos, a, [(.017,.0098), (.066,.0098), (.068,.008), (.068,0)])
    bar('nickel', pos-a*.0008, pos, .0036)
    for d in (.021, .026, .059):
        bar('paper', pos+a*d, pos+a*(d+.001), .0099)


def lamp():
    # Jointed bracket and an open double-walled rolled shade.
    foot = np.array([-1.14, .04, .34])
    joint = np.array([-1.19, .56, .46])
    pivot = np.array([-.816, .741, .19])
    bar('enamel', foot-UP*.04, foot+UP*.012, .115, 36)
    bar('blacked', foot, foot+UP*.078, .05)
    for d in (-.028, .028):
        cable('enamel', [foot+X*d, joint+X*d, pivot+Z*d], .016)
    for p in (foot+UP*.074, joint, pivot):
        bar('blacked', p-Z*.05, p+Z*.05, .04)
        bar('nickel', p-Z*.056, p-Z*.05, .02, 6)
    cable('rubber', [foot, joint-X*.055, joint+UP*.073, pivot+UP*.026, pivot], .007)
    axis = unit(np.array([.36, -.36, -.86]))
    lathe('blacked', pivot, axis, [(0,0), (.003,.065), (.07,.064), (.082,.052)], 44)
    lathe('enamel', pivot, axis, [(.062,.055), (.082,.089), (.101,.122), (.15,.161),
          (.219,.186), (.238,.19), (.244,.19), (.247,.186)], 64)
    lathe('reflector', pivot, axis, [(.247,.186), (.237,.185), (.217,.182), (.148,.157),
          (.10,.116), (.075,.066), (.075,0)], 64)
    lathe('nickel', pivot, axis, [(.235,.189), (.239,.193), (.245,.193), (.248,.185)], 64)
    lathe('paper', pivot, axis, [(.072,.047), (.127,.044), (.13,0)], 32)
    lathe('bulb', pivot, axis, [(.125,.029), (.158,.033), (.177,.048), (.203,.054),
          (.224,.048), (.239,.031), (.245,0)], 36)


def vise():
    # Keep the jaws below the working area, even with the long end of a model tilted down.
    center = np.array([.987, .0, -.661])
    first = {name: len(batch.points) for name, batch in batches.items()}
    rot = rotation(y=23)
    def at(x,y,z):
        return center + rot @ [x,y,z]
    lathe('vise', center, UP, [(0,.168), (.028,.168), (.035,.132), (.054,.123), (.054,0)], 44)
    for x in (-.117, .117):
        bar('nickel', at(x,.03,.084), at(x,.05,.084), .017, 6)
    box('vise', at(0,.108,.024), (.21,.114,.24), rot)
    box('steel', at(0,.134,-.12), (.16,.068,.38), rot)
    for z in (-.171, .044):
        box('vise', at(0,.199,z), (.206,.15,.09), rot)
        box('blacked', at(0,.262,z), (.237,.061,.103), rot)
        box('steel', at(0,.293,z), (.236,.011,.103), rot)
        for x in (-.082,.082):
            bar('nickel', at(x,.26,z-.056), at(x,.26,z-.05), .01, 8)
    bar('vise', at(0,.14,-.35), at(0,.14,-.18), .062, 28)
    bar('nickel', at(0,.14,-.39), at(0,.14,-.35), .046, 24)
    bar('steel', at(-.208,.114,-.369), at(.17,.162,-.369), .013)
    for x in (-.208, .17):
        bar('nickel', at(x-.02,.14+x*.125,-.369), at(x+.02,.14+x*.125,-.369), .027)
    for name, batch in batches.items():
        for i in range(first[name], len(batch.points)):
            vertex = batch.points[i]
            batch.points[i] = (*(center + .8*(vertex[:3]-center)), *vertex[3:])


def tools():
    # Long-nose pliers, two screwdrivers, ring spanner and small loose hardware.
    pivot = np.array([-.72, .022, -.453])
    for sign in (-1, 1):
        a = rotation(y=-40 + 13*sign) @ X
        p = pivot + UP*.005*sign
        bar('steel', p-.083*a, p+.046*a, .012, 8)
        lathe('red', p, a, [(-.21,0), (-.205,.019), (-.17,.018), (-.08,.015), (-.06,.019), (-.059,0)])
        lathe('steel', p, a, [(.022,.012), (.119,.003), (.12,0)], 6, False)
    bar('nickel', pivot-UP*.012, pivot+UP*.023, .023)
    bar('blacked', pivot+UP*.023, pivot+UP*.024, .011, 6)
    for x,z,angle,material in [(.50,.358,17,'amber'), (-.45,.394,-155,'red')]:
        a = rotation(y=angle) @ X
        p = np.array([x,.022,z])
        bar('nickel', p-.20*a, p, .006)
        bar('blacked', p-.214*a, p-.19*a, .007, 6)
        lathe(material, p, a, [(0,0), (0,.019), (.018,.017), (.034,.021), (.138,.022), (.157,.014), (.157,0)], 12, False)
        for dist in (.003,.127,.14):
            bar('rubber', p+a*dist, p+a*(dist+.006), .022)
    p, q = np.array([-.42,.007,.53]), np.array([-.113,.007,.408])
    bar('steel', p, q, .007, 6)
    for t in (p,q):
        lathe('nickel', t, UP, [(-.007,.012), (-.007,.024), (.006,.024), (.006,.012), (-.007,.012)], 12)
    for i in range(3):
        shell(np.array([.608+i*.038,.018,-.413-.037*i]), -12+i*7)
    for i in range(6):
        a = rotation(y=-22+i*13) @ X
        p = np.array([-.677+i*.017,.008,.302-i*.005])
        bar('brass', p, p+.043*a, .007, 12)
        bar('brass', p+.04*a, p+.048*a, .005, 12)
        lathe('oxide', p, a, [(.048,.0045),(.06,.004),(.071,0)],12)
    rand = random.Random(4)
    for i in range(32):
        p = np.array([rand.choice([-.60,.62]) + rand.uniform(-.18,.17), .007, rand.uniform(.225,.47)])
        if i%2:
            lathe('steel', p, UP, [(0,.005), (0,.012), (.006,.012), (.006,.005), (0,.005)], 6, False)
        else:
            a = rotation(y=rand.uniform(0,180)) @ X
            bar('blacked', p, p+a*.043, .004, 10)
            bar('nickel', p, p+a*.008, .009, 6)


def desk():
    sheet('planks', np.array([0,0,-.36]), 5.8*X, 2.0*Z)
    box('rubber', (0,.002,-.155), (1.84,.006,1.024))
    sheet('mat', np.array([0,.0052,-.155]), 1.835*X, 1.019*Z)


def wall():
    sheet('wall', np.array([0,.82,.615]), 5.8*X, 2.05*UP)
    box('blacked', (0,.023,.59), (5.8,.046,.04))
    # Wall chart and inspection slip; two strips of ageing masking tape.
    box('paper', (.308,.253,.603), (.276,.354,.003), rotation(z=-7))
    for j in range(9):
        box('oxide', (.32,.36-.026*j,.599), (.165,.0018,.002), rotation(z=-7))
    rot = rotation(z=-2.8)
    pos = np.array([-.053,.257,.595])
    sheet('chart', pos, rot@X*.573, rot@UP*.392)
    for side in (-1,1):
        p = pos + rot @ np.array([side*.245,.17,-.004])
        box('cloth', p, (.14,.041,.002), rotation(z=side*-28))
        bar('brass', p-Z*.005, p, .007)
    # Back left power conduit, rack and bin of sockets.
    for x in (-1.49, -1.405, .99):
        bar('blacked', [x,0,.568], [x,1.6,.568], .029)
        for y in (.2,.55,.9):
            bar('steel', [x,y,.568], [x,y+.04,.568], .036)
    for side in (-1,1):
        box('blacked', (1.295*side,.12,.52), (.68,.24,.145))
        for row in range(2):
            for i in range(3):
                x, y = side*(1.076+.214*i), .06+.117*row
                box('enamel', (x,y,.445), (.201,.104,.022))
                box('paper', (x,y+.02,.432), (.093,.022,.005))
                bar('nickel', (x-.044,y-.013,.416), (x+.044,y-.013,.416), .006)
    for x,z,scale in [(-.898,.48,.93),(-.747,.50,1.18),(.614,.506,1),(.761,.497,1.32)]:
        p = np.array([x,0,z])
        lathe('glass', p, UP, [(0,.052),(.01,.059),(.145*scale,.059),(.17*scale,.031),(.186*scale,.031)],24)
        bar('blacked', p+UP*.18*scale, p+UP*.21*scale, .034, 18)
        bar('brass', p+UP*.18*scale, p+UP*.185*scale, .035, 18)
        sheet('label', p+UP*.084*scale-Z*.059, X*.089, UP*.055)


def trays():
    # Small dented parts pan and a folded shop rag.
    for p in [np.array([-.975,.003,0]), np.array([.926,.004,.225])]:
        box('steel', p, (.278,.006,.181))
        for side in (-1,1):
            box('steel', p+X*.137*side+UP*.029, (.006,.059,.18))
            box('steel', p+Z*.089*side+UP*.029, (.277,.059,.006))
        for i in range(5):
            pt = p+X*(.047*i-.096) + Z*.017*(i%2)
            lathe('nickel', pt, UP, [(.004,.018), (.043,.018), (.043,.012), (.004,.012)], 12)
    for i in range(3):
        box('cloth', (-.862+i*.005,.012+.014*i,.212), (.224,.014,.131), rotation(y=i*6-15))


def draw_groups():
    # Same EGS1 payload, but a material shared between e.g. a bulb socket and a
    # worktop tool must not force both to disappear when only the lamp is in front.
    groups = {}
    for build in (desk, wall, trays, lamp, vise, tools):
        batches.update({name: Batch() for name in MATERIALS})
        build()
        for name, batch in batches.items():
            if batch.triangles:
                groups[build.__name__ + '/' + name] = batch
    return groups


def write():
    groups = draw_groups()
    DATA.parent.mkdir(exist_ok=True)
    images = surfaces.maps()
    with DATA.open('wb') as f:
        f.write(b'EGS1')
        f.write(struct.pack('<i', len(groups)))
        for label, batch in groups.items():
            name = label.split('/')[1]
            tint, metal, gloss, *emission = MATERIALS[name]
            texture = io.BytesIO()
            if name in images:
                images[name].save(texture, 'JPEG', quality=89, subsampling=0)
            points = np.array(batch.points, '<f4')
            faces = np.array(batch.triangles, '<i4')
            assert 0 < len(points) < 65535 and np.isfinite(points).all()
            assert faces.min() == 0 and faces.max() < len(points)
            f.write(struct.pack('<B', len(label)) + label.encode('ascii') + bytes.fromhex(tint))
            f.write(struct.pack('<fffiii', metal, gloss, *([0.] if not emission else emission),
                                len(points), len(faces), texture.tell()))
            f.write(points.tobytes() + faces.tobytes() + texture.getvalue())
    print(f'{DATA}: {DATA.stat().st_size:,} bytes; {len(groups)} batches; '
          f'{sum(len(b.triangles) for b in groups.values()):,} triangles')


if __name__ == '__main__':
    write()
