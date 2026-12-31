"""Regression checks in set coordinates, using a synthetic prop only. No client assets."""
import itertools
import numpy as np
from PIL import Image
import build_scene as art
import preview as view

FOV = 22
D = view.HALF_HEIGHT / np.tan(np.radians(FOV / 2))
BASIS = np.array([art.X, view.UP, view.FORWARD])
EYE = view.TARGET - D * view.FORWARD
DOWN = -BASIS[:, 1]
CLEARANCE = .075


def scale_for(extent):
    # Normalize by the distance to the native rotator, keeping the backdrop fixed.
    return (D * DOWN[2] + extent) / (D * DOWN[2] - CLEARANCE)


def check_view(data):
    scene = view.rtcore_scene.EmbreeScene()
    mesh = view.mesh_construction.TriangleMesh(scene, data[0][:, :, :3].copy())
    for aspect in (4/3, 16/9, 21/9, 32/9):
        y, x = np.mgrid[.71:-.71:-.006, -.71*aspect:.71*aspect:.006].reshape(2, -1)
        rays = np.stack((x/D, y/D, np.ones_like(x)), axis=1)
        directions = (rays @ BASIS).astype('f')
        hit = scene.run(np.tile(EYE.astype('f'), (len(x), 1)), directions, output=1)
        assert hit['primID'].min() >= 0, f'background gap at {aspect}'
        if aspect == 16/9:
            t = hit['tfar']
            high = (EYE[1] + t * directions[:, 1]) > CLEARANCE
            probe, depth = rays[high], t[high]
    print('PASS: full coverage at 4:3, 16:9, 21:9, 32:9')

    # Slab test the visible prop pixels against oriented boxes in rotator space.
    sizes = [(2.28,.45,.16), (2.42,.21,.14), (1.45,.8,.23), (1.2,.6,.23), (2.5,.6,.18), (3.2,.45,.22)]
    count = 0
    for yaw, tilt in itertools.product(range(-180, 180, 5), range(-30, 31, 15)):
        rot = art.rotation(x=tilt, y=yaw)
        origin = [0, 0, D] @ rot
        ray = probe @ rot + 1.e-12
        for size in sizes:
            half = np.array(size) / 2
            scale = scale_for(np.abs(DOWN @ rot) @ half)
            a, b = (origin-half)/ray, (origin+half)/ray
            front = np.minimum(a, b).max(axis=1)
            back = np.maximum(a, b).min(axis=1)
            blocked = (front < back) & (depth * scale < front)
            assert not blocked.any(), (size, yaw, tilt, blocked.sum())
            count += 1
    print(f'PASS: no foreground obstruction for {count} sampled envelopes at 16:9')


def fixture(material_ids):
    # Fictional hard-surface silhouette. It never enters the embedded art stream.
    art.box('blacked', (-.12,.036,0), (.68,.17,.136))
    art.box('enamel', (.325,.052,0), (.46,.135,.14))
    art.bar('steel', [.48,.05,0], [.89,.05,0], .036)
    art.bar('blacked', [.75,.05,0], [.92,.05,0], .06)
    art.box('enamel', (-.65,.036,0), (.43,.13,.108))
    art.box('enamel', (-.79,-.04,0), (.17,.18,.108), art.rotation(z=-16))
    art.box('rubber', (-.89,-.011,0), (.048,.29,.118), art.rotation(z=-6))
    art.box('rubber', (-.32,-.14,0), (.116,.25,.1), art.rotation(z=-17))
    art.box('steel', (.018,-.146,0), (.162,.27,.112), art.rotation(z=9))
    art.box('steel', (-.12,.13,0), (.56,.032,.113))
    art.box('blacked', (-.16,.169,0), (.155,.08,.086))
    art.bar('blacked', [-.36,.23,0], [.036,.23,0], .054)
    for x in (-.36,-.105,.025):
        art.bar('steel', [x,.23,0], [x+.036,.23,0], .067)
    for i in range(9):
        art.box('rubber', (.162+.043*i,.056,-.07), (.023,.054,.01), art.rotation(z=-18))
    for x in (-.4,-.13,.073):
        art.bar('nickel', [x,.067,-.074], [x,.067,-.066], .013, 8)
    art.box('amber', (-.285,.039,-.07), (.12,.027,.012))
    geom, ids = [], []
    for name, batch in art.batches.items():
        if batch.points:
            geom.append(np.asarray(batch.points, 'f')[batch.triangles])
            ids.extend([material_ids[name]]*len(batch.triangles))
    return np.concatenate(geom), np.array(ids)


def pose(prop, yaw, tilt):
    transform = art.rotation(x=tilt, y=yaw).T @ BASIS
    placed = prop.copy()
    points = prop[:, :, :3] @ transform + D * view.FORWARD
    placed[:, :, :3] = EYE + points / scale_for(-(prop[:, :, :3] @ transform)[:, :, 1].min())
    placed[:, :, 3:6] = prop[:, :, 3:6] @ transform
    assert abs(placed[:, :, 1].min() - CLEARANCE) < 1.e-5
    return placed


def shadow(placed):
    # Sample only the top of the mat; test occlusion of the key, not the model silhouette.
    scene = view.rtcore_scene.EmbreeScene()
    mesh = view.mesh_construction.TriangleMesh(scene, placed[:, :, :3].copy())
    z, x = np.mgrid[-.66:.35:.005, -.91:.91:.005].reshape(2, -1)
    origin = np.stack((x, np.full_like(x,.0052), z), axis=1).astype('f')
    return scene.run(origin, view.KEY-origin, output=1)['tfar'] < 1


if __name__ == '__main__':
    material_ids = {}
    data = view.load(material_ids)
    check_view(data)
    prop, ids = fixture(material_ids)
    poses = [pose(prop, 0, 0), pose(prop, 34, -14)]
    a, b = map(shadow, poses)
    assert min(a.sum(), b.sum(), (a ^ b).sum()) > 500
    print(f'PASS: mat shadow probes covered {a.sum()} -> {b.sum()}, changed {(a ^ b).sum()} of {len(a)}')
    comparison = Image.new('RGB', (1920, 540))
    for i, placed in enumerate(poses):
        merged = np.concatenate([data[0], placed]), np.concatenate([data[1], ids]), data[2]
        comparison.paste(view.render(960, FOV, merged), (960*i, 0))
    (view.ROOT / 'dist').mkdir(exist_ok=True)
    comparison.save(view.ROOT / 'dist' / 'Bay06-lighting-test.jpg', quality=95, subsampling=0)
