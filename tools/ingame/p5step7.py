"""P5 step 7 in game: planet rings. Uses its own save, pgrings (a copy of pgtest), switched to PG 420.0.0-144, whose gas
giant j has icy rings, so pgtest and its vessels stay as they are. Writes p5step7.json and screenshots to PG_TEST_OUT:
the ring status, KSP's map in the Tracking Station from four sides and at the limb, the galaxy map, a vessel on an orbit
through the ring (the camera in the ring plane), inside its inner edge and a few km above it (the fade near the camera),
and flight map view."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

SAVE, STAR, SLOT, BODY = "pgrings", "G92678FBC1719A9CB/S420.0.0/144", 16, "PGSlot16"
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:700], flush=True)
    json.dump(R, open(OUT + "/p5step7.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/s7-{name}.png", width=1280)

def settle(t=60):
    time.sleep(0.5)
    for _ in range(t * 2):
        s = pg("/gmap")
        if not s.get("open") or (not s.get("flying") and not s.get("workerBusy") and not s.get("pendingUploads")): return s
        time.sleep(0.5)
    return s

def ring():
    rings = pg("/rings").get("rings") or []
    return rings[0] if rings else None

if ksp.state().get("scene") != "TRACKSTATION" or ksp.state().get("save") != SAVE:
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)
ksp.guard_save([SAVE])
if ring() is None:
    log("materialize", pg("/materialize", {"star": STAR}).get("message")); time.sleep(2)
r0 = ring()
log("ring", r0)

# 1. KSP's map in the Tracking Station: lit face, from above, from below, against the star; then at the limb.
for name, v in (("front", (20, 25)), ("above", (90, 60)), ("below", (90, -25)), ("backlit", (170, 8)), ("limb", (50, 12))):
    pg("/map-camera", {"body": BODY, "distanceRadii": 3.2 if name == "limb" else 9, "headingDeg": v[0], "pitchDeg": v[1], "sunRelative": "true"})
    time.sleep(3)
    shot("ts-" + name)

# 2. The galaxy map: the ringed giant in the current system's view.
pg("/gmap", {"action": "open"}); settle()
pg("/gmap/view", {"current": "true", "width": 3e-4, "pitchDeg": 30}); time.sleep(4); settle()
bodies = pg("/gmap/view", {"bodyIndex": 0}).get("bodies") or []
j = next((int(b.split(" ", 1)[0]) for b in bodies if b.split(" ", 1)[1].startswith("PG 420.0.0-144 j")), None)
log("gmap.bodies", {"count": len(bodies), "j": j})
if j is not None:
    pg("/gmap/view", {"bodyIndex": j}); time.sleep(3); settle(); time.sleep(2)
    # The planet is framed with its moons; zoom in to a few ring widths (the lock keeps it centred).
    width = 8 * r0["outerKm"] * 1000 / 9.4607304725808e15
    for name, (h, p) in (("above", (30, 35)), ("edge", (30, 6)), ("below", (200, -30))):
        pg("/gmap/view", {"width": width, "headingDeg": h, "pitchDeg": p}); time.sleep(2)
        shot("gmap-" + name)
    log("gmap.view", {k: pg("/gmap").get(k) for k in ("viewWidthLy", "lock", "rollDeg")})
pg("/gmap", {"action": "close"}); time.sleep(1)

# 3. Flight: an orbit through the middle of the ring (the camera in the ring plane), then one inside its inner edge.
ksp.change_scene("SPACECENTER"); time.sleep(4)
ksp.launch_craft("Kerbal X", facility="VAB"); time.sleep(8)
radius = r0["radiusKm"] * 1000
for name, orbit_r in (("through", 0.5 * (r0["innerKm"] + r0["outerKm"]) * 1000), ("inside", radius + 0.6 * (r0["innerKm"] * 1000 - radius))):
    log(f"flight.{name}", pg("/orbit-planet-slot", {"slot": SLOT, "altitude": orbit_r - radius}).get("message"))
    time.sleep(6)
    for hdg, pitch in ((0, 3), (90, 3), (180, -8), (270, 15)):
        pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": 40}); time.sleep(2)
        shot(f"flight-{name}-h{hdg}-p{pitch}")
    log(f"flight.{name}.ring", ring())

# A near pass: an orbit tilted 0.03° crosses the ring plane twice per orbit and climbs about 5 km above it a quarter
# orbit later, so the ring under the vessel shows the fade near the camera.
log("flight.near", pg("/orbit-planet-slot", {"slot": SLOT, "altitude": 0.5 * (r0["innerKm"] + r0["outerKm"]) * 1000 - radius,
                                             "inclinationDeg": 0.03, "meanAnomalyDeg": 90}).get("message"))
time.sleep(6)
r = pg("/rings")
log("flight.near.height", {k: r.get(k) for k in ("vesselBody", "vesselPlaneHeightKm", "vesselRadiusKm")})
for hdg in (0, 180):
    pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": 55, "distance": 60}); time.sleep(2)
    shot(f"flight-near-h{hdg}")

# 4. Flight map view.
pg("/map", {"on": "true"}); time.sleep(3)
pg("/map-camera", {"body": BODY, "distanceRadii": 7, "headingDeg": 40, "pitchDeg": 20, "sunRelative": "true"}); time.sleep(3)
shot("flight-map")
pg("/map", {"on": "false"}); time.sleep(2)
ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
log("end", {"scene": ksp.state().get("scene"), "ring": ring() is not None})
print("DONE", flush=True)
