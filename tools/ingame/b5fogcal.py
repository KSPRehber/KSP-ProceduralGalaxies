"""Looks B5 step 4, fog calibration (pgrings save): our ground's aerial fog against stock's on the donor material.
Lands a rover at noon on <body> of <star> (default PG 420.0.0-0 c), takes the 3 km and 15 km views with Terrain Detail
high/ultra (ours) and medium (the donor), each with aerial fog off and on (POST /fog), and prints per screen row the change
the fog makes (on - off, RGB) with the fog-off colour. Matching rows mean matching fog. Restores Terrain Detail.
Shots and fogcal.json go to PG_TEST_OUT (default tools/ingame/out/b5fogcal).
Usage: python3 b5fogcal.py [star] [body display name]
"""
import os, sys, time, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from pgtest import ksp, pg, status
from PIL import Image
OUT = os.environ.get("PG_TEST_OUT", os.path.join(os.path.dirname(os.path.abspath(__file__)), "out", "b5fogcal"))
os.makedirs(OUT, exist_ok=True)
while ksp.state().get('scene') not in ('MAINMENU', 'TRACKSTATION', 'SPACECENTER', 'FLIGHT'): time.sleep(2)
time.sleep(4)
if ksp.state().get('scene') == 'FLIGHT': ksp.change_scene('TRACKSTATION', save=False); time.sleep(5)
ksp.load_save('pgrings', scene='TRACKSTATION'); time.sleep(8); ksp.guard_save(['pgrings'])
star = sys.argv[1] if len(sys.argv) > 1 else 'G92678FBC1719A9CB/S420.0.0/0'
body = sys.argv[2] if len(sys.argv) > 2 else 'PG 420.0.0-0 c'
pg('/materialize', {'star': star}); time.sleep(10)
slot = [s for s in status()['slots'] if (s.get('displayName') or '').replace('^N', '') == body and not s.get('parked')][0]['slot']
pts = pg('/terrain-at', {'slot': slot, 'grid': 14})['points']
dry = [p for p in pts if abs(p['lat']) < 40 and p['biome'] not in ('Water', 'Shores')]
spot = dry[len(dry) // 2]
for _ in range(5):
    r = pg('/noon-at', {'slot': slot, 'lon': spot['lon']}); time.sleep(1.5)
    print('noon', r.get('offDeg'), flush=True)
    if r.get('offDeg', 0) < 3 or r.get('tidallyLocked'): break
ksp.change_scene('SPACECENTER'); time.sleep(4)
ksp.launch_craft('Bug-E Buggy', facility='SPH'); time.sleep(6)
pg('/orbit-planet-slot', {'slot': slot}); time.sleep(6)
pg('/land-on-planet-slot', {'slot': slot, 'lat': spot['lat'], 'lon': spot['lon'], 'height': 10}); ksp.group('brakes', True); time.sleep(20)
q = pg('/gpu').get('terrainQuality', 3)
def rows(path):
    im = Image.open(path).convert('RGB'); w, h = im.size
    out = []
    for y in range(int(h * 0.25), int(h * 0.75), 4):
        px = im.crop((int(w * 0.3), y, int(w * 0.7), y + 4)).get_flattened_data() if hasattr(im, 'get_flattened_data') else list(im.crop((int(w * 0.3), y, int(w * 0.7), y + 4)).getdata())
        out.append((y, [sum(p[i] for p in px) / len(px) for i in range(3)]))
    return out
res = {}
for label, level in (('ours', q), ('donor', 1)):
    pg('/terrain-quality', {'level': level}); time.sleep(4)
    for view, pitch, dist in (('high', 12, 3000), ('air', 18, 15000)):
        pg('/flight-camera', {'headingDeg': 40, 'pitchDeg': pitch, 'distance': dist}); time.sleep(4)
        shots = {}
        for aerial in ('off', 'on'):
            print(pg('/fog', {'slot': slot, 'aerial': aerial}), flush=True); time.sleep(2)
            p = f"{OUT}/{label}-{view}-{aerial}.png"; ksp.screenshot(p, width=1280); shots[aerial] = rows(p)
        res[f"{label}-{view}"] = [(y, [round(a - b, 1) for a, b in zip(on, off)], [round(x, 1) for x in off]) for (y, on), (_, off) in zip(shots['on'], shots['off'])]
pg('/terrain-quality', {'level': q})
json.dump(res, open(OUT + '/fogcal.json', 'w'))
for k, v in res.items():
    print(k)
    for y, d, off in v[::6]: print('  y', y, 'delta', d, 'off', off)
ksp.change_scene('TRACKSTATION', save=False); time.sleep(5)
pg('/materialize', {'star': 'G92678FBC1719A9CB/S420.0.0/144'}); time.sleep(4)
print('DONE')
