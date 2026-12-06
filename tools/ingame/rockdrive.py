"""Rock collisions drive test (pgrings save, PG 420.0.0-1496 g's rock field): a crewed Prospector Rover drives the same
30 s route under each collider rule and the ride is measured, so tuning can be compared (owner, 2026-12-05: smaller
rocks felt like "invisible things", with "bumps or launches").
For each rule (POST /rocks {colliders, minExposed}): set the rover down at the start, release the brakes, wheel throttle
0.7 for 30 s, sampling every 0.25 s the height above the terrain, situation, part count and position. Reports distance,
mean speed, airborne samples (not LANDED), jolts (height change over 0.15 m between samples), the highest lift over the
ride's median height, stalls (under 0.5 m/s for 2 s or more) and parts lost.
Each rule gets a fresh Prospector Rover (crewed by a newly hired pilot, SAS on), so damage in one run cannot skew the
next. Launching makes KSP write the save, so the test runs in its own save, "pgrocks", copied from pgrings' persistent
save when it does not exist yet (2026-12-05: a run in pgrings overwrote the owner's game state).
Usage: python3 rockdrive.py [off] [rocks] [clear] [boulders]
Writes rockdrive.json and shots to PG_TEST_OUT (default tools/ingame/out/rockdrive).
"""
import json, math, os, statistics, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "rockdrive"))
os.makedirs(OUT, exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE, SLOT, R = "pgrocks", 5, 558302
START = (-22.4839, -67.5087)
RULES = [("off (terrain only)", "off", 0.25), ("rocks, every rock 0.4 m and up", "rocks", 0.0), ("rocks, standing 0.25 m clear", "rocks", 0.25)]
# Rule keys on the command line pick a subset (off, rocks, clear, boulders); none runs the three above.
ALL = {"off": RULES[0], "rocks": RULES[1], "clear": RULES[2], "boulders": ("boulders only", "boulders", 0.25)}
if len(sys.argv) > 1: RULES = [ALL[a] for a in sys.argv[1:]]
# Start spots about 40 m apart (0.004 deg on a 558 km body is 39 m); every rule drives from each, the same way.
SPOTS = [(START[0] + dl, START[1] + dn) for dl, dn in ((0, 0), (0.004, 0), (0, 0.004), (-0.004, -0.004))]
OUTR = {}

def save():
    json.dump(OUTR, open(os.path.join(OUT, "rockdrive.json"), "w"), indent=1, default=str)

def colliders():
    for s in pg("/scatter")["slots"]:
        if s["slot"] == "PGSlot%02d" % SLOT:
            return s["rockFields"].get("colliders") or {}
    return {}

saves = os.path.join(os.environ["KAB_KSP_DIR"], "saves")
if not os.path.isdir(os.path.join(saves, SAVE)):
    import shutil
    os.makedirs(os.path.join(saves, SAVE))
    shutil.copy(os.path.join(saves, "pgrings", "persistent.sfs"), os.path.join(saves, SAVE, "persistent.sfs"))
if ksp.state().get("save") != SAVE:
    if ksp.state().get("scene") == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(10)
ksp.guard_save([SAVE])
if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
if (status().get("galaxy") or {}).get("currentSystem") != "G92678FBC1719A9CB/S420.0.0/1496":
    pg("/materialize", {"star": "G92678FBC1719A9CB/S420.0.0/1496"}); time.sleep(10)
for _ in range(5):
    r = pg("/noon-at", {"slot": SLOT, "lon": START[1]}); time.sleep(1.5)
    if r.get("offDeg", 0) < 3: break

def fresh_rover():
    """A new Prospector Rover on the start spot, crewed by a newly hired pilot, brakes on, fuel cells on, SAS on."""
    ksp.change_scene("SPACECENTER", save=False); time.sleep(5)
    pilot = pg("/travel/probe/hire", {"trait": "Pilot"})["hired"][0]["name"]  # after the scene change, which reloads the roster
    ksp.launch_craft("Prospector Rover", facility="SPH", crew=[pilot]); time.sleep(6)
    pg("/orbit-planet-slot", {"slot": SLOT}); time.sleep(6)

runs = [(spot, rule) for spot in range(len(SPOTS)) for rule in RULES]
for spot, (name, level, exposed) in runs:
    pg("/rocks", {"colliders": level, "minExposed": exposed}); time.sleep(1)
    fresh_rover()
    pg("/land-on-planet-slot", {"slot": SLOT, "lat": SPOTS[spot][0], "lon": SPOTS[spot][1], "height": 10})
    ksp.group("brakes", True); ksp.group("Custom01", True)
    # Settled: off rails and landed (a vessel set down eases in and stays packed for a while; throttle does nothing then).
    t_wait = time.time()
    while time.time() - t_wait < 60:
        g = pg("/ground-check")
        if g.get("packed") is False and g.get("situation") == "LANDED": break
        time.sleep(1)
    time.sleep(5)
    ksp.act("actions/control", {"sas": "on"})
    c0 = colliders()
    av = ksp.state().get("activeVessel") or {}
    parts0 = av.get("partCount")
    ksp.group("brakes", False)
    ksp.act("actions/control", {"wheelThrottle": 0.7})
    samples, t0, shot, kicks = [], time.time(), False, 0
    while time.time() - t0 < 30:
        g = pg("/ground-check"); av = ksp.state().get("activeVessel") or {}
        samples.append((time.time() - t0, (g.get("altitude") or 0) - (g.get("terrainAlt") or 0), g.get("situation"),
                        av.get("partCount"), av.get("lat"), av.get("lon"), g.get("packed")))
        # Not rolling 3 s in (and never yet): send brakes off and the throttle again, once a second, at most 3 times.
        if kicks < 3 and 3 < time.time() - t0 < 8 and len(samples) > 8:
            a, b = samples[-9], samples[-1]
            moved = math.hypot((b[4] - a[4]) * R * math.pi / 180, (b[5] - a[5]) * R * math.pi / 180 * math.cos(math.radians(b[4])))
            if moved < 0.5:
                ksp.group("brakes", False); ksp.act("actions/control", {"wheelThrottle": 0.7}); kicks += 1
        if not shot and time.time() - t0 > 12:
            ksp.screenshot(f"{OUT}/{spot}-{level}-{exposed}.png", width=1280); shot = True
        time.sleep(0.25)
    ksp.act("actions/control", {"wheelThrottle": 0.0}); ksp.group("brakes", True); time.sleep(2)
    hs = [s[1] for s in samples]
    med = statistics.median(hs)
    jolts = sum(1 for a, b in zip(hs, hs[1:]) if abs(b - a) > 0.15)
    air = sum(1 for s in samples if s[2] not in ("LANDED", "SPLASHED"))
    dist, speeds = 0.0, []
    for a, b in zip(samples, samples[1:]):
        d = math.hypot((b[4] - a[4]) * R * math.pi / 180, (b[5] - a[5]) * R * math.pi / 180 * math.cos(math.radians(b[4])))
        dist += d
        speeds.append(d / max(b[0] - a[0], 1e-3))
    stall, run = 0.0, 0.0
    for (s, sp) in zip(samples[1:], speeds):
        if s[0] > 3 and sp < 0.5: run += 0.25; stall = max(stall, run)
        else: run = 0.0
    res = {"colliders": c0.get("live"), "minExposed": c0.get("minExposed"), "distanceM": round(dist, 1),
           "meanSpeed": round(dist / 30, 2), "airborneSamples": air, "jolts": jolts, "maxLiftM": round(max(hs) - med, 2),
           "longestStallS": stall, "partsBefore": parts0, "partsAfter": samples[-1][3], "kicks": kicks,
           "packedSamples": sum(1 for x in samples if x[6])}
    OUTR.setdefault(name, []).append(res)
    save()
    print(spot, name, json.dumps(res), flush=True)
# Totals per rule over the spots.
for name, _, _ in RULES:
    rs = OUTR.get(name, [])
    tot = {k: round(sum(r[k] for r in rs), 2) for k in ("distanceM", "airborneSamples", "jolts", "longestStallS")}
    tot["maxLiftM"] = max(r["maxLiftM"] for r in rs)
    tot["partsLostRuns"] = sum(1 for r in rs if r["partsAfter"] != r["partsBefore"])
    tot["runs"] = len(rs)
    OUTR.setdefault("totals", {})[name] = tot
    print("TOTAL", name, json.dumps(tot), flush=True)
save()
print("DONE", flush=True)
