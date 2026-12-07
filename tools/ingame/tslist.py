"""Tracking Station vessel list in game (docs/double-pool-plan.md step 4b), through GET/POST /ts-list
(src/ProceduralGalaxies/Dev/TrackingRoutes.cs) and /status.

Save: pgdouble (made by dpool.py; two generated systems loaded, vessels in both). Never pgtest or pgrings.
Checks: our list is up in place of stock's; it steps aside while the Galaxy Navigator's panel covers it; the Systems in KSP
box lists both loaded systems with their groups; the star, body and scope filters; a third system loaded into group 1 (the
real loader, POST /gmap/load) parks group 1's vessels, which then show as parked rows ("Parked ·", their star tagged
parked); Fly on a parked vessel loads its system and flies it (same pid); the "Stock vessel list" switch turns our list off
and back on. Screenshots in shots/ for the look (UI-VERIFY points in plan §7, 4b).
Writes tslist.json to PG_TEST_OUT (default tools/ingame/out/tslist). Usage: python3 tslist.py [--switch-save]
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "tslist"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE = "pgdouble"
S = lambda s: "G92678FBC1719A9CB/S" + s
THIRD = [S("420.0.0/1062"), S("420.0.0/794"), S("420.0.0/1190")]   # a system not loaded, to push group 1's system out
R = {"verdicts": {}}

def save():
    json.dump(R, open(os.path.join(OUT, "tslist.json"), "w"), indent=1, default=str)

def verdict(key, ok, detail=""):
    R["verdicts"][key] = {"pass": bool(ok), "detail": str(detail)[:400]}
    print(("PASS " if ok else "FAIL ") + key + (": " + str(detail)[:300] if detail != "" else ""), flush=True)
    save()

def ts(body=None):
    return pg("/ts-list", body) if body is not None else pg("/ts-list")

def shot(name):
    ksp.screenshot(f"{OUT}/shots/{name}.png", width=1600); time.sleep(0.5)

def vessels(t):
    return [r for r in (t.get("rows") or []) if r.get("kind") == "Vessel"]

st = ksp.state()
if st.get("save") in ("pgtest", "pgrings"): sys.exit("refusing: " + st.get("save") + " is loaded")
if st.get("save") != SAVE:
    if st.get("save") and "--switch-save" not in sys.argv: sys.exit("leave " + str(st.get("save")) + " first or pass --switch-save")
    if st.get("scene") == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(10)
ksp.guard_save([SAVE])
if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
time.sleep(3)

t = ts({"navigator": "open"}); time.sleep(1)
verdict("coveredByNavigator", t.get("navigatorPanel") and t.get("coveredByNavigator"),
        "panel %s, list covered %s" % (t.get("navigatorPanel"), t.get("coveredByNavigator")))
shot("0-navigator-open")
t = ts({"navigator": "close", "star": "all", "body": "all", "scope": "all"}); time.sleep(1.5)
t = ts()
R["start"] = {k: t.get(k) for k in ("active", "shown", "filter", "systemsInKsp", "shownVessels", "totalVessels")}
rows = vessels(t)
verdict("up", t.get("active") and t.get("shown") and not t.get("coveredByNavigator") and rows,
        "active %s, shown %s, covered %s, %d vessel rows of %s" % (t.get("active"), t.get("shown"), t.get("coveredByNavigator"), len(rows), t.get("totalVessels")))
box = t.get("systemsInKsp") or []
verdict("systemsBox", sorted(s.get("group") for s in box) == [0, 1], "Systems in KSP: %s" % [(s.get("name"), s.get("group")) for s in box])
shot("1-start")

# Filters: by star, by body, by scope.
stars = sorted({r.get("starKey") for r in rows if r.get("starKey")})
if stars:
    k = next((x for x in stars if not x.endswith("/2147483647")), stars[0])
    fr = vessels(ts({"star": k}))
    verdict("filterStar", fr and all(r.get("starKey") == k for r in fr), "%d vessels for %s" % (len(fr), k))
    bodies = sorted({r.get("body") for r in fr if r.get("body")})
    if bodies:
        br = vessels(ts({"star": k, "body": bodies[0]}))
        verdict("filterBody", br and all(r.get("body") == bodies[0] for r in br), "%d vessels on %s" % (len(br), bodies[0]))
    ts({"star": "all", "body": "all", "scope": "all"})
    inksp = vessels(ts({"scope": "inksp"}))
    verdict("filterInKsp", inksp and not any(r.get("parked") for r in inksp), "%d in KSP" % len(inksp))
    ts({"scope": "all"})

# Park group 1's system by loading a third one into group 1 through the real loader.
g1 = next((s for s in box if s.get("group") == 1), {})
g1sys = g1.get("star")
x = next(s for s in THIRD if s not in [b.get("star") for b in box])
r = pg("/gmap/load", {"star": x, "group": 1}); time.sleep(6)
R["load"] = r
verdict("thirdLoaded", r.get("ok") and r.get("group") == 1, "%s -> group %s; replaced %s, parked %s; notice %s" %
        (r.get("name"), r.get("group"), r.get("replacedName"), r.get("parked"), r.get("notice") or r.get("reason") or r.get("error")))
p = ts({"scope": "parked"})
prow = vessels(p)
from_g1 = [v for v in prow if v.get("starKey") == g1sys]
verdict("parkedRows", prow and all(v.get("parked") for v in prow) and (from_g1 or not r.get("parked")),
        "%d parked vessels; from %s: %d" % (len(prow), g1sys, len(from_g1)))
verdict("parkedStatus", prow and all(str(v.get("status", "")).startswith("Parked") for v in prow), [v.get("status") for v in prow[:3]])
heads = [h for h in (p.get("rows") or []) if h.get("kind") == "Star"]
verdict("parkedStarTag", heads and all("parked" in str(h.get("detail")) for h in heads), [(h.get("title"), h.get("detail")) for h in heads])
shot("2-parked")

# Fly a parked vessel: its system loads, the vessel flies.
pick = [v for v in (from_g1 or prow) if v.get("type") not in (0, 1, 12, 13, 14, 15, 16)]  # not debris, asteroids, flags or ground parts (VesselType)
target = pick[0] if pick else (prow[0] if prow else None)
if target:
    R["target"] = target
    sel = ts({"scope": "all", "star": target.get("starKey"), "select": target.get("key")}); time.sleep(1)
    verdict("selected", sel.get("selected") == target.get("key") and sel.get("parkedSelected") == target.get("key"),
            "selected %s, parked selection %s" % (sel.get("selected"), sel.get("parkedSelected")))
    shot("3-selected-parked")
    f = ts({"fly": True})
    R["fly"] = {k: f.get(k) for k in ("ok", "reason", "flyBusy")}
    t0 = time.time(); flew = None
    while time.time() - t0 < 120:
        time.sleep(3)
        try:
            s = ksp.state()
            av = s.get("activeVessel") or {}
            if s.get("scene") == "FLIGHT" and (av.get("pid") or av.get("id")):
                flew = av; break
        except Exception:
            pass
    want = str(target.get("key")).replace("-", "")
    got = str((flew or {}).get("pid") or (flew or {}).get("id") or "").replace("-", "")
    verdict("flew", flew and got == want, "flying %s (%s), wanted %s (%s); fly reply %s; took %.0f s" %
            ((flew or {}).get("name"), got, target.get("name"), want, R["fly"], time.time() - t0))
    if flew:
        time.sleep(8)
        st2 = status()
        verdict("flightGroups", st2.get("activeVessel") is not None, json.dumps((st2.get("galaxy") or {}).get("groups") or (st2.get("galaxy") or {}).get("here"))[:300])
        shot("4-flying")
        ksp.change_scene("TRACKSTATION", save=False); time.sleep(8)

# The stock list switch.
ts({"stockList": True}); time.sleep(2)
t = ts()
verdict("stockOn", not t.get("active"), "our list active: %s" % t.get("active"))
shot("5-stock")
ts({"stockList": False}); time.sleep(2)
t = ts()
verdict("stockOff", t.get("active") and t.get("shown"), "our list active %s, shown %s" % (t.get("active"), t.get("shown")))
fails = [k for k, v in R["verdicts"].items() if not v["pass"]]
print("DONE; %d FAIL: %s" % (len(fails), ", ".join(fails)), flush=True)
