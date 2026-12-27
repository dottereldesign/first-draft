"""Create the small display geometry from the pinned, attributed LINZ snapshot."""
import json
from pathlib import Path

root = Path(__file__).resolve().parent.parent
source = json.loads((root / 'src/windows/assets/territories/christchurch.geojson').read_text(encoding='utf-8-sig'))

def distance(p, a, b):
    dx, dy = b[0]-a[0], b[1]-a[1]
    t = max(0, min(1, ((p[0]-a[0])*dx+(p[1]-a[1])*dy)/(dx*dx+dy*dy))) if dx or dy else 0
    return (p[0]-a[0]-t*dx)**2+(p[1]-a[1]-t*dy)**2

def simplify(points):
    if len(points) < 3:
        return points
    distances = [distance(p, points[0], points[-1]) for p in points[1:-1]]
    if max(distances, default=0) <= .00005**2:
        return [points[0], points[-1]]
    split = distances.index(max(distances))+1
    return simplify(points[:split+1])[:-1]+simplify(points[split:])

for feature in source['features']:
    feature['properties'] = {'id': 'linz-'+str(feature['properties']['id']), 'name': feature['properties']['name']}
    geometry = feature['geometry']
    polygons = [geometry['coordinates']] if geometry['type'] == 'Polygon' else geometry['coordinates']
    for polygon in polygons:
        for i, ring in enumerate(polygon):
            reduced = simplify(ring)
            if len(reduced) < 4:
                reduced = ring
            area = sum(a[0]*b[1]-b[0]*a[1] for a, b in zip(reduced, reduced[1:]))
            if (i == 0 and area > 0) or (i != 0 and area < 0):
                reduced = reduced[::-1]
            polygon[i] = [[round(x, 6), round(y, 6)] for x, y in reduced]
output = root / 'explore/christchurch.json'
output.parent.mkdir(exist_ok=True)
output.write_text(json.dumps(source, ensure_ascii=False, separators=(',', ':')), encoding='utf-8')
print(f'{len(source["features"])} suburb shapes; {output.stat().st_size:,} display bytes')
