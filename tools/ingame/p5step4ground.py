"""P5 step 4 in game, part 2: the home sky from the ground in flight at day, dusk and night, and after a save reload.
KSP at the pgtest save or the main menu. Writes p5step4ground.json and screenshots to PG_TEST_OUT."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:400], flush=True)
    json.dump(R, open(OUT + "/p5step4ground.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/s4g-{name}.png", width=1280)

def fade():
    s = pg("/p5/sky")
    return float(s["faceColor"].split(",")[0]), s

sc = ksp.state().get("scene")
if sc == "MAINMENU": ksp.load_save("pgtest", scene="SPACECENTER"); time.sleep(4)
elif sc == "FLIGHT": ksp.change_scene("SPACECENTER", save=False); time.sleep(4)
elif sc != "SPACECENTER": ksp.change_scene("SPACECENTER"); time.sleep(4)
ksp.guard_save(["pgtest"])

# On the pad at home. Stock fades the sky to black by day (daytime fade limit about 500, so the sky stays black until the
# sun is about 115 degrees from the zenith, then switches on: there is no visible dusk) and sets it full in map view.
ksp.launch_craft("Kerbal X", facility="VAB"); time.sleep(8)

def look_up():
    pg("/map", {"on": "false"}); time.sleep(1)
    pg("/p5/flight-camera", {"distance": 25, "heading": 90, "pitch": -25}); time.sleep(2)

look_up()
f, s = fade()
log("pad.day", {k: s.get(k) for k in ("faceColor", "dayTimeFade", "atmosFade")})
shot("pad-day")
night = False
for _ in range(80):
    ksp.warp(index=3); time.sleep(1.0); ksp.warp(index=0); time.sleep(1.5)
    pg("/map", {"on": "false"}); time.sleep(0.5)
    f, s = fade()
    if float(s["dayTimeFade"]) < 0.5:
        night = True
        look_up()
        log("pad.night", {k: s.get(k) for k in ("faceColor", "dayTimeFade", "atmosFade")})
        log("pad.status", {k: pg("/p5/sky-status").get(k) for k in ("shown", "stockFacesHidden", "fade")})
        shot("pad-night")
        pg("/p5/sky-settings", {"enabled": "false"}); time.sleep(2); shot("pad-night-stock")
        pg("/p5/sky-settings", {"enabled": "true"}); time.sleep(2)
        break
log("pad.gotNight", night)

# Reload the save: the home sky is shown again without a rebuild failure.
ksp.change_scene("SPACECENTER", save=False); time.sleep(3)
ksp.change_scene("MAINMENU", save=False); time.sleep(4)
ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(6)
for _ in range(60):
    st = pg("/p5/sky-status")
    if st.get("home", {}).get("ready"): break
    time.sleep(1)
log("reload.status", {k: st.get(k) for k in ("shown", "stockFacesHidden")} | {"home": st.get("home")})
shot("reload-ts")
print("DONE", flush=True)
