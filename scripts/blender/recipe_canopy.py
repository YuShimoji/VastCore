"""DS-011 woody plants. Grow once in Blender, then work in RegionPropDeform Y-up metres."""
from dataclasses import dataclass
import heapq
import math
import random

import numpy as np

from recipe_deform import Field, recipe_hash, resolve


def growth_args(p, quick=False):
    # Grow in the original plane's metre space. Fit the skeleton to the requested
    # dimensions only after colonization, so small shrubs don't need tiny KD cells.
    from mathutils import Vector
    angle = math.radians(p.get("branchAngleDeg", 45) - 45)
    return dict(CROWN_C=Vector((0, 0, 7)), CROWN_R=Vector((4.9, 4.9, 3.5)),
                N_LOBES=8, LOBE_R=(2.2, 3.1), CROWN_BASE=3.4, TRUNK_H=2.9,
                N_ATTRACT=max(64, round((500 if quick else 6000)*p["branchDensity"])),
                SEG=0.28, INFLUENCE=2.2, KILL=0.5,
                TROPISM=Vector((0, 0, p.get("upTropism", 0.18) - 0.35*math.sin(angle))),
                PIPE_EXP=2.4, BASE_R=p.get("trunkRadiusM", 0.34))


def grow_stems(p, seed, quick):
    import tree_growth
    rng = random.Random(seed)
    stems = round(p.get("stems", 1))
    args = growth_args(p, quick)
    args["N_ATTRACT"] = max(64, round(args["N_ATTRACT"]/stems))
    # Sparse crowns need a larger search radius to reach the first attractors.
    if args["N_ATTRACT"] < 500:
        args["INFLUENCE"] = 4.0
    for _ in range(stems):
        yield tree_growth.grow(rng, **args)


def check_plane():
    import build_plane_tree as plane
    # The old CLI uses its own constants and an RNG untouched by twig_atlas.
    plane.rng = random.Random(5)
    original = plane.grow()
    reference = dict(heightM=10.5, crownBaseM=3.4, crownWidthM=9.8, crownShape="round",
                     branchAngleDeg=45, branchDensity=1, upTropism=0.18, trunkRadiusM=0.34,
                     leafSizeM=1, leafAmount=4200, deadRatio=0)
    candidate = next(grow_stems(resolve(reference, 5, 0), 5, False))
    if (not np.array_equal([tuple(v) for v in original[0]], [tuple(v) for v in candidate[0]])
            or original[1:] != candidate[1:]):
        raise ValueError("plane skeleton mismatch")
    print("plane seed=5 identical nodes, parents, children and radii:", len(original[0]))


def unit(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-12)


def skeleton(p, seed, quick):
    rng = random.Random(seed)
    shrub = "stems" in p
    stems = round(p.get("stems", 1))
    points, parents, radii = [], [], []
    rotation = rng.random()*math.tau if shrub else 0
    for stem, (pos, par, _, rad, _, _) in enumerate(grow_stems(p, seed, quick)):
        if len(pos) <= 12:
            raise ValueError("no crown growth")
        v = np.array([tuple(q) for q in pos])[:, [0, 2, 1]]
        v[:, 2] *= -1
        h = v[:, 1] / v[:, 1].max()
        if shrub:
            a = rotation + stem*math.tau/stems
            # Separate stem bases as well as their upper shoots.
            v[:, [0, 2]] += np.outer(2.6 + np.minimum(h*2, 1)*2.4, [math.cos(a), math.sin(a)])
            v[:, 1] *= rng.uniform(0.76, 1.0)
            rad = np.array(rad) * (0.018*p["heightM"]/rad[0])
        else:
            base = p["crownBaseM"]
            y = v[:, 1]
            u = np.clip((y-2.9)/(y.max()-2.9), 0, 1)
            shape = p["crownShape"]
            if shape == "cone":
                v[:, [0, 2]] *= (1-0.85*u[:, None])
            elif shape == "oval":
                v[:, [0, 2]] *= (1-0.6*(2*u[:, None]-1)**2)
            elif shape == "wind":
                v[:, 0] += 4*u**2
                v[:, 2] *= 0.72
            if shape == "flat":
                u = 1-(1-u)**2
            v[:, 1] = np.where(y < 2.9, base*y/2.9, base+(p["heightM"]-base)*u)
        parents.extend(i+len(points) if i >= 0 else -1 for i in par)
        points.extend(v)
        radii.extend(rad)
    v = np.array(points)
    if shrub:
        v[:, 1] /= v[:, 1].max()
        # Draw the tallest shoots inward and shorten the outer ones smoothly.
        # Clipping every shoot at a common height produces a flat shelf.
        trim = p["trim"]
        v[:, [0, 2]] *= 1 - trim*v[:, 1:2]**3
        radius = np.linalg.norm(v[:, [0, 2]], axis=1)
        v[:, 1] *= np.exp(-4*trim*(radius/radius.max())**2)
        v[:, 1] *= p["heightM"]/v[:, 1].max()
    v[:, [0, 2]] *= width(p)/max(np.ptp(v[:, [0, 2]], axis=0))
    return v, np.array(parents), np.array(radii)


def width(p):
    return p["spreadM"] if "stems" in p else p["crownWidthM"]


@dataclass
class Mesh:
    vertices: np.ndarray
    normals: np.ndarray
    uv: np.ndarray
    wood_quads: int
    sides: np.ndarray
    root_edges: np.ndarray

    def segments(self):
        # Measure ring centroids on the emitted, already deformed mesh.
        quads = self.vertices[:4*self.wood_quads].astype(float).reshape(-1, 4, 3)
        starts = np.cumsum(self.sides)-self.sides
        return np.add.reduceat(quads[:, [0, 3]], starts, axis=0)/self.sides[:, None, None]

    @property
    def triangles(self):
        return len(self.vertices)//2

    @property
    def leaf_area(self):
        a, b, c, d = self.vertices[self.wood_quads*4:].astype(float).reshape(-1, 4, 3).transpose(1, 0, 2)
        return float((np.linalg.norm(np.cross(b-a, c-a), axis=1).sum()
                      + np.linalg.norm(np.cross(c-a, d-a), axis=1).sum())/2)


def paths(v, par, rad, ids, budget, level):
    """Trace distributed leaf anchors back to roots, compressing only unbranched runs."""
    roots = np.flatnonzero(par < 0)
    # One tip introduces at most one additional fork. Reserve quads for bends.
    limit = budget//8
    anchors = set(ids[:6+len(roots)])
    if len(anchors) > limit:
        raise ValueError("wood budget cannot support the crown and stems")
    choices = np.unique(ids)
    closest = np.full(len(choices), np.inf)
    def cover(node):
        delta = v[choices]-v[node]
        np.minimum(closest, np.einsum("ij,ij->i", delta, delta), out=closest)
    for node in sorted(anchors):
        cover(node)
    while len(anchors) < limit and closest.max() > 1e-12:
        node = choices[closest.argmax()]
        anchors.add(node)
        cover(node)

    used = np.zeros(len(par), dtype=bool)
    for node in anchors:
        while node >= 0 and not used[node]:
            used[node] = True
            node = par[node]
    children = np.bincount(par[used & (par >= 0)], minlength=len(par))
    retain = used & ((children > 1) | (par < 0))
    retain[list(anchors)] = True
    # Spend remaining geometry on long runs before increasing trunk detail.
    runs = []
    for node in np.flatnonzero(retain & (par >= 0)):
        run = []
        j = par[node]
        while not retain[j]:
            run.append(j)
            j = par[j]
        if run:
            heapq.heappush(runs, (-len(run), run))
    count = np.count_nonzero(retain & (par >= 0))
    while runs and count < budget//(4 if level < 2 else 3):
        _, run = heapq.heappop(runs)
        k = len(run)//2
        retain[run[k]] = True
        count += 1
        for sub in (run[:k], run[k+1:]):
            if sub:
                heapq.heappush(runs, (-len(sub), sub))
    edges = np.flatnonzero(retain & (par >= 0))
    parent = par.copy()
    for i in edges:
        while not retain[parent[i]]:
            parent[i] = par[parent[i]]
    sides = np.full(len(edges), 3)
    spare = budget - 3*len(edges)
    # An unbranched trunk has one radius. Upgrade such a run only as a whole:
    # a side count that changes halfway up shows as a step in the silhouette.
    thickest = rad.max()
    widths = rad[edges]
    for radius in np.unique(widths)[::-1]:
        run = np.isclose(widths, radius, rtol=1e-6)
        extra = min(spare//np.count_nonzero(run), round((5-level*2)*radius/thickest))
        if extra < 1:
            break
        sides[run] += extra
        spare -= extra*np.count_nonzero(run)
    return parent, edges, sides


def nearest(centers, segments):
    """Closest point on any finite wood segment, in bounded batches."""
    start = segments[:, 0]
    axis = segments[:, 1]-start
    length2 = np.maximum(np.einsum("ij,ij->i", axis, axis), 1e-16)
    result = np.empty_like(centers)
    for i in range(0, len(centers), 128):
        delta = centers[i:i+128, None]-start
        t = np.clip(np.einsum("ijk,jk->ij", delta, axis)/length2, 0, 1)
        delta -= t[:, :, None]*axis
        j = np.einsum("ijk,ijk->ij", delta, delta).argmin(axis=1)
        result[i:i+128] = start[j]+t[np.arange(len(j)), j, None]*axis[j]
    return result


def wood(v, par, rad, edges, widths):
    # Parent and main child share their end rings. Side shoots start inside
    # the parent with their own radius. Root rings lie on the ground plane.
    rings, result, normals, uv = {}, [], [], []
    for i, sides in zip(edges, widths):
        angles = np.arange(sides) * math.tau/sides
        j = par[i]
        tangent = unit(v[i]-v[j])
        if j in rings:
            start, n0, distance, binormal = rings[j]
            ref = n0[0]
            if len(n0) != sides:
                n0 = np.outer(np.cos(angles), ref) + np.outer(np.sin(angles), binormal)
                start = v[j] + n0*rad[j]
            if rad[i] < 0.85*rad[j]:
                start = v[j] + n0*rad[i]
        else:
            ref = np.array([1., 0., 0.])
            n0 = np.column_stack((np.cos(angles), angles*0, -np.sin(angles)))
            start, distance = v[j]+rad[j]*n0, 0.
        if abs(tangent @ ref) > 0.99:
            ref = np.eye(3)[np.argmin(abs(tangent))]
        b = unit(np.cross(tangent, ref))
        n1 = np.outer(np.cos(angles), np.cross(b, tangent)) + np.outer(np.sin(angles), b)
        end = v[i] + rad[i]*n1
        length = np.linalg.norm(v[i]-v[j])
        rings[i] = end, n1, distance+length, b
        for k in range(sides):
            q = (k+1) % sides
            result.extend((start[k], start[q], end[q], end[k]))
            normals.extend((n0[k], n0[q], n1[q], n1[k]))
            uv.extend(((k/sides, distance), ((k+1)/sides, distance),
                       ((k+1)/sides, distance+length), (k/sides, distance+length)))
    return np.array(result), np.array(normals), np.array(uv)


def foliage(v, par, rad, p, rng):
    # Keep a deterministic subset of living tips. The first six cards protect
    # the crown extrema even at the coarsest LOD.
    tips = np.flatnonzero((par >= 0) & (rad <= min(rad)*1.6) &
                          (v[:, 1] > p.get("crownBaseM", 0.12*p["heightM"])))
    if not len(tips):
        raise ValueError("empty crown")
    rng.shuffle(tips)
    tips = tips[:max(1, round(len(tips)*(1-p["deadRatio"])))]
    count = round(p["leafAmount"]*(1-p["deadRatio"]))
    ids = rng.choice(tips, count)
    ids[:6] = tips[np.r_[v[tips].argmin(axis=0), v[tips].argmax(axis=0)]]
    if "stems" in p:
        roots = np.flatnonzero(par < 0)
        if count < 6+len(roots):
            raise ValueError("too few live cards to cover all stems")
        # Low shoots on every stem survive even the sparsest LOD.
        for i, (root, end) in enumerate(zip(roots, np.r_[roots[1:], len(v)])):
            stem = np.arange(root+1, min(root+12, end))
            ids[6+i] = stem[np.argmin(abs(v[stem, 1]-0.15*p["heightM"]))]
        low = np.flatnonzero((par >= 0) & (v[:, 1] >= 0.12*p["heightM"]) & (v[:, 1] <= 0.45*p["heightM"]))
        if len(low):
            slots = ids[6+len(roots)::5]
            slots[:] = rng.choice(low, len(slots))
    normal = unit(unit(v[ids]-v[tips].mean(axis=0)) + [0, 0.52, 0] + rng.normal(0, 0.42, (count, 3)))
    branch = unit(v[ids]-v[par[ids]])
    right = unit(np.cross(branch + rng.normal(0, 0.33, branch.shape), normal))
    up = np.cross(normal, right)
    corners = np.stack((-right-up, right-up, right+up, -right+up), axis=1)*0.5*p["leafSizeM"]
    tile = rng.integers(4, size=count)
    uv = (np.column_stack((tile % 2, tile//2))[:, None, :] + [[0, 0], [1, 0], [1, 1], [0, 1]])/2
    return ids, corners, normal, uv


def build(recipe, index, policy, quick=False):
    seed = recipe["seed"]
    p = resolve(recipe["params"], seed, index)
    ops = resolve(recipe.get("deform", {}), seed, index)
    # Variant zero preserves the input growth seed for legacy plane comparisons.
    growth_seed = seed if index == 0 else recipe_hash(seed, index, "skeleton")
    v, par, rad = skeleton(p, growth_seed, quick)
    ids, corners, normal, uv = foliage(v, par, rad, p, np.random.default_rng(recipe_hash(seed, index, "cards")))
    # Calibrate the common skeleton before deforming. All LODs use the same
    # undeformed full-detail card envelope and the trunk origin.
    target = np.array([width(p), p["heightM"]])
    phase = recipe_hash(seed, index, "noisePhase")
    for attempt in range(6):
        cards = v[ids, None] + corners
        lo = np.minimum(cards.min(axis=(0, 1)), v.min(axis=0))
        hi = np.maximum(cards.max(axis=(0, 1)), v.max(axis=0))
        field = Field(ops, phase, hi-lo)
        mapped = field.map(cards.reshape(-1, 3))
        span = np.ptp(mapped, axis=0)
        top = mapped[:, 1].max()
        ratio = target / [max(span[0], span[2]), top]
        if attempt == 5 or np.max(abs(ratio-1)) < 0.0005:
            break
        v *= ratio[[0, 1, 0]]
    meshes = []
    for level, lod in enumerate(recipe["lods"]):
        keep = lod.get("leafKeep", 1)
        n = max(6+round(p.get("stems", 0)), round(len(ids)*keep))
        scale = lod.get("leafScale", 1/math.sqrt(keep))
        offsets = corners[:n]*scale
        # Shift larger cards inward, keeping the original skeleton and bounds.
        centers = np.clip(v[ids[:n]], lo-offsets.min(axis=1), hi-offsets.max(axis=1))
        budget = int(policy["lod0Tris"][1]*policy["lodRatios"][level])
        parent, edges, sides = paths(v, par, rad, ids[:n], budget//2-n, level)
        wood_v, wood_n, wood_uv = wood(v, parent, rad, edges, sides)
        # Attach cards on omitted twigs to the nearest retained shoot. Leave
        # room for the deformation gradient and the larger far-LOD cards.
        attachment = nearest(centers, np.stack((v[parent[edges]], v[edges]), axis=1))
        delta = centers-attachment
        reach = p["leafSizeM"]*scale*(0.4 if level < 2 else 0.7)
        centers = attachment + unit(delta)*np.minimum(reach, np.linalg.norm(delta, axis=1, keepdims=True))
        if level > 0:
            # Lean and wind carry enlarged cards past the near plant's outline.
            # Measure that after deformation and pull only those cards back in.
            for _ in range(6):
                cards = field.map((centers[:, None] + offsets).reshape(-1, 3)).reshape(-1, 4, 3)
                centers = (centers + np.maximum(near_lo-cards.min(axis=1), 0)
                           - np.maximum(cards.max(axis=1)-near_hi, 0))
        leaves = (centers[:, None] + offsets).reshape(-1, 3)
        positions = np.vstack((wood_v, leaves))
        if level == 0:
            # Include the actual trunk rings, excluding pruned growth nodes.
            field = Field(ops, phase, np.ptp(positions, axis=0))
        vertices, normals = field.apply(positions, np.vstack((wood_n, normal[:n].repeat(4, axis=0))))
        if level == 0:
            near_lo, near_hi = vertices.min(axis=0), vertices.max(axis=0)
        meshes.append(Mesh(vertices.astype(np.float32), normals.astype(np.float32),
                           np.vstack((wood_uv, uv[:n].reshape(-1, 2))), len(wood_v)//4,
                           sides, par[parent[edges]] < 0))
    return meshes
