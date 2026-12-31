"""Read-only geometry checks for the installed 48982 client. No art is exported."""
from functools import lru_cache
from pathlib import Path
import sys

import numpy as np
from scipy.spatial.transform import Rotation
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler

DATA = Path(sys.argv[1] if len(sys.argv) > 1 and sys.argv[1] != '--lights-only' else 'D:/EFT 5.0') / 'EscapeFromTarkov_Data'
LEVEL = UnityPy.load(str(DATA / 'level161')).file
SIN, COS = np.sin(np.radians(46)), np.cos(np.radians(46))
RIGHT, UP, FORWARD = BASIS = np.array([[0, 0, -1], [SIN, COS, 0], [COS, -SIN, 0]])
PIVOT = np.array([.665, .894 + .305, 5.86])


def vector(v):
    return [v.x, v.y, v.z]


def matrix(t):
    r = t.m_LocalRotation
    result = np.eye(4)
    result[:3, :3] = Rotation.from_quat([*vector(r), r.w]).as_matrix() @ np.diag(vector(t.m_LocalScale))
    result[:3, 3] = vector(t.m_LocalPosition)
    return result


def world(t):
    return world(t.m_Father.read()) @ matrix(t) if t.m_Father.path_id else matrix(t)


def transform(game_id):
    return LEVEL.objects[game_id].read().m_Component[0].component.read()


def find(t, path):
    for name in path.split('/'):
        t = next(c.read() for c in t.m_Children if c.read().m_GameObject.read().m_Name == name)
    return t


@lru_cache(None)
def asset_file(index):
    return UnityPy.load(str(DATA / LEVEL.externals[index-1].path)).file if index else LEVEL


@lru_cache(None)
def mesh(index, path_id):
    handler = MeshHandler(asset_file(index).objects[path_id].read())
    handler.process()
    return np.asarray(handler.m_Vertices)[np.concatenate(handler.get_triangles())]


def branch(t, parent, stowed=()):
    g = t.m_GameObject.read()
    if g.m_Name in stowed:
        return
    local = parent @ matrix(t)
    parts = {c.component.deref().type.name: c.component for c in g.m_Component}
    if 'MeshRenderer' in parts and 'MeshFilter' in parts:
        renderer = parts['MeshRenderer'].read()
        ref = parts['MeshFilter'].read().m_Mesh
        if (renderer.m_CastShadows != 3 and not renderer.m_StaticBatchInfo.subMeshCount
                and renderer.m_Materials and renderer.m_Materials[0].path_id and ref.path_id):
            yield mesh(ref.file_id, ref.path_id) @ local[:3, :3].T + local[:3, 3]
    for link in t.m_Children:
        child = link.read()
        game = child.m_GameObject.read()
        name = game.m_Name.lower()
        if not game.m_IsActive or 'shadow' in name or 'crush' in name:
            continue
        if '_lod' in name and not name.endswith('_lod0'):
            continue
        yield from branch(child, local, stowed)


def geometry(tier, stowed=()):
    bench = transform(9281)
    assert bench.m_GameObject.read().m_Name == '10_workbench' and not bench.m_Father.path_id
    level = find(bench, f'level{tier}')
    props = find(level, 'highlight_transform')
    assert np.allclose(world(props), np.eye(4), atol=2.e-6)
    lamp = find(level, 'light_levels/2light/table_lamp1 (4)')
    for t in [c.read() for c in props.m_Children] + [lamp, transform(29451), transform(30327)]:
        name = t.m_GameObject.read().m_Name
        if name.startswith('GameObject') or name == 'armchair':
            continue
        for triangles in branch(t, world(t.m_Father.read()), stowed):
            yield name, triangles


def check_lights(report):
    # Compare the actual C# fallback constants with local inactive and active nodes.
    import csv
    desk = np.array([[0, 0, -1], [0, 1, 0], [1, 0, 0]])
    with report.open(encoding='utf-8-sig', newline='') as f:
        rows = list(csv.reader(f))[1:]
    assert len(rows) == len({(r[0], r[1]) for r in rows}) == 21
    for tier, path, *record in rows:
        bench = transform(9281)
        props = find(bench, f'level{tier}/highlight_transform')
        node = find(bench, f'level{tier}/light_levels/{path}')
        local = np.linalg.inv(world(props)) @ world(node)
        position = desk @ (local[:3, 3] - [.665, .894, 5.86])
        light = next(c.component.read() for c in node.m_GameObject.read().m_Component
                     if c.component.deref().type.name == 'Light')
        color = light.m_Color
        actual = [*position, color.r, color.g, color.b, light.m_Intensity, light.m_Range]
        values = np.array(record, dtype=float)
        assert np.allclose(values[:8], actual, rtol=0, atol=.00055), (tier, path, values[:8], actual)
        if values[-2] > 0:
            forward = desk @ local[:3, 2]
            assert light.m_Type == 0 and np.allclose(forward/np.linalg.norm(forward), [0, -1, 0], atol=1e-4)
            assert np.allclose(values[-2:], [light.m_SpotAngle, light.m_InnerSpotAngle], atol=.006)
        else:
            assert light.m_Type == 2
    print('PASS: 21 workbench anchors in level161, type, position, color, intensity, range, spot direction and angles')


def scene_for(tier, stowed=()):
    from embreex import rtcore_scene, mesh_construction
    names, chunks = zip(*geometry(tier, stowed))
    table = ['metal_table2 (1)', 'metal_table2', 'metal_table (2)'][tier-1]
    size = np.ptp(chunks[names.index(table)].reshape(-1, 3), axis=0)
    print(f'L{tier}: {len(chunks)} meshes, desk extents (m): {size.round(4)}')
    assert abs(size[2] - (1.315 if tier == 3 else 1.223)) < .005
    assert 'table_lamp1 (4)' in names and 'Hideout_Floor_Default_LOD0' in names
    scene = rtcore_scene.EmbreeScene()
    model = mesh_construction.TriangleMesh(scene, np.concatenate(chunks).astype('f'))
    return scene, model, np.repeat(names, [len(c) for c in chunks])


def cast(scene, origin, rays):
    return scene.run(np.tile(origin.astype('f'), (len(rays), 1)), rays.astype('f'), output=1)


TABLE_FOCUS = np.array([.72, .894 + .075, 5.86])


def coverage(scene, tags, focus=PIVOT):
    for aspect in (4/3, 16/9, 21/9, 32/9):
        v = max(.3825, .68/aspect)
        y, x = np.mgrid[v:-v:120j, -v*aspect:v*aspect:210j].reshape(2, -1)
        rays = np.stack((x, y, np.ones_like(x)), axis=1) @ BASIS
        hit = cast(scene, focus - FORWARD, rays)
        valid = (hit['primID'] >= 0) & (hit['tfar'] > .3) & (hit['tfar'] < 5)
        visible = tags[hit['primID'][valid]]
        print(f'  {aspect:.2f}: {(100 * valid.mean()):.2f}% coverage; lamp {np.count_nonzero(visible == "table_lamp1 (4)")}, desk {np.count_nonzero(np.char.startswith(visible, "metal_table"))}')
        assert valid.all() and 'table_lamp1 (4)' in visible and np.char.startswith(visible, 'metal_table').any()


def clearance(scene, tags, poses):
    # Compare the C# offsets to actual triangles, not another copy of Separation().
    # For each pixel ray in the synthetic box's silhouette, the first bunker surface
    # must be behind its EXIT face. Ignore the portion clipped by the camera.
    y, x = np.mgrid[.3825:-.3825:57j, -.68:.68:101j].reshape(2, -1)
    rays = np.stack((x, y, np.ones_like(x)), axis=1)
    count = 0
    for _, w, h, d, yaw, tilt, offset in poses:
        rot = Rotation.from_euler('xy', [tilt, yaw], degrees=True).as_matrix()
        half = np.array([w, h, d]) / 2
        direction = rays @ rot + 1.e-12
        for zoom in (.45, 1., 2.7):
            centre = zoom * rot[2]
            a, b = (centre-half)/direction, (centre+half)/direction
            entry = np.maximum(.3, np.minimum(a, b).max(axis=1))
            exit_depth = np.maximum(a, b).min(axis=1)
            visible = entry < exit_depth
            assert visible.any()
            selected = rays[visible] @ BASIS
            origin = PIVOT - FORWARD * (zoom + offset)
            hit = cast(scene, origin, selected)
            blocked = (hit['primID'] >= 0) & (hit['tfar'] < exit_depth[visible])
            assert not blocked.any(), (w, yaw, tilt, zoom, offset, np.unique(tags[hit['primID'][blocked]]))
            count += 1
    print(f'  PASS: {count} pose/zoom combinations clear of sampled bunker geometry at 16:9')


def tabletop(scene, tags, poses):
    # Unity desk axes expressed in bunker coordinates. Recreate the oriented box,
    # not its inflated world AABB, and compare the far face with actual geometry.
    desk = np.array([[0, 0, -1], [0, 1, 0], [1, 0, 0]])
    focus = TABLE_FOCUS
    y, x = np.mgrid[.3825:-.3825:57j, -.68:.68:101j].reshape(2, -1)
    rays = np.stack((x, y, np.ones_like(x)), axis=1) @ BASIS
    count = 0
    for _, w, h, d, roll, swing, axis, lift, fit in poses:
        rot = desk.T @ Rotation.from_euler('xy', [roll, swing], degrees=True).as_matrix()
        half = np.array([w, h, d]) / 2
        pivot = np.array([axis, .894 + lift, 5.86])
        direction = rays @ rot + 1.e-12
        for zoom in (fit, max(1., fit), 2.7):
            origin = focus - FORWARD * zoom
            centre = (pivot - origin) @ rot
            a, b = (centre-half)/direction, (centre+half)/direction
            entry = np.minimum(a, b).max(axis=1)
            exit_depth = np.maximum(a, b).min(axis=1)
            visible = entry < exit_depth
            assert visible.any() and entry[visible].min() > .3
            hit = cast(scene, origin, rays[visible])
            blocked = (hit['primID'] >= 0) & (hit['tfar'] < exit_depth[visible])
            assert not blocked.any(), (w, roll, swing, zoom, axis, np.unique(tags[hit['primID'][blocked]]))
            count += 1
    print(f'  PASS: {count} tabletop pose/zoom samples clear of bunker geometry at 16:9')


if __name__ == '__main__':
    output = Path(__file__).resolve().parents[2] / 'obj'
    check_lights(output / 'room-lights.csv')
    if '--lights-only' in sys.argv:
        sys.exit(0)
    stowed = set((output / 'table-stowed.txt').read_text(encoding='utf-8-sig').splitlines())
    if '--startup' in sys.argv:
        # Actual native renderer inputs, not a time estimate or an exported scene.
        from collections import Counter
        for tier in (1, 2, 3):
            def inventory(hidden):
                return Counter((name, triangles.shape, triangles.tobytes())
                               for name, triangles in geometry(tier, hidden))
            full, compact = inventory(()), inventory(stowed)
            assert compact < full and (full.total(), compact.total()) == [(20, 17), (71, 52), (132, 94)][tier - 1]
            assert any(name.startswith('metal_table') for name, _, _ in compact)
            assert any(name == 'table_lamp1 (4)' for name, _, _ in compact)
            print(f'PASS: L{tier} render meshes {full.total()} -> {compact.total()}, deferred {full.total()-compact.total()}')
        sys.exit(0)
    poses = np.loadtxt(output / 'native-poses.csv', delimiter=',', skiprows=1)
    seated = np.loadtxt(output / 'table-poses.csv', delimiter=',', skiprows=1)
    for tier in (1, 2, 3):
        scene, keep, tags = scene_for(tier)
        coverage(scene, tags)
        samples = poses[poses[:, 0] == tier]
        assert len(samples) == 1800
        clearance(scene, tags, samples)
        scene, keep, tags = scene_for(tier, stowed)
        coverage(scene, tags, TABLE_FOCUS)
        samples = seated[seated[:, 0] == tier]
        assert len(samples) == 1800
        tabletop(scene, tags, samples)
