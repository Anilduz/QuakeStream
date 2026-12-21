# Builds src/QuakeStream.Web/wwwroot/data/faults-tr.geojson from the GEM GAF-DB harmonized GeoJSON.
# Usage: python3 -I tools/faults_tr.py gem_active_faults_harmonized.geojson faults-tr.geojson 0.002
# Clips to lon 24-46, lat 34-44, simplifies (Douglas-Peucker, tolerance in degrees), keeps name and slip_type.
import json, sys, math
src, dst = sys.argv[1], sys.argv[2]
tol = float(sys.argv[3]) if len(sys.argv) > 3 else 0.005
X0, X1, Y0, Y1 = 24.0, 46.0, 34.0, 44.0

def clip_seg(p, q):
    (x0, y0), (x1, y1) = p, q
    dx, dy = x1 - x0, y1 - y0
    t0, t1 = 0.0, 1.0
    for pp, qq in ((-dx, x0 - X0), (dx, X1 - x0), (-dy, y0 - Y0), (dy, Y1 - y0)):
        if pp == 0:
            if qq < 0: return None
        else:
            r = qq / pp
            if pp < 0:
                if r > t1: return None
                t0 = max(t0, r)
            else:
                if r < t0: return None
                t1 = min(t1, r)
    return (x0 + t0*dx, y0 + t0*dy), (x0 + t1*dx, y0 + t1*dy), t0 > 0, t1 < 1

def clip_line(coords):
    parts, cur = [], []
    for a, b in zip(coords, coords[1:]):
        r = clip_seg(tuple(a[:2]), tuple(b[:2]))
        if r is None:
            if cur: parts.append(cur); cur = []
            continue
        s, e, cut0, cut1 = r
        if not cur or cut0: 
            if cur: parts.append(cur)
            cur = [s]
        cur.append(e)
        if cut1: parts.append(cur); cur = []
    if cur: parts.append(cur)
    return [p for p in parts if len(p) >= 2]

def perp(p, a, b):
    # planar distance in degrees, longitude scaled by cos(lat)
    k = math.cos(math.radians(a[1]))
    px, ax, bx = p[0]*k, a[0]*k, b[0]*k
    dx, dy = bx - ax, b[1] - a[1]
    if dx == 0 and dy == 0: return math.hypot(px-ax, p[1]-a[1])
    t = max(0, min(1, ((px-ax)*dx + (p[1]-a[1])*dy) / (dx*dx+dy*dy)))
    return math.hypot(px-(ax+t*dx), p[1]-(a[1]+t*dy))

def dp(pts):
    if len(pts) < 3: return pts
    keep = [False]*len(pts); keep[0] = keep[-1] = True
    stack = [(0, len(pts)-1)]
    while stack:
        i, j = stack.pop()
        best, idx = 0, -1
        for k in range(i+1, j):
            d = perp(pts[k], pts[i], pts[j])
            if d > best: best, idx = d, k
        if best > tol:
            keep[idx] = True; stack += [(i, idx), (idx, j)]
    return [p for p, f in zip(pts, keep) if f]

data = json.load(open(src, encoding='utf-8'))
out = []
for f in data['features']:
    g = f.get('geometry')
    if not g: continue
    lines = [g['coordinates']] if g['type'] == 'LineString' else g['coordinates'] if g['type'] == 'MultiLineString' else []
    pieces = []
    for l in lines:
        for part in clip_line(l):
            s = [[round(x, 3), round(y, 3)] for x, y in dp(part)]
            s = [p for i, p in enumerate(s) if i == 0 or p != s[i-1]]
            if len(s) >= 2: pieces.append(s)
    if not pieces: continue
    pr = f.get('properties') or {}
    props = {}
    if pr.get('name'): props['name'] = str(pr['name']).strip()
    if pr.get('slip_type'): props['slip_type'] = str(pr['slip_type']).strip()
    geom = {'type': 'LineString', 'coordinates': pieces[0]} if len(pieces) == 1 else {'type': 'MultiLineString', 'coordinates': pieces}
    out.append({'type': 'Feature', 'properties': props, 'geometry': geom})
json.dump({'type': 'FeatureCollection', 'features': out}, open(dst, 'w', encoding='utf-8'), ensure_ascii=False, separators=(',', ':'))
print(len(out), 'features')
